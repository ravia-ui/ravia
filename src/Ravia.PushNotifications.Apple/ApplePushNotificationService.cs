using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.PushNotifications.Apple;

/// <summary>Configuration options for <see cref="ApplePushNotificationService"/>.</summary>
public sealed class ApplePushOptions
{
    /// <summary>Minimum allowed APNs registration timeout (<c>1 s</c>).</summary>
    public static readonly TimeSpan MinRegistrationTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Maximum allowed APNs registration timeout (<c>120 s</c>).</summary>
    public static readonly TimeSpan MaxRegistrationTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Default APNs registration timeout (<c>20 s</c>).</summary>
    public static readonly TimeSpan DefaultRegistrationTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Maximum duration <see cref="IPushNotificationService.RegisterAsync"/> waits for APNs to deliver a device
    /// token before returning <see cref="PushStatus.TimedOut"/> (clamped to <c>1 s..120 s</c>, default <c>20 s</c>).
    /// </summary>
    public TimeSpan RegistrationTimeout { get; set; } = DefaultRegistrationTimeout;

    /// <summary>Clamps <paramref name="timeout"/> into the valid <c>[1 s, 120 s]</c> window.</summary>
    public static TimeSpan ClampRegistrationTimeout(TimeSpan timeout)
    {
        if (timeout < MinRegistrationTimeout)
        {
            return MinRegistrationTimeout;
        }

        if (timeout > MaxRegistrationTimeout)
        {
            return MaxRegistrationTimeout;
        }

        return timeout;
    }
}

/// <summary>
/// Apple APNs &amp; <c>UNUserNotificationCenter</c> <see cref="IPushNotificationService"/> backed by the Swift
/// <c>RaviaPushNotificationsApple.xcframework</c> (macOS 13+ / iOS 16+) and <see cref="AppleHostHooksCoordinator"/>.
/// Uses a lock-safe monotonic <c>long</c> registry (zero <c>GCHandle</c>s), guards <c>UNUserNotificationCenter</c>
/// against unbundled macOS CLI processes, and weak-chains prior delegates so local <c>INotifications</c> continues
/// working uninterrupted.
/// </summary>
public sealed class ApplePushNotificationService : IPushNotificationService, IAppleRemoteNotificationHandler, IDisposable
{
    private static long s_nextServiceId;
    private static readonly ConcurrentDictionary<long, ApplePushNotificationService> s_instances = new();

    private readonly long _serviceId;
    private readonly ApplePushOptions _options;
    private readonly PushMainThread _mainThread;
    private readonly PushLaunchTapBuffer _launchTaps = new();
    private readonly Lock _stateLock = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<PushPermissionStatus>> _pendingPermissions = new();
    private readonly bool _nativeAvailable;
    private readonly IDisposable? _remoteHandlerSub;
    private readonly Func<bool>? _hasBundleIdOverride;
    private readonly Func<PushAuthorizationOptions, CancellationToken, ValueTask<PushPermissionStatus>>? _authorizeOverride;
    private readonly Action? _registerRemoteOverride;
    private readonly Action? _unregisterRemoteOverride;

    private long _nextRequestId;
    private ulong _nativeHandle;
    private string? _currentToken;
    private PushPermissionStatus _permissionStatus = PushPermissionStatus.NotDetermined;
    private PushForegroundPresentation _foregroundPresentation = PushForegroundPresentation.Default;
    private TaskCompletionSource<PushRegistrationResult>? _pendingRegistration;
    private bool _unregistered;
    private int _disposed;

    /// <summary>Creates an <see cref="ApplePushNotificationService"/> bound to <paramref name="host"/>.</summary>
    public ApplePushNotificationService(IBridgeHostContext? host = null, ApplePushOptions? options = null)
        : this(host, options, hasBundleIdOverride: null, authorizeOverride: null, registerRemoteOverride: null, unregisterRemoteOverride: null)
    {
    }

    internal ApplePushNotificationService(
        IBridgeHostContext? host,
        ApplePushOptions? options,
        Func<bool>? hasBundleIdOverride,
        Func<PushAuthorizationOptions, CancellationToken, ValueTask<PushPermissionStatus>>? authorizeOverride,
        Action? registerRemoteOverride,
        Action? unregisterRemoteOverride)
    {
        ApplePushNativeMethods.EnsureResolverRegistered();
        _options = options ?? new ApplePushOptions();
        _mainThread = new PushMainThread(host);
        _hasBundleIdOverride = hasBundleIdOverride;
        _authorizeOverride = authorizeOverride;
        _registerRemoteOverride = registerRemoteOverride;
        _unregisterRemoteOverride = unregisterRemoteOverride;
        _nativeAvailable = hasBundleIdOverride is not null || ApplePushNativeMethods.IsNativeLibraryAvailable();
        _serviceId = Interlocked.Increment(ref s_nextServiceId);
        if (_nativeAvailable)
        {
            s_instances[_serviceId] = this;
        }

        // Resolve AppleHostHooksCoordinator directly first (D7: exposed by iOS, macOS, and RaviaTestHost),
        // falling back to IAppleHostHooks for custom hosts.
        if (host is not null && host.TryGetHostExtension<AppleHostHooksCoordinator>(out AppleHostHooksCoordinator? coordinator))
        {
            _remoteHandlerSub = coordinator.RegisterRemoteNotificationHandler(this);
            HydrateInitialState(coordinator.LastRemoteNotificationToken, coordinator.TakeInitialRemoteNotificationPayload());
        }
        else if (host is not null && host.TryGetHostExtension<IAppleHostHooks>(out IAppleHostHooks? hooks))
        {
            _remoteHandlerSub = hooks.RegisterRemoteNotificationHandler(this);
            HydrateInitialState(hooks.LastRemoteNotificationToken, hooks.TakeInitialRemoteNotificationPayload());
        }

        // Eagerly attach the UNUserNotificationCenter delegate when running in a bundled app so
        // foreground pushes and notification taps are captured even before RegisterAsync is called
        // (unbundled macOS CLIs still skip it via HasAppBundleIdentifier per D5).
        if (_hasBundleIdOverride is null && HasAppBundleIdentifier)
        {
            _ = TryEnsureNativeHandle(out _);
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _nativeAvailable && Volatile.Read(ref _disposed) == 0;

    /// <summary>True when running inside a bundled Apple app with a non-empty <c>CFBundleIdentifier</c>.</summary>
    public bool HasAppBundleIdentifier
    {
        get
        {
            if (!IsSupported)
            {
                return false;
            }

            if (_hasBundleIdOverride is not null)
            {
                return _hasBundleIdOverride();
            }

            return ApplePushNativeMethods.HasBundleId() != 0;
        }
    }

    /// <inheritdoc />
    public PushCapabilities Capabilities => IsSupported
        ? new PushCapabilities(
            Platform: PushPlatform.AppleApns,
            SupportsTopics: false,
            SupportsForegroundPresentation: true,
            SupportsSilentBackground: true,
            SupportsProvisionalAuthorization: true)
        : default;

    /// <inheritdoc />
    public string? CurrentToken
    {
        get
        {
            lock (_stateLock)
            {
                if (_unregistered)
                {
                    return null;
                }

                return _currentToken;
            }
        }
    }

    /// <inheritdoc />
    public PushPermissionStatus PermissionStatus
    {
        get
        {
            lock (_stateLock)
            {
                return _permissionStatus;
            }
        }
    }

    /// <inheritdoc />
    public PushForegroundPresentation ForegroundPresentation
    {
        get
        {
            lock (_stateLock)
            {
                return _foregroundPresentation;
            }
        }
        set
        {
            ulong handle;
            lock (_stateLock)
            {
                _foregroundPresentation = value;
                handle = _nativeHandle;
            }

            if (handle != 0 && _hasBundleIdOverride is null)
            {
                ApplePushNativeMethods.SetForegroundPresentation(handle, (int)value);
            }
        }
    }

    /// <inheritdoc />
    public event Action<PushTokenUpdate>? TokenRefreshed;

    /// <inheritdoc />
    public event Action<PushNotificationMessage>? NotificationReceived;

    /// <inheritdoc />
    public event Action<PushNotificationTap>? NotificationTapped;

    /// <inheritdoc />
    public async ValueTask<PushRegistrationResult> RegisterAsync(
        PushAuthorizationOptions options = PushAuthorizationOptions.Default,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!IsSupported)
        {
            return new PushRegistrationResult(
                PushStatus.Unsupported,
                null,
                PushPermissionStatus.Unavailable,
                "RaviaPushNotificationsApple native framework is unavailable.");
        }

        if (!HasAppBundleIdentifier)
        {
            return new PushRegistrationResult(
                PushStatus.RequiresAppBundle,
                null,
                PushPermissionStatus.Unavailable,
                "APNs and UNUserNotificationCenter require a bundled Apple app with a CFBundleIdentifier.");
        }

        PushPermissionStatus perm = await RequestAuthorizationCoreAsync(options, cancellationToken).ConfigureAwait(false);
        lock (_stateLock)
        {
            _permissionStatus = perm;
        }

        if (perm == PushPermissionStatus.Denied)
        {
            return new PushRegistrationResult(
                PushStatus.PermissionDenied,
                null,
                perm,
                "User denied Apple notification authorization.");
        }

        if (perm == PushPermissionStatus.Unavailable)
        {
            return new PushRegistrationResult(
                PushStatus.Failed,
                null,
                perm,
                "Apple notification authorization is unavailable.");
        }

        var tcs = new TaskCompletionSource<PushRegistrationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_stateLock)
        {
            _unregistered = false;
            _pendingRegistration?.TrySetResult(new PushRegistrationResult(
                PushStatus.Failed,
                null,
                perm,
                "Superseded by a newer APNs registration request."));
            _pendingRegistration = tcs;
        }

        if (_registerRemoteOverride is not null)
        {
            _registerRemoteOverride();
        }
        else
        {
            if (!TryEnsureNativeHandle(out ulong handle) || ApplePushNativeMethods.RegisterRemote(handle) == 0)
            {
                ClearPendingRegistrationIfMatch(tcs);
                return new PushRegistrationResult(PushStatus.Failed, null, perm, "Failed to initiate APNs remote registration.");
            }
        }

        TimeSpan timeout = ApplePushOptions.ClampRegistrationTimeout(_options.RegistrationTimeout);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        using CancellationTokenRegistration reg = timeoutCts.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                ClearPendingRegistrationIfMatch(tcs);
                _ = tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                ClearPendingRegistrationIfMatch(tcs);
                _ = tcs.TrySetResult(new PushRegistrationResult(
                    PushStatus.TimedOut,
                    null,
                    PermissionStatus,
                    $"Timed out after {(int)timeout.TotalSeconds}s waiting for APNs device token."));
            }
        });

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<PushPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!IsSupported || !HasAppBundleIdentifier)
        {
            return new(PushPermissionStatus.Unavailable);
        }

        if (_authorizeOverride is not null)
        {
            return new(PermissionStatus);
        }

        return QueryNativePermissionStatusAsync(cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnregisterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        TaskCompletionSource<PushRegistrationResult>? pending;
        lock (_stateLock)
        {
            _unregistered = true;
            _currentToken = null;
            pending = _pendingRegistration;
            _pendingRegistration = null;
        }

        _ = pending?.TrySetResult(new PushRegistrationResult(PushStatus.Failed, null, PermissionStatus, "Unregistered before APNs token arrived."));

        if (!IsSupported)
        {
            return new(new PushOperationResult(PushStatus.Unsupported, "RaviaPushNotificationsApple is unavailable."));
        }

        if (!HasAppBundleIdentifier)
        {
            return new(new PushOperationResult(PushStatus.RequiresAppBundle, "Unregister requires an Apple app bundle."));
        }

        if (_unregisterRemoteOverride is not null)
        {
            _unregisterRemoteOverride();
        }
        else if (TryEnsureNativeHandle(out ulong handle))
        {
            _ = ApplePushNativeMethods.UnregisterRemote(handle);
        }

        return new(new PushOperationResult(PushStatus.Ok));
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> SubscribeToTopicAsync(string topic, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(new PushOperationResult(PushStatus.Unsupported, "Apple APNs does not support client-side topic subscriptions."));
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnsubscribeFromTopicAsync(string topic, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(new PushOperationResult(PushStatus.Unsupported, "Apple APNs does not support client-side topic subscriptions."));
    }

    /// <inheritdoc />
    public PushNotificationTap? TakePendingLaunchNotification() =>
        _launchTaps.TryTakeNext(out PushNotificationTap tap) ? tap : null;

    /// <inheritdoc />
    public void DidRegisterForRemoteNotifications(ReadOnlySpan<byte> deviceToken)
    {
        if (Volatile.Read(ref _disposed) != 0 || deviceToken.IsEmpty)
        {
            return;
        }

        string hexToken = PushTokenFormatter.ToLowerHex(deviceToken);
        TaskCompletionSource<PushRegistrationResult>? pending;
        PushPermissionStatus perm;
        lock (_stateLock)
        {
            if (_unregistered && _pendingRegistration is null)
            {
                return;
            }

            _unregistered = false;
            _currentToken = hexToken;
            perm = _permissionStatus;
            pending = _pendingRegistration;
            _pendingRegistration = null;
        }

        _ = pending?.TrySetResult(new PushRegistrationResult(PushStatus.Ok, hexToken, perm));
        var update = new PushTokenUpdate(hexToken, PushPlatform.AppleApns, DateTimeOffset.UtcNow);
        _ = _mainThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                TokenRefreshed?.Invoke(update);
            }
        });
    }

    /// <inheritdoc />
    public void DidFailToRegisterForRemoteNotifications(string errorMessage)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        TaskCompletionSource<PushRegistrationResult>? pending;
        PushPermissionStatus perm;
        lock (_stateLock)
        {
            pending = _pendingRegistration;
            _pendingRegistration = null;
            perm = _permissionStatus;
        }

        _ = pending?.TrySetResult(new PushRegistrationResult(
            PushStatus.Failed,
            null,
            perm,
            string.IsNullOrWhiteSpace(errorMessage) ? "APNs remote registration failed." : errorMessage));
    }

    /// <inheritdoc />
    public void DidReceiveRemoteNotification(string payloadJson)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !PushPayloadParser.TryParse(payloadJson, out PushNotificationMessage message, out _))
        {
            return;
        }

        _ = _mainThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                NotificationReceived?.Invoke(message);
            }
        });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _ = ((IDictionary<long, ApplePushNotificationService>)s_instances).Remove(_serviceId);
        _remoteHandlerSub?.Dispose();

        ulong handle;
        TaskCompletionSource<PushRegistrationResult>? pending;
        lock (_stateLock)
        {
            handle = _nativeHandle;
            _nativeHandle = 0;
            pending = _pendingRegistration;
            _pendingRegistration = null;
        }

        _ = pending?.TrySetResult(new PushRegistrationResult(PushStatus.Failed, null, PermissionStatus, "ApplePushNotificationService was disposed."));

        foreach (KeyValuePair<long, TaskCompletionSource<PushPermissionStatus>> kvp in _pendingPermissions)
        {
            if (_pendingPermissions.TryRemove(kvp.Key, out TaskCompletionSource<PushPermissionStatus>? permTcs))
            {
                _ = permTcs.TrySetResult(PushPermissionStatus.Unavailable);
            }
        }

        if (handle != 0 && _hasBundleIdOverride is null)
        {
            ApplePushNativeMethods.Destroy(handle);
        }
    }

    private void HydrateInitialState(byte[]? lastTokenBytes, string? initialPayloadJson)
    {
        if (lastTokenBytes is { Length: > 0 })
        {
            lock (_stateLock)
            {
                if (!_unregistered)
                {
                    _currentToken = PushTokenFormatter.ToLowerHex(lastTokenBytes);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(initialPayloadJson) &&
            PushPayloadParser.TryParseTap(initialPayloadJson, isColdStart: true, out PushNotificationTap tap, out _))
        {
            _ = _launchTaps.TryEnqueue(tap);
        }
    }

    private void ClearPendingRegistrationIfMatch(TaskCompletionSource<PushRegistrationResult> tcs)
    {
        lock (_stateLock)
        {
            if (ReferenceEquals(_pendingRegistration, tcs))
            {
                _pendingRegistration = null;
            }
        }
    }

    private ValueTask<PushPermissionStatus> RequestAuthorizationCoreAsync(
        PushAuthorizationOptions options,
        CancellationToken cancellationToken)
    {
        if (_authorizeOverride is not null)
        {
            return _authorizeOverride(options, cancellationToken);
        }

        return RequestNativeAuthorizationAsync(options, cancellationToken);
    }

    [ExcludeFromCodeCoverage]
    private unsafe bool TryEnsureNativeHandle(out ulong handle)
    {
        if (!IsSupported || !HasAppBundleIdentifier)
        {
            handle = 0;
            return false;
        }

        lock (_stateLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                handle = 0;
                return false;
            }

            if (_nativeHandle == 0)
            {
                delegate* unmanaged[Cdecl]<byte*, int, long, void> fgFn = &OnForegroundPayload;
                delegate* unmanaged[Cdecl]<byte*, int, long, void> tapFn = &OnTapPayload;
                _nativeHandle = ApplePushNativeMethods.Create((int)_foregroundPresentation, (nint)fgFn, (nint)tapFn, _serviceId);
            }

            handle = _nativeHandle;
            return handle != 0;
        }
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<PushPermissionStatus> QueryNativePermissionStatusAsync(CancellationToken cancellationToken)
    {
        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(PushPermissionStatus.Unavailable);
        }

        long reqId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<PushPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPermissions[reqId] = tcs;
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() =>
            {
                if (_pendingPermissions.TryRemove(reqId, out TaskCompletionSource<PushPermissionStatus>? removed))
                {
                    _ = removed.TrySetCanceled(cancellationToken);
                }
            })
            : default;

        delegate* unmanaged[Cdecl]<long, int, long, void> statusFn = &OnPermissionStatus;
        if (ApplePushNativeMethods.GetPermissionStatus(handle, reqId, (nint)statusFn, _serviceId) == 0)
        {
            reg.Dispose();
            _ = ((IDictionary<long, TaskCompletionSource<PushPermissionStatus>>)_pendingPermissions).Remove(reqId);
            return new(PushPermissionStatus.Unavailable);
        }

        return AwaitPermissionAndDisposeAsync(tcs.Task, reg);
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<PushPermissionStatus> RequestNativeAuthorizationAsync(
        PushAuthorizationOptions options,
        CancellationToken cancellationToken)
    {
        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(PushPermissionStatus.Unavailable);
        }

        long reqId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<PushPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPermissions[reqId] = tcs;
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() =>
            {
                if (_pendingPermissions.TryRemove(reqId, out TaskCompletionSource<PushPermissionStatus>? removed))
                {
                    _ = removed.TrySetCanceled(cancellationToken);
                }
            })
            : default;

        delegate* unmanaged[Cdecl]<long, int, long, void> statusFn = &OnPermissionStatus;
        if (ApplePushNativeMethods.RequestAuthorization(handle, reqId, (int)options, (nint)statusFn, _serviceId) == 0)
        {
            reg.Dispose();
            _ = ((IDictionary<long, TaskCompletionSource<PushPermissionStatus>>)_pendingPermissions).Remove(reqId);
            return new(PushPermissionStatus.Unavailable);
        }

        return AwaitPermissionAndDisposeAsync(tcs.Task, reg);
    }

    [ExcludeFromCodeCoverage]
    private static async ValueTask<PushPermissionStatus> AwaitPermissionAndDisposeAsync(
        Task<PushPermissionStatus> task,
        CancellationTokenRegistration reg)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            reg.Dispose();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [ExcludeFromCodeCoverage]
    private static void OnPermissionStatus(long requestId, int statusCode, long serviceId)
    {
        try
        {
            if (!s_instances.TryGetValue(serviceId, out ApplePushNotificationService? service))
            {
                return;
            }

            PushPermissionStatus status = ApplePushNativeMethods.MapPermissionStatus(statusCode);
            lock (service._stateLock)
            {
                service._permissionStatus = status;
            }

            if (service._pendingPermissions.TryRemove(requestId, out TaskCompletionSource<PushPermissionStatus>? tcs))
            {
                _ = tcs.TrySetResult(status);
            }
        }
        catch
        {
            // Never let a managed exception cross the C ABI boundary back into Swift.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [ExcludeFromCodeCoverage]
    private static unsafe void OnForegroundPayload(byte* ptr, int len, long serviceId)
    {
        try
        {
            if (!s_instances.TryGetValue(serviceId, out ApplePushNotificationService? service))
            {
                return;
            }

            string? json = CopyUtf8(ptr, len);
            if (!string.IsNullOrEmpty(json))
            {
                service.DidReceiveRemoteNotification(json);
            }
        }
        catch
        {
            // Never let a managed exception cross the C ABI boundary back into Swift.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [ExcludeFromCodeCoverage]
    private static unsafe void OnTapPayload(byte* ptr, int len, long serviceId)
    {
        try
        {
            if (!s_instances.TryGetValue(serviceId, out ApplePushNotificationService? service))
            {
                return;
            }

            string? json = CopyUtf8(ptr, len);
            if (!string.IsNullOrEmpty(json))
            {
                service.HandleNotificationTapJson(json, isColdStart: false);
            }
        }
        catch
        {
            // Never let a managed exception cross the C ABI boundary back into Swift.
        }
    }

    internal void HandleNotificationTapJson(string json, bool isColdStart)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !PushPayloadParser.TryParseTap(json, isColdStart, out PushNotificationTap tap, out _))
        {
            return;
        }

        Action<PushNotificationTap>? handlers = NotificationTapped;
        if (handlers is null)
        {
            _ = _launchTaps.TryEnqueue(tap);
            return;
        }

        if (!_launchTaps.TryMarkDelivered(tap))
        {
            return;
        }

        _ = _mainThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                NotificationTapped?.Invoke(tap);
            }
        });
    }

    private static unsafe string? CopyUtf8(byte* ptr, int len)
    {
        if (ptr is null || len <= 0 || len > PushPayloadParser.MaxPayloadBytes)
        {
            return null;
        }

        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(ptr, len));
    }
}
