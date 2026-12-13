using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Billing.Apple;

/// <summary>
/// Apple StoreKit 2 <see cref="IBillingService"/> backed by the Swift <c>RaviaBillingApple.xcframework</c>
/// (macOS 13+ / iOS 16+). Uses a lock-safe monotonic <c>long</c> service registry (zero <c>GCHandle</c>s)
/// and anchors StoreKit 2 purchase confirmation sheets to the presenting <see cref="IAppleHostHooks"/> window/scene.
/// </summary>
public sealed class AppleBillingService : IBillingService, IDisposable
{
    private static long s_nextServiceId;
    private static readonly ConcurrentDictionary<long, AppleBillingService> s_instances = new();

    private readonly long _serviceId;
    private readonly IBridgeHostContext? _host;
    private readonly BillingMainThread _mainThread;
    private readonly Lock _handleLock = new();
    private readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    private readonly bool _available;
    private long _nextRequestId;
    private ulong _nativeHandle;
    private int _disposed;

    /// <summary>Creates an <see cref="AppleBillingService"/> with an optional <see cref="IBridgeHostContext"/>.</summary>
    public AppleBillingService(IBridgeHostContext? host = null)
    {
        AppleBillingNativeMethods.EnsureResolverRegistered();
        _host = host;
        _mainThread = new BillingMainThread(host);
        _available = AppleBillingNativeMethods.IsNativeLibraryAvailable();
        _serviceId = Interlocked.Increment(ref s_nextServiceId);
        if (_available)
        {
            s_instances[_serviceId] = this;
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _available && Volatile.Read(ref _disposed) == 0;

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

    /// <summary>Returns <c>true</c> when StoreKit 2 <c>AppStore.canMakePayments</c> reports payments are allowed.</summary>
    [ExcludeFromCodeCoverage]
    public bool CanMakePayments() => IsSupported && AppleBillingNativeMethods.CanMakePayments() != 0;

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public ValueTask<BillingProductsResult> QueryProductsAsync(
        ReadOnlyMemory<BillingProductQuery> queries,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryPartitionQueries(queries, out BillingProductQuery[] deduped, out _, out _, out string? error))
        {
            return new(new BillingProductsResult(BillingStatus.InvalidRequest, [], error));
        }

        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(new BillingProductsResult(BillingStatus.Unsupported, [], "RaviaBillingApple native framework is unavailable."));
        }

        string joined = JoinProductIds(deduped);
        byte[] utf8 = Encoding.UTF8.GetBytes(joined);
        return DispatchProductsAsync(handle, utf8, cancellationToken);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public ValueTask<BillingPurchaseResult> PurchaseAsync(
        BillingPurchaseRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryValidatePurchaseRequest(
                in request,
                requireOfferTokenForSubscriptions: false,
                enforcePlayObfuscatedIdLimits: false,
                out string? error))
        {
            return new(new BillingPurchaseResult(BillingStatus.InvalidRequest, null, error));
        }

        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(new BillingPurchaseResult(BillingStatus.Unsupported, null, "RaviaBillingApple native framework is unavailable."));
        }

        if (AppleBillingNativeMethods.CanMakePayments() == 0)
        {
            return new(new BillingPurchaseResult(BillingStatus.NotAllowed, null, "StoreKit payments are restricted on this device."));
        }

        nint windowHandle = 0;
        nint vcHandle = 0;
        if (_host is not null && _host.TryGetHostExtension<IAppleHostHooks>(out IAppleHostHooks? appleHooks))
        {
            windowHandle = appleHooks.PresentationWindowHandle;
            vcHandle = appleHooks.PresentationViewControllerHandle;
        }
        else if (_host is not null)
        {
            windowHandle = _host.WindowHandle;
        }

        byte[] productIdUtf8 = Encoding.UTF8.GetBytes(request.ProductId.Trim());
        byte[]? tokenUtf8 = request.AppAccountToken.HasValue
            ? Encoding.UTF8.GetBytes(request.AppAccountToken.Value.ToString("D"))
            : null;
        return DispatchPurchaseAsync(handle, productIdUtf8, request.Quantity, tokenUtf8, windowHandle, vcHandle, cancellationToken);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public ValueTask<BillingTransactionsResult> GetActiveEntitlementsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();
        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(new BillingTransactionsResult(BillingStatus.Unsupported, [], "RaviaBillingApple native framework is unavailable."));
        }

        return DispatchTransactionsAsync(handle, isUnfinished: false, cancellationToken);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public ValueTask<BillingTransactionsResult> GetUnfinishedTransactionsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();
        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(new BillingTransactionsResult(BillingStatus.Unsupported, [], "RaviaBillingApple native framework is unavailable."));
        }

        return DispatchTransactionsAsync(handle, isUnfinished: true, cancellationToken);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public async ValueTask<BillingRestoreResult> RestorePurchasesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();
        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new BillingRestoreResult(BillingStatus.Unsupported, [], "RaviaBillingApple native framework is unavailable.");
        }

        BillingTransactionsResult txResult = await DispatchRestoreAsync(handle, cancellationToken).ConfigureAwait(false);
        return new BillingRestoreResult(txResult.Status, txResult.Transactions, txResult.ErrorMessage, txResult.PlatformErrorCode);
    }

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public ValueTask<BillingFinishResult> FinishTransactionAsync(
        BillingFinishRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _mainThread.CaptureCurrentContext();

        if (!BillingRequestValidator.TryValidateFinishRequest(in request, requirePurchaseToken: false, out string? error))
        {
            return new(new BillingFinishResult(BillingStatus.InvalidRequest, error));
        }

        if (request.TransactionId.StartsWith("pending_", StringComparison.Ordinal))
        {
            return new(new BillingFinishResult(BillingStatus.InvalidState, "Cannot finish a pending StoreKit 2 transaction."));
        }

        if (!TryEnsureNativeHandle(out ulong handle))
        {
            return new(new BillingFinishResult(BillingStatus.Unsupported, "RaviaBillingApple native framework is unavailable."));
        }

        byte[] txIdUtf8 = Encoding.UTF8.GetBytes(request.TransactionId.Trim());
        return DispatchFinishAsync(handle, txIdUtf8, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _ = ((IDictionary<long, AppleBillingService>)s_instances).Remove(_serviceId);

        ulong handle;
        lock (_handleLock)
        {
            handle = _nativeHandle;
            _nativeHandle = 0;
        }

        if (handle != 0)
        {
            AppleBillingNativeMethods.Destroy(handle);
        }

        foreach (KeyValuePair<long, PendingRequest> kvp in _pending)
        {
            if (_pending.TryRemove(kvp.Key, out PendingRequest? req))
            {
                req.FailCancelled("AppleBillingService was disposed.");
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private unsafe bool TryEnsureNativeHandle(out ulong handle)
    {
        if (!IsSupported)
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
                delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> updatesFn = &OnNativeUpdate;
                _nativeHandle = AppleBillingNativeMethods.Create((nint)updatesFn, _serviceId);
            }

            handle = _nativeHandle;
            return handle != 0;
        }
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<BillingProductsResult> DispatchProductsAsync(
        ulong handle,
        byte[] idsUtf8,
        CancellationToken cancellationToken)
    {
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingProductsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingProductsResult>)state!).TrySetCanceled(), tcs)
            : default;
        var pending = PendingRequest.ForProducts(tcs, reg);
        _pending[requestId] = pending;

        int rc;
        delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> replyFn = &OnNativeReply;
        fixed (byte* idsPtr = idsUtf8)
        {
            rc = AppleBillingNativeMethods.QueryProducts(handle, requestId, idsPtr, idsUtf8.Length, (nint)replyFn, _serviceId);
        }

        if (rc != 0)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingProductsResult(BillingStatusMapper.FromAppleCode(rc), [], "StoreKit 2 query rejected."));
        }

        return new(tcs.Task);
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<BillingPurchaseResult> DispatchPurchaseAsync(
        ulong handle,
        byte[] productIdUtf8,
        int quantity,
        byte[]? tokenUtf8,
        nint windowHandle,
        nint vcHandle,
        CancellationToken cancellationToken)
    {
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingPurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingPurchaseResult>)state!).TrySetCanceled(), tcs)
            : default;
        var pending = PendingRequest.ForPurchase(tcs, reg);
        _pending[requestId] = pending;

        int rc;
        delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> replyFn = &OnNativeReply;
        fixed (byte* idPtr = productIdUtf8)
        fixed (byte* tokPtr = tokenUtf8)
        {
            rc = AppleBillingNativeMethods.Purchase(
                handle,
                requestId,
                idPtr,
                productIdUtf8.Length,
                quantity,
                tokPtr,
                tokenUtf8?.Length ?? 0,
                windowHandle,
                vcHandle,
                (nint)replyFn,
                _serviceId);
        }

        if (rc != 0)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingPurchaseResult(BillingStatusMapper.FromAppleCode(rc), null, "StoreKit 2 purchase rejected."));
        }

        return new(tcs.Task);
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<BillingTransactionsResult> DispatchTransactionsAsync(
        ulong handle,
        bool isUnfinished,
        CancellationToken cancellationToken)
    {
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingTransactionsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingTransactionsResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForTransactions(tcs, reg);

        delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> replyFn = &OnNativeReply;
        int rc = isUnfinished
            ? AppleBillingNativeMethods.UnfinishedTransactions(handle, requestId, (nint)replyFn, _serviceId)
            : AppleBillingNativeMethods.CurrentEntitlements(handle, requestId, (nint)replyFn, _serviceId);

        if (rc != 0)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingTransactionsResult(BillingStatusMapper.FromAppleCode(rc), [], "StoreKit 2 query rejected."));
        }

        return new(tcs.Task);
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<BillingTransactionsResult> DispatchRestoreAsync(
        ulong handle,
        CancellationToken cancellationToken)
    {
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingTransactionsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingTransactionsResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForTransactions(tcs, reg);

        delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> replyFn = &OnNativeReply;
        int rc = AppleBillingNativeMethods.Restore(handle, requestId, (nint)replyFn, _serviceId);
        if (rc != 0)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingTransactionsResult(BillingStatusMapper.FromAppleCode(rc), [], "StoreKit 2 restore rejected."));
        }

        return new(tcs.Task);
    }

    [ExcludeFromCodeCoverage]
    private unsafe ValueTask<BillingFinishResult> DispatchFinishAsync(
        ulong handle,
        byte[] txIdUtf8,
        CancellationToken cancellationToken)
    {
        long requestId = Interlocked.Increment(ref _nextRequestId);
        var tcs = new TaskCompletionSource<BillingFinishResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => ((TaskCompletionSource<BillingFinishResult>)state!).TrySetCanceled(), tcs)
            : default;
        _pending[requestId] = PendingRequest.ForFinish(tcs, reg);

        int rc;
        delegate* unmanaged[Cdecl]<long, int, byte*, int, long, void> replyFn = &OnNativeReply;
        fixed (byte* txPtr = txIdUtf8)
        {
            rc = AppleBillingNativeMethods.Finish(handle, requestId, txPtr, txIdUtf8.Length, (nint)replyFn, _serviceId);
        }

        if (rc != 0)
        {
            if (_pending.TryRemove(requestId, out PendingRequest? removed))
            {
                removed.DisposeRegistration();
            }

            return new(new BillingFinishResult(BillingStatusMapper.FromAppleCode(rc), "StoreKit 2 finish rejected."));
        }

        return new(tcs.Task);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [ExcludeFromCodeCoverage]
    private static unsafe void OnNativeReply(long requestId, int statusCode, byte* utf8Ptr, int utf8Len, long serviceId)
    {
        try
        {
            if (!s_instances.TryGetValue(serviceId, out AppleBillingService? service))
            {
                return;
            }

            byte[] payload = CopyPayload(utf8Ptr, utf8Len);
            service.CompleteNativeReply(requestId, statusCode, payload);
        }
        catch
        {
            // Never let a managed exception cross the C ABI boundary back into Swift.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [ExcludeFromCodeCoverage]
    private static unsafe void OnNativeUpdate(long requestId, int statusCode, byte* utf8Ptr, int utf8Len, long serviceId)
    {
        try
        {
            _ = requestId;
            _ = statusCode;
            if (!s_instances.TryGetValue(serviceId, out AppleBillingService? service))
            {
                return;
            }

            byte[] payload = CopyPayload(utf8Ptr, utf8Len);
            service.HandleNativeUpdate(payload);
        }
        catch
        {
            // Never let a managed exception cross the C ABI boundary back into Swift.
        }
    }

    private static unsafe byte[] CopyPayload(byte* ptr, int len)
    {
        if (ptr is null || len <= 0 || len > BillingWireCodec.MaxWirePayloadBytes)
        {
            return [];
        }

        var copy = new byte[len];
        new ReadOnlySpan<byte>(ptr, len).CopyTo(copy);
        return copy;
    }

    internal void CompleteNativeReply(long requestId, int statusCode, byte[] utf8Payload)
    {
        if (!_pending.TryRemove(requestId, out PendingRequest? pending))
        {
            return;
        }

        pending.Complete(utf8Payload, statusCode);
    }

    internal void HandleNativeUpdate(byte[] utf8Payload)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !BillingWireCodec.TryDecodeTransactionUpdate(utf8Payload, out BillingTransactionUpdate update))
        {
            return;
        }

        _ = _mainThread.Post(() =>
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                TransactionUpdated?.Invoke(update);
            }
        });
    }

    private static string JoinProductIds(BillingProductQuery[] queries)
    {
        var sb = new StringBuilder(queries.Length * 24);
        for (int i = 0; i < queries.Length; i++)
        {
            if (i > 0)
            {
                _ = sb.Append('\n');
            }

            _ = sb.Append(queries[i].ProductId);
        }

        return sb.ToString();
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

        public void Complete(byte[] payload, int statusCode)
        {
            _registration.Dispose();
            BillingStatus fallback = BillingStatusMapper.FromAppleCode(statusCode);

            if (_products is not null)
            {
                BillingProductsResult res = BillingWireCodec.TryDecodeProducts(payload, out BillingProductsResult decoded)
                    ? decoded
                    : new BillingProductsResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, [], "Invalid StoreKit 2 products payload.");
                _ = _products.TrySetResult(res);
                return;
            }

            if (_purchase is not null)
            {
                BillingPurchaseResult res = BillingWireCodec.TryDecodePurchase(payload, out BillingPurchaseResult decoded)
                    ? decoded
                    : new BillingPurchaseResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, null, "Invalid StoreKit 2 purchase payload.");
                _ = _purchase.TrySetResult(res);
                return;
            }

            if (_transactions is not null)
            {
                BillingTransactionsResult res = BillingWireCodec.TryDecodeTransactions(payload, out BillingTransactionsResult decoded)
                    ? decoded
                    : new BillingTransactionsResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, [], "Invalid StoreKit 2 transactions payload.");
                _ = _transactions.TrySetResult(res);
                return;
            }

            if (_finish is not null)
            {
                BillingFinishResult res = BillingWireCodec.TryDecodeFinish(payload, out BillingFinishResult decoded)
                    ? decoded
                    : new BillingFinishResult(fallback == BillingStatus.Ok ? BillingStatus.Failed : fallback, "Invalid StoreKit 2 finish payload.");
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
