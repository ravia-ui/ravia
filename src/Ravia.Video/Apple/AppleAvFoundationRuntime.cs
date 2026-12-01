using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Video.Apple;

/// <summary>
/// Zero-reflection, NativeAOT-safe Objective-C, CoreMedia, CoreVideo, and AVFoundation P/Invoke
/// runtime helpers for arm64 macOS and iOS (lazy <c>dlopen</c> framework loading so non-video apps
/// pay zero startup or RAM cost).
/// </summary>
[ExcludeFromCodeCoverage]
internal static unsafe partial class AppleAvFoundationRuntime
{
    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";
    private const string CoreMediaLib = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";
    private const string CoreVideoLib = "/System/Library/Frameworks/CoreVideo.framework/CoreVideo";

    internal const uint PixelFormat420v = 0x3432_3076; // '420v' NV12 video range

    private static bool s_frameworksLoaded;
    private static readonly Lock s_loadLock = new();
    private static nint s_coreVideoHandle;

    /// <summary>24-byte CoreMedia <c>CMTime</c> struct passed by value safely on arm64.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CMTime
    {
        public long Value;
        public int Timescale;
        public uint Flags;
        public long Epoch;
    }

    /// <summary>CoreGraphics 2D size.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct CGSize
    {
        public double Width;
        public double Height;
    }

    internal static bool IsSupportedHost =>
        (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) &&
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    internal static void EnsureFrameworksLoaded()
    {
        if (s_frameworksLoaded)
        {
            return;
        }

        lock (s_loadLock)
        {
            if (s_frameworksLoaded)
            {
                return;
            }

            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _);
            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
            _ = NativeLibrary.TryLoad(CoreVideoLib, out s_coreVideoHandle);
            _ = NativeLibrary.TryLoad(CoreMediaLib, out _);
            _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AVFoundation.framework/AVFoundation", out _);
            s_frameworksLoaded = true;
        }
    }

    internal static nint GetCoreVideoStringConstant(string symbolName, string fallback)
    {
        if (s_coreVideoHandle != 0 && NativeLibrary.TryGetExport(s_coreVideoHandle, symbolName, out nint addr) && addr != 0)
        {
            nint cfStr = *(nint*)addr;
            if (cfStr != 0)
            {
                return cfStr;
            }
        }

        return CreateNSString(fallback);
    }

    [LibraryImport(ObjCLib, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetClass(string name);

    [LibraryImport(ObjCLib, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint RegisterSelector(string name);

    [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPush")]
    internal static partial nint AutoreleasePoolPush();

    [LibraryImport(ObjCLib, EntryPoint = "objc_autoreleasePoolPop")]
    internal static partial void AutoreleasePoolPop(nint pool);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr_IntPtr(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_UInt(nint receiver, nint selector, uint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Byte(nint receiver, nint selector, byte arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr_IntPtr(nint receiver, nint selector, nint arg1, nint arg2);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Float(nint receiver, nint selector, float arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Byte(nint receiver, nint selector, byte arg1);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Nint(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial byte MsgSend_Byte_CMTime(nint receiver, nint selector, CMTime time);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial CMTime MsgSend_CMTime(nint receiver, nint selector);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial CMTime MsgSend_CMTime_Double(nint receiver, nint selector, double hostTime);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_CMTime_IntPtr(
        nint receiver,
        nint selector,
        CMTime itemTime,
        nint outItemTimeForDisplay);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CMTime(nint receiver, nint selector, CMTime time);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    internal static partial CGSize MsgSend_CGSize(nint receiver, nint selector);

    [LibraryImport(CoreMediaLib, EntryPoint = "CMTimeMakeWithSeconds")]
    internal static partial CMTime CMTimeMakeWithSeconds(double seconds, int preferredTimescale);

    [LibraryImport(CoreMediaLib, EntryPoint = "CMTimeGetSeconds")]
    internal static partial double CMTimeGetSeconds(CMTime time);

    [LibraryImport(CoreVideoLib, EntryPoint = "CVBufferRelease")]
    internal static partial void CVBufferRelease(nint cvBuffer);

    [LibraryImport(CoreVideoLib, EntryPoint = "CVPixelBufferGetWidth")]
    internal static partial nuint CVPixelBufferGetWidth(nint pixelBuffer);

    [LibraryImport(CoreVideoLib, EntryPoint = "CVPixelBufferGetHeight")]
    internal static partial nuint CVPixelBufferGetHeight(nint pixelBuffer);

    [LibraryImport("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", EntryPoint = "CACurrentMediaTime")]
    internal static partial double CACurrentMediaTime();

    internal static nint CreateNSString(string value)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(value + '\0');
        fixed (byte* ptr = utf8)
        {
            nint nsStringCls = GetClass("NSString");
            return MsgSend_IntPtr_IntPtr(nsStringCls, RegisterSelector("stringWithUTF8String:"), (nint)ptr);
        }
    }

    internal static nint CreateUrlFromSource(string source)
    {
        nint nsUrlCls = GetClass("NSURL");
        nint nsStr = CreateNSString(source);
        if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return MsgSend_IntPtr_IntPtr(nsUrlCls, RegisterSelector("URLWithString:"), nsStr);
        }

        string fullPath = Path.GetFullPath(source);
        nint pathStr = CreateNSString(fullPath);
        return MsgSend_IntPtr_IntPtr(nsUrlCls, RegisterSelector("fileURLWithPath:"), pathStr);
    }

    internal static void Release(nint obj)
    {
        if (obj != 0)
        {
            MsgSend_Void(obj, RegisterSelector("release"));
        }
    }
}
