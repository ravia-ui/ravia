using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ravia.Billing;

/// <summary>
/// NativeAOT-safe, zero-reflection UTF-8 JSON codec for StoreKit 2 and Google Play Billing v7 wire payloads.
/// Uses concrete DTOs registered on <see cref="BillingWireJsonContext"/> (zero <c>object?</c> properties) and enforces
/// a strict <see cref="MaxWirePayloadBytes"/> (<c>256 KiB</c>) cap.
/// </summary>
public static class BillingWireCodec
{
    /// <summary>Maximum permitted wire payload size in UTF-8 bytes (<c>256 KiB</c>).</summary>
    public const int MaxWirePayloadBytes = 256 * 1024;

    private const long MinUnixTimeMilliseconds = -62135596800000L;
    private const long MaxUnixTimeMilliseconds = 253402300799999L;

    /// <summary>Decodes a product-catalog envelope from UTF-8 JSON bytes.</summary>
    public static bool TryDecodeProducts(
        ReadOnlySpan<byte> utf8Json,
        out BillingProductsResult result)
    {
        if (!ValidateSize(utf8Json, out string? sizeError))
        {
            result = new BillingProductsResult(BillingStatus.Failed, [], sizeError);
            return false;
        }

        try
        {
            BillingProductsWireEnvelope? dto = JsonSerializer.Deserialize(
                utf8Json,
                BillingWireJsonContext.Default.BillingProductsWireEnvelope);
            if (dto is null)
            {
                result = new BillingProductsResult(BillingStatus.Failed, [], "Empty billing products payload.");
                return false;
            }

            BillingProduct[] products = dto.Products is { Length: > 0 }
                ? MapProducts(dto.Products)
                : [];
            result = new BillingProductsResult(
                MapStatus(dto.Status),
                products,
                dto.ErrorMessage,
                dto.PlatformErrorCode);
            return true;
        }
        catch (JsonException ex)
        {
            result = new BillingProductsResult(BillingStatus.Failed, [], $"Malformed billing products JSON: {ex.Message}");
            return false;
        }
    }

    /// <summary>Decodes a product-catalog envelope from a JSON string.</summary>
    public static bool TryDecodeProducts(string? json, out BillingProductsResult result)
    {
        if (string.IsNullOrEmpty(json))
        {
            result = new BillingProductsResult(BillingStatus.Failed, [], "Empty billing products payload.");
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxWirePayloadBytes)
        {
            result = new BillingProductsResult(BillingStatus.Failed, [], $"Billing wire payload exceeds {MaxWirePayloadBytes} bytes.");
            return false;
        }

        return TryDecodeProducts(Encoding.UTF8.GetBytes(json), out result);
    }

    /// <summary>Decodes a purchase-result envelope from UTF-8 JSON bytes.</summary>
    public static bool TryDecodePurchase(
        ReadOnlySpan<byte> utf8Json,
        out BillingPurchaseResult result)
    {
        if (!ValidateSize(utf8Json, out string? sizeError))
        {
            result = new BillingPurchaseResult(BillingStatus.Failed, null, sizeError);
            return false;
        }

        try
        {
            BillingPurchaseWireEnvelope? dto = JsonSerializer.Deserialize(
                utf8Json,
                BillingWireJsonContext.Default.BillingPurchaseWireEnvelope);
            if (dto is null)
            {
                result = new BillingPurchaseResult(BillingStatus.Failed, null, "Empty billing purchase payload.");
                return false;
            }

            BillingTransaction? tx = null;
            if (dto.Transaction is not null)
            {
                if (!TryMapTransaction(dto.Transaction, out tx))
                {
                    result = new BillingPurchaseResult(BillingStatus.Failed, null, "Billing purchase transaction contained an out-of-range timestamp.");
                    return false;
                }
            }

            result = new BillingPurchaseResult(
                MapStatus(dto.Status),
                tx,
                dto.ErrorMessage,
                dto.PlatformErrorCode);
            return true;
        }
        catch (JsonException ex)
        {
            result = new BillingPurchaseResult(BillingStatus.Failed, null, $"Malformed billing purchase JSON: {ex.Message}");
            return false;
        }
    }

    /// <summary>Decodes a purchase-result envelope from a JSON string.</summary>
    public static bool TryDecodePurchase(string? json, out BillingPurchaseResult result)
    {
        if (string.IsNullOrEmpty(json))
        {
            result = new BillingPurchaseResult(BillingStatus.Failed, null, "Empty billing purchase payload.");
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxWirePayloadBytes)
        {
            result = new BillingPurchaseResult(BillingStatus.Failed, null, $"Billing wire payload exceeds {MaxWirePayloadBytes} bytes.");
            return false;
        }

        return TryDecodePurchase(Encoding.UTF8.GetBytes(json), out result);
    }

    /// <summary>Decodes a transactions-list envelope from UTF-8 JSON bytes.</summary>
    public static bool TryDecodeTransactions(
        ReadOnlySpan<byte> utf8Json,
        out BillingTransactionsResult result)
    {
        if (!ValidateSize(utf8Json, out string? sizeError))
        {
            result = new BillingTransactionsResult(BillingStatus.Failed, [], sizeError);
            return false;
        }

        try
        {
            BillingTransactionsWireEnvelope? dto = JsonSerializer.Deserialize(
                utf8Json,
                BillingWireJsonContext.Default.BillingTransactionsWireEnvelope);
            if (dto is null)
            {
                result = new BillingTransactionsResult(BillingStatus.Failed, [], "Empty billing transactions payload.");
                return false;
            }

            BillingTransaction[] txs = [];
            if (dto.Transactions is { Length: > 0 } && !TryMapTransactions(dto.Transactions, out txs))
            {
                result = new BillingTransactionsResult(BillingStatus.Failed, [], "Billing transactions payload contained an out-of-range timestamp.");
                return false;
            }

            result = new BillingTransactionsResult(
                MapStatus(dto.Status),
                txs,
                dto.ErrorMessage,
                dto.PlatformErrorCode);
            return true;
        }
        catch (JsonException ex)
        {
            result = new BillingTransactionsResult(BillingStatus.Failed, [], $"Malformed billing transactions JSON: {ex.Message}");
            return false;
        }
    }

    /// <summary>Decodes a transactions-list envelope from a JSON string.</summary>
    public static bool TryDecodeTransactions(string? json, out BillingTransactionsResult result)
    {
        if (string.IsNullOrEmpty(json))
        {
            result = new BillingTransactionsResult(BillingStatus.Failed, [], "Empty billing transactions payload.");
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxWirePayloadBytes)
        {
            result = new BillingTransactionsResult(BillingStatus.Failed, [], $"Billing wire payload exceeds {MaxWirePayloadBytes} bytes.");
            return false;
        }

        return TryDecodeTransactions(Encoding.UTF8.GetBytes(json), out result);
    }

    /// <summary>Decodes an out-of-band transaction update envelope from UTF-8 JSON bytes.</summary>
    public static bool TryDecodeTransactionUpdate(
        ReadOnlySpan<byte> utf8Json,
        out BillingTransactionUpdate update)
    {
        if (!ValidateSize(utf8Json, out _))
        {
            update = default;
            return false;
        }

        try
        {
            BillingTransactionUpdateWireEnvelope? dto = JsonSerializer.Deserialize(
                utf8Json,
                BillingWireJsonContext.Default.BillingTransactionUpdateWireEnvelope);
            if (dto?.Transaction is null || !TryMapTransaction(dto.Transaction, out BillingTransaction tx))
            {
                update = default;
                return false;
            }

            BillingTransactionUpdateReason reason = MapUpdateReason(dto.Reason, tx.State);
            update = new BillingTransactionUpdate(tx, reason);
            return true;
        }
        catch (JsonException)
        {
            update = default;
            return false;
        }
    }

    /// <summary>Decodes an out-of-band transaction update envelope from a JSON string.</summary>
    public static bool TryDecodeTransactionUpdate(string? json, out BillingTransactionUpdate update)
    {
        if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MaxWirePayloadBytes)
        {
            update = default;
            return false;
        }

        return TryDecodeTransactionUpdate(Encoding.UTF8.GetBytes(json), out update);
    }

    /// <summary>Decodes a finish/acknowledge/consume result envelope from UTF-8 JSON bytes.</summary>
    public static bool TryDecodeFinish(
        ReadOnlySpan<byte> utf8Json,
        out BillingFinishResult result)
    {
        if (!ValidateSize(utf8Json, out string? sizeError))
        {
            result = new BillingFinishResult(BillingStatus.Failed, sizeError);
            return false;
        }

        try
        {
            BillingFinishWireEnvelope? dto = JsonSerializer.Deserialize(
                utf8Json,
                BillingWireJsonContext.Default.BillingFinishWireEnvelope);
            if (dto is null)
            {
                result = new BillingFinishResult(BillingStatus.Failed, "Empty billing finish payload.");
                return false;
            }

            result = new BillingFinishResult(
                MapStatus(dto.Status),
                dto.ErrorMessage,
                dto.PlatformErrorCode);
            return true;
        }
        catch (JsonException ex)
        {
            result = new BillingFinishResult(BillingStatus.Failed, $"Malformed billing finish JSON: {ex.Message}");
            return false;
        }
    }

    /// <summary>Decodes a finish/acknowledge/consume result envelope from a JSON string.</summary>
    public static bool TryDecodeFinish(string? json, out BillingFinishResult result)
    {
        if (string.IsNullOrEmpty(json))
        {
            result = new BillingFinishResult(BillingStatus.Failed, "Empty billing finish payload.");
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxWirePayloadBytes)
        {
            result = new BillingFinishResult(BillingStatus.Failed, $"Billing wire payload exceeds {MaxWirePayloadBytes} bytes.");
            return false;
        }

        return TryDecodeFinish(Encoding.UTF8.GetBytes(json), out result);
    }

    private static bool ValidateSize(ReadOnlySpan<byte> utf8Json, out string? errorMessage)
    {
        if (utf8Json.IsEmpty)
        {
            errorMessage = "Empty billing wire payload.";
            return false;
        }

        if (utf8Json.Length > MaxWirePayloadBytes)
        {
            errorMessage = $"Billing wire payload exceeds {MaxWirePayloadBytes} bytes.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private static BillingProduct[] MapProducts(BillingProductWireDto[] dtos)
    {
        var list = new BillingProduct[dtos.Length];
        for (int i = 0; i < dtos.Length; i++)
        {
            BillingProductWireDto d = dtos[i];
            BillingSubscriptionPeriod? period = d.SubscriptionPeriod is not null
                ? new BillingSubscriptionPeriod(d.SubscriptionPeriod.Value, MapUnit(d.SubscriptionPeriod.Unit))
                : null;
            BillingSubscriptionOffer[]? offers = null;
            if (d.SubscriptionOffers is { Length: > 0 })
            {
                offers = new BillingSubscriptionOffer[d.SubscriptionOffers.Length];
                for (int j = 0; j < d.SubscriptionOffers.Length; j++)
                {
                    BillingSubscriptionOfferWireDto o = d.SubscriptionOffers[j];
                    BillingPricingPhase[] phases = o.PricingPhases is { Length: > 0 }
                        ? MapPhases(o.PricingPhases)
                        : [];
                    offers[j] = new BillingSubscriptionOffer(o.OfferId, o.BasePlanId, o.OfferToken, phases);
                }
            }

            list[i] = new BillingProduct(
                d.ProductId ?? string.Empty,
                MapProductKind(d.Kind),
                d.Title ?? string.Empty,
                d.Description ?? string.Empty,
                d.FormattedPrice ?? string.Empty,
                d.CurrencyCode ?? string.Empty,
                d.PriceAmountMicros,
                period,
                offers);
        }

        return list;
    }

    private static BillingPricingPhase[] MapPhases(BillingPricingPhaseWireDto[] dtos)
    {
        var phases = new BillingPricingPhase[dtos.Length];
        for (int i = 0; i < dtos.Length; i++)
        {
            BillingPricingPhaseWireDto p = dtos[i];
            BillingSubscriptionPeriod period = p.BillingPeriod is not null
                ? new BillingSubscriptionPeriod(p.BillingPeriod.Value, MapUnit(p.BillingPeriod.Unit))
                : new BillingSubscriptionPeriod(1, BillingSubscriptionUnit.Month);
            phases[i] = new BillingPricingPhase(
                p.FormattedPrice ?? string.Empty,
                p.PriceAmountMicros,
                p.CurrencyCode ?? string.Empty,
                period,
                MapRecurrence(p.Recurrence),
                p.BillingCycleCount);
        }

        return phases;
    }

    private static bool TryMapTransactions(BillingTransactionWireDto[] dtos, out BillingTransaction[] transactions)
    {
        var list = new BillingTransaction[dtos.Length];
        for (int i = 0; i < dtos.Length; i++)
        {
            if (!TryMapTransaction(dtos[i], out BillingTransaction mapped))
            {
                transactions = [];
                return false;
            }

            list[i] = mapped;
        }

        transactions = list;
        return true;
    }

    private static bool TryConvertUnixMs(long unixMs, out DateTimeOffset timestamp)
    {
        if (unixMs < MinUnixTimeMilliseconds || unixMs > MaxUnixTimeMilliseconds)
        {
            timestamp = default;
            return false;
        }

        timestamp = DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        return true;
    }

    private static bool TryMapTransaction(BillingTransactionWireDto d, out BillingTransaction transaction)
    {
        DateTimeOffset purchaseDate = DateTimeOffset.UnixEpoch;
        if (d.PurchaseDateUnixMs != 0 && !TryConvertUnixMs(d.PurchaseDateUnixMs, out purchaseDate))
        {
            transaction = null!;
            return false;
        }

        DateTimeOffset? expirationDate = null;
        if (d.ExpirationDateUnixMs is long expMs && expMs != 0)
        {
            if (!TryConvertUnixMs(expMs, out DateTimeOffset parsedExp))
            {
                transaction = null!;
                return false;
            }

            expirationDate = parsedExp;
        }

        DateTimeOffset? revocationDate = null;
        if (d.RevocationDateUnixMs is long revMs && revMs != 0)
        {
            if (!TryConvertUnixMs(revMs, out DateTimeOffset parsedRev))
            {
                transaction = null!;
                return false;
            }

            revocationDate = parsedRev;
        }

        BillingTransactionState state = MapTransactionState(d.State);
        if (revocationDate is not null && state == BillingTransactionState.Purchased)
        {
            state = BillingTransactionState.Revoked;
        }

        transaction = new BillingTransaction(
            d.TransactionId ?? string.Empty,
            d.OriginalTransactionId,
            d.ProductId ?? string.Empty,
            MapProductKind(d.Kind),
            state,
            purchaseDate,
            d.Quantity > 0 ? d.Quantity : 1,
            d.PurchaseToken,
            d.VerificationPayload,
            d.Signature,
            d.IsAcknowledged,
            expirationDate,
            revocationDate,
            d.IsSandbox);
        return true;
    }

    private static BillingStatus MapStatus(string? value) => value switch
    {
        "Ok" or "ok" => BillingStatus.Ok,
        "Cancelled" or "cancelled" => BillingStatus.Cancelled,
        "Pending" or "pending" => BillingStatus.Pending,
        "AlreadyOwned" or "alreadyOwned" => BillingStatus.AlreadyOwned,
        "NotOwned" or "notOwned" => BillingStatus.NotOwned,
        "ProductNotFound" or "productNotFound" => BillingStatus.ProductNotFound,
        "NetworkError" or "networkError" => BillingStatus.NetworkError,
        "NotAllowed" or "notAllowed" => BillingStatus.NotAllowed,
        "VerificationFailed" or "verificationFailed" => BillingStatus.VerificationFailed,
        "InvalidRequest" or "invalidRequest" => BillingStatus.InvalidRequest,
        "InvalidState" or "invalidState" => BillingStatus.InvalidState,
        "Busy" or "busy" => BillingStatus.Busy,
        "Unsupported" or "unsupported" => BillingStatus.Unsupported,
        "ServiceUnavailable" or "serviceUnavailable" => BillingStatus.ServiceUnavailable,
        _ => BillingStatus.Failed,
    };

    private static BillingProductKind MapProductKind(string? value) => value switch
    {
        "Consumable" or "consumable" => BillingProductKind.Consumable,
        "AutoRenewableSubscription" or "autoRenewable" or "subs" => BillingProductKind.AutoRenewableSubscription,
        "NonRenewableSubscription" or "nonRenewable" => BillingProductKind.NonRenewableSubscription,
        _ => BillingProductKind.NonConsumable,
    };

    private static BillingTransactionState MapTransactionState(string? value) => value switch
    {
        "Pending" or "pending" => BillingTransactionState.Pending,
        "Deferred" or "deferred" => BillingTransactionState.Deferred,
        "Revoked" or "revoked" => BillingTransactionState.Revoked,
        "Refunded" or "refunded" => BillingTransactionState.Refunded,
        "Expired" or "expired" => BillingTransactionState.Expired,
        _ => BillingTransactionState.Purchased,
    };

    private static BillingSubscriptionUnit MapUnit(string? value) => value switch
    {
        "Day" or "day" or "D" => BillingSubscriptionUnit.Day,
        "Week" or "week" or "W" => BillingSubscriptionUnit.Week,
        "Year" or "year" or "Y" => BillingSubscriptionUnit.Year,
        _ => BillingSubscriptionUnit.Month,
    };

    private static BillingPricingRecurrence MapRecurrence(string? value) => value switch
    {
        "FiniteRecurring" or "finite" => BillingPricingRecurrence.FiniteRecurring,
        "NonRecurring" or "nonRecurring" => BillingPricingRecurrence.NonRecurring,
        _ => BillingPricingRecurrence.InfiniteRecurring,
    };

    private static BillingTransactionUpdateReason MapUpdateReason(string? value, BillingTransactionState state) => value switch
    {
        "Purchased" or "purchased" => BillingTransactionUpdateReason.Purchased,
        "PendingApproved" or "pendingApproved" => BillingTransactionUpdateReason.PendingApproved,
        "Renewal" or "renewal" => BillingTransactionUpdateReason.Renewal,
        "Revoked" or "revoked" => BillingTransactionUpdateReason.Revoked,
        "Refunded" or "refunded" => BillingTransactionUpdateReason.Refunded,
        "Expired" or "expired" => BillingTransactionUpdateReason.Expired,
        "Restored" or "restored" => BillingTransactionUpdateReason.Restored,
        "External" or "external" => BillingTransactionUpdateReason.External,
        _ => state switch
        {
            BillingTransactionState.Revoked => BillingTransactionUpdateReason.Revoked,
            BillingTransactionState.Refunded => BillingTransactionUpdateReason.Refunded,
            BillingTransactionState.Expired => BillingTransactionUpdateReason.Expired,
            _ => BillingTransactionUpdateReason.Purchased,
        },
    };
}

internal sealed class BillingProductsWireEnvelope
{
    public string? Status { get; set; }
    public BillingProductWireDto[]? Products { get; set; }
    public string? ErrorMessage { get; set; }
    public int? PlatformErrorCode { get; set; }
}

internal sealed class BillingPurchaseWireEnvelope
{
    public string? Status { get; set; }
    public BillingTransactionWireDto? Transaction { get; set; }
    public string? ErrorMessage { get; set; }
    public int? PlatformErrorCode { get; set; }
}

internal sealed class BillingTransactionsWireEnvelope
{
    public string? Status { get; set; }
    public BillingTransactionWireDto[]? Transactions { get; set; }
    public string? ErrorMessage { get; set; }
    public int? PlatformErrorCode { get; set; }
}

internal sealed class BillingTransactionUpdateWireEnvelope
{
    public string? Reason { get; set; }
    public BillingTransactionWireDto? Transaction { get; set; }
}

internal sealed class BillingFinishWireEnvelope
{
    public string? Status { get; set; }
    public string? ErrorMessage { get; set; }
    public int? PlatformErrorCode { get; set; }
}

internal sealed class BillingPeriodWireDto
{
    public int Value { get; set; }
    public string? Unit { get; set; }
}

internal sealed class BillingPricingPhaseWireDto
{
    public string? FormattedPrice { get; set; }
    public long PriceAmountMicros { get; set; }
    public string? CurrencyCode { get; set; }
    public BillingPeriodWireDto? BillingPeriod { get; set; }
    public string? Recurrence { get; set; }
    public int BillingCycleCount { get; set; }
}

internal sealed class BillingSubscriptionOfferWireDto
{
    public string? OfferId { get; set; }
    public string? BasePlanId { get; set; }
    public string? OfferToken { get; set; }
    public BillingPricingPhaseWireDto[]? PricingPhases { get; set; }
}

internal sealed class BillingProductWireDto
{
    public string? ProductId { get; set; }
    public string? Kind { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? FormattedPrice { get; set; }
    public string? CurrencyCode { get; set; }
    public long PriceAmountMicros { get; set; }
    public BillingPeriodWireDto? SubscriptionPeriod { get; set; }
    public BillingSubscriptionOfferWireDto[]? SubscriptionOffers { get; set; }
}

internal sealed class BillingTransactionWireDto
{
    public string? TransactionId { get; set; }
    public string? OriginalTransactionId { get; set; }
    public string? ProductId { get; set; }
    public string? Kind { get; set; }
    public string? State { get; set; }
    public long PurchaseDateUnixMs { get; set; }
    public int Quantity { get; set; }
    public string? PurchaseToken { get; set; }
    public string? VerificationPayload { get; set; }
    public string? Signature { get; set; }
    public bool IsAcknowledged { get; set; }
    public long? ExpirationDateUnixMs { get; set; }
    public long? RevocationDateUnixMs { get; set; }
    public bool IsSandbox { get; set; }
}

[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(BillingProductsWireEnvelope))]
[JsonSerializable(typeof(BillingPurchaseWireEnvelope))]
[JsonSerializable(typeof(BillingTransactionsWireEnvelope))]
[JsonSerializable(typeof(BillingTransactionUpdateWireEnvelope))]
[JsonSerializable(typeof(BillingFinishWireEnvelope))]
internal sealed partial class BillingWireJsonContext : JsonSerializerContext;
