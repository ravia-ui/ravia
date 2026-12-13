namespace Ravia.Billing;

/// <summary>Catalog product classification required by StoreKit 2 and Google Play Billing v7.</summary>
public enum BillingProductKind : byte
{
    /// <summary>One-time permanent entitlement (e.g., lifetime Pro unlock).</summary>
    NonConsumable = 0,

    /// <summary>One-time consumable purchase that must be consumed via <see cref="BillingFinishRequest.Consume"/>.</summary>
    Consumable = 1,

    /// <summary>Auto-renewing subscription.</summary>
    AutoRenewableSubscription = 2,

    /// <summary>Non-renewing time-limited subscription.</summary>
    NonRenewableSubscription = 3,
}

/// <summary>Outcome status returned by <see cref="IBillingService"/> operations.</summary>
public enum BillingStatus : byte
{
    /// <summary>Operation completed successfully.</summary>
    Ok = 0,

    /// <summary>The user cancelled the purchase sheet or prompt.</summary>
    Cancelled = 1,

    /// <summary>
    /// Payment requires external approval (e.g., Apple Ask-to-Buy or Google Play pending payment).
    /// Do not unlock entitlements or call <see cref="IBillingService.FinishTransactionAsync"/> until approved.
    /// </summary>
    Pending = 2,

    /// <summary>The item is already owned by the active store account.</summary>
    AlreadyOwned = 3,

    /// <summary>The item is not owned or cannot be consumed/finished.</summary>
    NotOwned = 4,

    /// <summary>One or more requested product identifiers were not found in the store catalog.</summary>
    ProductNotFound = 5,

    /// <summary>Transient store network connectivity failure.</summary>
    NetworkError = 6,

    /// <summary>Payments are restricted or disallowed on this device/account.</summary>
    NotAllowed = 7,

    /// <summary>StoreKit 2 JWS or platform transaction verification failed.</summary>
    VerificationFailed = 8,

    /// <summary>Caller-supplied request arguments failed upfront validation.</summary>
    InvalidRequest = 9,

    /// <summary>Operation is not valid for the transaction's current state (e.g., finishing a pending transaction).</summary>
    InvalidState = 10,

    /// <summary>Another purchase flow is already in flight.</summary>
    Busy = 11,

    /// <summary>Billing is not supported on this platform or no adapter is registered.</summary>
    Unsupported = 12,

    /// <summary>Store service or Play Billing SDK is unavailable on this device.</summary>
    ServiceUnavailable = 13,

    /// <summary>Unexpected store or bridge failure.</summary>
    Failed = 14,
}

/// <summary>Lifecycle state of a store <see cref="BillingTransaction"/>.</summary>
public enum BillingTransactionState : byte
{
    /// <summary>Payment succeeded and the entitlement may be verified and finished.</summary>
    Purchased = 0,

    /// <summary>Payment is awaiting external completion (Play PENDING / Ask-to-Buy).</summary>
    Pending = 1,

    /// <summary>Transaction was deferred by the store.</summary>
    Deferred = 2,

    /// <summary>Transaction was revoked (e.g., Apple Family Sharing or App Store revocation).</summary>
    Revoked = 3,

    /// <summary>Transaction was refunded by the store.</summary>
    Refunded = 4,

    /// <summary>Subscription transaction has expired.</summary>
    Expired = 5,
}

/// <summary>Time unit for a <see cref="BillingSubscriptionPeriod"/>.</summary>
public enum BillingSubscriptionUnit : byte
{
    /// <summary>Days.</summary>
    Day = 0,

    /// <summary>Weeks.</summary>
    Week = 1,

    /// <summary>Months.</summary>
    Month = 2,

    /// <summary>Years.</summary>
    Year = 3,
}

/// <summary>Billing recurrence mode for a <see cref="BillingPricingPhase"/>.</summary>
public enum BillingPricingRecurrence : byte
{
    /// <summary>Recurs for a fixed number of billing cycles.</summary>
    FiniteRecurring = 0,

    /// <summary>Recurs indefinitely until cancelled.</summary>
    InfiniteRecurring = 1,

    /// <summary>One-time non-recurring payment.</summary>
    NonRecurring = 2,
}

/// <summary>Reason an out-of-band <see cref="BillingTransactionUpdate"/> was emitted.</summary>
public enum BillingTransactionUpdateReason : byte
{
    /// <summary>New purchase completed.</summary>
    Purchased = 0,

    /// <summary>A previously pending purchase was approved and transitioned to <see cref="BillingTransactionState.Purchased"/>.</summary>
    PendingApproved = 1,

    /// <summary>An active subscription renewed.</summary>
    Renewal = 2,

    /// <summary>An entitlement was revoked.</summary>
    Revoked = 3,

    /// <summary>A purchase was refunded.</summary>
    Refunded = 4,

    /// <summary>A subscription expired.</summary>
    Expired = 5,

    /// <summary>A transaction was restored via store sync.</summary>
    Restored = 6,

    /// <summary>An external or promoted purchase arrived out-of-band.</summary>
    External = 7,
}

/// <summary>Subscription billing period duration.</summary>
/// <param name="Value">Positive unit count.</param>
/// <param name="Unit">Calendar unit.</param>
public readonly record struct BillingSubscriptionPeriod(int Value, BillingSubscriptionUnit Unit);

/// <summary>Single pricing phase within a <see cref="BillingSubscriptionOffer"/>.</summary>
/// <param name="FormattedPrice">Store-formatted localized price string.</param>
/// <param name="PriceAmountMicros">Price in currency micros (e.g. $4.99 = 4,990,000).</param>
/// <param name="CurrencyCode">ISO-4217 currency code (e.g. <c>USD</c>).</param>
/// <param name="BillingPeriod">Duration of each billing cycle in this phase.</param>
/// <param name="Recurrence">Recurrence mode for this phase.</param>
/// <param name="BillingCycleCount">Cycle count when <paramref name="Recurrence"/> is <see cref="BillingPricingRecurrence.FiniteRecurring"/>.</param>
public sealed record BillingPricingPhase(
    string FormattedPrice,
    long PriceAmountMicros,
    string CurrencyCode,
    BillingSubscriptionPeriod BillingPeriod,
    BillingPricingRecurrence Recurrence,
    int BillingCycleCount = 0);

/// <summary>Subscription offer / base plan descriptor surfaced by StoreKit 2 or Google Play Billing v7.</summary>
/// <param name="OfferId">Optional promotional/introductory offer identifier.</param>
/// <param name="BasePlanId">Optional Play Billing base plan identifier.</param>
/// <param name="OfferToken">Opaque Play Billing offer token required when purchasing Play subscriptions.</param>
/// <param name="PricingPhases">Ordered pricing phases for the offer.</param>
public sealed record BillingSubscriptionOffer(
    string? OfferId,
    string? BasePlanId,
    string? OfferToken,
    IReadOnlyList<BillingPricingPhase> PricingPhases);

/// <summary>Catalog query pairing a store product identifier with its explicit <see cref="BillingProductKind"/>.</summary>
/// <param name="ProductId">Store product identifier.</param>
/// <param name="Kind">Product kind (<c>INAPP</c> vs <c>SUBS</c> partitioning on Google Play).</param>
public readonly record struct BillingProductQuery(string ProductId, BillingProductKind Kind);

/// <summary>Store catalog product details returned by <see cref="IBillingService.QueryProductsAsync"/>.</summary>
/// <param name="ProductId">Store product identifier.</param>
/// <param name="Kind">Product kind.</param>
/// <param name="Title">Localized display title.</param>
/// <param name="Description">Localized description.</param>
/// <param name="FormattedPrice">Localized formatted price string.</param>
/// <param name="CurrencyCode">ISO-4217 currency code.</param>
/// <param name="PriceAmountMicros">Price in currency micros.</param>
/// <param name="SubscriptionPeriod">Optional subscription period.</param>
/// <param name="SubscriptionOffers">Optional subscription offers / Play base plans.</param>
public sealed record BillingProduct(
    string ProductId,
    BillingProductKind Kind,
    string Title,
    string Description,
    string FormattedPrice,
    string CurrencyCode,
    long PriceAmountMicros,
    BillingSubscriptionPeriod? SubscriptionPeriod = null,
    IReadOnlyList<BillingSubscriptionOffer>? SubscriptionOffers = null);

/// <summary>Parameters for initiating a store purchase via <see cref="IBillingService.PurchaseAsync"/>.</summary>
/// <param name="ProductId">Store product identifier.</param>
/// <param name="Kind">Explicit product kind.</param>
/// <param name="Quantity">Purchase quantity (must be &gt;= 1).</param>
/// <param name="OfferToken">Google Play subscription offer token (required for Play subscriptions).</param>
/// <param name="AppAccountToken">Apple StoreKit 2 RFC 4122 UUID account token; also used as a <c>D</c>-formatted fallback for Play if <paramref name="ObfuscatedAccountId"/> is null.</param>
/// <param name="ObfuscatedAccountId">Google Play obfuscated account ID (&lt;= 64 chars).</param>
/// <param name="ObfuscatedProfileId">Google Play obfuscated profile ID (&lt;= 64 chars; requires an account ID).</param>
public readonly record struct BillingPurchaseRequest(
    string ProductId,
    BillingProductKind Kind = BillingProductKind.NonConsumable,
    int Quantity = 1,
    string? OfferToken = null,
    Guid? AppAccountToken = null,
    string? ObfuscatedAccountId = null,
    string? ObfuscatedProfileId = null);

/// <summary>Parameters for explicitly finishing, acknowledging, or consuming a verified purchase.</summary>
/// <param name="TransactionId">Store transaction / order identifier.</param>
/// <param name="PurchaseToken">Google Play purchase token (optional on Apple StoreKit 2).</param>
/// <param name="Consume"><c>true</c> for consumables (Play <c>consumeAsync</c>); <c>false</c> for non-consumables/subscriptions (Play <c>acknowledgePurchase</c> / StoreKit 2 <c>finish</c>).</param>
public readonly record struct BillingFinishRequest(
    string TransactionId,
    string? PurchaseToken = null,
    bool Consume = false);

/// <summary>Platform-normalized transaction / entitlement record.</summary>
/// <param name="TransactionId">Store transaction identifier (StoreKit 2 <c>Transaction.id</c> or Play <c>orderId</c>/token fallback).</param>
/// <param name="OriginalTransactionId">Original transaction identifier for subscription chains.</param>
/// <param name="ProductId">Purchased product identifier.</param>
/// <param name="Kind">Product kind.</param>
/// <param name="State">Normalized transaction state.</param>
/// <param name="PurchaseDateUtc">Purchase timestamp in UTC.</param>
/// <param name="Quantity">Purchased quantity.</param>
/// <param name="PurchaseToken">Google Play purchase token (for backend verification and finish/consume).</param>
/// <param name="VerificationPayload">StoreKit 2 JWS representation or Play <c>originalJson</c> for server-side verification.</param>
/// <param name="Signature">Play Billing cryptographic signature (null on StoreKit 2 where JWS is self-signed).</param>
/// <param name="IsAcknowledged">Whether the store marks this transaction as acknowledged/finished.</param>
/// <param name="ExpirationDateUtc">Optional subscription expiration timestamp in UTC.</param>
/// <param name="RevocationDateUtc">Optional revocation/refund timestamp in UTC.</param>
/// <param name="IsSandbox">True when the transaction originated in a store sandbox/test environment.</param>
public sealed record BillingTransaction(
    string TransactionId,
    string? OriginalTransactionId,
    string ProductId,
    BillingProductKind Kind,
    BillingTransactionState State,
    DateTimeOffset PurchaseDateUtc,
    int Quantity = 1,
    string? PurchaseToken = null,
    string? VerificationPayload = null,
    string? Signature = null,
    bool IsAcknowledged = false,
    DateTimeOffset? ExpirationDateUtc = null,
    DateTimeOffset? RevocationDateUtc = null,
    bool IsSandbox = false);

/// <summary>Out-of-band transaction update raised by <see cref="IBillingService.TransactionUpdated"/>.</summary>
/// <param name="Transaction">Updated transaction record.</param>
/// <param name="Reason">Classification of the transaction update.</param>
public readonly record struct BillingTransactionUpdate(
    BillingTransaction Transaction,
    BillingTransactionUpdateReason Reason);

/// <summary>Platform capability descriptor reported by <see cref="IBillingService.Capabilities"/>.</summary>
/// <param name="SupportsPurchases">True when initiating purchases is supported.</param>
/// <param name="SupportsSubscriptions">True when subscriptions are supported.</param>
/// <param name="SupportsRestore">True when explicit purchase restoration/sync is supported.</param>
/// <param name="SupportsConsumables">True when consumable purchases are supported.</param>
/// <param name="SupportsPendingTransactions">True when deferred/pending purchases can occur.</param>
/// <param name="RequiresExplicitFinish">True when callers must invoke <see cref="IBillingService.FinishTransactionAsync"/> after verification.</param>
public readonly record struct BillingCapabilities(
    bool SupportsPurchases,
    bool SupportsSubscriptions,
    bool SupportsRestore,
    bool SupportsConsumables,
    bool SupportsPendingTransactions,
    bool RequiresExplicitFinish);

/// <summary>Result returned by <see cref="IBillingService.QueryProductsAsync"/>.</summary>
public readonly record struct BillingProductsResult(
    BillingStatus Status,
    IReadOnlyList<BillingProduct> Products,
    string? ErrorMessage = null,
    int? PlatformErrorCode = null);

/// <summary>Result returned by <see cref="IBillingService.PurchaseAsync"/>.</summary>
public readonly record struct BillingPurchaseResult(
    BillingStatus Status,
    BillingTransaction? Transaction = null,
    string? ErrorMessage = null,
    int? PlatformErrorCode = null);

/// <summary>Result returned by <see cref="IBillingService.GetActiveEntitlementsAsync"/> and <see cref="IBillingService.GetUnfinishedTransactionsAsync"/>.</summary>
public readonly record struct BillingTransactionsResult(
    BillingStatus Status,
    IReadOnlyList<BillingTransaction> Transactions,
    string? ErrorMessage = null,
    int? PlatformErrorCode = null);

/// <summary>Result returned by <see cref="IBillingService.RestorePurchasesAsync"/>.</summary>
public readonly record struct BillingRestoreResult(
    BillingStatus Status,
    IReadOnlyList<BillingTransaction> Transactions,
    string? ErrorMessage = null,
    int? PlatformErrorCode = null);

/// <summary>Result returned by <see cref="IBillingService.FinishTransactionAsync"/>.</summary>
public readonly record struct BillingFinishResult(
    BillingStatus Status,
    string? ErrorMessage = null,
    int? PlatformErrorCode = null);
