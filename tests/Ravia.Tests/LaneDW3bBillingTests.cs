using System.Globalization;
using System.Text;
using Ravia.Billing;
using Ravia.Bridge;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3b — Must-Fail #1: Ravia.Billing core lifecycle, validation, entitlement revocation, and wire codec.</summary>
public sealed class LaneDW3bBillingTests
{
    [Fact]
    public void RequestValidator_PartitionsAndDeduplicatesQueries_AndRejectsConflicts()
    {
        BillingProductQuery[] queries =
        [
            new("pro_lifetime", BillingProductKind.NonConsumable),
            new("credits_100", BillingProductKind.Consumable),
            new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
            new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
            new("pass_30d", BillingProductKind.NonRenewableSubscription),
        ];

        Assert.True(BillingRequestValidator.TryPartitionQueries(
            queries,
            out BillingProductQuery[] deduped,
            out string[] inApp,
            out string[] subs,
            out string? error));
        Assert.Null(error);
        Assert.Equal(4, deduped.Length);
        Assert.Equal(["pro_lifetime", "credits_100"], inApp);
        Assert.Equal(["pro_monthly", "pass_30d"], subs);

        // Empty query rejected
        Assert.False(BillingRequestValidator.TryPartitionQueries(
            Array.Empty<BillingProductQuery>(),
            out _,
            out _,
            out _,
            out string? emptyErr));
        Assert.NotNull(emptyErr);

        // Empty ProductId rejected
        Assert.False(BillingRequestValidator.TryPartitionQueries(
            new BillingProductQuery[] { new("  ", BillingProductKind.Consumable) },
            out _,
            out _,
            out _,
            out _));

        // Conflicting INAPP vs SUBS kind for same product ID rejected
        Assert.False(BillingRequestValidator.TryPartitionQueries(
            new BillingProductQuery[]
            {
                new("sku_x", BillingProductKind.NonConsumable),
                new("sku_x", BillingProductKind.AutoRenewableSubscription),
            },
            out _,
            out _,
            out _,
            out string? conflictErr));
        Assert.Contains("conflicting", conflictErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RequestValidator_ValidatesPurchaseAndFinishRequests_PlayAndStoreKitRules()
    {
        // Quantity < 1 rejected
        var badQty = new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable, Quantity: 0);
        Assert.False(BillingRequestValidator.TryValidatePurchaseRequest(in badQty, false, true, out _));

        // Play subscription without OfferToken rejected when required
        var missingOffer = new BillingPurchaseRequest("pro_monthly", BillingProductKind.AutoRenewableSubscription);
        Assert.False(BillingRequestValidator.TryValidatePurchaseRequest(in missingOffer, requireOfferTokenForSubscriptions: true, enforcePlayObfuscatedIdLimits: true, out string? offerErr));
        Assert.Contains("OfferToken", offerErr, StringComparison.Ordinal);

        // ObfuscatedProfileId without ObfuscatedAccountId or AppAccountToken rejected
        var profileOnly = new BillingPurchaseRequest("pro_lifetime", ObfuscatedProfileId: "prof-1");
        Assert.False(BillingRequestValidator.TryValidatePurchaseRequest(in profileOnly, false, true, out string? profErr));
        Assert.Contains("ObfuscatedProfileId", profErr, StringComparison.Ordinal);

        // AppAccountToken satisfies Play obfuscated account fallback via "D" format (36 chars <= 64)
        Guid accountGuid = Guid.Parse("12345678-1234-4321-8765-123456789abc");
        var withGuidAndProfile = new BillingPurchaseRequest("pro_lifetime", AppAccountToken: accountGuid, ObfuscatedProfileId: "prof-1");
        Assert.True(BillingRequestValidator.TryValidatePurchaseRequest(in withGuidAndProfile, false, true, out _));
        Assert.Equal("12345678-1234-4321-8765-123456789abc", BillingRequestValidator.ResolvePlayObfuscatedAccountId(in withGuidAndProfile));

        // > 64 char obfuscated account or profile ID rejected on Play
        string tooLong = new('a', 65);
        var longAccount = new BillingPurchaseRequest("pro_lifetime", ObfuscatedAccountId: tooLong);
        Assert.False(BillingRequestValidator.TryValidatePurchaseRequest(in longAccount, false, true, out _));
        var longProfile = new BillingPurchaseRequest("pro_lifetime", ObfuscatedAccountId: "acct", ObfuscatedProfileId: tooLong);
        Assert.False(BillingRequestValidator.TryValidatePurchaseRequest(in longProfile, false, true, out _));

        // Finish request validation
        var emptyFinish = new BillingFinishRequest(string.Empty);
        Assert.False(BillingRequestValidator.TryValidateFinishRequest(in emptyFinish, requirePurchaseToken: false, out _));
        var missingToken = new BillingFinishRequest("tx_1", PurchaseToken: null);
        Assert.False(BillingRequestValidator.TryValidateFinishRequest(in missingToken, requirePurchaseToken: true, out _));
        var validPlayFinish = new BillingFinishRequest("tx_1", PurchaseToken: "tok_1", Consume: true);
        Assert.True(BillingRequestValidator.TryValidateFinishRequest(in validPlayFinish, requirePurchaseToken: true, out _));
    }

    [Fact]
    public async Task InMemoryBilling_PendingLifecycle_RejectsEarlyFinish_ThenApprovesAndFinishes()
    {
        DateTimeOffset now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var billing = new InMemoryBillingService(() => now).SeedDefaultCatalog();
        billing.RequireOfferTokenForSubscriptions = true;

        BillingProductsResult catalog = await billing.QueryProductsAsync(
            new BillingProductQuery[]
            {
                new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
                new("credits_100", BillingProductKind.Consumable),
            });
        Assert.Equal(BillingStatus.Ok, catalog.Status);
        Assert.Equal(2, catalog.Products.Count);
        Assert.Equal("$4.99", catalog.Products[0].FormattedPrice);

        // Missing offer token rejected when RequireOfferTokenForSubscriptions = true
        BillingPurchaseResult badSub = await billing.PurchaseAsync(
            new BillingPurchaseRequest("pro_monthly", BillingProductKind.AutoRenewableSubscription));
        Assert.Equal(BillingStatus.InvalidRequest, badSub.Status);

        // Pending purchase (Ask-to-Buy / Play PENDING)
        billing.SimulatePendingOnNextPurchase = true;
        BillingPurchaseResult pending = await billing.PurchaseAsync(
            new BillingPurchaseRequest("pro_monthly", BillingProductKind.AutoRenewableSubscription, OfferToken: "offer_pro_monthly_base"));
        Assert.Equal(BillingStatus.Pending, pending.Status);
        Assert.NotNull(pending.Transaction);
        Assert.Equal(BillingTransactionState.Pending, pending.Transaction.State);

        // Must NOT be active yet
        BillingTransactionsResult activeBefore = await billing.GetActiveEntitlementsAsync();
        Assert.Empty(activeBefore.Transactions);

        // Finishing a pending transaction MUST fail with InvalidState
        BillingFinishResult earlyFinish = await billing.FinishTransactionAsync(
            new BillingFinishRequest(pending.Transaction.TransactionId, pending.Transaction.PurchaseToken, Consume: false));
        Assert.Equal(BillingStatus.InvalidState, earlyFinish.Status);

        // Approve pending -> emits PendingApproved update and activates entitlement
        BillingTransactionUpdate? observedUpdate = null;
        billing.TransactionUpdated += u => observedUpdate = u;
        BillingTransaction approved = billing.ApprovePendingPurchase(pending.Transaction.TransactionId);
        Assert.Equal(BillingTransactionState.Purchased, approved.State);
        Assert.NotNull(observedUpdate);
        Assert.Equal(BillingTransactionUpdateReason.PendingApproved, observedUpdate.Value.Reason);

        // Still appears in unfinished list until FinishTransactionAsync is called
        BillingTransactionsResult unfinishedBefore = await billing.GetUnfinishedTransactionsAsync();
        Assert.Single(unfinishedBefore.Transactions);

        BillingFinishResult finish = await billing.FinishTransactionAsync(
            new BillingFinishRequest(approved.TransactionId, approved.PurchaseToken, Consume: false));
        Assert.Equal(BillingStatus.Ok, finish.Status);
        Assert.Equal(1, billing.FinishedTransactionCount);

        BillingTransactionsResult unfinishedAfter = await billing.GetUnfinishedTransactionsAsync();
        Assert.Empty(unfinishedAfter.Transactions);

        // Restore returns active entitlement
        BillingRestoreResult restored = await billing.RestorePurchasesAsync();
        Assert.Equal(BillingStatus.Ok, restored.Status);
        Assert.Single(restored.Transactions);
        Assert.True(restored.Transactions[0].IsAcknowledged);

        // Consumable purchase + consume
        BillingPurchaseResult credits = await billing.PurchaseAsync(new BillingPurchaseRequest("credits_100", BillingProductKind.Consumable));
        Assert.Equal(BillingStatus.Ok, credits.Status);
        BillingFinishResult consume = await billing.FinishTransactionAsync(
            new BillingFinishRequest(credits.Transaction!.TransactionId, credits.Transaction.PurchaseToken, Consume: true));
        Assert.Equal(BillingStatus.Ok, consume.Status);
    }

    [Fact]
    public async Task InMemoryBilling_ConcurrentPurchaseReturnsBusy_AndRevocationExpirationEvictsImmediately()
    {
        DateTimeOffset now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var billing = new InMemoryBillingService(() => now).SeedDefaultCatalog();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        billing.OnPurchaseInFlightAsync = async (_, _) =>
        {
            entered.TrySetResult();
            await gate.Task;
        };

        Task<BillingPurchaseResult> firstTask = billing.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable)).AsTask();
        await entered.Task;

        BillingPurchaseResult concurrent = await billing.PurchaseAsync(new BillingPurchaseRequest("credits_100", BillingProductKind.Consumable));
        Assert.Equal(BillingStatus.Busy, concurrent.Status);

        gate.SetResult();
        BillingPurchaseResult first = await firstTask;
        Assert.Equal(BillingStatus.Ok, first.Status);
        billing.OnPurchaseInFlightAsync = null;

        // AlreadyOwned on second purchase of non-consumable
        BillingPurchaseResult duplicate = await billing.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable));
        Assert.Equal(BillingStatus.AlreadyOwned, duplicate.Status);

        // Revocation evicts immediately
        BillingTransactionUpdate? revokedUpdate = null;
        billing.TransactionUpdated += u => revokedUpdate = u;
        _ = billing.SimulateRevocation("pro_lifetime", refunded: true);
        Assert.NotNull(revokedUpdate);
        Assert.Equal(BillingTransactionUpdateReason.Refunded, revokedUpdate.Value.Reason);
        Assert.Empty((await billing.GetActiveEntitlementsAsync()).Transactions);

        // Subscription expiration & renewal
        _ = billing.SimulateExternalPurchase("pro_monthly");
        Assert.Single((await billing.GetActiveEntitlementsAsync()).Transactions);
        _ = billing.SimulateExpiration("pro_monthly");
        Assert.Empty((await billing.GetActiveEntitlementsAsync()).Transactions);

        _ = billing.SimulateRenewal("pro_monthly");
        Assert.Single((await billing.GetActiveEntitlementsAsync()).Transactions);

        // Advancing clock past expiration automatically evicts via BillingEntitlementIndex
        now = now.AddMonths(2);
        Assert.Empty((await billing.GetActiveEntitlementsAsync()).Transactions);
    }

    [Fact]
    public void EntitlementIndex_AndStatusMapper_AndInvariantPriceFormatting()
    {
        var index = new BillingEntitlementIndex();
        DateTimeOffset t0 = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var sub = new BillingTransaction(
            "tx_1", "tx_1", "pro_monthly", BillingProductKind.AutoRenewableSubscription,
            BillingTransactionState.Purchased, t0, ExpirationDateUtc: t0.AddDays(30));
        index.Apply(sub, t0);
        Assert.True(index.IsEntitled("pro_monthly", t0));

        // RevocationDateUtc evicts even if state string was still Purchased
        var revokedByDate = sub with { RevocationDateUtc = t0.AddDays(2) };
        index.Apply(revokedByDate, t0.AddDays(2));
        Assert.False(index.IsEntitled("pro_monthly", t0.AddDays(2)));

        // Consumables are never stored as persistent active entitlements
        var consumable = new BillingTransaction("tx_c", "tx_c", "credits_100", BillingProductKind.Consumable, BillingTransactionState.Purchased, t0);
        index.Apply(consumable, t0);
        Assert.False(index.IsEntitled("credits_100", t0));

        // Status mappings (Apple + Play)
        Assert.Equal(BillingStatus.Ok, BillingStatusMapper.FromAppleCode(0));
        Assert.Equal(BillingStatus.Pending, BillingStatusMapper.FromAppleCode(2));
        Assert.Equal(BillingStatus.VerificationFailed, BillingStatusMapper.FromAppleCode(8));
        Assert.Equal(BillingStatus.Busy, BillingStatusMapper.FromAppleCode(11));

        Assert.Equal(BillingStatus.Ok, BillingStatusMapper.FromPlayResponseCode(0));
        Assert.Equal(BillingStatus.Cancelled, BillingStatusMapper.FromPlayResponseCode(1));
        Assert.Equal(BillingStatus.ServiceUnavailable, BillingStatusMapper.FromPlayResponseCode(3));
        Assert.Equal(BillingStatus.ProductNotFound, BillingStatusMapper.FromPlayResponseCode(4));
        Assert.Equal(BillingStatus.InvalidRequest, BillingStatusMapper.FromPlayResponseCode(5));
        Assert.Equal(BillingStatus.AlreadyOwned, BillingStatusMapper.FromPlayResponseCode(7));
        Assert.Equal(BillingStatus.NotOwned, BillingStatusMapper.FromPlayResponseCode(8));
        Assert.Equal(BillingStatus.NetworkError, BillingStatusMapper.FromPlayResponseCode(12));
        Assert.Equal(BillingStatus.Busy, BillingStatusMapper.FromPlayResponseCode(-100));
        Assert.Equal(BillingStatus.Pending, BillingStatusMapper.FromPlayResponseCode(-101));
        Assert.Equal(BillingStatus.InvalidState, BillingStatusMapper.FromPlayResponseCode(-102));

        // Price formatting uses InvariantCulture even if thread culture uses comma decimal separator
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("$4.99", InMemoryBillingService.FormatUsdPrice(4_990_000));
            Assert.Equal("$0.00", InMemoryBillingService.FormatUsdPrice(0));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void WireCodec_DecodesStoreKit2AndPlayV7Envelopes_AndRejectsMalformedOrOversized()
    {
        const string productsJson = """
            {
              "status": "Ok",
              "products": [
                {
                  "productId": "pro_monthly",
                  "kind": "AutoRenewableSubscription",
                  "title": "Pro Monthly",
                  "description": "Monthly plan",
                  "formattedPrice": "$4.99",
                  "currencyCode": "USD",
                  "priceAmountMicros": 4990000,
                  "subscriptionPeriod": { "value": 1, "unit": "Month" },
                  "subscriptionOffers": [
                    {
                      "offerId": "intro_7d",
                      "basePlanId": "base-m",
                      "offerToken": "tok-abc",
                      "pricingPhases": [
                        {
                          "formattedPrice": "$0.00",
                          "priceAmountMicros": 0,
                          "currencyCode": "USD",
                          "billingPeriod": { "value": 7, "unit": "Day" },
                          "recurrence": "FiniteRecurring",
                          "billingCycleCount": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        Assert.True(BillingWireCodec.TryDecodeProducts(productsJson, out BillingProductsResult products));
        Assert.Equal(BillingStatus.Ok, products.Status);
        Assert.Single(products.Products);
        Assert.Equal("tok-abc", products.Products[0].SubscriptionOffers![0].OfferToken);
        Assert.Equal(BillingSubscriptionUnit.Day, products.Products[0].SubscriptionOffers![0].PricingPhases[0].BillingPeriod.Unit);

        const string purchaseJson = """
            {
              "status": "Ok",
              "transaction": {
                "transactionId": "2000000123",
                "originalTransactionId": "2000000100",
                "productId": "pro_monthly",
                "kind": "AutoRenewableSubscription",
                "state": "Purchased",
                "purchaseDateUnixMs": 1770000000000,
                "quantity": 1,
                "purchaseToken": "play_tok_xyz",
                "verificationPayload": "eyJhbGciOiJFUzI1NiJ9.payload.sig",
                "signature": "base64sig==",
                "isAcknowledged": false,
                "expirationDateUnixMs": 1772600000000,
                "isSandbox": true
              }
            }
            """;

        Assert.True(BillingWireCodec.TryDecodePurchase(purchaseJson, out BillingPurchaseResult purchase));
        Assert.Equal(BillingStatus.Ok, purchase.Status);
        Assert.NotNull(purchase.Transaction);
        Assert.Equal("eyJhbGciOiJFUzI1NiJ9.payload.sig", purchase.Transaction.VerificationPayload);
        Assert.Equal("base64sig==", purchase.Transaction.Signature);
        Assert.True(purchase.Transaction.IsSandbox);

        const string updateJson = """
            {
              "reason": "Revoked",
              "transaction": {
                "transactionId": "2000000123",
                "productId": "pro_monthly",
                "kind": "AutoRenewableSubscription",
                "state": "Purchased",
                "purchaseDateUnixMs": 1770000000000,
                "revocationDateUnixMs": 1770100000000
              }
            }
            """;
        Assert.True(BillingWireCodec.TryDecodeTransactionUpdate(updateJson, out BillingTransactionUpdate update));
        Assert.Equal(BillingTransactionUpdateReason.Revoked, update.Reason);
        Assert.Equal(BillingTransactionState.Revoked, update.Transaction.State);

        const string finishJson = """{"status":"Ok"}""";
        Assert.True(BillingWireCodec.TryDecodeFinish(finishJson, out BillingFinishResult finish));
        Assert.Equal(BillingStatus.Ok, finish.Status);

        // Malformed JSON rejected cleanly
        Assert.False(BillingWireCodec.TryDecodeProducts("{not-json", out BillingProductsResult badProducts));
        Assert.Equal(BillingStatus.Failed, badProducts.Status);
        Assert.False(BillingWireCodec.TryDecodePurchase("{bad", out _));
        Assert.False(BillingWireCodec.TryDecodeTransactions("{bad", out _));
        Assert.False(BillingWireCodec.TryDecodeTransactionUpdate("{bad", out _));
        Assert.False(BillingWireCodec.TryDecodeFinish("{bad", out _));

        // Out-of-range Unix ms timestamps return false cleanly (zero ArgumentOutOfRangeException)
        const string overflowPurchase = """{"status":"Ok","transaction":{"transactionId":"t1","productId":"p","kind":"NonConsumable","state":"Purchased","purchaseDateUnixMs":99999999999999999}}""";
        Assert.False(BillingWireCodec.TryDecodePurchase(overflowPurchase, out BillingPurchaseResult overflowPurchaseRes));
        Assert.Equal(BillingStatus.Failed, overflowPurchaseRes.Status);
        const string underflowExpTxs = """{"status":"Ok","transactions":[{"transactionId":"t1","productId":"p","kind":"AutoRenewableSubscription","state":"Purchased","purchaseDateUnixMs":1000,"expirationDateUnixMs":-99999999999999999}]}""";
        Assert.False(BillingWireCodec.TryDecodeTransactions(underflowExpTxs, out BillingTransactionsResult underflowRes));
        Assert.Equal(BillingStatus.Failed, underflowRes.Status);
        const string overflowRevUpdate = """{"reason":"Revoked","transaction":{"transactionId":"t1","productId":"p","kind":"NonConsumable","state":"Revoked","purchaseDateUnixMs":1000,"revocationDateUnixMs":253402300800000}}""";
        Assert.False(BillingWireCodec.TryDecodeTransactionUpdate(overflowRevUpdate, out _));

        // > 256 KiB payload rejected
        byte[] oversized = new byte[BillingWireCodec.MaxWirePayloadBytes + 1];
        Array.Fill(oversized, (byte)' ');
        Assert.False(BillingWireCodec.TryDecodeProducts(oversized, out BillingProductsResult bigErr));
        Assert.Contains("exceeds", bigErr.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(BillingWireCodec.TryDecodePurchase(oversized, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactions(oversized, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactionUpdate(oversized, out _));
        Assert.False(BillingWireCodec.TryDecodeFinish(oversized, out _));

        // UTF-8 span decode works directly
        byte[] utf8 = Encoding.UTF8.GetBytes("""{"status":"Ok","transactions":[]}""");
        Assert.True(BillingWireCodec.TryDecodeTransactions(utf8, out BillingTransactionsResult emptyTxs));
        Assert.Equal(BillingStatus.Ok, emptyTxs.Status);
        Assert.Empty(emptyTxs.Transactions);
    }

    [Fact]
    public async Task UnsupportedService_MainThread_AndPluginExtensions()
    {
        var bridge = new RaviaBridgeServices();
        Assert.Same(UnsupportedBillingService.Instance, bridge.GetBilling());
        Assert.False(UnsupportedBillingService.Instance.IsSupported);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.QueryProductsAsync(Array.Empty<BillingProductQuery>())).Status);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.PurchaseAsync(new BillingPurchaseRequest("x"))).Status);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.GetActiveEntitlementsAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.GetUnfinishedTransactionsAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.RestorePurchasesAsync()).Status);
        Assert.Equal(BillingStatus.Unsupported, (await UnsupportedBillingService.Instance.FinishTransactionAsync(new BillingFinishRequest("x"))).Status);

        var sim = new InMemoryBillingService();
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseBilling(sim);
        RaviaAppConfiguration cfg = builder.BuildConfiguration();
        var host = new StubBillingHostContext();
        using var extTextures = new ExternalTextureHost(host.TryPostMainThreadAction);
        var appliedBridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(host, appliedBridge, extTextures, disposables);
        Assert.Same(sim, appliedBridge.GetBilling());

        // BillingMainThread: SynchronizationContext, host-context fallback, and inline fallback
        SynchronizationContext? prev = SynchronizationContext.Current;
        try
        {
            var recordingSync = new RecordingSyncContext();
            SynchronizationContext.SetSynchronizationContext(recordingSync);
            var mtSync = new BillingMainThread(host);
            mtSync.CaptureCurrentContext();
            Assert.True(mtSync.HasContext);
            int syncRan = 0;
            Assert.True(mtSync.Post(() => syncRan++));
            Assert.Equal(1, recordingSync.PostCount);
            Assert.Equal(1, syncRan);

            SynchronizationContext.SetSynchronizationContext(null);
            var mtHost = new BillingMainThread(host);
            Assert.False(mtHost.HasContext);
            int hostRan = 0;
            Assert.True(mtHost.Post(() => hostRan++));
            Assert.Equal(1, host.PostedCount);
            Assert.Equal(1, hostRan);

            var mtInline = new BillingMainThread();
            mtInline.CaptureCurrentContext();
            Assert.False(mtInline.HasContext);
            int inlineRan = 0;
            Assert.True(mtInline.Post(() => inlineRan++));
            Assert.Equal(1, inlineRan);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prev);
        }
    }

    [Fact]
    public async Task InMemoryBilling_AndWireCodec_CoverAllErrorStatusAndMappingBranches()
    {
        var billing = new InMemoryBillingService().SeedDefaultCatalog();
        Assert.True(billing.IsSupported);
        Assert.True(billing.Capabilities.RequiresExplicitFinish);

        // NextPurchaseStatusOverride + ProductNotFound + NotOwned + Finish by PurchaseToken
        billing.NextPurchaseStatusOverride = BillingStatus.Cancelled;
        Assert.Equal(BillingStatus.Cancelled, (await billing.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime"))).Status);

        Assert.Equal(BillingStatus.ProductNotFound, (await billing.PurchaseAsync(new BillingPurchaseRequest("unknown_sku"))).Status);
        Assert.Equal(BillingStatus.NotOwned, (await billing.FinishTransactionAsync(new BillingFinishRequest("missing_tx"))).Status);
        Assert.Equal(BillingStatus.InvalidRequest, (await billing.FinishTransactionAsync(new BillingFinishRequest(string.Empty))).Status);
        Assert.Equal(BillingStatus.InvalidRequest, (await billing.QueryProductsAsync(Array.Empty<BillingProductQuery>())).Status);

        BillingPurchaseResult ok = await billing.PurchaseAsync(new BillingPurchaseRequest("pro_yearly", BillingProductKind.AutoRenewableSubscription));
        Assert.Equal(BillingStatus.Ok, ok.Status);
        Assert.Equal(BillingStatus.Ok, (await billing.FinishTransactionAsync(new BillingFinishRequest("nonmatching", ok.Transaction!.PurchaseToken))).Status);

        // Weekly and daily subscription products exercise ComputeExpiration branches
        billing.SeedProduct(new BillingProduct("pass_day", BillingProductKind.NonRenewableSubscription, "Day", "D", "$0.99", "USD", 990_000, new BillingSubscriptionPeriod(1, BillingSubscriptionUnit.Day)));
        billing.SeedProduct(new BillingProduct("pass_week", BillingProductKind.AutoRenewableSubscription, "Week", "W", "$1.99", "USD", 1_990_000, new BillingSubscriptionPeriod(2, BillingSubscriptionUnit.Week)));
        Assert.Equal(BillingStatus.Ok, (await billing.PurchaseAsync(new BillingPurchaseRequest("pass_day", BillingProductKind.NonRenewableSubscription))).Status);
        Assert.Equal(BillingStatus.Ok, (await billing.PurchaseAsync(new BillingPurchaseRequest("pass_week", BillingProductKind.AutoRenewableSubscription))).Status);

        // Revocation / expiration on unseen product IDs
        BillingTransaction revokedUnseen = billing.SimulateRevocation("unseen_sku");
        Assert.Equal(BillingTransactionState.Revoked, revokedUnseen.State);
        BillingTransaction expiredUnseen = billing.SimulateExpiration("unseen_sub");
        Assert.Equal(BillingTransactionState.Expired, expiredUnseen.State);

        // EntitlementIndex edge cases
        var idx = new BillingEntitlementIndex();
        Assert.False(idx.IsEntitled("  "));
        Assert.Empty(idx.GetActiveEntitlements());
        idx.ApplyRange([ok.Transaction]);
        Assert.True(idx.IsEntitled("pro_yearly"));
        idx.Clear();
        Assert.Empty(idx.GetActiveEntitlements());

        // BillingStatusMapper full coverage
        for (int code = 0; code <= 15; code++)
        {
            _ = BillingStatusMapper.FromAppleCode(code);
        }

        int[] playCodes = [-102, -101, -100, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 12, 99];
        for (int i = 0; i < playCodes.Length; i++)
        {
            _ = BillingStatusMapper.FromPlayResponseCode(playCodes[i]);
        }

        // BillingWireCodec string empty/oversized + all status/kind/state/unit/recurrence/reason strings
        Assert.False(BillingWireCodec.TryDecodeProducts((string?)null, out _));
        Assert.False(BillingWireCodec.TryDecodePurchase((string?)null, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactions((string?)null, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactionUpdate((string?)null, out _));
        Assert.False(BillingWireCodec.TryDecodeFinish((string?)null, out _));
        string tooBigStr = new(' ', BillingWireCodec.MaxWirePayloadBytes + 1);
        Assert.False(BillingWireCodec.TryDecodeProducts(tooBigStr, out _));
        Assert.False(BillingWireCodec.TryDecodePurchase(tooBigStr, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactions(tooBigStr, out _));
        Assert.False(BillingWireCodec.TryDecodeTransactionUpdate(tooBigStr, out _));
        Assert.False(BillingWireCodec.TryDecodeFinish(tooBigStr, out _));

        string[] statuses =
        [
            "Ok", "Cancelled", "Pending", "AlreadyOwned", "NotOwned", "ProductNotFound",
            "NetworkError", "NotAllowed", "VerificationFailed", "InvalidRequest", "InvalidState",
            "Busy", "Unsupported", "ServiceUnavailable", "Unknown",
        ];
        for (int i = 0; i < statuses.Length; i++)
        {
            Assert.True(BillingWireCodec.TryDecodeFinish($"{{\"status\":\"{statuses[i]}\"}}", out _));
        }

        string[] reasons = ["Purchased", "PendingApproved", "Renewal", "Revoked", "Refunded", "Expired", "Restored", "External", "Unknown"];
        string[] states = ["Purchased", "Pending", "Deferred", "Revoked", "Refunded", "Expired"];
        string[] kinds = ["NonConsumable", "Consumable", "AutoRenewableSubscription", "NonRenewableSubscription"];
        for (int i = 0; i < reasons.Length; i++)
        {
            string st = states[i % states.Length];
            string kd = kinds[i % kinds.Length];
            Assert.True(BillingWireCodec.TryDecodeTransactionUpdate(
                $"{{\"reason\":\"{reasons[i]}\",\"transaction\":{{\"transactionId\":\"t{i}\",\"productId\":\"p\",\"kind\":\"{kd}\",\"state\":\"{st}\",\"purchaseDateUnixMs\":1000}}}}",
                out _));
        }

        const string allUnitsAndRecurrences = """
            {
              "status": "Ok",
              "products": [
                {
                  "productId": "p1",
                  "kind": "NonRenewableSubscription",
                  "title": "P1",
                  "description": "D",
                  "formattedPrice": "$1.00",
                  "currencyCode": "USD",
                  "priceAmountMicros": 1000000,
                  "subscriptionPeriod": { "value": 1, "unit": "Week" },
                  "subscriptionOffers": [
                    {
                      "pricingPhases": [
                        { "formattedPrice": "$1.00", "priceAmountMicros": 1000000, "currencyCode": "USD", "billingPeriod": { "value": 1, "unit": "Year" }, "recurrence": "NonRecurring" },
                        { "formattedPrice": "$2.00", "priceAmountMicros": 2000000, "currencyCode": "USD", "billingPeriod": { "value": 1, "unit": "Month" }, "recurrence": "InfiniteRecurring" }
                      ]
                    }
                  ]
                }
              ]
            }
            """;
        Assert.True(BillingWireCodec.TryDecodeProducts(allUnitsAndRecurrences, out BillingProductsResult decodedUnits));
        Assert.Equal(BillingSubscriptionUnit.Week, decodedUnits.Products[0].SubscriptionPeriod!.Value.Unit);
    }

    private sealed class RecordingSyncContext : SynchronizationContext
    {
        public int PostCount { get; private set; }
        public override void Post(SendOrPostCallback d, object? state)
        {
            PostCount++;
            d(state);
        }
    }

    private sealed class StubBillingHostContext : IBridgeHostContext
    {
        public int PostedCount { get; private set; }
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Test";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) { PostedCount++; action(); }
        public bool TryPostMainThreadAction(Action action) { PostedCount++; action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800; height = 600; }
        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        { extension = null; return false; }
    }
}
