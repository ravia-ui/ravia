using UniformTypeIdentifiers;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Native iOS <see cref="IFileDialog"/> backed by <see cref="UIDocumentPickerViewController"/>
/// supporting multi-file picking, folder picking (<see cref="UTTypes.Folder"/>), and save-as destination
/// folder selection presented on the topmost <see cref="UIViewController"/>.
/// </summary>
internal sealed class IosFileDialog(IBridgeHostContext hostContext, IIosHostHooks iosHooks) : IFileDialog
{
    private readonly Lock _delegatesLock = new();
    private readonly HashSet<PickerDelegate> _activeDelegates = new();

    public bool IsSupported => iosHooks.TopViewController is not null;

    public ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return new ValueTask<FileDialogResult>(OpenDeferredAsync(options, cancellationToken));
    }

    public ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return new ValueTask<FileDialogResult>(SaveDeferredAsync(options, cancellationToken));
    }

    private async Task<FileDialogResult> OpenDeferredAsync(
        OpenFileDialogOptions options,
        CancellationToken cancellationToken) =>
        await PresentPickerAsync(
            BuildContentTypes(options),
            allowMultiple: options.AllowMultiple,
            defaultFileName: null,
            cancellationToken).ConfigureAwait(false);

    private async Task<FileDialogResult> SaveDeferredAsync(
        SaveFileDialogOptions options,
        CancellationToken cancellationToken)
    {
        // iOS UIDocumentPickerViewController exports only existing files; for IFileDialog.SaveAsync's
        // destination-path contract, pick a writable folder and compose a sanitized direct-child filename.
        // IosAppleHostHooks resolves child paths back to the cached security-scoped folder NSUrl.
        string fileName = MobileBridgeMapping.SanitizeSaveFileName(options.DefaultFileName);
        return await PresentPickerAsync(
            [UTTypes.Folder],
            allowMultiple: false,
            defaultFileName: fileName,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<FileDialogResult> PresentPickerAsync(
        UTType[] contentTypes,
        bool allowMultiple,
        string? defaultFileName,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<FileDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        UIDocumentPickerViewController? activePicker = null;
        PickerDelegate? activeDelegate = null;

        void CancelAndDismiss()
        {
            _ = tcs.TrySetResult(FileDialogResult.Cancelled);
            UIDocumentPickerViewController? picker = Interlocked.Exchange(ref activePicker, null);
            PickerDelegate? del = Interlocked.Exchange(ref activeDelegate, null);
            if (del is not null)
            {
                UnrootDelegate(del);
            }

            if (picker is not null)
            {
                _ = hostContext.TryPostMainThreadAction(() =>
                {
                    if (picker.PresentingViewController is not null)
                    {
                        picker.DismissViewController(animated: false, completionHandler: null);
                    }
                });
            }
        }

        CancellationTokenRegistration shutdownReg = default;
        try
        {
            shutdownReg = hostContext.ShutdownToken.Register(CancelAndDismiss);
        }
        catch (ObjectDisposedException)
        {
            return FileDialogResult.Cancelled;
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(CancelAndDismiss)
            : default;

        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            UIViewController? presenter = iosHooks.TopViewController;
            if (presenter is null || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
            {
                tcs.TrySetResult(FileDialogResult.Cancelled);
                return;
            }

            var picker = new UIDocumentPickerViewController(contentTypes, asCopy: false)
            {
                AllowsMultipleSelection = allowMultiple,
            };
            var pickerDelegate = new PickerDelegate(
                this,
                iosHooks as IosAppleHostHooks,
                tcs,
                defaultFileName,
                () => _ = Interlocked.Exchange(ref activePicker, null));
            RootDelegate(pickerDelegate);
            Volatile.Write(ref activeDelegate, pickerDelegate);
            Volatile.Write(ref activePicker, picker);
            picker.Delegate = pickerDelegate;
            presenter.PresentViewController(picker, animated: true, completionHandler: null);
        });

        if (!posted)
        {
            tcs.TrySetResult(FileDialogResult.Cancelled);
        }

        try
        {
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            PickerDelegate? remaining = Interlocked.Exchange(ref activeDelegate, null);
            if (remaining is not null)
            {
                UnrootDelegate(remaining);
            }
        }
    }

    private void RootDelegate(PickerDelegate pickerDelegate)
    {
        lock (_delegatesLock)
        {
            _ = _activeDelegates.Add(pickerDelegate);
        }
    }

    private void UnrootDelegate(PickerDelegate pickerDelegate)
    {
        lock (_delegatesLock)
        {
            _ = _activeDelegates.Remove(pickerDelegate);
        }
    }

    private static UTType[] BuildContentTypes(OpenFileDialogOptions options)
    {
        if (options.CanChooseDirectories && !options.CanChooseFiles)
        {
            return [UTTypes.Folder];
        }

        var types = new List<UTType>();
        if (options.CanChooseDirectories)
        {
            types.Add(UTTypes.Folder);
        }

        if (options.Filters is { Length: > 0 })
        {
            for (int i = 0; i < options.Filters.Length; i++)
            {
                string[]? exts = options.Filters[i].Extensions;
                if (exts is null)
                {
                    continue;
                }

                for (int j = 0; j < exts.Length; j++)
                {
                    string cleaned = (exts[j] ?? string.Empty).Trim().TrimStart('.');
                    if (cleaned.Length > 0 && cleaned != "*")
                    {
                        UTType? resolved = UTType.CreateFromExtension(cleaned);
                        if (resolved is not null)
                        {
                            types.Add(resolved);
                        }
                    }
                }
            }
        }

        if (types.Count == 0)
        {
            types.Add(UTTypes.Item);
        }

        return types.ToArray();
    }

    private sealed class PickerDelegate(
        IosFileDialog owner,
        IosAppleHostHooks? appleHooks,
        TaskCompletionSource<FileDialogResult> tcs,
        string? defaultFileName,
        Action onFinished) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            try
            {
                if (urls is null || urls.Length == 0)
                {
                    tcs.TrySetResult(FileDialogResult.Cancelled);
                    return;
                }

                var paths = new List<string>(urls.Length);
                for (int i = 0; i < urls.Length; i++)
                {
                    NSUrl pickedUrl = urls[i];
                    appleHooks?.CacheSecurityScopedUrl(pickedUrl);
                    string? path = pickedUrl.Path;
                    if (!string.IsNullOrEmpty(path))
                    {
                        paths.Add(defaultFileName is not null ? Path.Combine(path, defaultFileName) : path);
                    }
                }

                tcs.TrySetResult(paths.Count > 0 ? FileDialogResult.Selected(paths.ToArray()) : FileDialogResult.Cancelled);
            }
            finally
            {
                onFinished();
                owner.UnrootDelegate(this);
            }
        }

        public override void WasCancelled(UIDocumentPickerViewController controller)
        {
            try
            {
                tcs.TrySetResult(FileDialogResult.Cancelled);
            }
            finally
            {
                onFinished();
                owner.UnrootDelegate(this);
            }
        }
    }
}

/// <summary>
/// Native iOS <see cref="IPrintService"/> backed by <see cref="UIPrintInteractionController"/>.
/// </summary>
internal sealed class IosPrintService(IBridgeHostContext hostContext) : IPrintService
{
    public bool IsSupported => UIPrintInteractionController.PrintingAvailable;

    public ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Unavailable, "AirPrint is not available on this device."));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Cancelled));
        }

        if (!request.IsValid ||
            (request.Kind is PrintDocumentKind.PdfFile or PrintDocumentKind.ImageFile && !File.Exists(request.FilePath)))
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.InvalidRequest, "PrintRequest is invalid or source file does not exist."));
        }

        return new ValueTask<PrintResult>(PrintDeferredAsync(request, cancellationToken));
    }

    private async Task<PrintResult> PrintDeferredAsync(PrintRequest request, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<PrintResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int presentedFlag = 0;

        void CancelPrint()
        {
            _ = tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
            if (Interlocked.Exchange(ref presentedFlag, 0) != 0)
            {
                _ = hostContext.TryPostMainThreadAction(static () =>
                    UIPrintInteractionController.SharedPrintController.Dismiss(animated: false));
            }
        }

        CancellationTokenRegistration shutdownReg = default;
        try
        {
            shutdownReg = hostContext.ShutdownToken.Register(CancelPrint);
        }
        catch (ObjectDisposedException)
        {
            return new PrintResult(PrintStatus.Cancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(CancelPrint)
            : default;

        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
            {
                tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
                return;
            }

            UIPrintInteractionController printer = UIPrintInteractionController.SharedPrintController;
            UIPrintInfo printInfo = UIPrintInfo.PrintInfo;
            printInfo.JobName = request.JobName;
            printInfo.Orientation = request.Landscape
                ? UIPrintInfoOrientation.Landscape
                : UIPrintInfoOrientation.Portrait;
            printInfo.OutputType = request.Kind == PrintDocumentKind.ImageFile
                ? UIPrintInfoOutputType.Photo
                : UIPrintInfoOutputType.General;
            printer.PrintInfo = printInfo;

            if (request.Kind == PrintDocumentKind.PlainText)
            {
                printer.PrintFormatter = new UISimpleTextPrintFormatter(request.TextContent ?? string.Empty);
                printer.PrintingItem = null!;
            }
            else
            {
                printer.PrintFormatter = null!;
                printer.PrintingItem = NSUrl.CreateFileUrl(request.FilePath!, null)!;
            }

            Volatile.Write(ref presentedFlag, 1);
            printer.Present(animated: true, (_, completed, error) =>
            {
                Volatile.Write(ref presentedFlag, 0);
                if (error is not null)
                {
                    tcs.TrySetResult(new PrintResult(PrintStatus.Error, error.LocalizedDescription));
                }
                else
                {
                    tcs.TrySetResult(new PrintResult(completed ? PrintStatus.Completed : PrintStatus.Cancelled));
                }
            });
        });

        if (!posted)
        {
            tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
        }

        return await tcs.Task.ConfigureAwait(false);
    }
}

/// <summary>
/// Fluent <see cref="RaviaAppBuilder"/> extensions wiring native iOS host bridge capabilities
/// (<see cref="IosFileDialog"/>, <see cref="IosPrintService"/>, and <see cref="HostDeepLinkService"/>).
/// </summary>
public static class IosAppBuilderExtensions
{
    /// <summary>
    /// Layers native UIKit <see cref="IFileDialog"/> (folder + save-as), <see cref="IPrintService"/>,
    /// and <see cref="IDeepLinkService"/> defaults onto <paramref name="builder"/>.
    /// </summary>
    public static RaviaAppBuilder UseIosHostBridge(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge((services, hostContext) =>
        {
            if (hostContext.TryGetHostExtension<IIosHostHooks>(out IIosHostHooks? iosHooks))
            {
                services.RegisterOrUpdateDefault<IFileDialog>(() => new IosFileDialog(hostContext, iosHooks));
            }

            services.RegisterOrUpdateDefault<IPrintService>(() => new IosPrintService(hostContext));
            services.RegisterOrUpdateDefault<IBiometrics>(() => new IosBiometrics(hostContext));
            services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new IosAccessibilityAnnouncer(hostContext));
            services.RegisterDefaultIfMissing<IAppDirectories>(static () => new IosAppDirectories());
            services.RegisterIosRestoration(hostContext);
            services.RegisterIosBackgroundTasks();
            if (hostContext.TryGetHostExtension<IDeepLinkHostSource>(out IDeepLinkHostSource? deepLinkSource))
            {
                services.RegisterOrUpdateDefault<IDeepLinkService>(() => new HostDeepLinkService(hostContext, deepLinkSource));
            }
        });
    }

    /// <summary>Registers native iOS <see cref="IRestorationState"/> onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseIosRestoration(this RaviaAppBuilder builder, RestorationOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        RestorationOptions normalized = options.Normalize();
        return builder
            .UseRestoration(normalized)
            .ConfigureBridge((services, hostContext) => services.RegisterIosRestoration(hostContext, normalized));
    }

    /// <summary>Registers native iOS <see cref="IBackgroundTasks"/> (<c>BGTaskScheduler</c>) onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseIosBackgroundTasks(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) => services.RegisterIosBackgroundTasks());
    }

    /// <summary>Registers native iOS <see cref="IRestorationState"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterIosRestoration(
        this RaviaBridgeServices services,
        IBridgeHostContext hostContext,
        RestorationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(hostContext);
        if (hostContext.TryGetHostExtension<IRestorationHostSource>(out IRestorationHostSource? source))
        {
            RestorationOptions effective = (options ?? source.Options).Normalize();
            services.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(source, effective));
        }

        return services;
    }

    /// <summary>Registers native iOS <see cref="IBackgroundTasks"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterIosBackgroundTasks(this RaviaBridgeServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.RegisterOrUpdateDefault<IBackgroundTasks>(static () => IosBackgroundTasks.Instance, ownsLifetime: false);
        return services;
    }
}
