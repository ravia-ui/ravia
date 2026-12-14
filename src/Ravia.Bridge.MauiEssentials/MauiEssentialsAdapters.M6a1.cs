using Microsoft.Maui.Authentication;
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;
using Ravia.Host;

namespace Ravia.Bridge.MauiEssentials;

internal sealed class MauiEssentialsAppDirectories : IAppDirectories
{
    public bool IsSupported => true;

    public string AppDataDirectory => FileSystem.AppDataDirectory;

    public string CacheDirectory => FileSystem.CacheDirectory;

    public string TempDirectory => Path.GetTempPath();

    public string? DocumentsDirectory
    {
        get
        {
#if IOS
            string[] dirs = NSSearchPath.GetDirectories(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User);
            return dirs is { Length: > 0 } ? dirs[0] : null;
#elif ANDROID
            return global::Android.App.Application.Context.GetExternalFilesDir(global::Android.OS.Environment.DirectoryDocuments)?.AbsolutePath
                ?? FileSystem.AppDataDirectory;
#else
            return null;
#endif
        }
    }

    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
#if IOS
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        using var url = Foundation.NSUrl.CreateFileUrl(path, null);
        return url is not null && url.SetResource(Foundation.NSUrl.IsExcludedFromBackupKey, Foundation.NSNumber.FromBoolean(exclude));
#else
        _ = path;
        _ = exclude;
        return false;
#endif
    }

    public string? GetSharedContainerPath(string groupId)
    {
        if (!AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            return null;
        }

#if IOS
        using Foundation.NSUrl? url = Foundation.NSFileManager.DefaultManager.GetContainerUrl(normalized);
        string? path = url?.Path;
        return string.IsNullOrWhiteSpace(path) ? null : path;
#elif ANDROID
        string? baseDir = global::Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath
            ?? FileSystem.AppDataDirectory;
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return null;
        }

        string sharedPath = Path.Combine(baseDir, "ravia-shared", normalized);
        Directory.CreateDirectory(sharedPath);
        return sharedPath;
#else
        return null;
#endif
    }
}

internal sealed class MauiEssentialsWebAuthenticator : IWebAuthenticator
{
    public bool IsSupported => true;

    public async ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
        }

        if (!options.IsValid)
        {
            return new WebAuthenticatorResult(
                WebAuthenticatorStatus.InvalidRequest,
                ErrorMessage: "WebAuthenticatorOptions requires an absolute HTTP(S) AuthorizeUri and an absolute CallbackUri.");
        }

        try
        {
            Microsoft.Maui.Authentication.WebAuthenticatorResult mauiResult = await WebAuthenticator.Default.AuthenticateAsync(
                new Microsoft.Maui.Authentication.WebAuthenticatorOptions
                {
                    Url = options.AuthorizeUri,
                    CallbackUrl = options.CallbackUri,
                    PrefersEphemeralWebBrowserSession = options.PreferEphemeralSession,
                }).ConfigureAwait(false);

            var queryParts = new List<string>(mauiResult.Properties.Count);
            foreach (KeyValuePair<string, string> kv in mauiResult.Properties)
            {
                queryParts.Add($"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}");
            }

            var uriBuilder = new UriBuilder(options.CallbackUri);
            if (queryParts.Count > 0)
            {
                uriBuilder.Query = string.Join('&', queryParts);
            }

            return WebAuthenticatorResult.Succeeded(uriBuilder.Uri);
        }
        catch (TaskCanceledException)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
        }
        catch (OperationCanceledException)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
        }
        catch (Exception ex)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: ex.Message);
        }
    }
}

internal sealed class MauiEssentialsMediaPicker : IMediaPicker
{
    public bool IsSupported => true;

    public bool IsCaptureSupported => MediaPicker.Default.IsCaptureSupported;

    public async ValueTask<MediaPickerResult> PickAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return MediaPickerResult.Cancelled;
        }

        if (!MobileBridgeMapping.TryMapMauiMediaKind(
                options.Kind,
                isCapture: false,
                out bool isVideo,
                out string? unavailableReason))
        {
            return new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>(), unavailableReason);
        }

        try
        {
            var mauiOptions = new Microsoft.Maui.Media.MediaPickerOptions
            {
                Title = options.Title,
                SelectionLimit = options.AllowMultiple ? 0 : 1,
            };
            List<FileResult> results = isVideo
                ? await MediaPicker.Default.PickVideosAsync(mauiOptions).ConfigureAwait(false)
                : await MediaPicker.Default.PickPhotosAsync(mauiOptions).ConfigureAwait(false);
            return MapFileResults(results);
        }
        catch (OperationCanceledException)
        {
            return MediaPickerResult.Cancelled;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new MediaPickerResult(MediaPickerStatus.PermissionDenied, Array.Empty<MediaPickerItem>(), ex.Message);
        }
        catch (Exception ex)
        {
            return new MediaPickerResult(MediaPickerStatus.Error, Array.Empty<MediaPickerItem>(), ex.Message);
        }
    }

    public async ValueTask<MediaPickerResult> CaptureAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (!IsCaptureSupported)
        {
            return new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>(), "Camera capture is unavailable.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return MediaPickerResult.Cancelled;
        }

        if (!MobileBridgeMapping.TryMapMauiMediaKind(
                options.Kind,
                isCapture: true,
                out bool isVideo,
                out string? unavailableReason))
        {
            return new MediaPickerResult(MediaPickerStatus.Unavailable, Array.Empty<MediaPickerItem>(), unavailableReason);
        }

        try
        {
            var mauiOptions = new Microsoft.Maui.Media.MediaPickerOptions { Title = options.Title };
            FileResult? result = isVideo
                ? await MediaPicker.Default.CaptureVideoAsync(mauiOptions).ConfigureAwait(false)
                : await MediaPicker.Default.CapturePhotoAsync(mauiOptions).ConfigureAwait(false);
            return MapFileResult(result);
        }
        catch (OperationCanceledException)
        {
            return MediaPickerResult.Cancelled;
        }
        catch (UnauthorizedAccessException ex)
        {
            return new MediaPickerResult(MediaPickerStatus.PermissionDenied, Array.Empty<MediaPickerItem>(), ex.Message);
        }
        catch (Exception ex)
        {
            return new MediaPickerResult(MediaPickerStatus.Error, Array.Empty<MediaPickerItem>(), ex.Message);
        }
    }

    private static MediaPickerResult MapFileResults(List<FileResult>? files)
    {
        if (files is null || files.Count == 0)
        {
            return MediaPickerResult.Cancelled;
        }

        var items = new List<MediaPickerItem>(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            FileResult? file = files[i];
            if (file is not null && !string.IsNullOrEmpty(file.FullPath))
            {
                items.Add(new MediaPickerItem(file.FullPath, file.ContentType, file.FileName));
            }
        }

        return items.Count == 0
            ? MediaPickerResult.Cancelled
            : new MediaPickerResult(MediaPickerStatus.Picked, items.ToArray());
    }

    private static MediaPickerResult MapFileResult(FileResult? file) =>
        file is null || string.IsNullOrEmpty(file.FullPath)
            ? MediaPickerResult.Cancelled
            : MediaPickerResult.Picked(new MediaPickerItem(file.FullPath, file.ContentType, file.FileName));
}

/// <summary>
/// Fluent <see cref="RaviaAppBuilder"/> extensions wiring standalone <c>Microsoft.Maui.Essentials</c>
/// mobile bridge defaults (strictly zero <c>Microsoft.Maui.Controls</c>, zero <c>Ravia.Host.Android</c> reference).
/// </summary>
public static class MauiEssentialsAppBuilderExtensions
{
    /// <summary>
    /// Registers standalone <c>Microsoft.Maui.Essentials</c> mobile bridge defaults onto <paramref name="builder"/>,
    /// automatically wiring Android <c>Platform.Init</c>, <c>OnResume</c>, <c>OnNewIntent</c>, and
    /// <c>OnRequestPermissionsResult</c> through <see cref="IAndroidPlatformLifecycleSource"/> when running on Android.
    /// </summary>
    public static RaviaAppBuilder UseMauiEssentialsBridge(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Register defaults in Phase 1 (ConfigureBridge) so chaining
        // `.UseMauiEssentialsBridge().UseIosHostBridge()` or `.UseMauiEssentialsBridge().UseAndroidHostBridge()`
        // preserves exact fluent call order and lets platform host bridges layer on top of Maui.Essentials.
        builder.ConfigureBridge(static (services, hostContext) =>
            MauiEssentialsBridge.ConfigureDefaults(services, hostContext));
#if ANDROID
        EnsureAndroidLifecyclePlugin(builder);
#endif
        return builder;
    }

#if ANDROID
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RaviaAppBuilder, object> s_androidLifecycleAttached = new();

    internal static void EnsureAndroidLifecyclePlugin(RaviaAppBuilder builder)
    {
        if (s_androidLifecycleAttached.TryGetValue(builder, out object? existing) && existing is not null)
        {
            return;
        }

        s_androidLifecycleAttached.AddOrUpdate(builder, new object());
        builder.UsePlugin(new MauiEssentialsAndroidLifecyclePlugin());
    }

    internal sealed class MauiEssentialsAndroidLifecyclePlugin : IRaviaPlugin, IDisposable
    {
        private readonly List<IDisposable> _lifecycleSubs = new();

        public void Register(RaviaPluginContext context)
        {
            if (context.HostContext.TryGetHostExtension<IAndroidPlatformLifecycleSource>(
                out IAndroidPlatformLifecycleSource? lifecycle) &&
                lifecycle.CurrentActivityObject is global::Android.App.Activity activity)
            {
                MauiEssentialsBridge.Init(activity, lifecycle.SavedInstanceStateObject as global::Android.OS.Bundle);
                _lifecycleSubs.Add(lifecycle.RegisterResumeHandler(static actObj =>
                {
                    if (actObj is global::Android.App.Activity resumed)
                    {
                        Microsoft.Maui.ApplicationModel.Platform.OnResume(resumed);
                    }
                }));
                _lifecycleSubs.Add(lifecycle.RegisterNewIntentObjectHandler(static intentObj =>
                {
                    if (intentObj is global::Android.Content.Intent intent)
                    {
                        Microsoft.Maui.ApplicationModel.Platform.OnNewIntent(intent);
                    }
                }));
                _lifecycleSubs.Add(lifecycle.RegisterPermissionResultObserver(static (requestCode, permissions, grantResults) =>
                {
                    var typed = new global::Android.Content.PM.Permission[grantResults.Length];
                    for (int i = 0; i < grantResults.Length; i++)
                    {
                        typed[i] = (global::Android.Content.PM.Permission)grantResults[i];
                    }

                    MauiEssentialsBridge.OnRequestPermissionsResult(requestCode, permissions, typed);
                }));
            }
        }

        public void Dispose()
        {
            for (int i = _lifecycleSubs.Count - 1; i >= 0; i--)
            {
                _lifecycleSubs[i].Dispose();
            }

            _lifecycleSubs.Clear();
        }
    }
#endif
}
