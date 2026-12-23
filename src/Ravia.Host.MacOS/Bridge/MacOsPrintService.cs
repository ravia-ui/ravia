using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>NSPrintOperation</c> implementation of <see cref="IPrintService"/>
/// supporting plain text (<c>NSTextView</c>), images (<c>NSImageView</c>), and PDF files
/// (via lazily loaded <c>PDFKit.framework</c>).
/// </summary>
internal sealed class MacOsPrintService : IPrintService
{
    private const string PdfKitFrameworkPath =
        "/System/Library/Frameworks/PDFKit.framework/PDFKit";

    private static bool s_pdfKitLoaded;
    private readonly IBridgeHostContext _context;

    public MacOsPrintService(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && _context.ApplicationHandle != 0;

    internal static bool ValidateRequest(in PrintRequest request, [MaybeNullWhen(true)] out string error)
    {
        if (!request.IsValid)
        {
            error = "PrintRequest requires a non-empty JobName and a valid FilePath or TextContent.";
            return false;
        }

        if (request.Kind is PrintDocumentKind.PdfFile or PrintDocumentKind.ImageFile &&
            !File.Exists(request.FilePath))
        {
            error = $"Print source file does not exist: '{request.FilePath}'.";
            return false;
        }

        error = null;
        return true;
    }

    public ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Unavailable, "macOS AppKit print service is unavailable."));
        }

        if (cancellationToken.IsCancellationRequested || _context.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Cancelled));
        }

        if (!ValidateRequest(in request, out string? error))
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.InvalidRequest, error));
        }

        return new ValueTask<PrintResult>(RunPrintDeferredAsync(request, cancellationToken));
    }

    [ExcludeFromCodeCoverage]
    private async Task<PrintResult> RunPrintDeferredAsync(PrintRequest request, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<PrintResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration shutdownReg;
        try
        {
            shutdownReg = _context.ShutdownToken.Register(
                static s => ((TaskCompletionSource<PrintResult>)s!).TrySetResult(new PrintResult(PrintStatus.Cancelled)),
                tcs);
        }
        catch (ObjectDisposedException)
        {
            return new PrintResult(PrintStatus.Cancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(
                static s => ((TaskCompletionSource<PrintResult>)s!).TrySetResult(new PrintResult(PrintStatus.Cancelled)),
                tcs)
            : default;

        bool posted = _context.TryPostMainThreadAction(() =>
        {
            if (_context.ShutdownToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
                return;
            }

            try
            {
                tcs.TrySetResult(RunPrintOperationOnMainThread(request));
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new PrintResult(PrintStatus.Error, ex.Message));
            }
        });

        if (!posted)
        {
            tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    [ExcludeFromCodeCoverage]
    private static PrintResult RunPrintOperationOnMainThread(PrintRequest request)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint printInfoCls = ObjCRuntime.GetClass("NSPrintInfo");
            nint sharedInfo = ObjCRuntime.MsgSend_IntPtr(printInfoCls, ObjCRuntime.RegisterSelector("sharedPrintInfo"));
            nint printInfo = sharedInfo != 0
                ? ObjCRuntime.MsgSend_IntPtr(sharedInfo, ObjCRuntime.RegisterSelector("copy"))
                : 0;
            if (printInfo == 0)
            {
                return new PrintResult(PrintStatus.Error, "Failed to copy NSPrintInfo.");
            }

            try
            {
                // NSPaperOrientationPortrait == 0, NSPaperOrientationLandscape == 1
                ObjCRuntime.MsgSend_Void_Nint(
                    printInfo,
                    ObjCRuntime.RegisterSelector("setOrientation:"),
                    request.Landscape ? 1 : 0);

                nint operation = request.Kind switch
                {
                    PrintDocumentKind.PdfFile => CreatePdfPrintOperation(request.FilePath!, printInfo),
                    PrintDocumentKind.ImageFile => CreateImagePrintOperation(request.FilePath!, printInfo),
                    PrintDocumentKind.PlainText => CreatePlainTextPrintOperation(request.TextContent!, printInfo),
                    _ => 0,
                };

                if (operation == 0)
                {
                    return new PrintResult(PrintStatus.Error, "Could not create NSPrintOperation for the requested document.");
                }

                ObjCRuntime.MsgSend_Void_IntPtr(
                    operation,
                    ObjCRuntime.RegisterSelector("setJobTitle:"),
                    ObjCRuntime.CreateNSString(request.JobName));

                bool ok = ObjCRuntime.MsgSend_Bool(operation, ObjCRuntime.RegisterSelector("runOperation"));
                return ok ? new PrintResult(PrintStatus.Completed) : new PrintResult(PrintStatus.Cancelled);
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(printInfo, ObjCRuntime.RegisterSelector("release"));
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint CreatePdfPrintOperation(string filePath, nint printInfo)
    {
        if (!s_pdfKitLoaded)
        {
            _ = NativeLibrary.TryLoad(PdfKitFrameworkPath, out _);
            s_pdfKitLoaded = true;
        }

        nint pdfDocCls = ObjCRuntime.GetClass("PDFDocument");
        if (pdfDocCls == 0)
        {
            return 0;
        }

        nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
        nint fileUrl = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            nsUrlCls,
            ObjCRuntime.RegisterSelector("fileURLWithPath:"),
            ObjCRuntime.CreateNSString(filePath));
        nint alloc = ObjCRuntime.MsgSend_IntPtr(pdfDocCls, ObjCRuntime.RegisterSelector("alloc"));
        nint pdfDoc = ObjCRuntime.MsgSend_IntPtr_IntPtr(alloc, ObjCRuntime.RegisterSelector("initWithURL:"), fileUrl);
        if (pdfDoc == 0)
        {
            return 0;
        }

        _ = ObjCRuntime.MsgSend_IntPtr(pdfDoc, ObjCRuntime.RegisterSelector("autorelease"));
        // PDFPrintScalingMode.PageScaleToFit == 1, autoRotate == true
        return ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
            pdfDoc,
            ObjCRuntime.RegisterSelector("printOperationForPrintInfo:scalingMode:autoRotate:"),
            printInfo,
            1,
            1);
    }

    [ExcludeFromCodeCoverage]
    private static nint CreateImagePrintOperation(string filePath, nint printInfo)
    {
        nint nsImageCls = ObjCRuntime.GetClass("NSImage");
        nint allocImg = ObjCRuntime.MsgSend_IntPtr(nsImageCls, ObjCRuntime.RegisterSelector("alloc"));
        nint image = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            allocImg,
            ObjCRuntime.RegisterSelector("initWithContentsOfFile:"),
            ObjCRuntime.CreateNSString(filePath));
        if (image == 0)
        {
            return 0;
        }

        _ = ObjCRuntime.MsgSend_IntPtr(image, ObjCRuntime.RegisterSelector("autorelease"));
        nint nsImageViewCls = ObjCRuntime.GetClass("NSImageView");
        nint view = ObjCRuntime.MsgSend_IntPtr_CGRect(
            ObjCRuntime.MsgSend_IntPtr(nsImageViewCls, ObjCRuntime.RegisterSelector("alloc")),
            ObjCRuntime.RegisterSelector("initWithFrame:"),
            new ObjCRuntime.CGRect(0, 0, 595, 842));
        _ = ObjCRuntime.MsgSend_IntPtr(view, ObjCRuntime.RegisterSelector("autorelease"));
        ObjCRuntime.MsgSend_Void_IntPtr(view, ObjCRuntime.RegisterSelector("setImage:"), image);

        nint printOpCls = ObjCRuntime.GetClass("NSPrintOperation");
        return ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr(
            printOpCls,
            ObjCRuntime.RegisterSelector("printOperationWithView:printInfo:"),
            view,
            printInfo);
    }

    [ExcludeFromCodeCoverage]
    private static nint CreatePlainTextPrintOperation(string text, nint printInfo)
    {
        nint nsTextViewCls = ObjCRuntime.GetClass("NSTextView");
        nint view = ObjCRuntime.MsgSend_IntPtr_CGRect(
            ObjCRuntime.MsgSend_IntPtr(nsTextViewCls, ObjCRuntime.RegisterSelector("alloc")),
            ObjCRuntime.RegisterSelector("initWithFrame:"),
            new ObjCRuntime.CGRect(0, 0, 540, 720));
        _ = ObjCRuntime.MsgSend_IntPtr(view, ObjCRuntime.RegisterSelector("autorelease"));
        ObjCRuntime.MsgSend_Void_IntPtr(
            view,
            ObjCRuntime.RegisterSelector("setString:"),
            ObjCRuntime.CreateNSString(text));

        nint printOpCls = ObjCRuntime.GetClass("NSPrintOperation");
        return ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr(
            printOpCls,
            ObjCRuntime.RegisterSelector("printOperationWithView:printInfo:"),
            view,
            printInfo);
    }
}
