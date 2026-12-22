using System.Runtime.InteropServices;
using Android.Media;
using Android.Runtime;

namespace Ravia.Host.Android;

/// <summary>
/// The <c>AHardwareBuffer</c> behind an acquired <see cref="Image"/>. It calls through the JNI function table because the
/// bindings and the <c>JNIEnv.Call*</c> helpers allocate managed memory on every call. The buffer is valid until
/// <see cref="Close"/>, which must run before the image is closed.
/// </summary>
internal readonly unsafe partial struct AndroidHardwareFrame
{
    // Positions in the JNI function table, fixed by the JNI specification.
    private const int ExceptionClear = 17;
    private const int CallObjectMethodA = 36;
    private const int CallVoidMethodA = 63;
    private const int CallBooleanMethodA = 39;
    private const int ExceptionCheck = 228;

    private static nint s_getHardwareBuffer;
    private static nint s_closeHardwareBuffer;
    private static nint s_getFence;
    private static nint s_isFenceValid;
    private static nint s_awaitFence;
    private static nint s_closeFence;

    private readonly nint _javaBuffer;

    private AndroidHardwareFrame(nint javaBuffer, nint buffer, in BufferDescription description)
    {
        _javaBuffer = javaBuffer;
        Buffer = buffer;
        Format = description.Format;
        Usage = description.Usage;
    }

    /// <summary>The borrowed <c>AHardwareBuffer*</c>.</summary>
    public nint Buffer { get; }

    /// <summary>The pixel format the decoder really allocated, which may be a vendor format.</summary>
    public uint Format { get; }

    /// <summary>The <c>AHARDWAREBUFFER_USAGE_*</c> flags the buffer was allocated with.</summary>
    public ulong Usage { get; }

    /// <summary>Opens the buffer of <paramref name="image"/>; <c>false</c> when that fails, so its format is unknown.</summary>
    public static bool TryOpen(Image image, out AndroidHardwareFrame frame)
    {
        frame = default;
        if (s_getHardwareBuffer == 0)
        {
            s_closeHardwareBuffer = FindMethod("android/hardware/HardwareBuffer", "close", "()V");
            s_getHardwareBuffer = FindMethod("android/media/Image", "getHardwareBuffer", "()Landroid/hardware/HardwareBuffer;");
        }

        nint javaBuffer = CallObject(image.Handle, s_getHardwareBuffer);
        if (javaBuffer == 0)
        {
            return false;
        }

        nint buffer = FromHardwareBuffer(JNIEnv.Handle, javaBuffer);
        BufferDescription description = default;
        if (buffer != 0)
        {
            Describe(buffer, &description);
        }

        frame = new AndroidHardwareFrame(javaBuffer, buffer, in description);
        return buffer != 0;
    }

    /// <summary>
    /// Waits until the decoder has finished writing; <c>false</c> when that cannot be established. Before Android 13 no fence
    /// is exposed.
    /// </summary>
    public static bool WaitForDecoder(Image image)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return true;
        }

        if (s_getFence == 0)
        {
            s_isFenceValid = FindMethod("android/hardware/SyncFence", "isValid", "()Z");
            s_awaitFence = FindMethod("android/hardware/SyncFence", "awaitForever", "()Z");
            s_closeFence = FindMethod("android/hardware/SyncFence", "close", "()V");
            s_getFence = FindMethod("android/media/Image", "getFence", "()Landroid/hardware/SyncFence;");
        }

        nint fence = CallObject(image.Handle, s_getFence);
        if (fence == 0)
        {
            return false;
        }

        // An invalid fence means that the frame is complete. Android documents that awaiting one returns true, but it returns
        // false, so it has to be told apart from a failed wait.
        bool ready = (CallBoolean(fence, s_isFenceValid, out bool isValid) && !isValid) ||
            (CallBoolean(fence, s_awaitFence, out bool signaled) && signaled);
        CallVoid(fence, s_closeFence);
        JNIEnv.DeleteLocalRef(fence);
        return ready;
    }

    /// <summary>Releases the buffer.</summary>
    public void Close()
    {
        if (_javaBuffer == 0)
        {
            return;
        }

        CallVoid(_javaBuffer, s_closeHardwareBuffer);
        JNIEnv.DeleteLocalRef(_javaBuffer);
    }

    private static nint FindMethod(string className, string name, string signature)
    {
        // JNIEnv.FindClass returns a global reference. Framework classes are never unloaded, so the method ID outlives it.
        nint type = JNIEnv.FindClass(className);
        try
        {
            return JNIEnv.GetMethodID(type, name, signature);
        }
        finally
        {
            JNIEnv.DeleteGlobalRef(type);
        }
    }

    private static void* Function(nint env, int index) => (*(void***)env)[index];

    /// <summary>Calls a method without arguments; returns 0 when it throws.</summary>
    private static nint CallObject(nint instance, nint method)
    {
        nint env = JNIEnv.Handle;
        nint result = ((delegate* unmanaged<nint, nint, nint, void*, nint>)Function(env, CallObjectMethodA))(env, instance, method, null);
        return ClearException(env) ? 0 : result;
    }

    /// <summary>Calls a method without arguments; returns <c>false</c> when it throws.</summary>
    private static bool CallBoolean(nint instance, nint method, out bool result)
    {
        nint env = JNIEnv.Handle;
        result = ((delegate* unmanaged<nint, nint, nint, void*, byte>)Function(env, CallBooleanMethodA))(env, instance, method, null) != 0;
        return !ClearException(env);
    }

    private static void CallVoid(nint instance, nint method)
    {
        nint env = JNIEnv.Handle;
        ((delegate* unmanaged<nint, nint, nint, void*, void>)Function(env, CallVoidMethodA))(env, instance, method, null);
        _ = ClearException(env);
    }

    private static bool ClearException(nint env)
    {
        if (((delegate* unmanaged<nint, byte>)Function(env, ExceptionCheck))(env) == 0)
        {
            return false;
        }

        ((delegate* unmanaged<nint, void>)Function(env, ExceptionClear))(env);
        return true;
    }

    /// <summary><c>AHardwareBuffer_Desc</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDescription
    {
        public uint Width;
        public uint Height;
        public uint Layers;
        public uint Format;
        public ulong Usage;
        public uint Stride;
        public uint Reserved0;
        public ulong Reserved1;
    }

    [LibraryImport("android", EntryPoint = "AHardwareBuffer_fromHardwareBuffer")]
    private static partial nint FromHardwareBuffer(nint env, nint hardwareBuffer);

    [LibraryImport("android", EntryPoint = "AHardwareBuffer_describe")]
    private static partial void Describe(nint buffer, BufferDescription* description);
}
