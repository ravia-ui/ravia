namespace Ravia.Billing.Android;

/// <summary>JNI class / method / signature triple for a Kotlin <c>@JvmStatic</c> entry point.</summary>
/// <param name="ClassName">JNI class name (slash-separated).</param>
/// <param name="Name">Method name.</param>
/// <param name="Signature">JNI method descriptor.</param>
internal readonly record struct JniMethod(string ClassName, string Name, string Signature);

/// <summary>
/// Every Kotlin <c>@JvmStatic</c> entry point that <c>Ravia.Billing.Android</c> invokes through <c>JNIEnv</c>.
/// Verified 1:1 against <c>RaviaBillingFacade.kt</c> by MF #4 — keep one <c>new(Class, "name", "sig")</c> per line.
/// </summary>
internal static class AndroidBillingJni
{
    public const string FacadeClass = "dev/raviaui/billing/RaviaBillingFacade";

    /// <summary><c>Message.what</c> for product query results.</summary>
    public const int MsgQueryProductsResult = 1;

    /// <summary><c>Message.what</c> for purchase launch outcomes.</summary>
    public const int MsgPurchaseResult = 2;

    /// <summary><c>Message.what</c> for active or unfinished purchase query results.</summary>
    public const int MsgQueryPurchasesResult = 3;

    /// <summary><c>Message.what</c> for acknowledge/consume finish results.</summary>
    public const int MsgFinishResult = 4;

    /// <summary><c>Message.what</c> for out-of-band purchase updates.</summary>
    public const int MsgTransactionUpdate = 5;

    public static readonly JniMethod IsAvailable = new(FacadeClass, "isAvailable", "()Z");
    public static readonly JniMethod Create = new(FacadeClass, "create", "(Landroid/content/Context;Landroid/os/Handler$Callback;)J");
    public static readonly JniMethod Destroy = new(FacadeClass, "destroy", "(J)V");
    public static readonly JniMethod QueryProducts = new(FacadeClass, "queryProducts", "(JJLjava/lang/String;Ljava/lang/String;)Z");
    public static readonly JniMethod LaunchPurchase = new(FacadeClass, "launchPurchase", "(JJLandroid/app/Activity;Ljava/lang/String;ZLjava/lang/String;Ljava/lang/String;Ljava/lang/String;)Z");
    public static readonly JniMethod QueryPurchases = new(FacadeClass, "queryPurchases", "(JJZ)Z");
    public static readonly JniMethod FinishPurchase = new(FacadeClass, "finishPurchase", "(JJLjava/lang/String;Z)Z");
}
