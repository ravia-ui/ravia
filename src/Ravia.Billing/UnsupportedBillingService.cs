namespace Ravia.Billing;

/// <summary>Default no-op <see cref="IBillingService"/> returned when no platform billing adapter is registered.</summary>
public sealed class UnsupportedBillingService : IBillingService
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly UnsupportedBillingService Instance = new();

    private UnsupportedBillingService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public BillingCapabilities Capabilities => default;

    /// <inheritdoc />
    public ValueTask<BillingProductsResult> QueryProductsAsync(
        ReadOnlyMemory<BillingProductQuery> queries,
        CancellationToken cancellationToken = default) =>
        new(new BillingProductsResult(BillingStatus.Unsupported, [], "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<BillingPurchaseResult> PurchaseAsync(
        BillingPurchaseRequest request,
        CancellationToken cancellationToken = default) =>
        new(new BillingPurchaseResult(BillingStatus.Unsupported, null, "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetActiveEntitlementsAsync(CancellationToken cancellationToken = default) =>
        new(new BillingTransactionsResult(BillingStatus.Unsupported, [], "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetUnfinishedTransactionsAsync(CancellationToken cancellationToken = default) =>
        new(new BillingTransactionsResult(BillingStatus.Unsupported, [], "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<BillingRestoreResult> RestorePurchasesAsync(CancellationToken cancellationToken = default) =>
        new(new BillingRestoreResult(BillingStatus.Unsupported, [], "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<BillingFinishResult> FinishTransactionAsync(
        BillingFinishRequest request,
        CancellationToken cancellationToken = default) =>
        new(new BillingFinishResult(BillingStatus.Unsupported, "No Ravia.Billing platform adapter is registered."));

    /// <inheritdoc />
    public event Action<BillingTransactionUpdate>? TransactionUpdated
    {
        add { }
        remove { }
    }
}
