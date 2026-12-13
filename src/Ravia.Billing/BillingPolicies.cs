namespace Ravia.Billing;

/// <summary>
/// Pure upfront validation and query partitioning helpers shared by StoreKit 2, Google Play Billing v7,
/// and <see cref="InMemoryBillingService"/>.
/// </summary>
public static class BillingRequestValidator
{
    /// <summary>Maximum length permitted by Google Play Billing for obfuscated account and profile IDs.</summary>
    public const int MaxPlayObfuscatedIdLength = 64;

    /// <summary>
    /// Validates and deduplicates <paramref name="queries"/>, partitioning product IDs into <c>INAPP</c>
    /// (<see cref="BillingProductKind.NonConsumable"/> / <see cref="BillingProductKind.Consumable"/>) and <c>SUBS</c>
    /// (<see cref="BillingProductKind.AutoRenewableSubscription"/> / <see cref="BillingProductKind.NonRenewableSubscription"/>).
    /// </summary>
    public static bool TryPartitionQueries(
        ReadOnlyMemory<BillingProductQuery> queries,
        out BillingProductQuery[] deduplicated,
        out string[] inAppIds,
        out string[] subscriptionIds,
        out string? errorMessage)
    {
        ReadOnlySpan<BillingProductQuery> span = queries.Span;
        if (span.IsEmpty)
        {
            deduplicated = [];
            inAppIds = [];
            subscriptionIds = [];
            errorMessage = "At least one BillingProductQuery is required.";
            return false;
        }

        var seenKinds = new Dictionary<string, BillingProductKind>(span.Length, StringComparer.Ordinal);
        var dedupList = new List<BillingProductQuery>(span.Length);
        var inAppList = new List<string>(span.Length);
        var subsList = new List<string>(span.Length);

        for (int i = 0; i < span.Length; i++)
        {
            BillingProductQuery q = span[i];
            if (string.IsNullOrWhiteSpace(q.ProductId))
            {
                deduplicated = [];
                inAppIds = [];
                subscriptionIds = [];
                errorMessage = $"Product query at index {i} has an empty ProductId.";
                return false;
            }

            string id = q.ProductId.Trim();
            if (seenKinds.TryGetValue(id, out BillingProductKind existingKind))
            {
                if (IsSubscription(existingKind) != IsSubscription(q.Kind))
                {
                    deduplicated = [];
                    inAppIds = [];
                    subscriptionIds = [];
                    errorMessage = $"ProductId '{id}' was queried with conflicting in-app and subscription kinds.";
                    return false;
                }

                continue;
            }

            seenKinds[id] = q.Kind;
            dedupList.Add(new BillingProductQuery(id, q.Kind));
            if (IsSubscription(q.Kind))
            {
                subsList.Add(id);
            }
            else
            {
                inAppList.Add(id);
            }
        }

        deduplicated = dedupList.ToArray();
        inAppIds = inAppList.ToArray();
        subscriptionIds = subsList.ToArray();
        errorMessage = null;
        return true;
    }

    /// <summary>Returns <c>true</c> when <paramref name="kind"/> is a subscription kind.</summary>
    public static bool IsSubscription(BillingProductKind kind) =>
        kind is BillingProductKind.AutoRenewableSubscription or BillingProductKind.NonRenewableSubscription;

    /// <summary>
    /// Resolves the Play Billing obfuscated account identifier, falling back to a <c>D</c>-formatted
    /// <see cref="BillingPurchaseRequest.AppAccountToken"/> when <see cref="BillingPurchaseRequest.ObfuscatedAccountId"/> is null.
    /// </summary>
    public static string? ResolvePlayObfuscatedAccountId(in BillingPurchaseRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.ObfuscatedAccountId))
        {
            return request.ObfuscatedAccountId;
        }

        return request.AppAccountToken.HasValue ? request.AppAccountToken.Value.ToString("D") : null;
    }

    /// <summary>Validates <paramref name="request"/> before hitting any store SDK.</summary>
    public static bool TryValidatePurchaseRequest(
        in BillingPurchaseRequest request,
        bool requireOfferTokenForSubscriptions,
        bool enforcePlayObfuscatedIdLimits,
        out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(request.ProductId))
        {
            errorMessage = "ProductId is required.";
            return false;
        }

        if (request.Quantity < 1)
        {
            errorMessage = "Quantity must be at least 1.";
            return false;
        }

        if (requireOfferTokenForSubscriptions &&
            IsSubscription(request.Kind) &&
            string.IsNullOrWhiteSpace(request.OfferToken))
        {
            errorMessage = "OfferToken is required when purchasing a Google Play subscription.";
            return false;
        }

        string? resolvedAccountId = ResolvePlayObfuscatedAccountId(in request);
        if (!string.IsNullOrWhiteSpace(request.ObfuscatedProfileId) && string.IsNullOrWhiteSpace(resolvedAccountId))
        {
            errorMessage = "ObfuscatedProfileId requires ObfuscatedAccountId or AppAccountToken to be set.";
            return false;
        }

        if (enforcePlayObfuscatedIdLimits)
        {
            if (resolvedAccountId is { Length: > MaxPlayObfuscatedIdLength })
            {
                errorMessage = $"ObfuscatedAccountId exceeds Google Play's {MaxPlayObfuscatedIdLength}-character limit.";
                return false;
            }

            if (request.ObfuscatedProfileId is { Length: > MaxPlayObfuscatedIdLength })
            {
                errorMessage = $"ObfuscatedProfileId exceeds Google Play's {MaxPlayObfuscatedIdLength}-character limit.";
                return false;
            }
        }

        errorMessage = null;
        return true;
    }

    /// <summary>Validates <paramref name="request"/> before calling finish/acknowledge/consume.</summary>
    public static bool TryValidateFinishRequest(
        in BillingFinishRequest request,
        bool requirePurchaseToken,
        out string? errorMessage)
    {
        if (requirePurchaseToken)
        {
            if (string.IsNullOrWhiteSpace(request.PurchaseToken))
            {
                errorMessage = "PurchaseToken is required to finish or consume a Google Play purchase.";
                return false;
            }
        }
        else if (string.IsNullOrWhiteSpace(request.TransactionId))
        {
            errorMessage = "TransactionId is required to finish a transaction.";
            return false;
        }

        errorMessage = null;
        return true;
    }
}

/// <summary>
/// Deterministic, thread-safe active-entitlement reducer that tracks purchased non-consumables and
/// unexpired subscriptions while immediately evicting revoked, refunded, or expired transactions.
/// </summary>
public sealed class BillingEntitlementIndex
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, BillingTransaction> _activeByProduct = new(StringComparer.Ordinal);

    /// <summary>Applies a single transaction update against the index.</summary>
    public void Apply(BillingTransaction transaction, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;

        lock (_lock)
        {
            if (IsEvicting(transaction, now))
            {
                _ = _activeByProduct.Remove(transaction.ProductId);
                return;
            }

            if (transaction.State != BillingTransactionState.Purchased ||
                transaction.Kind == BillingProductKind.Consumable)
            {
                return;
            }

            _activeByProduct[transaction.ProductId] = transaction;
        }
    }

    /// <summary>Replaces or merges a snapshot of transactions into the index.</summary>
    public void ApplyRange(IEnumerable<BillingTransaction> transactions, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(transactions);
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        foreach (BillingTransaction tx in transactions)
        {
            Apply(tx, now);
        }
    }

    /// <summary>Returns <c>true</c> when <paramref name="productId"/> has an active, unrevoked, unexpired entitlement.</summary>
    public bool IsEntitled(string productId, DateTimeOffset? nowUtc = null)
    {
        if (string.IsNullOrWhiteSpace(productId))
        {
            return false;
        }

        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            if (!_activeByProduct.TryGetValue(productId, out BillingTransaction? tx))
            {
                return false;
            }

            if (IsEvicting(tx, now))
            {
                _ = _activeByProduct.Remove(productId);
                return false;
            }

            return true;
        }
    }

    /// <summary>Returns a snapshot of all currently active entitlements, evicting any newly expired subscriptions.</summary>
    public BillingTransaction[] GetActiveEntitlements(DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            if (_activeByProduct.Count == 0)
            {
                return [];
            }

            List<string>? expiredKeys = null;
            var active = new List<BillingTransaction>(_activeByProduct.Count);
            foreach (KeyValuePair<string, BillingTransaction> kvp in _activeByProduct)
            {
                if (IsEvicting(kvp.Value, now))
                {
                    expiredKeys ??= [];
                    expiredKeys.Add(kvp.Key);
                }
                else
                {
                    active.Add(kvp.Value);
                }
            }

            if (expiredKeys is not null)
            {
                for (int i = 0; i < expiredKeys.Count; i++)
                {
                    _ = _activeByProduct.Remove(expiredKeys[i]);
                }
            }

            return active.ToArray();
        }
    }

    /// <summary>Clears all tracked entitlements.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _activeByProduct.Clear();
        }
    }

    /// <summary>Returns <c>true</c> if <paramref name="transaction"/> is revoked, refunded, or expired at <paramref name="nowUtc"/>.</summary>
    public static bool IsEvicting(BillingTransaction transaction, DateTimeOffset nowUtc)
    {
        if (transaction.State is BillingTransactionState.Revoked or BillingTransactionState.Refunded or BillingTransactionState.Expired)
        {
            return true;
        }

        if (transaction.RevocationDateUtc is not null)
        {
            return true;
        }

        if (transaction.ExpirationDateUtc is DateTimeOffset exp && exp <= nowUtc)
        {
            return true;
        }

        return false;
    }
}

/// <summary>Maps Apple StoreKit 2 bridge status codes and Google Play Billing v7 response codes to <see cref="BillingStatus"/>.</summary>
public static class BillingStatusMapper
{
    /// <summary>Maps an Apple StoreKit 2 bridge integer code (identical to <see cref="BillingStatus"/> ordinals).</summary>
    public static BillingStatus FromAppleCode(int code) => code switch
    {
        0 => BillingStatus.Ok,
        1 => BillingStatus.Cancelled,
        2 => BillingStatus.Pending,
        3 => BillingStatus.AlreadyOwned,
        4 => BillingStatus.NotOwned,
        5 => BillingStatus.ProductNotFound,
        6 => BillingStatus.NetworkError,
        7 => BillingStatus.NotAllowed,
        8 => BillingStatus.VerificationFailed,
        9 => BillingStatus.InvalidRequest,
        10 => BillingStatus.InvalidState,
        11 => BillingStatus.Busy,
        12 => BillingStatus.Unsupported,
        13 => BillingStatus.ServiceUnavailable,
        _ => BillingStatus.Failed,
    };

    /// <summary>Maps a Google Play <c>BillingClient.BillingResponseCode</c> integer to <see cref="BillingStatus"/>.</summary>
    public static BillingStatus FromPlayResponseCode(int responseCode) => responseCode switch
    {
        0 => BillingStatus.Ok,                  // OK
        1 => BillingStatus.Cancelled,           // USER_CANCELED
        2 => BillingStatus.ServiceUnavailable,  // SERVICE_UNAVAILABLE
        3 => BillingStatus.ServiceUnavailable,  // BILLING_UNAVAILABLE
        4 => BillingStatus.ProductNotFound,     // ITEM_UNAVAILABLE
        5 => BillingStatus.InvalidRequest,      // DEVELOPER_ERROR
        6 => BillingStatus.Failed,              // ERROR
        7 => BillingStatus.AlreadyOwned,        // ITEM_ALREADY_OWNED
        8 => BillingStatus.NotOwned,            // ITEM_NOT_OWNED
        12 => BillingStatus.NetworkError,       // NETWORK_ERROR
        -1 => BillingStatus.ServiceUnavailable, // SERVICE_DISCONNECTED
        -2 => BillingStatus.Unsupported,        // FEATURE_NOT_SUPPORTED
        -3 => BillingStatus.NetworkError,       // SERVICE_TIMEOUT
        // Internal Ravia Play bridge sentinel codes (negative outside Play's -3..12 range):
        -100 => BillingStatus.Busy,
        -101 => BillingStatus.Pending,
        -102 => BillingStatus.InvalidState,
        _ => BillingStatus.Failed,
    };
}
