using System.Globalization;

namespace Ravia.Billing;

/// <summary>
/// Deterministic in-memory <see cref="IBillingService"/> test double and desktop simulator.
/// Mirrors StoreKit 2 and Google Play Billing v7 semantics: explicit finish/acknowledge, pending purchase
/// approval, single in-flight purchase guard, live revocation/expiration eviction, and
/// <see cref="CultureInfo.InvariantCulture"/> price formatting.
/// </summary>
public sealed class InMemoryBillingService : IBillingService
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, BillingProduct> _catalog = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BillingTransaction> _transactionsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BillingTransaction> _unfinishedById = new(StringComparer.Ordinal);
    private readonly BillingEntitlementIndex _entitlements = new();
    private readonly Func<DateTimeOffset> _clock;
    private long _nextTxSequence = 1000;
    private int _purchaseInFlight;

    /// <summary>Creates an <see cref="InMemoryBillingService"/> with an optional deterministic UTC clock.</summary>
    public InMemoryBillingService(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public BillingCapabilities Capabilities { get; set; } = new(
        SupportsPurchases: true,
        SupportsSubscriptions: true,
        SupportsRestore: true,
        SupportsConsumables: true,
        SupportsPendingTransactions: true,
        RequiresExplicitFinish: true);

    /// <summary>When <c>true</c>, subscription purchases require a non-empty <see cref="BillingPurchaseRequest.OfferToken"/> (Play Billing v7 parity).</summary>
    public bool RequireOfferTokenForSubscriptions { get; set; }

    /// <summary>When <c>true</c>, validates Google Play's 64-character obfuscated ID limits.</summary>
    public bool EnforcePlayObfuscatedIdLimits { get; set; } = true;

    /// <summary>Optional forced status returned by the next <see cref="PurchaseAsync"/> call (auto-resets after use).</summary>
    public BillingStatus? NextPurchaseStatusOverride { get; set; }

    /// <summary>When <c>true</c>, the next <see cref="PurchaseAsync"/> creates a <see cref="BillingTransactionState.Pending"/> transaction (auto-resets after use).</summary>
    public bool SimulatePendingOnNextPurchase { get; set; }

    /// <summary>Optional hook invoked while a purchase is in flight (useful for testing <see cref="BillingStatus.Busy"/>).</summary>
    public Func<BillingPurchaseRequest, CancellationToken, ValueTask>? OnPurchaseInFlightAsync { get; set; }

    /// <summary>Total number of finished/acknowledged/consumed transactions recorded by this service.</summary>
    public int FinishedTransactionCount { get; private set; }

    /// <inheritdoc />
    public event Action<BillingTransactionUpdate>? TransactionUpdated;

    /// <summary>Formats a USD price in micros using <see cref="CultureInfo.InvariantCulture"/> (safe under <c>InvariantGlobalization</c>).</summary>
    public static string FormatUsdPrice(long priceAmountMicros)
    {
        decimal dollars = priceAmountMicros / 1_000_000m;
        return string.Concat("$", dollars.ToString("0.00", CultureInfo.InvariantCulture));
    }

    /// <summary>Seeds a realistic default catalog (monthly/yearly Pro subscriptions, lifetime unlock, and consumable credits).</summary>
    public InMemoryBillingService SeedDefaultCatalog()
    {
        var monthlyPeriod = new BillingSubscriptionPeriod(1, BillingSubscriptionUnit.Month);
        var yearlyPeriod = new BillingSubscriptionPeriod(1, BillingSubscriptionUnit.Year);

        SeedProduct(new BillingProduct(
            ProductId: "pro_monthly",
            Kind: BillingProductKind.AutoRenewableSubscription,
            Title: "Ravia Pro (Monthly)",
            Description: "Unlimited cloud sync and pro themes, billed monthly.",
            FormattedPrice: FormatUsdPrice(4_990_000),
            CurrencyCode: "USD",
            PriceAmountMicros: 4_990_000,
            SubscriptionPeriod: monthlyPeriod,
            SubscriptionOffers:
            [
                new BillingSubscriptionOffer(
                    OfferId: "intro_free_7d",
                    BasePlanId: "monthly-base",
                    OfferToken: "offer_pro_monthly_base",
                    PricingPhases:
                    [
                        new BillingPricingPhase(FormatUsdPrice(0), 0, "USD", new BillingSubscriptionPeriod(7, BillingSubscriptionUnit.Day), BillingPricingRecurrence.FiniteRecurring, 1),
                        new BillingPricingPhase(FormatUsdPrice(4_990_000), 4_990_000, "USD", monthlyPeriod, BillingPricingRecurrence.InfiniteRecurring),
                    ]),
            ]));

        SeedProduct(new BillingProduct(
            ProductId: "pro_yearly",
            Kind: BillingProductKind.AutoRenewableSubscription,
            Title: "Ravia Pro (Yearly)",
            Description: "Unlimited cloud sync and pro themes, billed annually.",
            FormattedPrice: FormatUsdPrice(39_990_000),
            CurrencyCode: "USD",
            PriceAmountMicros: 39_990_000,
            SubscriptionPeriod: yearlyPeriod,
            SubscriptionOffers:
            [
                new BillingSubscriptionOffer(
                    OfferId: null,
                    BasePlanId: "yearly-base",
                    OfferToken: "offer_pro_yearly_base",
                    PricingPhases:
                    [
                        new BillingPricingPhase(FormatUsdPrice(39_990_000), 39_990_000, "USD", yearlyPeriod, BillingPricingRecurrence.InfiniteRecurring),
                    ]),
            ]));

        SeedProduct(new BillingProduct(
            ProductId: "pro_lifetime",
            Kind: BillingProductKind.NonConsumable,
            Title: "Ravia Pro (Lifetime)",
            Description: "One-time permanent Pro unlock across devices.",
            FormattedPrice: FormatUsdPrice(79_990_000),
            CurrencyCode: "USD",
            PriceAmountMicros: 79_990_000));

        SeedProduct(new BillingProduct(
            ProductId: "credits_100",
            Kind: BillingProductKind.Consumable,
            Title: "100 Render Credits",
            Description: "Consumable pack of 100 cloud export credits.",
            FormattedPrice: FormatUsdPrice(2_990_000),
            CurrencyCode: "USD",
            PriceAmountMicros: 2_990_000));

        return this;
    }

    /// <summary>Adds or updates a catalog product.</summary>
    public void SeedProduct(BillingProduct product)
    {
        ArgumentNullException.ThrowIfNull(product);
        lock (_lock)
        {
            _catalog[product.ProductId] = product;
        }
    }

    /// <inheritdoc />
    public ValueTask<BillingProductsResult> QueryProductsAsync(
        ReadOnlyMemory<BillingProductQuery> queries,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!BillingRequestValidator.TryPartitionQueries(queries, out BillingProductQuery[] deduped, out _, out _, out string? error))
        {
            return new(new BillingProductsResult(BillingStatus.InvalidRequest, [], error));
        }

        var found = new List<BillingProduct>(deduped.Length);
        lock (_lock)
        {
            for (int i = 0; i < deduped.Length; i++)
            {
                BillingProductQuery q = deduped[i];
                if (_catalog.TryGetValue(q.ProductId, out BillingProduct? product) &&
                    BillingRequestValidator.IsSubscription(product.Kind) == BillingRequestValidator.IsSubscription(q.Kind))
                {
                    found.Add(product);
                }
            }
        }

        return new(new BillingProductsResult(BillingStatus.Ok, found.ToArray()));
    }

    /// <inheritdoc />
    public async ValueTask<BillingPurchaseResult> PurchaseAsync(
        BillingPurchaseRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!BillingRequestValidator.TryValidatePurchaseRequest(
                in request,
                RequireOfferTokenForSubscriptions,
                EnforcePlayObfuscatedIdLimits,
                out string? error))
        {
            return new BillingPurchaseResult(BillingStatus.InvalidRequest, null, error);
        }

        if (Interlocked.CompareExchange(ref _purchaseInFlight, 1, 0) != 0)
        {
            return new BillingPurchaseResult(BillingStatus.Busy, null, "Another purchase flow is already in flight.");
        }

        try
        {
            if (OnPurchaseInFlightAsync is not null)
            {
                await OnPurchaseInFlightAsync(request, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            BillingStatus? forced = NextPurchaseStatusOverride;
            NextPurchaseStatusOverride = null;
            if (forced is not null && forced != BillingStatus.Ok && forced != BillingStatus.Pending)
            {
                return new BillingPurchaseResult(forced.Value, null, $"Simulated status: {forced.Value}");
            }

            bool pending = SimulatePendingOnNextPurchase || forced == BillingStatus.Pending;
            SimulatePendingOnNextPurchase = false;

            BillingProduct? product;
            lock (_lock)
            {
                _ = _catalog.TryGetValue(request.ProductId.Trim(), out product);
            }

            if (product is null)
            {
                return new BillingPurchaseResult(BillingStatus.ProductNotFound, null, $"Unknown product '{request.ProductId}'.");
            }

            DateTimeOffset now = _clock();
            if (product.Kind != BillingProductKind.Consumable && _entitlements.IsEntitled(product.ProductId, now))
            {
                return new BillingPurchaseResult(BillingStatus.AlreadyOwned, null, $"Product '{product.ProductId}' is already owned.");
            }

            BillingTransaction tx = CreateTransaction(
                product,
                pending ? BillingTransactionState.Pending : BillingTransactionState.Purchased,
                now,
                request.Quantity);

            lock (_lock)
            {
                _transactionsById[tx.TransactionId] = tx;
                _unfinishedById[tx.TransactionId] = tx;
                if (!pending)
                {
                    _entitlements.Apply(tx, now);
                }
            }

            return new BillingPurchaseResult(
                pending ? BillingStatus.Pending : BillingStatus.Ok,
                tx);
        }
        finally
        {
            Volatile.Write(ref _purchaseInFlight, 0);
        }
    }

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetActiveEntitlementsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BillingTransaction[] active = _entitlements.GetActiveEntitlements(_clock());
        return new(new BillingTransactionsResult(BillingStatus.Ok, active));
    }

    /// <inheritdoc />
    public ValueTask<BillingTransactionsResult> GetUnfinishedTransactionsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BillingTransaction[] items;
        lock (_lock)
        {
            items = _unfinishedById.Count > 0 ? [.. _unfinishedById.Values] : [];
        }

        return new(new BillingTransactionsResult(BillingStatus.Ok, items));
    }

    /// <inheritdoc />
    public ValueTask<BillingRestoreResult> RestorePurchasesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        BillingTransaction[] active = _entitlements.GetActiveEntitlements(_clock());
        return new(new BillingRestoreResult(BillingStatus.Ok, active));
    }

    /// <inheritdoc />
    public ValueTask<BillingFinishResult> FinishTransactionAsync(
        BillingFinishRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!BillingRequestValidator.TryValidateFinishRequest(in request, requirePurchaseToken: false, out string? error))
        {
            return new(new BillingFinishResult(BillingStatus.InvalidRequest, error));
        }

        lock (_lock)
        {
            BillingTransaction? tx = FindTransactionLocked(request.TransactionId, request.PurchaseToken);
            if (tx is null)
            {
                return new(new BillingFinishResult(BillingStatus.NotOwned, $"Transaction '{request.TransactionId}' was not found."));
            }

            if (tx.State is BillingTransactionState.Pending or BillingTransactionState.Deferred)
            {
                return new(new BillingFinishResult(
                    BillingStatus.InvalidState,
                    "Cannot finish or acknowledge a pending transaction before store approval."));
            }

            BillingTransaction finished = tx with { IsAcknowledged = true };
            _transactionsById[finished.TransactionId] = finished;
            _ = _unfinishedById.Remove(finished.TransactionId);
            if (!request.Consume && finished.Kind != BillingProductKind.Consumable)
            {
                _entitlements.Apply(finished, _clock());
            }

            FinishedTransactionCount++;
        }

        return new(new BillingFinishResult(BillingStatus.Ok));
    }

    /// <summary>Approves a previously <see cref="BillingTransactionState.Pending"/> transaction and raises <see cref="TransactionUpdated"/>.</summary>
    public BillingTransaction ApprovePendingPurchase(string transactionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transactionId);
        BillingTransaction approved;
        DateTimeOffset now = _clock();
        lock (_lock)
        {
            if (!_transactionsById.TryGetValue(transactionId, out BillingTransaction? existing))
            {
                throw new InvalidOperationException($"Transaction '{transactionId}' not found.");
            }

            if (existing.State != BillingTransactionState.Pending)
            {
                throw new InvalidOperationException($"Transaction '{transactionId}' is not pending (state={existing.State}).");
            }

            DateTimeOffset? expiry = existing.ExpirationDateUtc is not null
                ? ComputeExpiration(existing.Kind, now)
                : null;
            approved = existing with
            {
                State = BillingTransactionState.Purchased,
                PurchaseDateUtc = now,
                ExpirationDateUtc = expiry,
            };
            _transactionsById[approved.TransactionId] = approved;
            _unfinishedById[approved.TransactionId] = approved;
            _entitlements.Apply(approved, now);
        }

        RaiseTransactionUpdated(new BillingTransactionUpdate(approved, BillingTransactionUpdateReason.PendingApproved));
        return approved;
    }

    /// <summary>Simulates an out-of-band external/promoted purchase and raises <see cref="TransactionUpdated"/>.</summary>
    public BillingTransaction SimulateExternalPurchase(string productId, int quantity = 1)
    {
        BillingProduct product;
        DateTimeOffset now = _clock();
        BillingTransaction tx;
        lock (_lock)
        {
            if (!_catalog.TryGetValue(productId, out BillingProduct? found))
            {
                throw new InvalidOperationException($"Unknown product '{productId}'.");
            }

            product = found;
            tx = CreateTransaction(product, BillingTransactionState.Purchased, now, quantity);
            _transactionsById[tx.TransactionId] = tx;
            _unfinishedById[tx.TransactionId] = tx;
            _entitlements.Apply(tx, now);
        }

        RaiseTransactionUpdated(new BillingTransactionUpdate(tx, BillingTransactionUpdateReason.External));
        return tx;
    }

    /// <summary>Simulates a subscription renewal and raises <see cref="TransactionUpdated"/>.</summary>
    public BillingTransaction SimulateRenewal(string productId)
    {
        DateTimeOffset now = _clock();
        BillingTransaction renewed;
        lock (_lock)
        {
            if (!_catalog.TryGetValue(productId, out BillingProduct? product))
            {
                throw new InvalidOperationException($"Unknown product '{productId}'.");
            }

            renewed = CreateTransaction(product, BillingTransactionState.Purchased, now, quantity: 1) with
            {
                IsAcknowledged = true,
            };
            _transactionsById[renewed.TransactionId] = renewed;
            _entitlements.Apply(renewed, now);
        }

        RaiseTransactionUpdated(new BillingTransactionUpdate(renewed, BillingTransactionUpdateReason.Renewal));
        return renewed;
    }

    /// <summary>Simulates a store revocation/refund for <paramref name="productId"/>, evicts the entitlement immediately, and raises <see cref="TransactionUpdated"/>.</summary>
    public BillingTransaction SimulateRevocation(string productId, bool refunded = false)
    {
        DateTimeOffset now = _clock();
        BillingTransaction revoked;
        lock (_lock)
        {
            BillingTransaction? existing = null;
            foreach (BillingTransaction candidate in _transactionsById.Values)
            {
                if (string.Equals(candidate.ProductId, productId, StringComparison.Ordinal))
                {
                    existing = candidate;
                }
            }

            BillingProductKind kind = existing?.Kind ??
                (_catalog.TryGetValue(productId, out BillingProduct? p) ? p.Kind : BillingProductKind.NonConsumable);
            string txId = existing?.TransactionId ?? $"tx_revoked_{Interlocked.Increment(ref _nextTxSequence)}";
            revoked = new BillingTransaction(
                TransactionId: txId,
                OriginalTransactionId: existing?.OriginalTransactionId ?? txId,
                ProductId: productId,
                Kind: kind,
                State: refunded ? BillingTransactionState.Refunded : BillingTransactionState.Revoked,
                PurchaseDateUtc: existing?.PurchaseDateUtc ?? now,
                Quantity: existing?.Quantity ?? 1,
                PurchaseToken: existing?.PurchaseToken ?? $"tok_{txId}",
                VerificationPayload: existing?.VerificationPayload ?? $"sim.jws.{txId}",
                IsAcknowledged: true,
                ExpirationDateUtc: existing?.ExpirationDateUtc,
                RevocationDateUtc: now,
                IsSandbox: true);

            _transactionsById[revoked.TransactionId] = revoked;
            _ = _unfinishedById.Remove(revoked.TransactionId);
            _entitlements.Apply(revoked, now);
        }

        RaiseTransactionUpdated(new BillingTransactionUpdate(
            revoked,
            refunded ? BillingTransactionUpdateReason.Refunded : BillingTransactionUpdateReason.Revoked));
        return revoked;
    }

    /// <summary>Simulates subscription expiration for <paramref name="productId"/>, evicting the entitlement immediately.</summary>
    public BillingTransaction SimulateExpiration(string productId)
    {
        DateTimeOffset now = _clock();
        BillingTransaction expired;
        lock (_lock)
        {
            BillingTransaction? existing = null;
            foreach (BillingTransaction candidate in _transactionsById.Values)
            {
                if (string.Equals(candidate.ProductId, productId, StringComparison.Ordinal))
                {
                    existing = candidate;
                }
            }

            string txId = existing?.TransactionId ?? $"tx_expired_{Interlocked.Increment(ref _nextTxSequence)}";
            expired = new BillingTransaction(
                TransactionId: txId,
                OriginalTransactionId: existing?.OriginalTransactionId ?? txId,
                ProductId: productId,
                Kind: existing?.Kind ?? BillingProductKind.AutoRenewableSubscription,
                State: BillingTransactionState.Expired,
                PurchaseDateUtc: existing?.PurchaseDateUtc ?? now.AddMonths(-1),
                Quantity: 1,
                PurchaseToken: existing?.PurchaseToken ?? $"tok_{txId}",
                VerificationPayload: existing?.VerificationPayload ?? $"sim.jws.{txId}",
                IsAcknowledged: true,
                ExpirationDateUtc: now.AddSeconds(-1),
                RevocationDateUtc: null,
                IsSandbox: true);

            _transactionsById[expired.TransactionId] = expired;
            _ = _unfinishedById.Remove(expired.TransactionId);
            _entitlements.Apply(expired, now);
        }

        RaiseTransactionUpdated(new BillingTransactionUpdate(expired, BillingTransactionUpdateReason.Expired));
        return expired;
    }

    private BillingTransaction CreateTransaction(
        BillingProduct product,
        BillingTransactionState state,
        DateTimeOffset now,
        int quantity)
    {
        long seq = Interlocked.Increment(ref _nextTxSequence);
        string txId = $"sim_tx_{seq.ToString(CultureInfo.InvariantCulture)}";
        DateTimeOffset? expiration = ComputeExpiration(product.Kind, now, product.SubscriptionPeriod);
        return new BillingTransaction(
            TransactionId: txId,
            OriginalTransactionId: txId,
            ProductId: product.ProductId,
            Kind: product.Kind,
            State: state,
            PurchaseDateUtc: now,
            Quantity: quantity,
            PurchaseToken: $"sim_tok_{seq.ToString(CultureInfo.InvariantCulture)}",
            VerificationPayload: $"eyJhbGciOiJFUzI1NiJ9.sim_{product.ProductId}_{seq.ToString(CultureInfo.InvariantCulture)}.sig",
            Signature: $"sim_sig_{seq.ToString(CultureInfo.InvariantCulture)}",
            IsAcknowledged: false,
            ExpirationDateUtc: expiration,
            RevocationDateUtc: null,
            IsSandbox: true);
    }

    private static DateTimeOffset? ComputeExpiration(
        BillingProductKind kind,
        DateTimeOffset now,
        BillingSubscriptionPeriod? period = null)
    {
        if (!BillingRequestValidator.IsSubscription(kind))
        {
            return null;
        }

        if (period is BillingSubscriptionPeriod p && p.Value > 0)
        {
            return p.Unit switch
            {
                BillingSubscriptionUnit.Day => now.AddDays(p.Value),
                BillingSubscriptionUnit.Week => now.AddDays(p.Value * 7),
                BillingSubscriptionUnit.Year => now.AddYears(p.Value),
                _ => now.AddMonths(p.Value),
            };
        }

        return now.AddMonths(1);
    }

    private BillingTransaction? FindTransactionLocked(string transactionId, string? purchaseToken)
    {
        if (!string.IsNullOrWhiteSpace(transactionId) &&
            _transactionsById.TryGetValue(transactionId, out BillingTransaction? byId))
        {
            return byId;
        }

        if (!string.IsNullOrWhiteSpace(purchaseToken))
        {
            foreach (BillingTransaction candidate in _transactionsById.Values)
            {
                if (string.Equals(candidate.PurchaseToken, purchaseToken, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private void RaiseTransactionUpdated(BillingTransactionUpdate update) => TransactionUpdated?.Invoke(update);
}
