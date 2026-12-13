using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Android.OS;
using Android.Runtime;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.Billing.Android;

/// <summary>
/// Bare-<c>Activity</c> Android Google Play Billing v7 <see cref="IBillingService"/> backed by the
/// <c>RaviaBillingFacade</c> Kotlin <c>.aar</c> and wired to <see cref="IAndroidHostHooks"/> lifecycle
/// (<see cref="IAndroidLifecycleObserver.OnDestroy"/>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidBillingService : IBillingService, IAndroidLifecycleObserver, IDisposable
{
    private readonly IAndroidHostHooks? _hostHooks;
    private readonly BillingMainThread _mainThread;
    private readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    private readonly Lock _handleLock = new();
    private readonly BillingHandlerCallback _handlerCallback;
    private readonly IDisposable? _lifecycleSub;
    private long _nextRequestId;
    private long _nativeHandle;
    private int _disposed;

    /// <summary>Creates an <see cref="AndroidBillingService"/> bound to <paramref name="hostHooks"/>.</summary>
    public AndroidBillingService(IAndroidHostHooks? hostHooks = null, IBridgeHostContext? hostContext = null)
    {
        _hostHooks = hostHooks;
        _mainThread = new BillingMainThread(hostContext);
        _handlerCallback = new BillingHandlerCallback(this);
        _lifecycleSub = hostHooks?.RegisterLifecycleObserver(this);
    }

    /// <inheritdoc />
    public bool IsSupported =>
        Volatile.Read(ref _disposed) == 0 &&
        _hostHooks?.CurrentActivity is not null &&
        CallIsAvailable();

    /// <inheritdoc />
    public BillingCapabilities Capabilities => IsSupported
        ? new BillingCapabilities(
            SupportsPurchases: true,
            SupportsSubscriptions: true,
            SupportsRestore: true,
            SupportsConsumables: true,
            SupportsPendingTransactions: true,
            RequiresExplicitFinish: true)
        : default;

    /// <inheritdoc />
    public event Action<BillingTransactionUpdate>? TransactionUpdated;

    /// <inheritdoc />
    public ValueTask<BillingProductsResult> QueryProductsAsync(
        ReadOnlyMemory<BillingProductQuery> queries,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryPartitionQueries(queries, out _, out string[] inAppIds, out string[] subsIds, out string? error))
        {
            return new(new BillingProductsResult(BillingStatus.InvalidRequest, [], error));
        }

        if (!TryEnsureHandle(out long handle))
        {
            return new(new BillingProductsResult(
                BillingStatus.ServiceUnavailable,
                [],
                "Google Play Billing SDK is not bundled or unavailable on this Android host."));
        }

        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingProductsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingProductsResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForProducts(tcs, reg);

        bool accepted = CallQueryProducts(handle, requestId, string.Join(',', inAppIds), string.Join(',', subsIds));
        if (!accepted)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingProductsResult(BillingStatus.ServiceUnavailable, [], "Failed to invoke RaviaBillingFacade.queryProducts."));
        }

        return new(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<BillingPurchaseResult> PurchaseAsync(
        BillingPurchaseRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryValidatePurchaseRequest(
                in request,
                requireOfferTokenForSubscriptions: true,
                enforcePlayObfuscatedIdLimits: true,
                out string? error))
        {
            return new(new BillingPurchaseResult(BillingStatus.InvalidRequest, null, error));
        }

        Activity? activity = _hostHooks?.CurrentActivity;
        if (activity is null || !TryEnsureHandle(out long handle))
        {
            return new(new BillingPurchaseResult(
                BillingStatus.ServiceUnavailable,
                null,
                "Google Play Billing SDK or foreground Activity is unavailable."));
        }

        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingPurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingPurchaseResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForPurchase(tcs, reg);

        string? accountId = BillingRequestValidator.ResolvePlayObfuscatedAccountId(in request);
        bool accepted = CallLaunchPurchase(
            handle,
            requestId,
            activity,
            request.ProductId.Trim(),
            BillingRequestValidator.IsSubscription(request.Kind),
            request.OfferToken,
            accountId,
            request.ObfuscatedProfileId);

        if (!accepted)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingPurchaseResult(BillingStatus.ServiceUnavailable, null, "Failed to invoke RaviaBillingFacade.launchPurchase."));
        }

        return new(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetActiveEntitlementsAsync(CancellationToken cancellationToken = default) =>
        QueryPurchasesCoreAsync(includePending: false, cancellationToken);

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetUnfinishedTransactionsAsync(CancellationToken cancellationToken = default) =>
        QueryPurchasesCoreAsync(includePending: true, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<BillingRestoreResult> RestorePurchasesAsync(CancellationToken cancellationToken = default)
    {
        BillingTransactionsResult txResult = await QueryPurchasesCoreAsync(includePending: false, cancellationToken).ConfigureAwait(false);
        return new BillingRestoreResult(txResult.Status, txResult.Transactions, txResult.ErrorMessage, txResult.PlatformErrorCode);
    }

    /// <inheritdoc />
    public ValueTask<BillingFinishResult> FinishTransactionAsync(
        BillingFinishRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryValidateFinishRequest(in request, requirePurchaseToken: true, out string? error))
        {
            return new(new BillingFinishResult(BillingStatus.InvalidRequest, error));
        }

        if (!TryEnsureHandle(out long handle))
        {
            return new(new BillingFinishResult(BillingStatus.ServiceUnavailable, "Google Play Billing SDK is unavailable."));
        }

        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingFinishResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingFinishResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForFinish(tcs, reg);

        bool accepted = CallFinishPurchase(handle, requestId, request.PurchaseToken!, request.Consume);
        if (!accepted)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingFinishResult(BillingStatus.ServiceUnavailable, "Failed to invoke RaviaBillingFacade.finishPurchase."));
        }

        return new(tcs.Task);
    }

    /// <inheritdoc />
    public void OnDestroy(Activity activity) => Dispose();

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _lifecycleSub?.Dispose();

        long handle;
        lock (_handleLock)
        {
            handle = _nativeHandle;
            _nativeHandle = 0;
        }

        if (handle != 0)
        {
            CallDestroy(handle);
        }

        foreach (KeyValuePair<long, PendingRequest> kvp in _pending)
        {
            if (_pending.TryRemove(kvp.Key, out PendingRequest? req))
            {
                req.FailCancelled("AndroidBillingService was disposed.");
            }
        }

        _handlerCallback.Dispose();
    }

    private ValueTask<BillingTransactionsResult> QueryPurchasesCoreAsync(
        bool includePending,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!TryEnsureHandle(out long handle))
        {
            return new(new BillingTransactionsResult(
                BillingStatus.ServiceUnavailable,
                [],
                "Google Play Billing SDK is not bundled or unavailable on this Android host."));
        }

        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingTransactionsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingTransactionsResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForTransactions(tcs, reg);

        bool accepted = CallQueryPurchases(handle, requestId, includePending);
        if (!accepted)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingTransactionsResult(BillingStatus.ServiceUnavailable, [], "Failed to invoke RaviaBillingFacade.queryPurchases."));
        }

        return new(tcs.Task);
    }

    private bool TryEnsureHandle(out long handle)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            handle = 0;
            return false;
        }

        Activity? activity = _hostHooks?.CurrentActivity;
        if (activity is null)
        {
            handle = 0;
            return false;
        }

        lock (_handleLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                handle = 0;
                return false;
            }

            if (_nativeHandle == 0)
            {
                _nativeHandle = CallCreate(activity, _handlerCallback);
            }

            handle = _nativeHandle;
            return handle != 0;
        }
    }

    private void OnMessageCopied(int what, int responseCode, string? rawBody)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(rawBody))
        {
            return;
        }

        if (what == AndroidBillingJni.MsgTransactionUpdate)
        {
            if (BillingWireCodec.TryDecodeTransactionUpdate(rawBody, out BillingTransactionUpdate update))
            {
                _ = _mainThread.Post(() =>
                {
                    if (Volatile.Read(ref _disposed) == 0)
                    {
                        TransactionUpdated?.Invoke(update);
                    }
                });
            }

            return;
        }

        int nl = rawBody.IndexOf('\n');
        if (nl <= 0 || !long.TryParse(rawBody.AsSpan(0, nl), out long requestId))
        {
            return;
        }

        string json = rawBody[(nl + 1)..];
        if (!_pending.TryRemove(requestId, out PendingRequest? pending))
        {
            return;
        }

        pending.Complete(what, responseCode, json);
    }

    // ---- JNI calls (all signatures pinned in AndroidBillingJni) ----

    private static global::Java.Interop.JniObjectReference TryFindFacadeClass()
    {
        try
        {
            return global::Java.Interop.JniEnvironment.Types.FindClass(AndroidBillingJni.FacadeClass);
        }
        catch (Java.Lang.Throwable)
        {
            return default;
        }
    }

    private static bool CallIsAvailable()
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.IsAvailable.Name, AndroidBillingJni.IsAvailable.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(cls.Handle, method);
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

    private static long CallCreate(Activity activity, Handler.ICallback callback)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return 0;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.Create.Name, AndroidBillingJni.Create.Signature);
            return method == 0
                ? 0
                : JNIEnv.CallStaticLongMethod(cls.Handle, method, new JValue(activity), new JValue(callback));
        }
        catch (Java.Lang.Throwable)
        {
            return 0;
        }
        finally
        {
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static void CallDestroy(long handle)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.Destroy.Name, AndroidBillingJni.Destroy.Signature);
            if (method != 0)
            {
                JNIEnv.CallStaticVoidMethod(cls.Handle, method, new JValue(handle));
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

    private static bool CallQueryProducts(long handle, long requestId, string inAppCsv, string subsCsv)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        nint jInApp = JNIEnv.NewString(inAppCsv);
        nint jSubs = JNIEnv.NewString(subsCsv);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.QueryProducts.Name, AndroidBillingJni.QueryProducts.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(handle),
                new JValue(requestId),
                new JValue(jInApp),
                new JValue(jSubs));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            if (jSubs != 0) JNIEnv.DeleteLocalRef(jSubs);
            if (jInApp != 0) JNIEnv.DeleteLocalRef(jInApp);
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static bool CallLaunchPurchase(
        long handle,
        long requestId,
        Activity activity,
        string productId,
        bool isSubscription,
        string? offerToken,
        string? obfuscatedAccountId,
        string? obfuscatedProfileId)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        nint jProductId = JNIEnv.NewString(productId);
        nint jOfferToken = offerToken is null ? 0 : JNIEnv.NewString(offerToken);
        nint jAccountId = obfuscatedAccountId is null ? 0 : JNIEnv.NewString(obfuscatedAccountId);
        nint jProfileId = obfuscatedProfileId is null ? 0 : JNIEnv.NewString(obfuscatedProfileId);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.LaunchPurchase.Name, AndroidBillingJni.LaunchPurchase.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(handle),
                new JValue(requestId),
                new JValue(activity),
                new JValue(jProductId),
                new JValue(isSubscription),
                new JValue(jOfferToken),
                new JValue(jAccountId),
                new JValue(jProfileId));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            if (jProfileId != 0) JNIEnv.DeleteLocalRef(jProfileId);
            if (jAccountId != 0) JNIEnv.DeleteLocalRef(jAccountId);
            if (jOfferToken != 0) JNIEnv.DeleteLocalRef(jOfferToken);
            if (jProductId != 0) JNIEnv.DeleteLocalRef(jProductId);
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private static bool CallQueryPurchases(long handle, long requestId, bool includePending)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.QueryPurchases.Name, AndroidBillingJni.QueryPurchases.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(handle),
                new JValue(requestId),
                new JValue(includePending));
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

    private static bool CallFinishPurchase(long handle, long requestId, string purchaseToken, bool consume)
    {
        global::Java.Interop.JniObjectReference cls = TryFindFacadeClass();
        if (!cls.IsValid)
        {
            return false;
        }

        nint jToken = JNIEnv.NewString(purchaseToken);
        try
        {
            nint method = JNIEnv.GetStaticMethodID(cls.Handle, AndroidBillingJni.FinishPurchase.Name, AndroidBillingJni.FinishPurchase.Signature);
            return method != 0 && JNIEnv.CallStaticBooleanMethod(
                cls.Handle,
                method,
                new JValue(handle),
                new JValue(requestId),
                new JValue(jToken),
                new JValue(consume));
        }
        catch (Java.Lang.Throwable)
        {
            return false;
        }
        finally
        {
            if (jToken != 0) JNIEnv.DeleteLocalRef(jToken);
            global::Java.Interop.JniObjectReference.Dispose(ref cls);
        }
    }

    private sealed class BillingHandlerCallback(AndroidBillingService owner) : Java.Lang.Object, Handler.ICallback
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

    private sealed class PendingRequest
    {
        private readonly TaskCompletionSource<BillingProductsResult>? _products;
        private readonly TaskCompletionSource<BillingPurchaseResult>? _purchase;
        private readonly TaskCompletionSource<BillingTransactionsResult>? _transactions;
        private readonly TaskCompletionSource<BillingFinishResult>? _finish;
        private readonly CancellationTokenRegistration _registration;

        private PendingRequest(
            TaskCompletionSource<BillingProductsResult>? products,
            TaskCompletionSource<BillingPurchaseResult>? purchase,
            TaskCompletionSource<BillingTransactionsResult>? transactions,
            TaskCompletionSource<BillingFinishResult>? finish,
            CancellationTokenRegistration registration)
        {
            _products = products;
            _purchase = purchase;
            _transactions = transactions;
            _finish = finish;
            _registration = registration;
        }

        public static PendingRequest ForProducts(TaskCompletionSource<BillingProductsResult> tcs, CancellationTokenRegistration reg) =>
            new(tcs, null, null, null, reg);

        public static PendingRequest ForPurchase(TaskCompletionSource<BillingPurchaseResult> tcs, CancellationTokenRegistration reg) =>
            new(null, tcs, null, null, reg);

        public static PendingRequest ForTransactions(TaskCompletionSource<BillingTransactionsResult> tcs, CancellationTokenRegistration reg) =>
            new(null, null, tcs, null, reg);

        public static PendingRequest ForFinish(TaskCompletionSource<BillingFinishResult> tcs, CancellationTokenRegistration reg) =>
            new(null, null, null, tcs, reg);

        public void DisposeRegistration() => _registration.Dispose();

        public void Complete(int what, int responseCode, string json)
        {
            _registration.Dispose();
            BillingStatus fallback = BillingStatusMapper.FromPlayResponseCode(responseCode);

            if (what == AndroidBillingJni.MsgQueryProductsResult && _products is not null)
            {
                BillingProductsResult res = BillingWireCodec.TryDecodeProducts(json, out BillingProductsResult decoded)
                    ? decoded
                    : new BillingProductsResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, [], "Invalid Play Billing products payload.", responseCode);
                _ = _products.TrySetResult(res);
                return;
            }

            if (what == AndroidBillingJni.MsgPurchaseResult && _purchase is not null)
            {
                BillingPurchaseResult res = BillingWireCodec.TryDecodePurchase(json, out BillingPurchaseResult decoded)
                    ? decoded
                    : new BillingPurchaseResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, null, "Invalid Play Billing purchase payload.", responseCode);
                _ = _purchase.TrySetResult(res);
                return;
            }

            if (what == AndroidBillingJni.MsgQueryPurchasesResult && _transactions is not null)
            {
                BillingTransactionsResult res = BillingWireCodec.TryDecodeTransactions(json, out BillingTransactionsResult decoded)
                    ? decoded
                    : new BillingTransactionsResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, [], "Invalid Play Billing purchases payload.", responseCode);
                _ = _transactions.TrySetResult(res);
                return;
            }

            if (what == AndroidBillingJni.MsgFinishResult && _finish is not null)
            {
                BillingFinishResult res = BillingWireCodec.TryDecodeFinish(json, out BillingFinishResult decoded)
                    ? decoded
                    : new BillingFinishResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, "Invalid Play Billing finish payload.", responseCode);
                _ = _finish.TrySetResult(res);
            }
        }

        public void FailCancelled(string reason)
        {
            _registration.Dispose();
            _ = _products?.TrySetResult(new BillingProductsResult(BillingStatus.Cancelled, [], reason));
            _ = _purchase?.TrySetResult(new BillingPurchaseResult(BillingStatus.Cancelled, null, reason));
            _ = _transactions?.TrySetResult(new BillingTransactionsResult(BillingStatus.Cancelled, [], reason));
            _ = _finish?.TrySetResult(new BillingFinishResult(BillingStatus.Cancelled, reason));
        }
    }
}
