using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>UNUserNotificationCenter</c> implementation of <see cref="INotifications"/>.
/// Checks <c>NSBundle.mainBundle.bundleIdentifier</c> before loading <c>UserNotifications.framework</c>;
/// returns typed <see cref="NotificationStatus.RequiresAppBundle"/> cleanly when run as an unbundled CLI binary.
/// </summary>
internal sealed class MacOsNotifications : INotifications
{
    private const string UserNotificationsFramework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";
    private const ulong UnAuthOptionsAlertSoundBadge = (1UL << 0) | (1UL << 1) | (1UL << 2);

    private static bool s_frameworkLoaded;

    private readonly Func<string?> _bundleIdentifierProvider;

    public MacOsNotifications(Func<string?>? bundleIdentifierProvider = null)
    {
        _bundleIdentifierProvider = bundleIdentifierProvider ?? TryGetMainBundleIdentifier;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && !string.IsNullOrWhiteSpace(_bundleIdentifierProvider());

    /// <summary>Reads <c>NSBundle.mainBundle.bundleIdentifier</c> without loading <c>UserNotifications.framework</c>.</summary>
    [ExcludeFromCodeCoverage]
    internal static string? TryGetMainBundleIdentifier()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint bundleCls = ObjCRuntime.GetClass("NSBundle");
            if (bundleCls == 0)
            {
                return null;
            }

            nint mainBundle = ObjCRuntime.MsgSend_IntPtr(bundleCls, ObjCRuntime.RegisterSelector("mainBundle"));
            if (mainBundle == 0)
            {
                return null;
            }

            nint idStr = ObjCRuntime.MsgSend_IntPtr(mainBundle, ObjCRuntime.RegisterSelector("bundleIdentifier"));
            string? bundleId = ObjCRuntime.ReadNSString(idStr);
            return string.IsNullOrWhiteSpace(bundleId) ? null : bundleId;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult(NotificationPermissionStatus.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(NotificationPermissionStatus.Denied);
        }

        if (string.IsNullOrWhiteSpace(_bundleIdentifierProvider()))
        {
            return ValueTask.FromResult(NotificationPermissionStatus.RequiresAppBundle);
        }

        return RequestPermissionBundledAsync(cancellationToken);
    }

    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Unavailable, "Notifications require macOS."));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Cancelled."));
        }

        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title))
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.InvalidRequest, "Notification Id and Title are required."));
        }

        if (string.IsNullOrWhiteSpace(_bundleIdentifierProvider()))
        {
            return ValueTask.FromResult(new NotificationResult(
                NotificationStatus.RequiresAppBundle,
                "macOS UNUserNotificationCenter requires a bundled .app with CFBundleIdentifier."));
        }

        return ShowBundledAsync(request, cancellationToken);
    }

    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS() ||
            cancellationToken.IsCancellationRequested ||
            string.IsNullOrWhiteSpace(id) ||
            string.IsNullOrWhiteSpace(_bundleIdentifierProvider()))
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(CancelBundled(id));
    }

    [ExcludeFromCodeCoverage]
    private static bool EnsureUserNotificationsLoaded()
    {
        if (!Volatile.Read(ref s_frameworkLoaded))
        {
            _ = NativeLibrary.TryLoad(UserNotificationsFramework, out _);
            Volatile.Write(ref s_frameworkLoaded, true);
        }

        return ObjCRuntime.GetClass("UNUserNotificationCenter") != 0;
    }

    [ExcludeFromCodeCoverage]
    private static unsafe ValueTask<NotificationPermissionStatus> RequestPermissionBundledAsync(CancellationToken cancellationToken)
    {
        if (!EnsureUserNotificationsLoaded())
        {
            return ValueTask.FromResult(NotificationPermissionStatus.Unavailable);
        }

        var tcs = new TaskCompletionSource<NotificationPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint centerCls = ObjCRuntime.GetClass("UNUserNotificationCenter");
            nint center = ObjCRuntime.MsgSend_IntPtr(centerCls, ObjCRuntime.RegisterSelector("currentNotificationCenter"));
            if (center == 0)
            {
                return ValueTask.FromResult(NotificationPermissionStatus.Unavailable);
            }

            delegate* unmanaged[Cdecl]<nint, byte, nint, void> invokeFn = &AuthCompletionImp;
            nint block = ObjCBlock.CreateHeapBlock((nint)invokeFn, tcs);
            if (block == 0)
            {
                return ValueTask.FromResult(NotificationPermissionStatus.Unavailable);
            }

            try
            {
                ObjCRuntime.MsgSend_Void_Ulong_IntPtr(
                    center,
                    ObjCRuntime.RegisterSelector("requestAuthorizationWithOptions:completionHandler:"),
                    UnAuthOptionsAlertSoundBadge,
                    block);
            }
            finally
            {
                ObjCBlock.BlockRelease(block);
            }

            return new ValueTask<NotificationPermissionStatus>(
                AwaitWithCancellationAsync(tcs, NotificationPermissionStatus.Denied, cancellationToken));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static unsafe ValueTask<NotificationResult> ShowBundledAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        if (!EnsureUserNotificationsLoaded())
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Unavailable, "UserNotifications.framework unavailable."));
        }

        var tcs = new TaskCompletionSource<NotificationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint centerCls = ObjCRuntime.GetClass("UNUserNotificationCenter");
            nint center = ObjCRuntime.MsgSend_IntPtr(centerCls, ObjCRuntime.RegisterSelector("currentNotificationCenter"));
            nint contentCls = ObjCRuntime.GetClass("UNMutableNotificationContent");
            nint reqCls = ObjCRuntime.GetClass("UNNotificationRequest");
            if (center == 0 || contentCls == 0 || reqCls == 0)
            {
                return ValueTask.FromResult(new NotificationResult(NotificationStatus.Unavailable, "UserNotifications classes unavailable."));
            }

            nint content = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(contentCls, ObjCRuntime.RegisterSelector("alloc")),
                ObjCRuntime.RegisterSelector("init"));
            if (content == 0)
            {
                return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Failed to allocate UNMutableNotificationContent."));
            }

            try
            {
                ObjCRuntime.MsgSend_Void_IntPtr(content, ObjCRuntime.RegisterSelector("setTitle:"), ObjCRuntime.CreateNSString(request.Title));
                if (!string.IsNullOrEmpty(request.Subtitle))
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(content, ObjCRuntime.RegisterSelector("setSubtitle:"), ObjCRuntime.CreateNSString(request.Subtitle));
                }

                ObjCRuntime.MsgSend_Void_IntPtr(content, ObjCRuntime.RegisterSelector("setBody:"), ObjCRuntime.CreateNSString(request.Body ?? string.Empty));
                if (request.PlaySound)
                {
                    nint soundCls = ObjCRuntime.GetClass("UNNotificationSound");
                    if (soundCls != 0)
                    {
                        nint sound = ObjCRuntime.MsgSend_IntPtr(soundCls, ObjCRuntime.RegisterSelector("defaultSound"));
                        if (sound != 0)
                        {
                            ObjCRuntime.MsgSend_Void_IntPtr(content, ObjCRuntime.RegisterSelector("setSound:"), sound);
                        }
                    }
                }

                nint unReq = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                    reqCls,
                    ObjCRuntime.RegisterSelector("requestWithIdentifier:content:trigger:"),
                    ObjCRuntime.CreateNSString(request.Id),
                    content,
                    0);
                if (unReq == 0)
                {
                    return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Failed to create UNNotificationRequest."));
                }

                delegate* unmanaged[Cdecl]<nint, nint, void> invokeFn = &AddRequestCompletionImp;
                nint block = ObjCBlock.CreateHeapBlock((nint)invokeFn, tcs);
                if (block == 0)
                {
                    return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Failed to allocate completion block."));
                }

                try
                {
                    ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(
                        center,
                        ObjCRuntime.RegisterSelector("addNotificationRequest:withCompletionHandler:"),
                        unReq,
                        block);
                }
                finally
                {
                    ObjCBlock.BlockRelease(block);
                }

                return new ValueTask<NotificationResult>(
                    AwaitWithCancellationAsync(tcs, new NotificationResult(NotificationStatus.Error, "Cancelled."), cancellationToken));
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(content, ObjCRuntime.RegisterSelector("release"));
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    internal static async Task<T> AwaitWithCancellationAsync<T>(
        TaskCompletionSource<T> tcs,
        T cancelledValue,
        CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return await tcs.Task.ConfigureAwait(false);
        }

        using CancellationTokenRegistration reg = cancellationToken.Register(
            static state =>
            {
                (TaskCompletionSource<T> source, T value) = ((TaskCompletionSource<T>, T))state!;
                source.TrySetResult(value);
            },
            (tcs, cancelledValue));
        return await tcs.Task.ConfigureAwait(false);
    }

    [ExcludeFromCodeCoverage]
    private static bool CancelBundled(string id)
    {
        if (!EnsureUserNotificationsLoaded())
        {
            return false;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint center = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.GetClass("UNUserNotificationCenter"),
                ObjCRuntime.RegisterSelector("currentNotificationCenter"));
            if (center == 0)
            {
                return false;
            }

            nint idArr = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                ObjCRuntime.GetClass("NSArray"),
                ObjCRuntime.RegisterSelector("arrayWithObject:"),
                ObjCRuntime.CreateNSString(id));
            if (idArr == 0)
            {
                return false;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(center, ObjCRuntime.RegisterSelector("removePendingNotificationRequestsWithIdentifiers:"), idArr);
            ObjCRuntime.MsgSend_Void_IntPtr(center, ObjCRuntime.RegisterSelector("removeDeliveredNotificationsWithIdentifiers:"), idArr);
            return true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AuthCompletionImp(nint block, byte granted, nint nsError)
    {
        _ = nsError;
        try
        {
            var tcs = ObjCBlock.TryGetContext<TaskCompletionSource<NotificationPermissionStatus>>(block);
            tcs?.TrySetResult(granted != 0 ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Denied);
        }
        catch
        {
            // Never unwind managed exceptions into XPC callback queue.
        }
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AddRequestCompletionImp(nint block, nint nsError)
    {
        try
        {
            var tcs = ObjCBlock.TryGetContext<TaskCompletionSource<NotificationResult>>(block);
            if (tcs is null)
            {
                return;
            }

            if (nsError == 0)
            {
                tcs.TrySetResult(new NotificationResult(NotificationStatus.Delivered));
            }
            else
            {
                nint pool = ObjCRuntime.AutoreleasePoolPush();
                string? desc;
                try
                {
                    desc = ObjCRuntime.ReadNSString(
                        ObjCRuntime.MsgSend_IntPtr(nsError, ObjCRuntime.RegisterSelector("localizedDescription")));
                }
                finally
                {
                    ObjCRuntime.AutoreleasePoolPop(pool);
                }

                tcs.TrySetResult(new NotificationResult(NotificationStatus.Error, desc ?? "Notification delivery failed."));
            }
        }
        catch
        {
            // Never unwind managed exceptions into XPC callback queue.
        }
    }
}
