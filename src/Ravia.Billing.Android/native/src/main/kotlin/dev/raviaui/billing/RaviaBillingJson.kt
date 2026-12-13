package dev.raviaui.billing

import com.android.billingclient.api.BillingClient
import com.android.billingclient.api.BillingResult
import com.android.billingclient.api.ProductDetails
import com.android.billingclient.api.Purchase
import org.json.JSONArray
import org.json.JSONObject

/**
 * Zero-dependency `org.json` encoder producing payloads decoded by C# `BillingWireCodec`.
 */
internal object RaviaBillingJson {
    fun mapPlayStatusName(responseCode: Int): String = when (responseCode) {
        BillingClient.BillingResponseCode.OK -> "Ok"
        BillingClient.BillingResponseCode.USER_CANCELED -> "Cancelled"
        BillingClient.BillingResponseCode.SERVICE_UNAVAILABLE,
        BillingClient.BillingResponseCode.BILLING_UNAVAILABLE,
        BillingClient.BillingResponseCode.SERVICE_DISCONNECTED,
        -> "ServiceUnavailable"
        BillingClient.BillingResponseCode.ITEM_UNAVAILABLE -> "ProductNotFound"
        BillingClient.BillingResponseCode.DEVELOPER_ERROR -> "InvalidRequest"
        BillingClient.BillingResponseCode.ITEM_ALREADY_OWNED -> "AlreadyOwned"
        BillingClient.BillingResponseCode.ITEM_NOT_OWNED -> "NotOwned"
        BillingClient.BillingResponseCode.NETWORK_ERROR,
        -3, // SERVICE_TIMEOUT (deprecated in BillingClient 7)
        -> "NetworkError"
        BillingClient.BillingResponseCode.FEATURE_NOT_SUPPORTED -> "Unsupported"
        -100 -> "Busy"
        -101 -> "Pending"
        -102 -> "InvalidState"
        else -> "Failed"
    }

    fun encodeProductsResult(
        responseCode: Int,
        products: List<ProductDetails>,
        errorMessage: String? = null,
    ): String {
        val root = JSONObject()
        root.put("status", mapPlayStatusName(responseCode))
        val arr = JSONArray()
        for (p in products) {
            arr.put(encodeProduct(p))
        }
        root.put("products", arr)
        if (!errorMessage.isNullOrEmpty()) {
            root.put("errorMessage", errorMessage)
        }
        if (responseCode != BillingClient.BillingResponseCode.OK) {
            root.put("platformErrorCode", responseCode)
        }
        return root.toString()
    }

    fun encodePurchaseResult(
        statusName: String,
        responseCode: Int,
        purchase: Purchase? = null,
        isSubscription: Boolean = false,
        errorMessage: String? = null,
    ): String {
        val root = JSONObject()
        root.put("status", statusName)
        if (purchase != null) {
            root.put("transaction", encodePurchase(purchase, isSubscription))
        }
        if (!errorMessage.isNullOrEmpty()) {
            root.put("errorMessage", errorMessage)
        }
        if (responseCode != BillingClient.BillingResponseCode.OK) {
            root.put("platformErrorCode", responseCode)
        }
        return root.toString()
    }

    fun encodeTransactionsResult(
        responseCode: Int,
        entries: List<Pair<Purchase, Boolean>>,
        errorMessage: String? = null,
    ): String {
        val root = JSONObject()
        root.put("status", mapPlayStatusName(responseCode))
        val arr = JSONArray()
        for ((purchase, isSubs) in entries) {
            arr.put(encodePurchase(purchase, isSubs))
        }
        root.put("transactions", arr)
        if (!errorMessage.isNullOrEmpty()) {
            root.put("errorMessage", errorMessage)
        }
        if (responseCode != BillingClient.BillingResponseCode.OK) {
            root.put("platformErrorCode", responseCode)
        }
        return root.toString()
    }

    fun encodeTransactionUpdate(purchase: Purchase, isSubscription: Boolean, reason: String): String {
        val root = JSONObject()
        root.put("reason", reason)
        root.put("transaction", encodePurchase(purchase, isSubscription))
        return root.toString()
    }

    fun encodeFinishResult(billingResult: BillingResult): String {
        val root = JSONObject()
        val code = billingResult.responseCode
        root.put("status", mapPlayStatusName(code))
        if (code != BillingClient.BillingResponseCode.OK) {
            root.put("platformErrorCode", code)
            if (billingResult.debugMessage.isNotEmpty()) {
                root.put("errorMessage", billingResult.debugMessage)
            }
        }
        return root.toString()
    }

    fun encodeFinishError(statusName: String, responseCode: Int, errorMessage: String): String {
        val root = JSONObject()
        root.put("status", statusName)
        root.put("platformErrorCode", responseCode)
        root.put("errorMessage", errorMessage)
        return root.toString()
    }

    private fun encodeProduct(p: ProductDetails): JSONObject {
        val obj = JSONObject()
        val isSubs = p.productType == BillingClient.ProductType.SUBS
        obj.put("productId", p.productId)
        obj.put("kind", if (isSubs) "AutoRenewableSubscription" else "NonConsumable")
        obj.put("title", p.title)
        obj.put("description", p.description)

        if (!isSubs) {
            val oneTime = p.oneTimePurchaseOfferDetails
            obj.put("formattedPrice", oneTime?.formattedPrice ?: "")
            obj.put("currencyCode", oneTime?.priceCurrencyCode ?: "")
            obj.put("priceAmountMicros", oneTime?.priceAmountMicros ?: 0L)
        } else {
            val offers = p.subscriptionOfferDetails ?: emptyList()
            val offersArr = JSONArray()
            var primaryFormatted = ""
            var primaryCurrency = ""
            var primaryMicros = 0L
            var primaryPeriod: JSONObject? = null

            for (offer in offers) {
                val offerObj = JSONObject()
                if (!offer.offerId.isNullOrEmpty()) {
                    offerObj.put("offerId", offer.offerId)
                }
                offerObj.put("basePlanId", offer.basePlanId)
                offerObj.put("offerToken", offer.offerToken)

                val phasesArr = JSONArray()
                for (phase in offer.pricingPhases.pricingPhaseList) {
                    val periodObj = parseIsoPeriod(phase.billingPeriod)
                    if (primaryFormatted.isEmpty()) {
                        primaryFormatted = phase.formattedPrice
                        primaryCurrency = phase.priceCurrencyCode
                        primaryMicros = phase.priceAmountMicros
                        primaryPeriod = periodObj
                    }
                    val phaseObj = JSONObject()
                    phaseObj.put("formattedPrice", phase.formattedPrice)
                    phaseObj.put("priceAmountMicros", phase.priceAmountMicros)
                    phaseObj.put("currencyCode", phase.priceCurrencyCode)
                    phaseObj.put("billingPeriod", periodObj)
                    phaseObj.put(
                        "recurrence",
                        when (phase.recurrenceMode) {
                            ProductDetails.RecurrenceMode.FINITE_RECURRING -> "FiniteRecurring"
                            ProductDetails.RecurrenceMode.NON_RECURRING -> "NonRecurring"
                            else -> "InfiniteRecurring"
                        },
                    )
                    phaseObj.put("billingCycleCount", phase.billingCycleCount)
                    phasesArr.put(phaseObj)
                }
                offerObj.put("pricingPhases", phasesArr)
                offersArr.put(offerObj)
            }

            obj.put("formattedPrice", primaryFormatted)
            obj.put("currencyCode", primaryCurrency)
            obj.put("priceAmountMicros", primaryMicros)
            if (primaryPeriod != null) {
                obj.put("subscriptionPeriod", primaryPeriod)
            }
            obj.put("subscriptionOffers", offersArr)
        }

        return obj
    }

    private fun encodePurchase(purchase: Purchase, isSubscription: Boolean): JSONObject {
        val obj = JSONObject()
        val productId = purchase.products.firstOrNull() ?: ""
        val txId = purchase.orderId?.takeIf { it.isNotEmpty() } ?: purchase.purchaseToken
        val state = when (purchase.purchaseState) {
            Purchase.PurchaseState.PENDING -> "Pending"
            Purchase.PurchaseState.PURCHASED -> "Purchased"
            else -> "Deferred"
        }

        obj.put("transactionId", txId)
        obj.put("originalTransactionId", txId)
        obj.put("productId", productId)
        obj.put("kind", if (isSubscription) "AutoRenewableSubscription" else "NonConsumable")
        obj.put("state", state)
        obj.put("purchaseDateUnixMs", purchase.purchaseTime)
        obj.put("quantity", purchase.quantity)
        obj.put("purchaseToken", purchase.purchaseToken)
        obj.put("verificationPayload", purchase.originalJson)
        obj.put("signature", purchase.signature)
        obj.put("isAcknowledged", purchase.isAcknowledged)
        obj.put("isSandbox", false)
        return obj
    }

    private fun parseIsoPeriod(iso: String): JSONObject {
        val obj = JSONObject()
        var value = 1
        var unit = "Month"
        if (iso.length >= 3 && iso[0] == 'P') {
            val suffix = iso.last()
            val num = iso.substring(1, iso.length - 1).toIntOrNull()
            if (num != null && num > 0) {
                value = num
            }
            unit = when (suffix) {
                'D' -> "Day"
                'W' -> "Week"
                'Y' -> "Year"
                else -> "Month"
            }
        }
        obj.put("value", value)
        obj.put("unit", unit)
        return obj
    }
}
