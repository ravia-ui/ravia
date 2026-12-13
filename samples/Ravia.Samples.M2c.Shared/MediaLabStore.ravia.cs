using Ravia.Billing;
using Ravia.PushNotifications;

namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Mobile Store &amp; Push Lab (Lane D Wave 3b) wired to <see cref="IBillingService"/> (StoreKit 2 / Play Billing v7)
/// and <see cref="IPushNotificationService"/> (APNs / FCM), falling back to <see cref="InMemoryBillingService"/> and
/// <see cref="InMemoryPushNotificationService"/> when running on unconfigured mobile builds.
/// </summary>
public partial class MediaLabStore
{
    private static readonly BillingProductQuery[] s_queries =
    [
        new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
        new("pro_lifetime", BillingProductKind.NonConsumable),
    ];

    private readonly InMemoryBillingService _fallbackBilling = new InMemoryBillingService().SeedDefaultCatalog();
    private readonly InMemoryPushNotificationService _fallbackPush = new();
    private IBillingService _billing = UnsupportedBillingService.Instance;
    private IPushNotificationService _push = UnsupportedPushNotificationService.Instance;
    private string _billingAdapter = "none";
    private string _pushAdapter = "none";
    private BillingStatus _billingStatus = BillingStatus.Ok;
    private PushStatus _pushStatus = PushStatus.Ok;
    private string _billingNote = "ready";
    private string _pushNote = "ready";
    private string _redactedToken = "(none)";
    private BillingProduct[] _products = [];
    private BillingTransaction[] _entitlements = [];
    private CachedEnumText<BillingStatus> _billingStatusText;
    private CachedEnumText<PushStatus> _pushStatusText;
    private CachedEnumText<PushPermissionStatus> _permText;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        IBillingService hostBilling = Bridge.GetBilling();
        _billing = hostBilling.IsSupported ? hostBilling : _fallbackBilling;
        _billingAdapter = hostBilling.IsSupported ? hostBilling.GetType().Name : "InMemory fallback";

        IPushNotificationService hostPush = Bridge.GetPushNotifications();
        _push = hostPush.IsSupported ? hostPush : _fallbackPush;
        _pushAdapter = hostPush.IsSupported ? hostPush.GetType().Name : "InMemory fallback";

        _redactedToken = PushTokenFormatter.FormatRedactedToken(_push.CurrentToken);
        _billing.TransactionUpdated += OnTransactionUpdated;
        _push.TokenRefreshed += OnTokenRefreshed;
        _push.NotificationTapped += OnNotificationTapped;

        if (_push.TakePendingLaunchNotification() is { } launchTap)
        {
            _pushNote = $"launch tap: {launchTap.Message.Title ?? launchTap.Message.MessageId ?? "(tap)"}";
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _billing.TransactionUpdated -= OnTransactionUpdated;
        _push.TokenRefreshed -= OnTokenRefreshed;
        _push.NotificationTapped -= OnNotificationTapped;
    }

    private async void QueryCatalogAsync()
    {
        BillingProductsResult res = await _billing.QueryProductsAsync(s_queries);
        _billingStatus = res.Status;
        _products = ToArray(res.Products);
        _billingNote = res.Status == BillingStatus.Ok ? $"loaded {_products.Length}" : res.ErrorMessage ?? "failed";
        StateHasChanged();
    }

    private async void BuyProAsync()
    {
        string? offerToken = _products.Length > 0 && _products[0].SubscriptionOffers is { Count: > 0 } offers
            ? offers[0].OfferToken
            : "offer_pro_monthly_base";
        BillingPurchaseResult res = await _billing.PurchaseAsync(
            new BillingPurchaseRequest("pro_monthly", BillingProductKind.AutoRenewableSubscription, OfferToken: offerToken));
        _billingStatus = res.Status;
        if (res.Status == BillingStatus.Ok && res.Transaction is { State: BillingTransactionState.Purchased } tx)
        {
            BillingFinishResult fin = await _billing.FinishTransactionAsync(
                new BillingFinishRequest(tx.TransactionId, tx.PurchaseToken, Consume: false));
            _billingStatus = fin.Status;
            _billingNote = fin.Status == BillingStatus.Ok ? $"unlocked {tx.TransactionId}" : fin.ErrorMessage ?? "finish failed";
        }
        else
        {
            _billingNote = res.ErrorMessage ?? $"status {res.Status}";
        }

        BillingTransactionsResult active = await _billing.GetActiveEntitlementsAsync();
        _entitlements = ToArray(active.Transactions);
        StateHasChanged();
    }

    private async void RestoreAsync()
    {
        BillingRestoreResult res = await _billing.RestorePurchasesAsync();
        _billingStatus = res.Status;
        _entitlements = ToArray(res.Transactions);
        _billingNote = res.Status == BillingStatus.Ok ? $"restored {_entitlements.Length}" : res.ErrorMessage ?? "failed";
        StateHasChanged();
    }

    private async void RegisterPushAsync()
    {
        PushRegistrationResult res = await _push.RegisterAsync();
        _pushStatus = res.Status;
        _redactedToken = PushTokenFormatter.FormatRedactedToken(res.Token ?? _push.CurrentToken);
        _pushNote = res.Status == PushStatus.Ok ? "registered" : res.ErrorMessage ?? $"status {res.Status}";
        StateHasChanged();
    }

    private void OnTransactionUpdated(BillingTransactionUpdate update)
    {
        _billingNote = $"{update.Reason}: {update.Transaction.ProductId}";
        StateHasChanged();
    }

    private void OnTokenRefreshed(PushTokenUpdate update)
    {
        _redactedToken = PushTokenFormatter.FormatRedactedToken(update.Token);
        StateHasChanged();
    }

    private void OnNotificationTapped(PushNotificationTap tap)
    {
        _pushNote = $"tapped {tap.Message.Title ?? tap.Message.MessageId ?? "(tap)"}";
        StateHasChanged();
    }

    private static T[] ToArray<T>(IReadOnlyList<T> list)
    {
        if (list is T[] arr)
        {
            return arr;
        }

        var copy = new T[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            copy[i] = list[i];
        }

        return copy;
    }
}
