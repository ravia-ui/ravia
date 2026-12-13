using Ravia.Billing;
using Ravia.Bridge;
using Ravia.PushNotifications;

namespace Ravia.Learn.Snippets;

internal static class LaneDW3bSnippets
{
    #region BillingPurchaseAndFinish
    public static async ValueTask<bool> BuyProMonthlyAsync(IRaviaBridge bridge, Guid userAccountId, CancellationToken ct)
    {
        IBillingService billing = bridge.GetBilling();

        // Always pass explicit BillingProductKind (Play Billing v7 partitions INAPP vs SUBS).
        BillingProductsResult catalog = await billing.QueryProductsAsync(
            new BillingProductQuery[] { new("pro_monthly", BillingProductKind.AutoRenewableSubscription) },
            ct);
        if (catalog.Status != BillingStatus.Ok || catalog.Products.Count == 0)
        {
            return false;
        }

        BillingProduct pro = catalog.Products[0];
        string? offerToken = pro.SubscriptionOffers is { Count: > 0 } ? pro.SubscriptionOffers[0].OfferToken : null;

        BillingPurchaseResult purchase = await billing.PurchaseAsync(
            new BillingPurchaseRequest(
                ProductId: pro.ProductId,
                Kind: pro.Kind,
                Quantity: 1,
                OfferToken: offerToken,
                AppAccountToken: userAccountId),
            ct);

        if (purchase.Status == BillingStatus.Pending)
        {
            // Ask-to-Buy / Play PENDING: do NOT unlock or call FinishTransactionAsync yet.
            // Wait for TransactionUpdated when store approval completes.
            return false;
        }

        if (purchase.Status == BillingStatus.Ok &&
            purchase.Transaction is { State: BillingTransactionState.Purchased } tx)
        {
            // Verify tx.VerificationPayload (StoreKit 2 JWS) or tx.PurchaseToken (Play) with your backend first,
            // then explicitly finish/acknowledge so Google Play does not auto-refund after 3 days.
            BillingFinishResult finish = await billing.FinishTransactionAsync(
                new BillingFinishRequest(tx.TransactionId, tx.PurchaseToken, Consume: false),
                ct);
            return finish.Status == BillingStatus.Ok;
        }

        return false;
    }
    #endregion

    #region BillingColdStartAndRevocation
    public static async ValueTask SyncEntitlementsOnStartupAsync(
        IRaviaBridge bridge,
        BillingEntitlementIndex entitlements,
        CancellationToken ct)
    {
        IBillingService billing = bridge.GetBilling();

        // 1. Drain unfinished transactions (e.g., Ask-to-Buy approved while app was closed).
        BillingTransactionsResult unfinished = await billing.GetUnfinishedTransactionsAsync(ct);
        if (unfinished.Status == BillingStatus.Ok)
        {
            for (int i = 0; i < unfinished.Transactions.Count; i++)
            {
                BillingTransaction tx = unfinished.Transactions[i];
                if (tx.State == BillingTransactionState.Purchased)
                {
                    _ = await billing.FinishTransactionAsync(
                        new BillingFinishRequest(tx.TransactionId, tx.PurchaseToken, Consume: tx.Kind == BillingProductKind.Consumable),
                        ct);
                }
            }
        }

        // 2. Hydrate active entitlements and listen for renewals/revocations.
        BillingTransactionsResult active = await billing.GetActiveEntitlementsAsync(ct);
        if (active.Status == BillingStatus.Ok)
        {
            entitlements.ApplyRange(active.Transactions);
        }

        billing.TransactionUpdated += update => entitlements.Apply(update.Transaction);
    }
    #endregion

    #region PushRegistrationAndColdStartTap
    public static async ValueTask<string> EnablePushAndCheckLaunchTapAsync(IRaviaBridge bridge, CancellationToken ct)
    {
        IPushNotificationService push = bridge.GetPushNotifications();
        push.ForegroundPresentation = PushForegroundPresentation.Default;

        // Pull any cold-start notification tap captured before this component mounted.
        if (push.TakePendingLaunchNotification() is { } launchTap)
        {
            _ = launchTap.Message.Data.TryGetValue("route", out string? deepRoute);
            _ = deepRoute;
        }

        PushRegistrationResult reg = await push.RegisterAsync(PushAuthorizationOptions.Default, ct);
        if (reg.Status != PushStatus.Ok)
        {
            return $"registration failed: {reg.Status}";
        }

        if (push.Capabilities.SupportsTopics)
        {
            _ = await push.SubscribeToTopicAsync("releases", ct);
        }

        return PushTokenFormatter.FormatRedactedToken(reg.Token);
    }
    #endregion

    #region InMemoryBillingAndPushTesting
    public static RaviaAppBuilder ConfigureInMemoryStoreForTests(RaviaAppBuilder builder)
    {
        var billing = new InMemoryBillingService().SeedDefaultCatalog();
        var push = new InMemoryPushNotificationService();
        return builder
            .UseBilling(billing)
            .UsePushNotifications(push);
    }
    #endregion
}
