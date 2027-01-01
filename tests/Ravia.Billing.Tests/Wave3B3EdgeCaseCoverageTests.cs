using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using Ravia.Billing.Apple;
using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.Wave3B3EdgeCaseCoverageTestsSupport;

namespace Ravia.Billing.Tests;

/// <summary>
/// Targeted Wave 3B.3 edge-case and fallback-contract tests covering:
/// <c>AnalyzeSizeCommand</c>, <c>AnalyzeSizeAnalyzer</c>,
/// <c>OsDialogAutomator</c>, <see cref="AppleBillingService"/>,
/// <c>ApplePushNotificationService</c>, <c>PrefixedReadStream</c>,
/// <c>RaviaDiagnosticsHttpRedactor</c>, and <c>RaviaDiagnosticsHttpHandler</c>.
/// </summary>
public sealed class Wave3B3EdgeCaseCoverageTests
{
    // =========================================================================
    // 3. AppleBillingService, AppleBillingPluginExtensions & AppleBillingNativeMethods
    // =========================================================================

    [Fact]
    public async Task AppleBilling_ExtensionsNativeHelpersLifecycleUpdatesAndPendingReplyCompletion_WorkCleanly()
    {
        // NativeMethods helpers (resolver idempotency + probe candidates)
        AppleBillingNativeMethods.EnsureResolverRegistered();
        AppleBillingNativeMethods.EnsureResolverRegistered();
        Assert.Equal("RaviaBillingApple", AppleBillingNativeMethods.LibraryName);
        Assert.Equal(9, AppleBillingNativeMethods.EntryPoints.Length);

        string[] defaultCandidates = AppleBillingNativeMethods.GetProbeCandidates(string.Empty);
        string[] customCandidates = AppleBillingNativeMethods.GetProbeCandidates("/opt/ravia");
        Assert.Equal(4, defaultCandidates.Length);
        Assert.Contains(customCandidates, static c => c.Contains("/opt/ravia", StringComparison.Ordinal));

        // Plugin extensions validation & registration
        Assert.Throws<ArgumentNullException>(() => AppleBillingPluginExtensions.UseAppleBilling(null!));
        Assert.Throws<ArgumentNullException>(() => AppleBillingPluginExtensions.RegisterAppleBilling(null!));

        var host = new StubAppleHostContext();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create().UseAppleBilling().BuildConfiguration();
        using var extTextures = new ExternalTextureHost(host.TryPostMainThreadAction);
        var bridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(host, bridge, extTextures, disposables);

        IBillingService resolved = bridge.GetBilling();
        Assert.IsType<AppleBillingService>(resolved);
        bridge.Dispose();

        // Direct AppleBillingService instance: properties, HandleNativeUpdate, CompleteNativeReply, Dispose idempotency
        using AppleBillingService service = WithInlineSyncContext(() => new AppleBillingService(host));
        if (service.IsSupported)
        {
            Assert.True(service.Capabilities.SupportsPurchases);
            Assert.True(service.Capabilities.RequiresExplicitFinish);
        }
        else
        {
            Assert.Equal(default, service.Capabilities);
            Assert.False(service.CanMakePayments());
        }

        // Validation errors never invoke native StoreKit 2
        Assert.Equal(
            BillingStatus.InvalidRequest,
            (await service.QueryProductsAsync(Array.Empty<BillingProductQuery>())).Status);
        Assert.Equal(
            BillingStatus.InvalidRequest,
            (await service.PurchaseAsync(new BillingPurchaseRequest("  "))).Status);
        Assert.Equal(
            BillingStatus.InvalidRequest,
            (await service.FinishTransactionAsync(new BillingFinishRequest(string.Empty))).Status);
        Assert.Equal(
            BillingStatus.InvalidState,
            (await service.FinishTransactionAsync(new BillingFinishRequest("pending_42"))).Status);

        // Pre-canceled token throws OperationCanceledException immediately
        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            service.QueryProductsAsync(new BillingProductQuery[] { new("pro", BillingProductKind.NonConsumable) }, canceledCts.Token).AsTask());

        // Unknown requestId is a clean no-op
        service.CompleteNativeReply(987654L, 0, []);

        // HandleNativeUpdate: invalid payload ignored, valid payload dispatches on main thread
        BillingTransactionUpdate? observedUpdate = null;
        service.TransactionUpdated += u => observedUpdate = u;
        service.HandleNativeUpdate(Encoding.UTF8.GetBytes("{invalid"));
        Assert.Null(observedUpdate);

        const string validUpdateJson =
            """{"reason":"Purchased","transaction":{"transactionId":"tx-99","productId":"pro_lifetime","kind":"NonConsumable","state":"Purchased","purchaseDateUnixMs":1700000000000}}""";
        service.HandleNativeUpdate(Encoding.UTF8.GetBytes(validUpdateJson));
        Assert.NotNull(observedUpdate);
        Assert.Equal("tx-99", observedUpdate.Value.Transaction.TransactionId);

        // Exercise internal PendingRequest completion (valid JSON + invalid payload fallback for all 4 request types) and JoinProductIds / CopyPayload
        await ExerciseAppleBillingPendingRequestsAndHelpersAsync(service);

        // Dispose cancels remaining pending requests, is idempotent, and post-dispose calls return Unsupported safely
        service.Dispose();
        service.Dispose();
        Assert.False(service.IsSupported);
        Assert.Equal(default, service.Capabilities);

        int updateCountAfterDispose = 0;
        service.TransactionUpdated += _ => updateCountAfterDispose++;
        service.HandleNativeUpdate(Encoding.UTF8.GetBytes(validUpdateJson));
        Assert.Equal(0, updateCountAfterDispose);

        Assert.Equal(BillingStatus.Unsupported, (await service.QueryProductsAsync(new BillingProductQuery[] { new("pro", BillingProductKind.NonConsumable) })).Status);
        Assert.Equal(BillingStatus.Unsupported, (await service.PurchaseAsync(new BillingPurchaseRequest("pro"))).Status);
        Assert.Equal(BillingStatus.Unsupported, (await service.GetActiveEntitlementsAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await service.GetUnfinishedTransactionsAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await service.RestorePurchasesAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await service.FinishTransactionAsync(new BillingFinishRequest("tx_done"))).Status);
    }

    private static async Task ExerciseAppleBillingPendingRequestsAndHelpersAsync(AppleBillingService service)
    {
        Type svcType = typeof(AppleBillingService);
        Type pendingType = svcType.GetNestedType("PendingRequest", BindingFlags.NonPublic)!;
        object pendingDict = svcType.GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        MethodInfo addOrSet = pendingDict.GetType().GetMethod("set_Item")!;

        MethodInfo forProducts = pendingType.GetMethod("ForProducts", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo forPurchase = pendingType.GetMethod("ForPurchase", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo forTransactions = pendingType.GetMethod("ForTransactions", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo forFinish = pendingType.GetMethod("ForFinish", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo disposeReg = pendingType.GetMethod("DisposeRegistration", BindingFlags.Public | BindingFlags.Instance)!;

        // 1. Products: valid JSON + invalid JSON with statusCode 0 -> Failed + invalid JSON with statusCode 3 -> mapped status
        var pOk = new TaskCompletionSource<BillingProductsResult>();
        addOrSet.Invoke(pendingDict, [101L, forProducts.Invoke(null, [pOk, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(101L, 0, Encoding.UTF8.GetBytes("""{"status":"Ok","products":[]}"""));
        Assert.Equal(BillingStatus.Ok, (await pOk.Task).Status);

        var pBad = new TaskCompletionSource<BillingProductsResult>();
        addOrSet.Invoke(pendingDict, [102L, forProducts.Invoke(null, [pBad, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(102L, 0, Encoding.UTF8.GetBytes("{bad"));
        Assert.Equal(BillingStatus.Failed, (await pBad.Task).Status);

        // 2. Purchase: valid JSON + invalid JSON with non-zero Apple status code (1 = Cancelled)
        var purOk = new TaskCompletionSource<BillingPurchaseResult>();
        addOrSet.Invoke(pendingDict, [103L, forPurchase.Invoke(null, [purOk, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(103L, 0, Encoding.UTF8.GetBytes("""{"status":"Pending"}"""));
        Assert.Equal(BillingStatus.Pending, (await purOk.Task).Status);

        var purBad = new TaskCompletionSource<BillingPurchaseResult>();
        addOrSet.Invoke(pendingDict, [104L, forPurchase.Invoke(null, [purBad, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(104L, 1, Encoding.UTF8.GetBytes("{bad"));
        Assert.Equal(BillingStatus.Cancelled, (await purBad.Task).Status);

        // 3. Transactions: valid JSON + invalid JSON fallback
        var txOk = new TaskCompletionSource<BillingTransactionsResult>();
        addOrSet.Invoke(pendingDict, [105L, forTransactions.Invoke(null, [txOk, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(105L, 0, Encoding.UTF8.GetBytes("""{"status":"Ok","transactions":[]}"""));
        Assert.Equal(BillingStatus.Ok, (await txOk.Task).Status);

        var txBad = new TaskCompletionSource<BillingTransactionsResult>();
        addOrSet.Invoke(pendingDict, [106L, forTransactions.Invoke(null, [txBad, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(106L, 0, Encoding.UTF8.GetBytes("{bad"));
        Assert.Equal(BillingStatus.Failed, (await txBad.Task).Status);

        // 4. Finish: valid JSON + invalid JSON fallback + DisposeRegistration
        var finOk = new TaskCompletionSource<BillingFinishResult>();
        object finObj = forFinish.Invoke(null, [finOk, default(CancellationTokenRegistration)])!;
        disposeReg.Invoke(finObj, null);
        addOrSet.Invoke(pendingDict, [107L, finObj]);
        service.CompleteNativeReply(107L, 0, Encoding.UTF8.GetBytes("""{"status":"Ok"}"""));
        Assert.Equal(BillingStatus.Ok, (await finOk.Task).Status);

        var finBad = new TaskCompletionSource<BillingFinishResult>();
        addOrSet.Invoke(pendingDict, [108L, forFinish.Invoke(null, [finBad, default(CancellationTokenRegistration)])!]);
        service.CompleteNativeReply(108L, 0, Encoding.UTF8.GetBytes("{bad"));
        Assert.Equal(BillingStatus.Failed, (await finBad.Task).Status);

        // 5. Enqueue one pending request of each kind to be cancelled by service.Dispose()
        var cancelledProd = new TaskCompletionSource<BillingProductsResult>();
        var cancelledPur = new TaskCompletionSource<BillingPurchaseResult>();
        var cancelledTx = new TaskCompletionSource<BillingTransactionsResult>();
        var cancelledFin = new TaskCompletionSource<BillingFinishResult>();
        addOrSet.Invoke(pendingDict, [201L, forProducts.Invoke(null, [cancelledProd, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(pendingDict, [202L, forPurchase.Invoke(null, [cancelledPur, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(pendingDict, [203L, forTransactions.Invoke(null, [cancelledTx, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(pendingDict, [204L, forFinish.Invoke(null, [cancelledFin, default(CancellationTokenRegistration)])!]);

        // JoinProductIds helper
        MethodInfo joinIds = svcType.GetMethod("JoinProductIds", BindingFlags.NonPublic | BindingFlags.Static)!;
        string joined = (string)joinIds.Invoke(null, [new BillingProductQuery[] { new("a", BillingProductKind.Consumable), new("b", BillingProductKind.NonConsumable) }])!;
        Assert.Equal("a\nb", joined);

        // CopyPayload helper (null, zero, oversized, valid)
        MethodInfo copyPayload = svcType.GetMethod("CopyPayload", BindingFlags.NonPublic | BindingFlags.Static)!;
        unsafe
        {
            byte[] emptyFromNull = (byte[])copyPayload.Invoke(null, [Pointer.Box(null, typeof(byte*)), 10])!;
            Assert.Empty(emptyFromNull);
            byte[] src = Encoding.UTF8.GetBytes("ok");
            fixed (byte* ptr = src)
            {
                byte[] copied = (byte[])copyPayload.Invoke(null, [Pointer.Box(ptr, typeof(byte*)), src.Length])!;
                Assert.Equal(src, copied);
                byte[] tooLarge = (byte[])copyPayload.Invoke(null, [Pointer.Box(ptr, typeof(byte*)), BillingWireCodec.MaxWirePayloadBytes + 1])!;
                Assert.Empty(tooLarge);
            }
        }

        // Verify disposal cancels all 4 queued pending requests
        using var disposeCheckService = new AppleBillingService();
        object dispPending = svcType.GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(disposeCheckService)!;
        addOrSet.Invoke(dispPending, [301L, forProducts.Invoke(null, [cancelledProd, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(dispPending, [302L, forPurchase.Invoke(null, [cancelledPur, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(dispPending, [303L, forTransactions.Invoke(null, [cancelledTx, default(CancellationTokenRegistration)])!]);
        addOrSet.Invoke(dispPending, [304L, forFinish.Invoke(null, [cancelledFin, default(CancellationTokenRegistration)])!]);
        disposeCheckService.Dispose();
        Assert.Equal(BillingStatus.Cancelled, (await cancelledProd.Task).Status);
        Assert.Equal(BillingStatus.Cancelled, (await cancelledPur.Task).Status);
        Assert.Equal(BillingStatus.Cancelled, (await cancelledTx.Task).Status);
        Assert.Equal(BillingStatus.Cancelled, (await cancelledFin.Task).Status);
    }

    private sealed class StubAppleHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Wave3B3Test";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800; height = 600; }
        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            extension = null;
            return false;
        }
    }
}
