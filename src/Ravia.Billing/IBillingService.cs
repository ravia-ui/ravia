namespace Ravia.Billing;

/// <summary>
/// Opt-in commercial store billing contract backed by Apple StoreKit 2 (<c>Ravia.Billing.Apple</c>),
/// Google Play Billing v7 (<c>Ravia.Billing.Android</c>), or <see cref="InMemoryBillingService"/> in tests.
/// </summary>
public interface IBillingService
{
    /// <summary>True when a store billing adapter is available and supported on this host.</summary>
    bool IsSupported { get; }

    /// <summary>Capabilities reported by the active billing adapter.</summary>
    BillingCapabilities Capabilities { get; }

    /// <summary>Queries catalog products and localized prices for the requested <paramref name="queries"/>.</summary>
    ValueTask<BillingProductsResult> QueryProductsAsync(
        ReadOnlyMemory<BillingProductQuery> queries,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Initiates a store purchase. Never auto-finishes or auto-acknowledges; callers must verify the returned
    /// transaction and explicitly call <see cref="FinishTransactionAsync"/> once <see cref="BillingTransaction.State"/>
    /// is <see cref="BillingTransactionState.Purchased"/>.
    /// </summary>
    ValueTask<BillingPurchaseResult> PurchaseAsync(
        BillingPurchaseRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Returns currently active (unrevoked, unexpired) entitlements for the active store account.</summary>
    ValueTask<BillingTransactionsResult> GetActiveEntitlementsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns transactions not yet finished/acknowledged (including cold-start StoreKit 2 <c>Transaction.unfinished</c>
    /// and unacknowledged Google Play purchases).
    /// </summary>
    ValueTask<BillingTransactionsResult> GetUnfinishedTransactionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Explicitly restores/syncs store purchases and returns the restored entitlements.</summary>
    /// <remarks>
    /// On Apple StoreKit 2, calls <c>AppStore.sync()</c> which may prompt for Apple ID credentials; invoke only from
    /// an explicit user action, never on app startup.
    /// </remarks>
    ValueTask<BillingRestoreResult> RestorePurchasesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Finishes, acknowledges, or consumes a verified <see cref="BillingTransactionState.Purchased"/> transaction.
    /// Rejects <see cref="BillingTransactionState.Pending"/> transactions with <see cref="BillingStatus.InvalidState"/>.
    /// </summary>
    ValueTask<BillingFinishResult> FinishTransactionAsync(
        BillingFinishRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Raised on the UI thread when an out-of-band purchase, approval, renewal, revocation, or expiration occurs.</summary>
    event Action<BillingTransactionUpdate>? TransactionUpdated;
}
