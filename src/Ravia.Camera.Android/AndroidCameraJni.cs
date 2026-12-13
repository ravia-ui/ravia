namespace Ravia.Camera.Android;

/// <summary>JNI class / method / signature triple for a Kotlin <c>@JvmStatic</c> entry point.</summary>
/// <param name="ClassName">JNI class name (slash-separated).</param>
/// <param name="Name">Method name.</param>
/// <param name="Signature">JNI method descriptor.</param>
internal readonly record struct JniMethod(string ClassName, string Name, string Signature);

/// <summary>
/// Every Kotlin <c>@JvmStatic</c> entry point that <c>Ravia.Camera.Android</c> calls through <c>JNIEnv</c>. The ABI
/// drift test (MF #8) text-scans this file and the Kotlin sources, so keep one <c>new(Class, "name", "sig")</c> per line.
/// </summary>
internal static class AndroidCameraJni
{
    public const string FacadeClass = "dev/raviaui/camera/RaviaCameraFacade";
    public const string CaptureClass = "dev/raviaui/camera/RaviaCameraCapture";
    public const string DevicesClass = "dev/raviaui/camera/RaviaCameraDevices";

    /// <summary><c>Message.what</c> for a still result; <c>obj</c> is a <c>CameraCaptureMessages</c> row.</summary>
    public const int MsgPhotoResult = 5;

    /// <summary><c>Message.what</c> for a finished recording; <c>obj</c> is a <c>CameraCaptureMessages</c> row.</summary>
    public const int MsgRecordingResult = 6;

    public static readonly JniMethod StartSession = new(FacadeClass, "startSession", "(Landroid/content/Context;Landroid/view/Surface;IIIILandroid/os/Handler$Callback;)J");
    public static readonly JniMethod StartSessionEx = new(FacadeClass, "startSessionEx", "(Landroid/content/Context;Landroid/view/Surface;Ljava/lang/String;IIIIILandroid/os/Handler$Callback;)J");
    public static readonly JniMethod StopSession = new(FacadeClass, "stopSession", "(J)V");
    public static readonly JniMethod SetTorch = new(FacadeClass, "setTorch", "(JZ)Z");
    public static readonly JniMethod SwitchCamera = new(FacadeClass, "switchCamera", "(JLjava/lang/String;)Z");
    public static readonly JniMethod CapturePhoto = new(CaptureClass, "capturePhoto", "(JLjava/lang/String;II)Z");
    public static readonly JniMethod StartRecording = new(CaptureClass, "startRecording", "(JLjava/lang/String;ZIJI)I");
    public static readonly JniMethod StopRecording = new(CaptureClass, "stopRecording", "(J)Z");
    public static readonly JniMethod ListDevices = new(DevicesClass, "listDevices", "(Landroid/content/Context;)Ljava/lang/String;");
}
