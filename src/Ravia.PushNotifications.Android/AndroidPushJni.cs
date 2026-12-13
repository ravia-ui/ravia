namespace Ravia.PushNotifications.Android;

/// <summary>JNI class / method / signature triple for a Kotlin <c>@JvmStatic</c> entry point.</summary>
/// <param name="ClassName">JNI class name (slash-separated).</param>
/// <param name="Name">Method name.</param>
/// <param name="Signature">JNI method descriptor.</param>
internal readonly record struct JniMethod(string ClassName, string Name, string Signature);

/// <summary>
/// Every Kotlin <c>@JvmStatic</c> entry point that <c>Ravia.PushNotifications.Android</c> invokes through <c>JNIEnv</c>.
/// Verified 1:1 against <c>RaviaPushFacade.kt</c> by MF #4 — keep one <c>new(Class, "name", "sig")</c> per line.
/// </summary>
internal static class AndroidPushJni
{
    public const string FacadeClass = "dev/raviaui/push/RaviaPushFacade";

    /// <summary><c>Message.what</c> for async <c>getToken</c> results.</summary>
    public const int MsgTokenResult = 1;

    /// <summary><c>Message.what</c> for async <c>deleteToken</c> / topic subscribe / unsubscribe results.</summary>
    public const int MsgOpResult = 2;

    /// <summary><c>Message.what</c> for out-of-band FCM token refresh callbacks.</summary>
    public const int MsgTokenRefreshed = 3;

    /// <summary><c>Message.what</c> for foreground / data FCM messages.</summary>
    public const int MsgMessageReceived = 4;

    public static readonly JniMethod IsFirebaseConfigured = new(FacadeClass, "isFirebaseConfigured", "(Landroid/content/Context;)Z");
    public static readonly JniMethod AttachCallback = new(FacadeClass, "attachCallback", "(Landroid/os/Handler$Callback;)V");
    public static readonly JniMethod GetToken = new(FacadeClass, "getToken", "(Landroid/content/Context;JLandroid/os/Handler$Callback;)Z");
    public static readonly JniMethod DeleteToken = new(FacadeClass, "deleteToken", "(Landroid/content/Context;JLandroid/os/Handler$Callback;)Z");
    public static readonly JniMethod SubscribeToTopic = new(FacadeClass, "subscribeToTopic", "(Ljava/lang/String;JLandroid/os/Handler$Callback;)Z");
    public static readonly JniMethod UnsubscribeFromTopic = new(FacadeClass, "unsubscribeFromTopic", "(Ljava/lang/String;JLandroid/os/Handler$Callback;)Z");
    public static readonly JniMethod ExtractLaunchPayloadJson = new(FacadeClass, "extractLaunchPayloadJson", "(Landroid/content/Intent;)Ljava/lang/String;");
}
