using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

/// <summary>
/// NativeAOT-compatible <c>[LibraryImport]</c> CoreGraphics, CoreFoundation, and QuartzCore
/// bitmap presentation bindings with exact LP64 <see cref="nuint"/> (<c>size_t</c>) signatures
/// (<c>M14</c> <c>D7a</c>).
/// </summary>
[ExcludeFromCodeCoverage]
internal static unsafe partial class MacOsCoreGraphics
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string QuartzCore = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";

    private static nint s_srgbColorSpaceName;
    private static int s_srgbColorSpaceResolved;
    private static nint s_gravityResize;

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataCreateMutable")]
    internal static partial nint CFDataCreateMutable(nint allocator, nint capacity);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataSetLength")]
    internal static partial void CFDataSetLength(nint data, nint length);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataGetMutableBytePtr")]
    internal static partial byte* CFDataGetMutableBytePtr(nint data);

    [LibraryImport(CoreGraphics, EntryPoint = "CGAssociateMouseAndMouseCursorPosition")]
    internal static partial int CGAssociateMouseAndMouseCursorPosition(int connected);

    [LibraryImport(CoreGraphics, EntryPoint = "CGDisplayHideCursor")]
    internal static partial int CGDisplayHideCursor(uint display);

    [LibraryImport(CoreGraphics, EntryPoint = "CGDisplayShowCursor")]
    internal static partial int CGDisplayShowCursor(uint display);

    [LibraryImport(CoreGraphics, EntryPoint = "CGColorSpaceCreateDeviceRGB")]
    internal static partial nint CGColorSpaceCreateDeviceRGB();

    [LibraryImport(CoreGraphics, EntryPoint = "CGDataProviderCreateWithCFData")]
    internal static partial nint CGDataProviderCreateWithCFData(nint data);

    [LibraryImport(CoreGraphics, EntryPoint = "CGDataProviderRelease")]
    internal static partial void CGDataProviderRelease(nint provider);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageCreate")]
    internal static partial nint CGImageCreate(
        nuint width,
        nuint height,
        nuint bitsPerComponent,
        nuint bitsPerPixel,
        nuint bytesPerRow,
        nint space,
        uint bitmapInfo,
        nint provider,
        nint decode,
        [MarshalAs(UnmanagedType.U1)] bool shouldInterpolate,
        int intent);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageRelease")]
    internal static partial void CGImageRelease(nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageGetWidth")]
    internal static partial nuint CGImageGetWidth(nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageGetHeight")]
    internal static partial nuint CGImageGetHeight(nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageGetBytesPerRow")]
    internal static partial nuint CGImageGetBytesPerRow(nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGImageGetBitmapInfo")]
    internal static partial uint CGImageGetBitmapInfo(nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGBitmapContextCreate")]
    internal static partial nint CGBitmapContextCreate(
        void* data,
        nuint width,
        nuint height,
        nuint bitsPerComponent,
        nuint bytesPerRow,
        nint space,
        uint bitmapInfo);

    [LibraryImport(CoreGraphics, EntryPoint = "CGContextSetBlendMode")]
    internal static partial void CGContextSetBlendMode(nint context, int mode);

    [LibraryImport(CoreGraphics, EntryPoint = "CGContextDrawImage")]
    internal static partial void CGContextDrawImage(nint context, ObjCRuntime.CGRect rect, nint image);

    [LibraryImport(CoreGraphics, EntryPoint = "CGContextRelease")]
    internal static partial void CGContextRelease(nint context);

    /// <summary>
    /// Creates a retained sRGB <c>CGColorSpaceRef</c> (<c>kCGColorSpaceSRGB</c>, falling back to
    /// <c>CGColorSpaceCreateDeviceRGB</c>). Caller owns the returned reference and must release it
    /// via <see cref="ObjCRuntime.CGColorSpaceRelease"/>.
    /// </summary>
    internal static nint CreateSrgbColorSpace()
    {
        if (Volatile.Read(ref s_srgbColorSpaceResolved) == 0)
        {
            ObjCRuntime.EnsureFrameworksLoaded();
            if (NativeLibrary.TryLoad(CoreGraphics, out nint cgHandle) &&
                NativeLibrary.TryGetExport(cgHandle, "kCGColorSpaceSRGB", out nint symbolAddr) &&
                symbolAddr != 0)
            {
                nint exportedName = *(nint*)symbolAddr;
                if (exportedName != 0)
                {
                    Volatile.Write(ref s_srgbColorSpaceName, exportedName);
                }
            }

            Volatile.Write(ref s_srgbColorSpaceResolved, 1);
        }

        nint colorSpaceName = Volatile.Read(ref s_srgbColorSpaceName);
        if (colorSpaceName != 0)
        {
            nint srgb = ObjCRuntime.CGColorSpaceCreateWithName(colorSpaceName);
            if (srgb != 0)
            {
                return srgb;
            }
        }

        return CGColorSpaceCreateDeviceRGB();
    }

    /// <summary>
    /// Returns a process-lifetime cached <c>NSString*</c> for <c>kCAGravityResize</c> (0 B GC after first call).
    /// </summary>
    internal static nint GetGravityResizeNSString()
    {
        nint cached = Volatile.Read(ref s_gravityResize);
        if (cached != 0)
        {
            return cached;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        if (NativeLibrary.TryLoad(QuartzCore, out nint qcHandle) &&
            NativeLibrary.TryGetExport(qcHandle, "kCAGravityResize", out nint symbolAddr) &&
            symbolAddr != 0)
        {
            nint exportedGravity = *(nint*)symbolAddr;
            if (exportedGravity != 0)
            {
                nint prior = Interlocked.CompareExchange(ref s_gravityResize, exportedGravity, 0);
                return prior != 0 ? prior : exportedGravity;
            }
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint fallback = ObjCRuntime.CreateNSString("resize");
            if (fallback == 0)
            {
                return 0;
            }

            nint selRetain = ObjCRuntime.RegisterSelector("retain");
            nint selRelease = ObjCRuntime.RegisterSelector("release");
            nint retained = ObjCRuntime.MsgSend_IntPtr(fallback, selRetain);
            nint prior = Interlocked.CompareExchange(ref s_gravityResize, retained, 0);
            if (prior != 0)
            {
                ObjCRuntime.MsgSend_Void(retained, selRelease);
                return prior;
            }

            return retained;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }
}
