using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.PushNotifications.Android;

/// <summary>
/// Bare-<c>Activity</c> Android Firebase Cloud Messaging (FCM) <see cref="IPushNotificationService"/> backed by the
/// <c>RaviaPushFacade</c> Kotlin <c>.aar</c> and wired to <see cref="IAndroidHostHooks"/> (API 33+
/// <c>POST_NOTIFICATIONS</c> permission, API 28–32 <see cref="NotificationManager.AreNotificationsEnabled"/>,
/// <see cref="IAndroidHostHooks.LaunchIntent"/>, <see cref="IAndroidHostHooks.RegisterNewIntentHandler"/>, and
/// <see cref="IAndroidLifecycleObserver.OnDestroy"/>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidPushNotificationService : IPushNotificationService, IAndroidLifecycleObserver, IDisposable
{
    private const string PostNotificationsPermission = "android.permission.POST_NOTIFICATIONS";

    private readonly IAndroidHostHooks? _hostHooks;
    private readonly PushMainThread _mainThread;
    private readonly PushLaunchTapBuffer _launchTaps = new();
    private readonly ConcurrentDictionary<long, PendingPushOp> _pending = new();
    private readonly Lock _stateLock = new();
    private readonly PushHandlerCallback _handlerCallback;
    private readonly IDisposable? _newIntentSub;
    private readonly IDisposable? _lifecycleSub;

    private long _nextRequestId;
    private string? _currentToken;
    private PushPermissionStatus _permissionStatus = PushPermissionStatus.NotDetermined;
    private PushForegroundPresentation _foregroundPresentation = PushForegroundPresentation.Default;
    private int _disposed;

    /// <summary>Creates an <see cref="AndroidPushNotificationService"/> bound to <paramref name="hostHooks"/>.</summary>
    public AndroidPushNotificationService(IAndroidHostHooks? hostHooks = null, IBridgeHostContext? hostContext = null)
    {
        _hostHooks = hostHooks;
        _mainThread = new PushMainThread(hostContext);
        _handlerCallback = new PushHandlerCallback(this);
        _lifecycleSub = hostHooks?.RegisterLifecycleObserver(this);
        _newIntentSub = hostHooks?.RegisterNewIntentHandler(OnNewIntent);

        CallAttachCallback(_handlerCallback);

        if (hostHooks?.CurrentActivity is Activity activity)
        {
            _permissionStatus = QueryPermissionStatusCore(activity);
            InspectIntentForNotificationTap(hostHooks.LaunchIntent, isColdStart: true);
        }
    }

    /// <inheritdoc />
    public bool IsSupported =>
        Volatile.Read(ref _disposed) == 0 &&
        _hostHooks?.CurrentActivity is not null;

    /// <inheritdoc />
    public PushCapabilities Capabilities => IsSupported
        ? new PushCapabilities(
            Platform: PushPlatform.AndroidFcm,
            SupportsTopics: true,
            SupportsForegroundPresentation: true,
            SupportsSilentBackground: true,
            SupportsProvisionalAuthorization: false)
        : default;

    /// <inheritdoc />
    public string? CurrentToken
    {
        get
        {
            lock (_stateLock)
            {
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
            lock (_stateLock)
            {
                _foregroundPresentation = value;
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

        Activity? activity = _hostHooks?.CurrentActivity;
        if (_hostHooks is null || activity is null || Volatile.Read(ref _disposed) != 0)
        {
            return new PushRegistrationResult(
                PushStatus.Unsupported,
                null,
                PushPermissionStatus.Unavailable,
                "Android foreground Activity is unavailable.");
        }

        PushPermissionStatus perm = await EnsureNotificationPermissionAsync(activity, options, cancellationToken).ConfigureAwait(false);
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
                "Android notification permission denied or disabled in OS settings.");
        }

        if (!CallIsFirebaseConfigured(activity))
        {
            return new PushRegistrationResult(
                PushStatus.NotConfigured,
                null,
                perm,
                "Firebase Cloud Messaging is not configured (bundle Xamarin.Firebase.Messaging + <GoogleServicesJson>).");
        }

        long reqId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<PushRegistrationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<PushRegistrationResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[reqId] = PendingPushOp.ForRegistration(tcs, perm, reg);

        if (!CallGetToken(activity, reqId, _handlerCallback))
        {
            if (_pending.TryRemove(reqId, out PendingPushOp? removed))
            {
                removed.DisposeRegistration();
            }

            return new PushRegistrationResult(PushStatus.NotConfigured, null, perm, "Firebase Messaging token request rejected.");
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<PushPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Activity? activity = _hostHooks?.CurrentActivity;
        if (activity is null || Volatile.Read(ref _disposed) != 0)
        {
            return new(PushPermissionStatus.Unavailable);
        }

        PushPermissionStatus status = QueryPermissionStatusCore(activity);
        lock (_stateLock)
        {
            _permissionStatus = status;
        }

        return new(status);
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnregisterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        lock (_stateLock)
        {
            _currentToken = null;
        }

        Activity? activity = _hostHooks?.CurrentActivity;
        if (activity is null || Volatile.Read(ref _disposed) != 0)
        {
            return new(new PushOperationResult(PushStatus.Unsupported, "Android Activity is unavailable."));
        }

        if (!CallIsFirebaseConfigured(activity))
        {
            return new(new PushOperationResult(PushStatus.NotConfigured, "Firebase Cloud Messaging is not configured."));
        }

        long reqId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<PushOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<PushOperationResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[reqId] = PendingPushOp.ForOperation(tcs, reg);

        if (!CallDeleteToken(activity, reqId, _handlerCallback))
        {
            if (_pending.TryRemove(reqId, out PendingPushOp? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new PushOperationResult(PushStatus.NotConfigured, "Firebase deleteToken request rejected."));
        }

        return new(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> SubscribeToTopicAsync(string topic, CancellationToken cancellationToken = default) =>
        TopicOpCoreAsync(topic, subscribe: true, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnsubscribeFromTopicAsync(string topic, CancellationToken cancellationToken = default) =>
        TopicOpCoreAsync(topic, subscribe: false, cancellationToken);

    /// <inheritdoc />
    public PushNotificationTap? TakePendingLaunchNotification() =>
        _launchTaps.TryTakeNext(out PushNotificationTap tap) ? tap : null;

    /// <inheritdoc />
    public void OnDestroy(Activity activity) => Dispose();

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CallAttachCallback(null);
        _newIntentSub?.Dispose();
        _lifecycleSub?.Dispose();

        foreach (KeyValuePair<long, PendingPushOp> kvp in _pending)
        {
            if (_pending.TryRemove(kvp.Key, out PendingPushOp? op))
            {
                op.FailDisposed();
            }
        }

        _handlerCallback.Dispose();
    }

    private ValueTask<PushOperationResult> TopicOpCoreAsync(string topic, bool subscribe, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!PushTopicValidator.TryValidate(topic, out string? error))
        {
            return new(new PushOperationResult(PushStatus.InvalidTopic, error));
        }

        Activity? activity = _hostHooks?.CurrentActivity;
        if (activity is null || Volatile.Read(ref _disposed) != 0)
        {
            return new(new PushOperationResult(PushStatus.Unsupported, "Android Activity is unavailable."));
        }

        if (!CallIsFirebaseConfigured(activity))
        {
            return new(new PushOperationResult(PushStatus.NotConfigured, "Firebase Cloud Messaging is not configured."));
        }

        long reqId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<PushOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<PushOperationResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[reqId] = PendingPushOp.ForOperation(tcs, reg);

        bool accepted = subscribe
            ? CallSubscribeToTopic(topic, reqId, _handlerCallback)
            : CallUnsubscribeFromTopic(topic, reqId, _handlerCallback);
        if (!accepted)
        {
            if (_pending.TryRemove(reqId, out PendingPushOp? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new PushOperationResult(PushStatus.NotConfigured, "Firebase topic request rejected."));
        }

        return new(tcs.Task);
    }

    private async Task<PushPermissionStatus> EnsureNotificationPermissionAsync(
        Activity activity,
        PushAuthorizationOptions options,
        CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            if (activity.CheckSelfPermission(PostNotificationsPermission) == Permission.Granted)
            {
                return PushPermissionStatus.Authorized;
            }

            if (options == PushAuthorizationOptions.None)
            {
                return PushPermissionStatus.NotDetermined;
            }

            AndroidPermissionResult result = await _hostHooks!
                .RequestPermissionsAsync([PostNotificationsPermission], cancellationToken)
                .ConfigureAwait(false);
            return result.AllGranted ? PushPermissionStatus.Authorized : PushPermissionStatus.Denied;
        }

        // Android API 28–32: check NotificationManager.AreNotificationsEnabled() (D8).
        return QueryPermissionStatusCore(activity);
    }

    private static PushPermissionStatus QueryPermissionStatusCore(Activity activity)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return activity.CheckSelfPermission(PostNotificationsPermission) == Permission.Granted
                ? PushPermissionStatus.Authorized
                : PushPermissionStatus.NotDetermined;
        }

        var manager = activity.GetSystemService(Context.NotificationService) as NotificationManager;
        if (manager is null)
        {
            return PushPermissionStatus.Unavailable;
        }

        return manager.AreNotificationsEnabled()
            ? PushPermissionStatus.Authorized
            : PushPermissionStatus.Denied;
    }

    private void OnNewIntent(Intent intent) => InspectIntentForNotificationTap(intent, isColdStart: false);

    private void InspectIntentForNotificationTap(Intent? intent, bool isColdStart)
    {
        if (intent is null || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        string? json = CallExtractLaunchPayloadJson(intent);
        if (string.IsNullOrWhiteSpace(json) ||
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

    private void OnMessageCopied(int what, int okFlag, string? body)
    {
        if (Volatile.Read(ref _disposed) != 0 || body is null)
        {
            return;
        }

        if (what == AndroidPushJni.MsgTokenRefreshed)
        {
            if (body.Length == 0)
            {
                return;
            }

            lock (_stateLock)
            {
                _currentToken = body;
            }

            var update = new PushTokenUpdate(body, PushPlatform.AndroidFcm, DateTimeOffset.UtcNow);
            _ = _mainThread.Post(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    TokenRefreshed?.Invoke(update);
                }
            });
            return;
        }

        if (what == AndroidPushJni.MsgMessageReceived)
        {
            if (PushPayloadParser.TryParse(body, out PushNotificationMessage message, out _))
            {
                _ = _mainThread.Post(() =>
                {
                    if (Volatile.Read(ref _disposed) == 0)
                    {
                        NotificationReceived?.Invoke(message);
                    }
                });
            }

            return;
        }

        int nl = body.IndexOf('\n');
        if (nl <= 0 || !long.TryParse(body.AsSpan(0, nl), out long requestId))
        {
            return;
        }

        string payload = body[(nl + 1)..];
        if (!_pending.TryRemove(requestId, out PendingPushOp? op))
        {
            return;
        }

        bool succeeded = okFlag != 0;
        if (what == AndroidPushJni.MsgTokenResult && succeeded && payload.Length > 0)
        {
            lock (_stateLock)
            {
                _currentToken = payload;
            }

            var update = new PushTokenUpdate(payload, PushPlatform.AndroidFcm, DateTimeOffset.UtcNow);
            _ = _mainThread.Post(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    TokenRefreshed?.Invoke(update);
                }
            });
        }

        op.Complete(succeeded, payload);
    }

    // ---- JNI calls (all signatures pinned in AndroidPushJni) ----

    private static global::Java.Interop.JniObjectReference TryFindFacadeClass()
    {
        try
        {
            return global::Java.Interop.JniEnvironment.Types.FindClass(AndroidPushJni.FacadeClass);
        }
        catch (Java.Lang.Throwable)
        {
            return default;
        }
    }

    private static bool CallIsFirebaseConfigured(Context context)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidPushJni.IsFirebaseConfigured.Name, AndroidPushJni.IsFirebaseConfigured.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(cls.Handle, method, new JValue(context));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static void CallAttachCallback(Handler.ICallback? callback)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidPushJni.AttachCallback.Name, AndroidPushJni.AttachCallback.Signature);
            if (method != 0)
            {
                JValue cbVal = callback is null ? new JValue(nint.Zero) : new JValue(callback);
                JNIEnv.CallStaticVoidMethod(cls.Handle, method, cbVal);
            }
        }
        catch (Java.Lang.Throwable)
        {
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static bool CallGetToken(Context context, long requestId, Handler.ICallback callback)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidPushJni.GetToken.Name, AndroidPushJni.GetToken.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(context),
                new JValue(requestId),
                new JValue(callback));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static bool CallDeleteToken(Context context, long requestId, Handler.ICallback callback)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidPushJni.DeleteToken.Name, AndroidPushJni.DeleteToken.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(context),
                new JValue(requestId),
                new JValue(callback));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static bool CallSubscribeToTopic(string topic, long requestId, Handler.ICallback callback) =>
        CallTopicMethod(AndroidPushJni.SubscribeToTopic, topic, requestId, callback);

    private static bool CallUnsubscribeFromTopic(string topic, long requestId, Handler.ICallback callback) =>
        CallTopicMethod(AndroidPushJni.UnsubscribeFromTopic, topic, requestId, callback);

    private static bool CallTopicMethod(JniMethod target, string topic, long requestId, Handler.ICallback callback)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        nint jTopic = JNIEnv.NewString(topic);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, target.Name, target.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(jTopic),
                new JValue(requestId),
                new JValue(callback));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            if (jTopic != 0) JNIEnv.DeleteLocalRef(jTopic);
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static string? CallExtractLaunchPayloadJson(Intent intent)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return null;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidPushJni.ExtractLaunchPayloadJson.Name, AndroidPushJni.ExtractLaunchPayloadJson.Signature);
            if (method == 0)
            {
                return null;
            }

            nint result = JNIEnv.CallStaticObjectMethod(cls.Handle, method, new JValue(intent));
            return result == 0 ? null : JNIEnv.GetString(result, JniHandleOwnership.TransferLocalRef);
        }
        catch (Java.Lang.Throwable)
        {
            return null;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private sealed class PushHandlerCallback(AndroidPushNotificationService owner) : Java.Lang.Object, Handler.ICallback
    {
        public bool HandleMessage(Message msg)
        {
            // Synchronously copy every Message field before Kotlin calls msg.recycle() (D12).
            int what = msg.What;
            int arg1 = msg.Arg1;
            string? body = msg.Obj?.ToString();
            owner.OnMessageCopied(what, arg1, body);
            return true;
        }
    }

    private sealed class PendingPushOp
    {
        private readonly TaskCompletionSource<PushRegistrationResult>? _registration;
        private readonly PushPermissionStatus _permission;
        private readonly TaskCompletionSource<PushOperationResult>? _operation;
        private readonly CancellationTokenRegistration _cancellationReg;

        private PendingPushOp(
            TaskCompletionSource<PushRegistrationResult>? registration,
            PushPermissionStatus permission,
            TaskCompletionSource<PushOperationResult>? operation,
            CancellationTokenRegistration cancellationReg)
        {
            _registration = registration;
            _permission = permission;
            _operation = operation;
            _cancellationReg = cancellationReg;
        }

        public static PendingPushOp ForRegistration(
            TaskCompletionSource<PushRegistrationResult> tcs,
            PushPermissionStatus perm,
            CancellationTokenRegistration reg) =>
            new(tcs, perm, null, reg);

        public static PendingPushOp ForOperation(
            TaskCompletionSource<PushOperationResult> tcs,
            CancellationTokenRegistration reg) =>
            new(null, PushPermissionStatus.NotDetermined, tcs, reg);

        public void DisposeRegistration() => _cancellationReg.Dispose();

        public void Complete(bool succeeded, string payload)
        {
            _cancellationReg.Dispose();
            if (_registration is not null)
            {
                _ = _registration.TrySetResult(succeeded && payload.Length > 0
                    ? new PushRegistrationResult(PushStatus.Ok, payload, _permission)
                    : new PushRegistrationResult(PushStatus.Failed, null, _permission, string.IsNullOrEmpty(payload) ? "FCM token retrieval failed." : payload));
                return;
            }

            if (_operation is not null)
            {
                _ = _operation.TrySetResult(succeeded
                    ? new PushOperationResult(PushStatus.Ok)
                    : new PushOperationResult(PushStatus.Failed, string.IsNullOrEmpty(payload) ? "FCM operation failed." : payload));
            }
        }

        public void FailDisposed()
        {
            _cancellationReg.Dispose();
            _ = _registration?.TrySetResult(new PushRegistrationResult(PushStatus.Failed, null, _permission, "AndroidPushNotificationService was disposed."));
            _ = _operation?.TrySetResult(new PushOperationResult(PushStatus.Failed, "AndroidPushNotificationService was disposed."));
        }
    }
}
