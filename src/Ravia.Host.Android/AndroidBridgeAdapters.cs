using Android.Content;
using Android.Graphics;
using Android.Graphics.Pdf;
using Android.OS;
using Android.Print;
using Android.Print.Pdf;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Native Android Storage Access Framework (SAF) <see cref="IFileDialog"/> wired through
/// <see cref="IAndroidHostHooks.LaunchActivityForResultAsync"/> supporting folder picking
/// (<c>ACTION_OPEN_DOCUMENT_TREE</c> with <c>TakePersistableUriPermission</c>), save-as
/// (<c>ACTION_CREATE_DOCUMENT</c>), and single/multi-file picking (<c>ACTION_OPEN_DOCUMENT</c>).
/// Returns Android <c>content://</c> URI strings in <see cref="FileDialogResult.Paths"/>.
/// </summary>
internal sealed class AndroidFileDialog(IAndroidHostHooks hooks) : IFileDialog
{
    public bool IsSupported => true;

    public async ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return FileDialogResult.Cancelled;
        }

        if (options.CanChooseDirectories && !options.CanChooseFiles)
        {
            using var treeIntent = new Intent(Intent.ActionOpenDocumentTree);
            treeIntent.AddFlags(ActivityFlags.GrantReadUriPermission |
                                ActivityFlags.GrantWriteUriPermission |
                                ActivityFlags.GrantPersistableUriPermission |
                                ActivityFlags.GrantPrefixUriPermission);
            AndroidActivityResult treeResult = await hooks
                .LaunchActivityForResultAsync(treeIntent, cancellationToken)
                .ConfigureAwait(false);
            global::Android.Net.Uri? treeUri = treeResult.Succeeded ? treeResult.Data?.Data : null;
            if (treeUri is null)
            {
                return FileDialogResult.Cancelled;
            }

            TryPersistPermissions(treeUri, treeResult.Data?.Flags ?? 0);
            return FileDialogResult.Selected(treeUri.ToString()!);
        }

        using var openIntent = new Intent(Intent.ActionOpenDocument);
        openIntent.AddCategory(Intent.CategoryOpenable);
        openIntent.SetType("*/*");
        openIntent.PutExtra(Intent.ExtraAllowMultiple, options.AllowMultiple);
        openIntent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);

        string[] mimeTypes = BuildMimeTypes(options.Filters);
        if (mimeTypes.Length > 0)
        {
            openIntent.PutExtra(Intent.ExtraMimeTypes, mimeTypes);
        }

        AndroidActivityResult result = await hooks
            .LaunchActivityForResultAsync(openIntent, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded || result.Data is null)
        {
            return FileDialogResult.Cancelled;
        }

        var uris = new List<string>();
        ClipData? clip = result.Data.ClipData;
        if (clip is not null && clip.ItemCount > 0)
        {
            for (int i = 0; i < clip.ItemCount; i++)
            {
                global::Android.Net.Uri? itemUri = clip.GetItemAt(i)?.Uri;
                if (itemUri is not null)
                {
                    TryPersistPermissions(itemUri, result.Data.Flags);
                    uris.Add(itemUri.ToString()!);
                }
            }
        }
        else if (result.Data.Data is global::Android.Net.Uri singleUri)
        {
            TryPersistPermissions(singleUri, result.Data.Flags);
            uris.Add(singleUri.ToString()!);
        }

        return uris.Count > 0 ? FileDialogResult.Selected(uris.ToArray()) : FileDialogResult.Cancelled;
    }

    public async ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return FileDialogResult.Cancelled;
        }

        using var saveIntent = new Intent(Intent.ActionCreateDocument);
        saveIntent.AddCategory(Intent.CategoryOpenable);
        string[] mimeTypes = BuildMimeTypes(options.Filters);
        saveIntent.SetType(mimeTypes.Length > 0 ? mimeTypes[0] : "application/octet-stream");
        if (!string.IsNullOrWhiteSpace(options.DefaultFileName))
        {
            saveIntent.PutExtra(Intent.ExtraTitle, options.DefaultFileName);
        }

        AndroidActivityResult result = await hooks
            .LaunchActivityForResultAsync(saveIntent, cancellationToken)
            .ConfigureAwait(false);
        global::Android.Net.Uri? createdUri = result.Succeeded ? result.Data?.Data : null;
        return createdUri is null
            ? FileDialogResult.Cancelled
            : FileDialogResult.Selected(createdUri.ToString()!);
    }

    private void TryPersistPermissions(global::Android.Net.Uri uri, ActivityFlags returnedFlags)
    {
        try
        {
            ActivityFlags mask = returnedFlags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            if (mask == 0)
            {
                mask = ActivityFlags.GrantReadUriPermission;
            }

            hooks.CurrentActivity.ContentResolver?.TakePersistableUriPermission(uri, mask);
        }
        catch
        {
            // Some SAF providers (e.g., one-shot pickers) do not offer persistable grants.
        }
    }

    private static string[] BuildMimeTypes(FileFilter[]? filters)
    {
        string[] exts = MobileBridgeMapping.NormalizeFileExtensions(filters);
        if (exts.Length == 0)
        {
            return Array.Empty<string>();
        }

        var mimes = new List<string>(exts.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < exts.Length; i++)
        {
            string? mime = global::Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(exts[i].ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(mime) && seen.Add(mime))
            {
                mimes.Add(mime);
            }
        }

        return mimes.ToArray();
    }
}

/// <summary>
/// Native Android <see cref="IPrintService"/> backed by <see cref="PrintManager"/> supporting
/// local PDF streaming, image bitmap rendering, and plain-text <see cref="PrintedPdfDocument"/> output.
/// </summary>
internal sealed class AndroidPrintService(IBridgeHostContext hostContext, IAndroidHostHooks hooks) : IPrintService
{
    public bool IsSupported => hooks.CurrentActivity.GetSystemService(Context.PrintService) is PrintManager;

    public ValueTask<PrintResult> PrintAsync(
        PrintRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new PrintResult(PrintStatus.Unavailable, "Android PrintManager is unavailable."));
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
        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
            {
                tcs.TrySetResult(new PrintResult(PrintStatus.Cancelled));
                return;
            }

            if (hooks.CurrentActivity.GetSystemService(Context.PrintService) is not PrintManager printManager)
            {
                tcs.TrySetResult(new PrintResult(PrintStatus.Unavailable));
                return;
            }

            try
            {
                var attrBuilder = new PrintAttributes.Builder();
                PrintAttributes.MediaSize? isoA4 = PrintAttributes.MediaSize.IsoA4;
                if (isoA4 is not null)
                {
                    PrintAttributes.MediaSize? oriented = request.Landscape ? isoA4.AsLandscape() : isoA4.AsPortrait();
                    if (oriented is not null)
                    {
                        _ = attrBuilder.SetMediaSize(oriented);
                    }
                }

                PrintAttributes attributes = attrBuilder.Build();
                var adapter = new RaviaPrintDocumentAdapter(hooks.CurrentActivity, request);
                _ = printManager.Print(request.JobName, adapter, attributes);
                tcs.TrySetResult(new PrintResult(PrintStatus.Completed));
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

    private sealed class RaviaPrintDocumentAdapter(Context context, PrintRequest request) : PrintDocumentAdapter
    {
        private PrintAttributes? _attributes;

        public override void OnLayout(
            PrintAttributes? oldAttributes,
            PrintAttributes? newAttributes,
            CancellationSignal? cancellationSignal,
            LayoutResultCallback? callback,
            Bundle? extras)
        {
            if (cancellationSignal is { IsCanceled: true })
            {
                callback?.OnLayoutCancelled();
                return;
            }

            _attributes = newAttributes;
            PrintDocumentInfo info = new PrintDocumentInfo.Builder(request.JobName)
                .SetContentType(PrintContentType.Document)
                .Build();
            callback?.OnLayoutFinished(info, changed: true);
        }

        public override void OnWrite(
            PageRange[]? pages,
            ParcelFileDescriptor? destination,
            CancellationSignal? cancellationSignal,
            WriteResultCallback? callback)
        {
            if (cancellationSignal is { IsCanceled: true } || destination is null)
            {
                callback?.OnWriteCancelled();
                return;
            }

            try
            {
                using var outStream = new Java.IO.FileOutputStream(destination.FileDescriptor);
                if (request.Kind == PrintDocumentKind.PdfFile)
                {
                    using FileStream src = File.OpenRead(request.FilePath!);
                    byte[] chunk = new byte[16384];
                    int read;
                    while ((read = src.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        outStream.Write(chunk, 0, read);
                    }
                }
                else
                {
                    PrintAttributes attrs;
                    if (_attributes is not null)
                    {
                        attrs = _attributes;
                    }
                    else
                    {
                        var fallbackBuilder = new PrintAttributes.Builder();
                        if (PrintAttributes.MediaSize.IsoA4 is { } mediaSize)
                        {
                            _ = fallbackBuilder.SetMediaSize(mediaSize);
                        }

                        if (PrintAttributes.Margins.NoMargins is { } noMargins)
                        {
                            _ = fallbackBuilder.SetMinMargins(noMargins);
                        }

                        attrs = fallbackBuilder.Build();
                    }
                    using var pdfDoc = new PrintedPdfDocument(context, attrs);
                    PdfDocument.Page? page = pdfDoc.StartPage(0);
                    if (page is not null)
                    {
                        Canvas? canvas = page.Canvas;
                        if (canvas is not null)
                        {
                            if (request.Kind == PrintDocumentKind.ImageFile)
                            {
                                using Bitmap? bmp = BitmapFactory.DecodeFile(request.FilePath);
                                if (bmp is not null)
                                {
                                    var dst = new RectF(0f, 0f, canvas.Width, canvas.Height);
                                    canvas.DrawBitmap(bmp, null, dst, null);
                                }
                            }
                            else
                            {
                                using var paint = new Paint { Color = Color.Black, TextSize = 12f, AntiAlias = true };
                                string[] lines = (request.TextContent ?? string.Empty).Split('\n');
                                float y = 36f;
                                for (int i = 0; i < lines.Length && y < canvas.Height - 24f; i++)
                                {
                                    canvas.DrawText(lines[i].TrimEnd('\r'), 24f, y, paint);
                                    y += 18f;
                                }
                            }
                        }

                        pdfDoc.FinishPage(page);
                    }

                    using var ms = new MemoryStream();
                    pdfDoc.WriteTo(ms);
                    outStream.Write(ms.ToArray());
                }

                PageRange[] finishedPages = PageRange.AllPages is { } allPages ? [allPages] : [];
                callback?.OnWriteFinished(finishedPages);
            }
            catch (Exception ex)
            {
                callback?.OnWriteFailed(ex.Message);
            }
        }
    }
}

/// <summary>
/// Fluent <see cref="RaviaAppBuilder"/> extensions wiring native Android host bridge capabilities
/// and hardware Android video playback.
/// </summary>
public static class AndroidAppBuilderExtensions
{
    /// <summary>
    /// Layers native Android SAF <see cref="IFileDialog"/> (folder + save-as + multi-file),
    /// <see cref="IPrintService"/>, <see cref="INotifications"/>, and <see cref="IDeepLinkService"/> defaults onto <paramref name="builder"/>.
    /// </summary>
    public static RaviaAppBuilder UseAndroidHostBridge(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge((services, hostContext) =>
        {
            if (hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? androidHooks))
            {
                services.RegisterOrUpdateDefault<IFileDialog>(() => new AndroidFileDialog(androidHooks));
                services.RegisterOrUpdateDefault<IPrintService>(() => new AndroidPrintService(hostContext, androidHooks));
                services.RegisterOrUpdateDefault<INotifications>(() => new AndroidNotifications(hostContext, androidHooks));
                services.RegisterOrUpdateDefault<IBiometrics>(() => new AndroidBiometrics(hostContext, () => androidHooks.CurrentActivity));
                services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new AndroidAccessibilityAnnouncer(hostContext, androidHooks.CurrentActivity));
                services.RegisterDefaultIfMissing<IAppDirectories>(() => new AndroidAppDirectories(androidHooks.CurrentActivity));
                services.RegisterAndroidBackgroundTasks(androidHooks.CurrentActivity);
            }

            services.RegisterAndroidRestoration(hostContext);
            if (hostContext.TryGetHostExtension<IDeepLinkHostSource>(out IDeepLinkHostSource? deepLinkSource))
            {
                services.RegisterOrUpdateDefault<IDeepLinkService>(() => new HostDeepLinkService(hostContext, deepLinkSource));
            }
        });
    }

    /// <summary>Registers native Android <see cref="IRestorationState"/> onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseAndroidRestoration(this RaviaAppBuilder builder, RestorationOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        RestorationOptions normalized = options.Normalize();
        return builder
            .UseRestoration(normalized)
            .ConfigureBridge((services, hostContext) => services.RegisterAndroidRestoration(hostContext, normalized));
    }

    /// <summary>Registers native Android <see cref="IBackgroundTasks"/> (<c>JobScheduler</c>) onto <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseAndroidBackgroundTasks(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks))
            {
                services.RegisterAndroidBackgroundTasks(hooks.CurrentActivity);
            }
        });
    }

    /// <summary>Registers native Android <see cref="IRestorationState"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterAndroidRestoration(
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

    /// <summary>Registers native Android <see cref="IBackgroundTasks"/> directly onto a host-composed <paramref name="services"/> bridge.</summary>
    public static RaviaBridgeServices RegisterAndroidBackgroundTasks(
        this RaviaBridgeServices services,
        Context context)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);
        Context appContext = context.ApplicationContext ?? context;
        services.RegisterOrUpdateDefault<IBackgroundTasks>(() => new AndroidBackgroundTasks(appContext));
        return services;
    }

    /// <summary>
    /// Layers Android hardware <see cref="IVideoPlayerFactory"/> (<see cref="AndroidRaviaVideo.CreateDefaultFactory"/>)
    /// onto <paramref name="builder"/> via the same <see cref="RaviaPluginContext.SetVideoPlayerFactory"/> channel
    /// used by <c>Ravia.Video.UseVideo()</c>.
    /// </summary>
    public static RaviaAppBuilder UseAndroidVideo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidVideoPlugin());
    }
}

/// <summary>
/// Public parameterless <see cref="IRaviaPlugin"/> entrypoint registering Android hardware
/// <see cref="IVideoPlayerFactory"/> (<see cref="AndroidRaviaVideo.CreateDefaultFactory"/>) when
/// <see cref="IAndroidHostHooks"/> is available on the host context.
/// </summary>
public sealed class AndroidVideoPlugin : IRaviaPlugin
{
    /// <summary>Creates an <see cref="AndroidVideoPlugin"/>.</summary>
    public AndroidVideoPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks))
        {
            Func<IVideoPlayerFactory> factory = () => AndroidRaviaVideo.CreateDefaultFactory(hooks.CurrentActivity);
            context.SetVideoPlayerFactory(factory);
            context.Bridge.RegisterOrUpdateDefault<IVideoPlayerFactory>(factory, ownsLifetime: false);
        }
    }
}
