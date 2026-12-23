using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>NSOpenPanel</c> / <c>NSSavePanel</c> implementation of <see cref="IFileDialog"/>.
/// Always defers <c>runModal</c> to the top level of the host UI event loop via
/// <see cref="IBridgeHostContext.PostMainThreadAction"/> so modal panels never nest inside <c>DispatchEvent</c>.
/// </summary>
internal sealed class MacOsFileDialog : IFileDialog
{
    private const nint NsModalResponseOk = 1;
    private const string UtFrameworkPath = "/System/Library/Frameworks/UniformTypeIdentifiers.framework/UniformTypeIdentifiers";

    private static bool s_utLoaded;
    private readonly IBridgeHostContext _context;

    public MacOsFileDialog(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && _context.ApplicationHandle != 0;

    public ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || _context.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return new ValueTask<FileDialogResult>(RunModalDeferredAsync(
            () => RunOpenPanelOnMainThread(options),
            cancellationToken));
    }

    public ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || _context.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return new ValueTask<FileDialogResult>(RunModalDeferredAsync(
            () => RunSavePanelOnMainThread(options),
            cancellationToken));
    }

    private async Task<FileDialogResult> RunModalDeferredAsync(
        Func<FileDialogResult> runPanelOnMainThread,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<FileDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration shutdownReg;
        try
        {
            shutdownReg = _context.ShutdownToken.Register(
                static state => ((TaskCompletionSource<FileDialogResult>)state!).TrySetResult(FileDialogResult.Cancelled),
                tcs);
        }
        catch (ObjectDisposedException)
        {
            return FileDialogResult.Cancelled;
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(
                static state => ((TaskCompletionSource<FileDialogResult>)state!).TrySetResult(FileDialogResult.Cancelled),
                tcs)
            : default;

        bool posted = _context.TryPostMainThreadAction(() =>
        {
            if (_context.ShutdownToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetResult(FileDialogResult.Cancelled);
                return;
            }

            try
            {
                tcs.TrySetResult(runPanelOnMainThread());
            }
            catch
            {
                tcs.TrySetResult(FileDialogResult.Cancelled);
            }
        });

        if (!posted)
        {
            tcs.TrySetResult(FileDialogResult.Cancelled);
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>Normalizes raw filter extensions by stripping whitespace and leading dots.</summary>
    internal static string[] NormalizeExtensions(FileFilter[]? filters)
    {
        if (filters is null || filters.Length == 0)
        {
            return Array.Empty<string>();
        }

        var unique = new List<string>(8);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < filters.Length; i++)
        {
            string[]? exts = filters[i].Extensions;
            if (exts is null)
            {
                continue;
            }

            for (int j = 0; j < exts.Length; j++)
            {
                string cleaned = (exts[j] ?? string.Empty).Trim().TrimStart('.');
                if (cleaned.Length > 0 && cleaned != "*" && seen.Add(cleaned))
                {
                    unique.Add(cleaned);
                }
            }
        }

        return unique.Count == 0 ? Array.Empty<string>() : unique.ToArray();
    }

    [ExcludeFromCodeCoverage]
    private static FileDialogResult RunOpenPanelOnMainThread(OpenFileDialogOptions options)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint cls = ObjCRuntime.GetClass("NSOpenPanel");
            nint panel = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("openPanel"));
            if (panel == 0)
            {
                return FileDialogResult.Cancelled;
            }

            if (!string.IsNullOrEmpty(options.Title))
            {
                ObjCRuntime.MsgSend_Void_IntPtr(panel, ObjCRuntime.RegisterSelector("setTitle:"), ObjCRuntime.CreateNSString(options.Title));
            }

            ApplyDefaultDirectory(panel, options.DefaultDirectory);
            ApplyContentTypeFilters(panel, options.Filters);

            bool canFiles = options.CanChooseFiles || !options.CanChooseDirectories;
            ObjCRuntime.MsgSend_Void_Bool(panel, ObjCRuntime.RegisterSelector("setCanChooseFiles:"), canFiles);
            ObjCRuntime.MsgSend_Void_Bool(panel, ObjCRuntime.RegisterSelector("setCanChooseDirectories:"), options.CanChooseDirectories);
            ObjCRuntime.MsgSend_Void_Bool(panel, ObjCRuntime.RegisterSelector("setAllowsMultipleSelection:"), options.AllowMultiple);

            nint response = ObjCRuntime.MsgSend_Nint(panel, ObjCRuntime.RegisterSelector("runModal"));
            if (response != NsModalResponseOk)
            {
                return FileDialogResult.Cancelled;
            }

            nint urls = ObjCRuntime.MsgSend_IntPtr(panel, ObjCRuntime.RegisterSelector("URLs"));
            if (urls == 0)
            {
                return FileDialogResult.Cancelled;
            }

            nuint count = ObjCRuntime.MsgSend_Nuint(urls, ObjCRuntime.RegisterSelector("count"));
            if (count == 0)
            {
                return FileDialogResult.Cancelled;
            }

            var paths = new List<string>((int)Math.Min(count, 1024));
            nint selObjAt = ObjCRuntime.RegisterSelector("objectAtIndex:");
            nint selPath = ObjCRuntime.RegisterSelector("path");
            for (ulong i = 0; i < count; i++)
            {
                nint url = ObjCRuntime.MsgSend_IntPtr_Ulong(urls, selObjAt, i);
                if (url == 0)
                {
                    continue;
                }

                nint nsPath = ObjCRuntime.MsgSend_IntPtr(url, selPath);
                string? path = ObjCRuntime.ReadNSString(nsPath);
                if (!string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            return paths.Count > 0 ? FileDialogResult.Selected(paths.ToArray()) : FileDialogResult.Cancelled;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static FileDialogResult RunSavePanelOnMainThread(SaveFileDialogOptions options)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint cls = ObjCRuntime.GetClass("NSSavePanel");
            nint panel = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("savePanel"));
            if (panel == 0)
            {
                return FileDialogResult.Cancelled;
            }

            if (!string.IsNullOrEmpty(options.Title))
            {
                ObjCRuntime.MsgSend_Void_IntPtr(panel, ObjCRuntime.RegisterSelector("setTitle:"), ObjCRuntime.CreateNSString(options.Title));
            }

            if (!string.IsNullOrEmpty(options.DefaultFileName))
            {
                ObjCRuntime.MsgSend_Void_IntPtr(
                    panel,
                    ObjCRuntime.RegisterSelector("setNameFieldStringValue:"),
                    ObjCRuntime.CreateNSString(options.DefaultFileName));
            }

            ApplyDefaultDirectory(panel, options.DefaultDirectory);
            ApplyContentTypeFilters(panel, options.Filters);

            nint response = ObjCRuntime.MsgSend_Nint(panel, ObjCRuntime.RegisterSelector("runModal"));
            if (response != NsModalResponseOk)
            {
                return FileDialogResult.Cancelled;
            }

            nint url = ObjCRuntime.MsgSend_IntPtr(panel, ObjCRuntime.RegisterSelector("URL"));
            if (url == 0)
            {
                return FileDialogResult.Cancelled;
            }

            string? path = ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(url, ObjCRuntime.RegisterSelector("path")));
            return !string.IsNullOrEmpty(path) ? FileDialogResult.Selected(path) : FileDialogResult.Cancelled;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static void ApplyDefaultDirectory(nint panel, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
        nint url = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            nsUrlCls,
            ObjCRuntime.RegisterSelector("fileURLWithPath:"),
            ObjCRuntime.CreateNSString(directory));
        if (url != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(panel, ObjCRuntime.RegisterSelector("setDirectoryURL:"), url);
        }
    }

    [ExcludeFromCodeCoverage]
    private static void ApplyContentTypeFilters(nint panel, FileFilter[]? filters)
    {
        string[] extensions = NormalizeExtensions(filters);
        if (extensions.Length == 0)
        {
            return;
        }

        if (!Volatile.Read(ref s_utLoaded))
        {
            _ = NativeLibrary.TryLoad(UtFrameworkPath, out _);
            Volatile.Write(ref s_utLoaded, true);
        }

        nint utTypeCls = ObjCRuntime.GetClass("UTType");
        if (utTypeCls == 0)
        {
            return;
        }

        nint mutArrCls = ObjCRuntime.GetClass("NSMutableArray");
        nint arr = ObjCRuntime.MsgSend_IntPtr(mutArrCls, ObjCRuntime.RegisterSelector("array"));
        if (arr == 0)
        {
            return;
        }

        nint selTypeWithExt = ObjCRuntime.RegisterSelector("typeWithFilenameExtension:");
        nint selAddObj = ObjCRuntime.RegisterSelector("addObject:");
        int added = 0;
        for (int i = 0; i < extensions.Length; i++)
        {
            nint ut = ObjCRuntime.MsgSend_IntPtr_IntPtr(utTypeCls, selTypeWithExt, ObjCRuntime.CreateNSString(extensions[i]));
            if (ut != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(arr, selAddObj, ut);
                added++;
            }
        }

        if (added > 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(panel, ObjCRuntime.RegisterSelector("setAllowedContentTypes:"), arr);
        }
    }
}
