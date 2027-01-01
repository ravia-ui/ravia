using Ravia.Billing;
using Ravia.PushNotifications;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3b — Must-Fail #3 through #8: Apple Swift ABI parity &amp; local coexistence, Android Kotlin JNI parity &amp;
/// lazy SDK isolation, Android .aar auto-build parity &amp; clean-checkout pack rules, package boundaries, 0 B steady-state
/// render GC, and unbundled macOS / unconfigured Android runtime guards.
/// </summary>
public sealed class LaneDW3bBoundaryAbiAndZeroGcTests
{
    // ---- MF #7: 0 B steady-state render GC across 120 frames on populated Billing & Push UI ----

    [Fact]
    public async Task ZeroGc_BillingAndPushLab_120Frames()
    {
        var billing = new InMemoryBillingService().SeedDefaultCatalog();
        BillingProductsResult catalog = await billing.QueryProductsAsync(
            new BillingProductQuery[]
            {
                new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
                new("pro_yearly", BillingProductKind.AutoRenewableSubscription),
                new("pro_lifetime", BillingProductKind.NonConsumable),
                new("credits_100", BillingProductKind.Consumable),
            });
        _ = await billing.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable));
        BillingTransactionsResult active = await billing.GetActiveEntitlementsAsync();

        var push = new InMemoryPushNotificationService();
        PushRegistrationResult reg = await push.RegisterAsync();
        _ = await push.SubscribeToTopicAsync("releases");

        var products = new BillingProduct[catalog.Products.Count];
        for (int i = 0; i < products.Length; i++) products[i] = catalog.Products[i];
        var entitlements = new BillingTransaction[active.Transactions.Count];
        for (int i = 0; i < entitlements.Length; i++) entitlements[i] = active.Transactions[i];
        string[] topics = push.GetSubscribedTopics();
        string redactedToken = PushTokenFormatter.FormatRedactedToken(reg.Token);

        using var arena = new FrameArena();
        var scene = new BillingAndPushRenderFixture(products, entitlements, topics, redactedToken, BillingStatus.Ok, push.PermissionStatus);

        // Warmup
        for (int i = 0; i < 8; i++)
        {
            FrameBuilder builder = arena.BeginFrame(960f, 720f, 2f);
            scene.Render(ref builder);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            FrameBuilder builder = arena.BeginFrame(960f, 720f, 2f);
            scene.Render(ref builder);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
    }

    private sealed class BillingAndPushRenderFixture(
        BillingProduct[] products,
        BillingTransaction[] entitlements,
        string[] topics,
        string redactedToken,
        BillingStatus billingStatus,
        PushPermissionStatus pushPerm)
    {
        private readonly string _billingStatusText = billingStatus.ToString();
        private readonly string _pushPermText = pushPerm.ToString();

        public void Render(ref FrameBuilder fb)
        {
            Style rootStyle = default;
            fb.OpenBox(in rootStyle);

            Style textStyle = default;
            fb.Text(in textStyle, $"Store: {_billingStatusText} · products {products.Length} · entitlements {entitlements.Length}");
            fb.Text(in textStyle, $"Push: {_pushPermText} · token {redactedToken} · topics {topics.Length}");

            for (int i = 0; i < products.Length; i++)
            {
                fb.Text(in textStyle, $"{products[i].Title} ({products[i].FormattedPrice})");
            }

            for (int i = 0; i < entitlements.Length; i++)
            {
                fb.Text(in textStyle, $"{entitlements[i].ProductId} · {entitlements[i].TransactionId}");
            }

            for (int i = 0; i < topics.Length; i++)
            {
                fb.Text(in textStyle, $"{topics[i]}");
            }

            fb.CloseBox();
        }
    }
}
