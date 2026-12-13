using Ravia.Billing;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// BillingLab (M8c2b): exercises <see cref="IBillingService"/> catalog queries, StoreKit 2 / Play Billing v7
/// pending approval &amp; explicit finish/acknowledge lifecycle, restore, and live revocation eviction at
/// <c>0 B</c> steady-state render GC.
/// </summary>
public partial class BillingLab
{
    private static readonly BillingProductQuery[] s_defaultQueries =
    [
        new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
        new("pro_yearly", BillingProductKind.AutoRenewableSubscription),
        new("pro_lifetime", BillingProductKind.NonConsumable),
        new("credits_100", BillingProductKind.Consumable),
    ];

    private readonly InMemoryBillingService _simulator = new InMemoryBillingService().SeedDefaultCatalog();
    private IBillingService _live = UnsupportedBillingService.Instance;
    private bool _useSimulator = true;
    private string _liveStatus = "not registered";
    private string _lastMessage = "ready";
    private BillingStatus _lastStatus = BillingStatus.Ok;
    private CachedEnumText<BillingStatus> _statusText;
    private BillingProduct[] _products = [];
    private BillingTransaction[] _entitlements = [];
    private string? _latestTransactionId;
    private string? _latestPurchaseToken;
    private string? _pendingTransactionId;
    private int _unfinishedCount;

    private IBillingService ActiveService => _useSimulator ? _simulator : _live;

    private string ActiveModeWord => _useSimulator ? "InMemory simulator" : "Live Apple StoreKit 2";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _live = Bridge.GetBilling();
        _liveStatus = _live.IsSupported ? $"{_live.GetType().Name} (ready)" : "unavailable (simulator active)";
        _useSimulator = true;
        _simulator.TransactionUpdated += OnTransactionUpdated;
        if (_live.IsSupported)
        {
            _live.TransactionUpdated += OnTransactionUpdated;
        }

        // Pre-seed catalog & a sample lifetime entitlement synchronously so steady-state frames render populated UI.
        SeedInitialSimulatorState();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _simulator.TransactionUpdated -= OnTransactionUpdated;
        if (_live.IsSupported)
        {
            _live.TransactionUpdated -= OnTransactionUpdated;
        }
    }

    private void SeedInitialSimulatorState()
    {
        BillingProductsResult catalog = _simulator.QueryProductsAsync(s_defaultQueries).GetAwaiter().GetResult();
        _products = ToProductArray(catalog.Products);
        BillingPurchaseResult seed = _simulator.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable)).GetAwaiter().GetResult();
        if (seed.Transaction is { } tx)
        {
            _ = _simulator.FinishTransactionAsync(new BillingFinishRequest(tx.TransactionId, tx.PurchaseToken, Consume: false)).GetAwaiter().GetResult();
            _latestTransactionId = tx.TransactionId;
            _latestPurchaseToken = tx.PurchaseToken;
        }

        RefreshSimulatorSnapshotSync();
        _lastMessage = "simulator seeded (4 products, 1 entitlement)";
    }

    private void ToggleMode()
    {
        _useSimulator = !_useSimulator;
        _lastMessage = _useSimulator ? "switched to InMemory simulator" : "switched to live adapter";
        RefreshCatalogAsync();
    }

    private async void RefreshCatalogAsync()
    {
        BillingProductsResult res = await ActiveService.QueryProductsAsync(s_defaultQueries);
        _lastStatus = res.Status;
        _products = ToProductArray(res.Products);
        _lastMessage = res.Status == BillingStatus.Ok
            ? $"loaded {_products.Length} products"
            : res.ErrorMessage ?? "query failed";
        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async void BuyProMonthlyAsync()
    {
        BillingPurchaseResult res = await ActiveService.PurchaseAsync(new BillingPurchaseRequest(
            "pro_monthly",
            BillingProductKind.AutoRenewableSubscription,
            OfferToken: "offer_pro_monthly_base"));
        _lastStatus = res.Status;
        if (res.Transaction is { } tx)
        {
            _latestTransactionId = tx.TransactionId;
            _latestPurchaseToken = tx.PurchaseToken;
            _lastMessage = $"purchased {tx.ProductId} ({tx.TransactionId})";
        }
        else
        {
            _lastMessage = res.ErrorMessage ?? $"purchase {res.Status}";
        }

        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async void BuyPendingAsync()
    {
        if (_useSimulator)
        {
            _simulator.SimulatePendingOnNextPurchase = true;
        }

        BillingPurchaseResult res = await ActiveService.PurchaseAsync(new BillingPurchaseRequest("credits_100", BillingProductKind.Consumable));
        _lastStatus = res.Status;
        if (res.Transaction is { } tx)
        {
            _pendingTransactionId = tx.TransactionId;
            _latestTransactionId = tx.TransactionId;
            _latestPurchaseToken = tx.PurchaseToken;
            _lastMessage = $"pending approval ({tx.TransactionId})";
        }
        else
        {
            _lastMessage = res.ErrorMessage ?? $"status {res.Status}";
        }

        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async void ApprovePendingAsync()
    {
        if (!_useSimulator || string.IsNullOrEmpty(_pendingTransactionId))
        {
            _lastMessage = "no pending simulator purchase to approve";
            StateHasChanged();
            return;
        }

        BillingTransaction approved = _simulator.ApprovePendingPurchase(_pendingTransactionId);
        _pendingTransactionId = null;
        _latestTransactionId = approved.TransactionId;
        _latestPurchaseToken = approved.PurchaseToken;
        _lastStatus = BillingStatus.Ok;
        _lastMessage = $"approved {approved.TransactionId}";
        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async void FinishLatestAsync()
    {
        if (string.IsNullOrEmpty(_latestTransactionId))
        {
            _lastMessage = "no transaction to finish";
            StateHasChanged();
            return;
        }

        BillingFinishResult res = await ActiveService.FinishTransactionAsync(
            new BillingFinishRequest(_latestTransactionId, _latestPurchaseToken, Consume: false));
        _lastStatus = res.Status;
        _lastMessage = res.Status == BillingStatus.Ok
            ? $"finished {_latestTransactionId}"
            : res.ErrorMessage ?? $"finish {res.Status}";
        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async void RestoreAsync()
    {
        BillingRestoreResult res = await ActiveService.RestorePurchasesAsync();
        _lastStatus = res.Status;
        _entitlements = ToTransactionArray(res.Transactions);
        _lastMessage = res.Status == BillingStatus.Ok
            ? $"restored {_entitlements.Length} entitlements"
            : res.ErrorMessage ?? "restore failed";
        StateHasChanged();
    }

    private void SimulateRevocation()
    {
        if (!_useSimulator)
        {
            _lastMessage = "revocation simulation requires simulator mode";
            StateHasChanged();
            return;
        }

        _ = _simulator.SimulateRevocation("pro_monthly");
        _ = _simulator.SimulateRevocation("pro_lifetime");
        RefreshSimulatorSnapshotSync();
        _lastStatus = BillingStatus.Ok;
        _lastMessage = "simulated store revocation (entitlements evicted)";
        StateHasChanged();
    }

    private async void OnTransactionUpdated(BillingTransactionUpdate update)
    {
        _lastMessage = $"update {update.Reason}: {update.Transaction.ProductId} ({update.Transaction.State})";
        await RefreshSnapshotAsync();
        StateHasChanged();
    }

    private async Task RefreshSnapshotAsync()
    {
        BillingTransactionsResult active = await ActiveService.GetActiveEntitlementsAsync();
        BillingTransactionsResult unfinished = await ActiveService.GetUnfinishedTransactionsAsync();
        _entitlements = ToTransactionArray(active.Transactions);
        _unfinishedCount = unfinished.Transactions.Count;
    }

    private void RefreshSimulatorSnapshotSync()
    {
        BillingTransactionsResult active = _simulator.GetActiveEntitlementsAsync().GetAwaiter().GetResult();
        BillingTransactionsResult unfinished = _simulator.GetUnfinishedTransactionsAsync().GetAwaiter().GetResult();
        _entitlements = ToTransactionArray(active.Transactions);
        _unfinishedCount = unfinished.Transactions.Count;
    }

    private static BillingProduct[] ToProductArray(IReadOnlyList<BillingProduct> list)
    {
        if (list is BillingProduct[] arr)
        {
            return arr;
        }

        var copy = new BillingProduct[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            copy[i] = list[i];
        }

        return copy;
    }

    private static BillingTransaction[] ToTransactionArray(IReadOnlyList<BillingTransaction> list)
    {
        if (list is BillingTransaction[] arr)
        {
            return arr;
        }

        var copy = new BillingTransaction[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            copy[i] = list[i];
        }

        return copy;
    }
}
