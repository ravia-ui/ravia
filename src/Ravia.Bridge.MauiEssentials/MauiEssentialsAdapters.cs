using System.Text;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using Ravia.Host;

namespace Ravia.Bridge.MauiEssentials;

internal sealed class MauiEssentialsClipboard : IClipboard
{
    public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
    {
        string? text = GetText();
        return MobileBridgeMapping.TryWriteClipboardUtf8(text, destination, out bytesWritten);
    }

    public void WriteUtf8(ReadOnlySpan<byte> utf8) =>
        SetText(utf8.IsEmpty ? string.Empty : Encoding.UTF8.GetString(utf8));

    public string? GetText() =>
        Clipboard.Default.HasText ? Clipboard.Default.GetTextAsync().GetAwaiter().GetResult() : null;

    public void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = Clipboard.Default.SetTextAsync(text);
    }

    public bool Clear()
    {
        _ = Clipboard.Default.SetTextAsync(null);
        return true;
    }
}

internal sealed class MauiEssentialsFileDialog : IFileDialog
{
    public bool IsSupported => true;

    // Standalone Microsoft.Maui.Storage.FilePicker supports opening files only; layer
    // UseIosHostBridge() / UseAndroidHostBridge() for native SaveAsync and folder picking.
    public bool CanSave => false;

    public async ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return FileDialogResult.Cancelled;
        }

        string[] extensions = MobileBridgeMapping.NormalizeFileExtensions(options.Filters);
        var pickOptions = new PickOptions { PickerTitle = options.Title };
        if (extensions.Length > 0)
        {
            pickOptions.FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.iOS] = extensions,
                [DevicePlatform.Android] = extensions,
            });
        }

        if (options.AllowMultiple)
        {
            IEnumerable<FileResult>? results = await FilePicker.Default.PickMultipleAsync(pickOptions).ConfigureAwait(false);
            if (results is null)
            {
                return FileDialogResult.Cancelled;
            }

            var paths = new List<string>();
            foreach (FileResult item in results)
            {
                if (!string.IsNullOrEmpty(item.FullPath))
                {
                    paths.Add(item.FullPath);
                }
            }

            return paths.Count == 0 ? FileDialogResult.Cancelled : new FileDialogResult(false, paths.ToArray());
        }

        FileResult? single = await FilePicker.Default.PickAsync(pickOptions).ConfigureAwait(false);
        return single is null || string.IsNullOrEmpty(single.FullPath)
            ? FileDialogResult.Cancelled
            : new FileDialogResult(false, [single.FullPath]);
    }

    public ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        _ = options;
        _ = cancellationToken;
        return ValueTask.FromResult(FileDialogResult.Cancelled);
    }
}

internal sealed class MauiEssentialsSecureStore : ISecureStore
{
    public bool IsSupported => true;

    public async ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new SecureStoreResult(SecureStoreStatus.AccessDenied, ErrorMessage: "Cancelled.");
        }

        string key = MobileBridgeMapping.BuildSecureStoreKey(service, account);
        string? value = await SecureStorage.Default.GetAsync(key).ConfigureAwait(false);
        return value is null ? SecureStoreResult.Missing : SecureStoreResult.Found(value);
    }

    public async ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (cancellationToken.IsCancellationRequested)
        {
            return SecureStoreStatus.AccessDenied;
        }

        string key = MobileBridgeMapping.BuildSecureStoreKey(service, account);
        await SecureStorage.Default.SetAsync(key, secret).ConfigureAwait(false);
        return SecureStoreStatus.Ok;
    }

    public ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(SecureStoreStatus.AccessDenied);
        }

        string key = MobileBridgeMapping.BuildSecureStoreKey(service, account);
        return ValueTask.FromResult(SecureStorage.Default.Remove(key)
            ? SecureStoreStatus.Ok
            : SecureStoreStatus.NotFound);
    }
}

internal sealed class MauiEssentialsShare : IShare
{
    public bool IsSupported => true;

    public async ValueTask<ShareResult> ShareAsync(
        ShareRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new ShareResult(ShareStatus.Cancelled);
        }

        if (!MobileBridgeMapping.ValidateShareRequest(in request, out string? error))
        {
            return new ShareResult(ShareStatus.InvalidRequest, error);
        }

        if (request.FilePaths is { Length: > 0 } files)
        {
            var shareFiles = new List<ShareFile>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(files[i]))
                {
                    shareFiles.Add(new ShareFile(files[i]));
                }
            }

            if (shareFiles.Count > 1)
            {
                await Share.Default.RequestAsync(new ShareMultipleFilesRequest
                {
                    Title = request.Text,
                    Files = shareFiles,
                }).ConfigureAwait(false);
                return new ShareResult(ShareStatus.Presented);
            }

            if (shareFiles.Count == 1)
            {
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = request.Text,
                    File = shareFiles[0],
                }).ConfigureAwait(false);
                return new ShareResult(ShareStatus.Presented);
            }
        }

        await Share.Default.RequestAsync(new ShareTextRequest
        {
            Text = request.Text,
            Uri = request.Url?.AbsoluteUri,
        }).ConfigureAwait(false);
        return new ShareResult(ShareStatus.Presented);
    }
}

internal sealed class MauiEssentialsHaptics : IHaptics, IDisposable
{
    private bool _disposed;
#if IOS
    private readonly IBridgeHostContext _hostContext;
    private UIKit.UISelectionFeedbackGenerator? _selectionGenerator;
    private UIKit.UIImpactFeedbackGenerator? _lightImpactGenerator;
    private UIKit.UIImpactFeedbackGenerator? _mediumImpactGenerator;
    private UIKit.UIImpactFeedbackGenerator? _heavyImpactGenerator;
    private UIKit.UINotificationFeedbackGenerator? _notificationGenerator;
#elif ANDROID
    private readonly IBridgeHostContext _hostContext;
#endif

    public MauiEssentialsHaptics(IBridgeHostContext hostContext)
    {
#if IOS || ANDROID
        _hostContext = hostContext;
#else
        _ = hostContext;
#endif
    }

    public bool IsSupported => !_disposed && HapticFeedback.Default.IsSupported;

    public bool Trigger(HapticFeedbackKind kind)
    {
        if (_disposed)
        {
            return false;
        }

        MobileHapticDescriptor descriptor = MobileBridgeMapping.MapHaptic(kind);
#if IOS
        return TriggerIos(descriptor);
#elif ANDROID
        return TriggerAndroid(descriptor);
#else
        if (!HapticFeedback.Default.IsSupported)
        {
            return false;
        }

        HapticFeedback.Default.Perform(descriptor.FallbackUseLongPress
            ? HapticFeedbackType.LongPress
            : HapticFeedbackType.Click);
        return true;
#endif
    }

#if IOS
    private bool TriggerIos(MobileHapticDescriptor descriptor)
    {
        if (!IsSupported)
        {
            return false;
        }

        switch (descriptor.Channel)
        {
            case MobileHapticChannel.Selection:
                {
                    _selectionGenerator ??= new UIKit.UISelectionFeedbackGenerator();
                    _selectionGenerator.Prepare();
                    _selectionGenerator.SelectionChanged();
                    return true;
                }
            case MobileHapticChannel.Impact:
                {
                    UIKit.UIImpactFeedbackGenerator gen = descriptor.VariantIndex switch
                    {
                        0 => _lightImpactGenerator ??= CreateImpactGenerator(UIKit.UIImpactFeedbackStyle.Light),
                        1 => _mediumImpactGenerator ??= CreateImpactGenerator(UIKit.UIImpactFeedbackStyle.Medium),
                        _ => _heavyImpactGenerator ??= CreateImpactGenerator(UIKit.UIImpactFeedbackStyle.Heavy),
                    };
                    gen.Prepare();
                    gen.ImpactOccurred();
                    return true;
                }
            default:
                {
                    UIKit.UINotificationFeedbackType type = descriptor.VariantIndex switch
                    {
                        0 => UIKit.UINotificationFeedbackType.Success,
                        1 => UIKit.UINotificationFeedbackType.Warning,
                        _ => UIKit.UINotificationFeedbackType.Error,
                    };
                    _notificationGenerator ??= new UIKit.UINotificationFeedbackGenerator();
                    _notificationGenerator.Prepare();
                    _notificationGenerator.NotificationOccurred(type);
                    return true;
                }
        }
    }

    private UIKit.UIImpactFeedbackGenerator CreateImpactGenerator(UIKit.UIImpactFeedbackStyle style)
    {
        if (OperatingSystem.IsIOSVersionAtLeast(17, 5) && _hostContext.ViewHandle != 0)
        {
            UIKit.UIView? hostView = ObjCRuntime.Runtime.GetNSObject<UIKit.UIView>(_hostContext.ViewHandle);
            if (hostView is not null)
            {
                return UIKit.UIImpactFeedbackGenerator.GetFeedbackGenerator(style, hostView);
            }
        }

#pragma warning disable CA1422 // Required fallback on iOS 16.0-17.4 or when no UIView handle is bound.
        return new UIKit.UIImpactFeedbackGenerator(style);
#pragma warning restore CA1422
    }
#elif ANDROID
    private bool TriggerAndroid(MobileHapticDescriptor descriptor)
    {
        global::Android.Views.View? targetView = _hostContext.ViewHandle != 0
            ? global::Java.Lang.Object.GetObject<global::Android.Views.View>(
                _hostContext.ViewHandle,
                global::Android.Runtime.JniHandleOwnership.DoNotTransfer)
            : null;
        targetView ??= Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window?.DecorView;

        if (targetView is not null)
        {
            global::Android.Views.FeedbackConstants constant = descriptor.Channel switch
            {
                MobileHapticChannel.Selection => global::Android.Views.FeedbackConstants.ClockTick,
                MobileHapticChannel.Impact when descriptor.VariantIndex == 0 => global::Android.Views.FeedbackConstants.KeyboardTap,
                MobileHapticChannel.Impact when descriptor.VariantIndex == 1 => global::Android.Views.FeedbackConstants.ContextClick,
                MobileHapticChannel.Impact => global::Android.Views.FeedbackConstants.LongPress,
                MobileHapticChannel.Notification when descriptor.VariantIndex == 0 && OperatingSystem.IsAndroidVersionAtLeast(30) => global::Android.Views.FeedbackConstants.Confirm,
                MobileHapticChannel.Notification when OperatingSystem.IsAndroidVersionAtLeast(30) => global::Android.Views.FeedbackConstants.Reject,
                _ => global::Android.Views.FeedbackConstants.KeyboardTap,
            };
            if (targetView.PerformHapticFeedback(constant))
            {
                return true;
            }
        }

        if (!HapticFeedback.Default.IsSupported)
        {
            return false;
        }

        try
        {
            HapticFeedback.Default.Perform(descriptor.FallbackUseLongPress
                ? HapticFeedbackType.LongPress
                : HapticFeedbackType.Click);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
#endif

    public void Dispose()
    {
        _disposed = true;
#if IOS
        _selectionGenerator?.Dispose();
        _selectionGenerator = null;
        _lightImpactGenerator?.Dispose();
        _lightImpactGenerator = null;
        _mediumImpactGenerator?.Dispose();
        _mediumImpactGenerator = null;
        _heavyImpactGenerator?.Dispose();
        _heavyImpactGenerator = null;
        _notificationGenerator?.Dispose();
        _notificationGenerator = null;
#endif
    }
}

internal sealed class MobilePlatformNotifications(IBridgeHostContext hostContext) : INotifications
{
    public bool IsSupported
    {
        get
        {
#if IOS
            return true;
#elif ANDROID
            return AndroidNotificationDelivery.IsSupported(ResolveAndroidContext());
#else
            return false;
#endif
        }
    }

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(NotificationPermissionStatus.Denied);
        }

#if IOS
        return RequestPermissionIosAsync();
#elif ANDROID
        Func<string[], CancellationToken, Task<AndroidRawPermissionResult>>? requester = null;
        if (hostContext.TryGetHostExtension<IAndroidPlatformLifecycleSource>(out IAndroidPlatformLifecycleSource? lifecycle))
        {
            requester = lifecycle.RequestPermissionsAsync;
        }

        return AndroidNotificationDelivery.RequestPermissionAsync(
            ResolveAndroidContext(),
            requester,
            cancellationToken,
            hostContext.ShutdownToken);
#else
        return ValueTask.FromResult(NotificationPermissionStatus.Unavailable);
#endif
    }

    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Cancelled."));
        }

        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title))
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.InvalidRequest, "Notification Id and Title are required."));
        }

#if IOS
        return ShowIosAsync(request);
#elif ANDROID
        return AndroidNotificationDelivery.ShowAsync(
            ResolveAndroidContext(),
            request,
            cancellationToken,
            hostContext.ShutdownToken);
#else
        return ValueTask.FromResult(new NotificationResult(
            NotificationStatus.Unavailable,
            "Notifications are unavailable on this platform."));
#endif
    }

#if IOS
    private static async ValueTask<NotificationPermissionStatus> RequestPermissionIosAsync()
    {
        (bool granted, _) = await UserNotifications.UNUserNotificationCenter.Current
            .RequestAuthorizationAsync(
                UserNotifications.UNAuthorizationOptions.Alert |
                UserNotifications.UNAuthorizationOptions.Sound)
            .ConfigureAwait(false);
        return granted ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Denied;
    }

    private static async ValueTask<NotificationResult> ShowIosAsync(NotificationRequest request)
    {
        try
        {
            using var content = new UserNotifications.UNMutableNotificationContent
            {
                Title = request.Title,
                Body = request.Body ?? string.Empty,
            };
            if (!string.IsNullOrWhiteSpace(request.Subtitle))
            {
                content.Subtitle = request.Subtitle;
            }

            if (request.PlaySound)
            {
                content.Sound = UserNotifications.UNNotificationSound.Default;
            }

            using var unReq = UserNotifications.UNNotificationRequest.FromIdentifier(request.Id, content, trigger: null);
            await UserNotifications.UNUserNotificationCenter.Current.AddNotificationRequestAsync(unReq).ConfigureAwait(false);
            return new NotificationResult(NotificationStatus.Delivered);
        }
        catch (Exception ex)
        {
            return new NotificationResult(NotificationStatus.Error, ex.Message);
        }
    }
#elif ANDROID
    private global::Android.Content.Context? ResolveAndroidContext()
    {
        if (hostContext.TryGetHostExtension<IAndroidPlatformLifecycleSource>(out IAndroidPlatformLifecycleSource? lifecycle) &&
            lifecycle.CurrentActivityObject is global::Android.Content.Context activityCtx)
        {
            return activityCtx;
        }

        return Microsoft.Maui.ApplicationModel.Platform.CurrentActivity
            ?? global::Android.App.Application.Context;
    }
#endif

    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id) || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

#if IOS
        UserNotifications.UNUserNotificationCenter.Current.RemovePendingNotificationRequests([id]);
        UserNotifications.UNUserNotificationCenter.Current.RemoveDeliveredNotifications([id]);
        return ValueTask.FromResult(true);
#elif ANDROID
        return AndroidNotificationDelivery.CancelAsync(
            ResolveAndroidContext(),
            id,
            cancellationToken,
            hostContext.ShutdownToken);
#else
        return ValueTask.FromResult(false);
#endif
    }
}
