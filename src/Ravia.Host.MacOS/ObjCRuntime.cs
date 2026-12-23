using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

/// <summary>
/// Minimal NativeAOT-compatible Objective-C runtime, CoreGraphics, and AppKit P/Invoke bindings.
/// </summary>
[ExcludeFromCodeCoverage]
internal static unsafe partial class ObjCRuntime
{
    private const string LibObjc = "/usr/lib/libobjc.A.dylib";
    private const string AppKitPath = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private static nint s_nsAccessibilityPostNotification;
    private static nint s_nsAccessibilityPostNotificationWithUserInfo;
    private static bool s_nsAccessibilityResolved;
    private static nint s_extendedSrgbColorSpaceName;
    private static bool s_extendedSrgbColorSpaceResolved;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct CGPoint
    {
        public readonly double X;
        public readonly double Y;

        public CGPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct CGSize
    {
        public readonly double Width;
        public readonly double Height;

        public CGSize(double width, double height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct CGRect
    {
        public readonly CGPoint Origin;
        public readonly CGSize Size;

        public CGRect(double x, double y, double width, double height)
        {
            Origin = new CGPoint(x, y);
            Size = new CGSize(width, height);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct NSRange
    {
        /// <summary>64-bit macOS <c>NSNotFound</c> sentinel (<c>NSIntegerMax == 0x7FFF_FFFF_FFFF_FFFF</c>).</summary>
        public const ulong NotFound = long.MaxValue;

        public readonly ulong Location;
        public readonly ulong Length;

        public NSRange(ulong location, ulong length)
        {
            Location = location;
            Length = length;
        }

        public bool IsNotFound => Location == NotFound || Location == ulong.MaxValue;

        public static NSRange EmptyNotFound => new(NotFound, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ObjcSuper
    {
        public nint Receiver;
        public nint SuperClass;
    }

    internal static void EnsureFrameworksLoaded()
    {
        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _);
        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
        _ = NativeLibrary.TryLoad(CoreGraphics, out _);
    }

    [LibraryImport(CoreGraphics, EntryPoint = "CGMainDisplayID")]
    internal static partial uint CGMainDisplayID();

    [LibraryImport(CoreGraphics, EntryPoint = "CGSessionCopyCurrentDictionary")]
    internal static partial nint CGSessionCopyCurrentDictionary();

    [LibraryImport(CoreGraphics, EntryPoint = "CGColorSpaceCreateWithName")]
    internal static partial nint CGColorSpaceCreateWithName(nint name);

    [LibraryImport(CoreGraphics, EntryPoint = "CGColorSpaceRelease")]
    internal static partial void CGColorSpaceRelease(nint colorSpace);

    /// <summary>
    /// Creates a retained <c>CGColorSpaceRef</c> for <c>kCGColorSpaceExtendedSRGB</c> (caller must release
    /// via <see cref="CGColorSpaceRelease"/>), returning <c>0</c> if unavailable.
    /// </summary>
    internal static nint TryCreateExtendedSrgbColorSpace()
    {
        if (!s_extendedSrgbColorSpaceResolved)
        {
            if (NativeLibrary.TryLoad(CoreGraphics, out nint cgHandle) &&
                NativeLibrary.TryGetExport(cgHandle, "kCGColorSpaceExtendedSRGB", out nint symbolAddr) &&
                symbolAddr != 0)
            {
                s_extendedSrgbColorSpaceName = *(nint*)symbolAddr;
            }

            s_extendedSrgbColorSpaceResolved = true;
        }

        return s_extendedSrgbColorSpaceName != 0
            ? CGColorSpaceCreateWithName(s_extendedSrgbColorSpaceName)
            : 0;
    }

    [LibraryImport(CoreFoundation, EntryPoint = "CFRelease")]
    internal static partial void CFRelease(nint cfObject);

    [LibraryImport(CoreFoundation, EntryPoint = "CFStringCreateWithBytes")]
    internal static partial nint CFStringCreateWithBytes(
        nint alloc,
        byte* bytes,
        nint numBytes,
        uint encoding,
        [MarshalAs(UnmanagedType.U1)] bool isExternalRepresentation);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataCreate")]
    internal static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataGetBytePtr")]
    internal static partial byte* CFDataGetBytePtr(nint data);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDataGetLength")]
    internal static partial nint CFDataGetLength(nint data);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDictionaryCreateMutable")]
    internal static partial nint CFDictionaryCreateMutable(
        nint allocator,
        nint capacity,
        nint keyCallBacks,
        nint valueCallBacks);

    [LibraryImport(CoreFoundation, EntryPoint = "CFDictionarySetValue")]
    internal static partial void CFDictionarySetValue(nint dict, nint key, nint value);

    internal static void NSAccessibilityPostNotification(nint element, nint notification)
    {
        EnsureAccessibilitySymbolsResolved();
        nint fn = s_nsAccessibilityPostNotification;
        if (fn != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, void>)fn)(element, notification);
        }
    }

    internal static void NSAccessibilityPostNotificationWithUserInfo(nint element, nint notification, nint userInfo)
    {
        EnsureAccessibilitySymbolsResolved();
        nint fn = s_nsAccessibilityPostNotificationWithUserInfo;
        if (fn != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)fn)(element, notification, userInfo);
        }
    }

    private static void EnsureAccessibilitySymbolsResolved()
    {
        if (s_nsAccessibilityResolved)
        {
            return;
        }

        if (NativeLibrary.TryLoad(AppKitPath, out nint appKitHandle))
        {
            if (NativeLibrary.TryGetExport(appKitHandle, "NSAccessibilityPostNotification", out nint postSymbol))
            {
                s_nsAccessibilityPostNotification = postSymbol;
            }

            if (NativeLibrary.TryGetExport(appKitHandle, "NSAccessibilityPostNotificationWithUserInfo", out nint postUserInfoSymbol))
            {
                s_nsAccessibilityPostNotificationWithUserInfo = postUserInfoSymbol;
            }
        }

        s_nsAccessibilityResolved = true;
    }

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPush")]
    internal static partial nint AutoreleasePoolPush();

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPop")]
    internal static partial void AutoreleasePoolPop(nint pool);

    internal static AutoreleasePoolScope EnterAutoreleasePool() =>
        new(AutoreleasePoolPush(), &PopAutoreleasePool);

    private static void PopAutoreleasePool(nint pool) => AutoreleasePoolPop(pool);

    [LibraryImport(LibObjc, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetClass(string name);

    [LibraryImport(LibObjc, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint RegisterSelector(string name);

    [LibraryImport(LibObjc, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint AllocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(LibObjc, EntryPoint = "objc_registerClassPair")]
    internal static partial void RegisterClassPair(nint cls);

    [LibraryImport(LibObjc, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool AddMethod(nint cls, nint selector, nint imp, string types);

    [LibraryImport(LibObjc, EntryPoint = "class_addIvar", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool AddIvar(nint cls, string name, nuint size, byte alignmentLog2, string types);

    [LibraryImport(LibObjc, EntryPoint = "class_getInstanceVariable", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetInstanceVariable(nint cls, string name);

    [LibraryImport(LibObjc, EntryPoint = "ivar_getOffset")]
    internal static partial nint IvarGetOffset(nint ivar);

    [LibraryImport(LibObjc, EntryPoint = "objc_getProtocol", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetProtocol(string name);

    [LibraryImport(LibObjc, EntryPoint = "class_addProtocol")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool AddProtocol(nint cls, nint protocol);

    [LibraryImport(LibObjc, EntryPoint = "object_getClass")]
    internal static partial nint ObjectGetClass(nint obj);

    [LibraryImport(LibObjc, EntryPoint = "class_getSuperclass")]
    internal static partial nint ClassGetSuperclass(nint cls);

    // Typed objc_msgSend overloads (required on arm64 — never call varargs).
    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial byte* MsgSend_BytePtr(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool MsgSend_Bool_IntPtr_IntPtr(nint receiver, nint selector, nint arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Double(nint receiver, nint selector, double arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Utf8(
        nint receiver,
        nint selector,
        byte* utf8NullTerminated);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_CGRect_Ulong_Ulong_Bool(
        nint receiver,
        nint selector,
        CGRect rect,
        nuint styleMask,
        nuint backing,
        [MarshalAs(UnmanagedType.U1)] bool defer);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_CGRect(nint receiver, nint selector, CGRect rect);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_CGRect_Ulong_IntPtr_IntPtr(
        nint receiver,
        nint selector,
        CGRect rect,
        nuint options,
        nint owner,
        nint userInfo);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_OtherEvent(
        nint receiver,
        nint selector,
        ulong type,
        CGPoint location,
        ulong modifierFlags,
        double timestamp,
        nint windowNumber,
        nint context,
        short subtype,
        nint data1,
        nint data2);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_NextEvent(
        nint receiver,
        nint selector,
        ulong mask,
        nint untilDate,
        nint mode,
        [MarshalAs(UnmanagedType.U1)] bool dequeue);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr_Bool(
        nint receiver,
        nint selector,
        nint arg0,
        [MarshalAs(UnmanagedType.U1)] bool arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Bool(
        nint receiver,
        nint selector,
        [MarshalAs(UnmanagedType.U1)] bool arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Nint(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Nint_Nuint(nint receiver, nint selector, nint arg0, nuint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Double(nint receiver, nint selector, double arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool MsgSend_Bool(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool MsgSend_Bool_Nint(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial double MsgSend_Double(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial float MsgSend_Float(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint MsgSend_CGPoint(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint MsgSend_CGPoint_CGPoint_IntPtr(
        nint receiver,
        nint selector,
        CGPoint point,
        nint fromView);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGRect MsgSend_CGRect(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGRect MsgSend_CGRect_CGRect_IntPtr(nint receiver, nint selector, CGRect rect, nint view);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGRect MsgSend_CGRect_CGRect(nint receiver, nint selector, CGRect rect);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool MsgSend_Bool_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Bytes_Nuint_Ulong(
        nint receiver,
        nint selector,
        byte* bytes,
        nuint length,
        ulong encoding);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial ulong MsgSend_Ulong(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial ushort MsgSend_Ushort(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSendSuper")]
    internal static partial void MsgSendSuper_Void_CGSize(ObjcSuper* super, nint selector, CGSize size);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSendSuper")]
    internal static partial void MsgSendSuper_Void(ObjcSuper* super, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr_IntPtr(nint receiver, nint selector, nint arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(nint receiver, nint selector, nint arg0, nint arg1, nint arg2);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Nint(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Ulong(nint receiver, nint selector, ulong arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Nuint_Nuint(nint receiver, nint selector, nuint arg0, nuint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_CGPoint(nint receiver, nint selector, CGPoint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_NSRange(nint receiver, nint selector, NSRange arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Bytes_Nuint(nint receiver, nint selector, byte* bytes, nuint length);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Nint(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nuint MsgSend_Nuint(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nuint MsgSend_Nuint_Ulong(nint receiver, nint selector, ulong arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Ulong(nint receiver, nint selector, ulong arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CGSize(nint receiver, nint selector, CGSize arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CGRect(nint receiver, nint selector, CGRect arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CGRect_IntPtr_Ulong(nint receiver, nint selector, CGRect rect, nint view, ulong edge);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Ulong_IntPtr(nint receiver, nint selector, ulong options, nint block);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr_IntPtr(nint receiver, nint selector, nint arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
        nint receiver,
        nint selector,
        nint arg0,
        nint arg1,
        nint arg2,
        nint arg3);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_NSRange(nint receiver, nint selector, NSRange range);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint MsgSend_CGPoint_CGPoint(nint receiver, nint selector, CGPoint pt);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool MsgSend_Bool_Nint_IntPtrPtr(nint receiver, nint selector, nint arg0, nint* arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Nint_IntPtr_IntPtr(nint receiver, nint selector, nint arg0, nint arg1, nint arg2);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Double_IntPtr(nint receiver, nint selector, double arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Bool_IntPtr(nint receiver, nint selector, [MarshalAs(UnmanagedType.U1)] bool arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_Nint_IntPtr(nint receiver, nint selector, nint arg0, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial double MsgSend_Double_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_Nint_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CGPoint(nint receiver, nint selector, CGPoint pt);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_CGRect_Bool(nint receiver, nint selector, CGRect rect, [MarshalAs(UnmanagedType.U1)] bool display);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_Bool(nint receiver, nint selector, [MarshalAs(UnmanagedType.U1)] bool arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr_IntPtr_Bool(nint receiver, nint selector, nint arg0, nint arg1, [MarshalAs(UnmanagedType.U1)] bool arg2);

    internal static nint CreateNSString(string text)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* ptr = utf8)
        {
            nint cls = GetClass("NSString");
            return MsgSend_IntPtr_Utf8(cls, RegisterSelector("stringWithUTF8String:"), ptr);
        }
    }

    internal static string? ReadNSString(nint nsString)
    {
        if (nsString == 0)
        {
            return null;
        }

        byte* utf8Ptr = MsgSend_BytePtr(nsString, RegisterSelector("UTF8String"));
        if (utf8Ptr == null)
        {
            return null;
        }

        return Marshal.PtrToStringUTF8((nint)utf8Ptr);
    }

    internal static nint CreateNSStringFromUtf8(ReadOnlySpan<byte> utf8)
    {
        nint cls = GetClass("NSString");
        nint alloc = MsgSend_IntPtr(cls, RegisterSelector("alloc"));
        if (utf8.IsEmpty)
        {
            nint empty = MsgSend_IntPtr(alloc, RegisterSelector("init"));
            return empty != 0 ? MsgSend_IntPtr(empty, RegisterSelector("autorelease")) : 0;
        }

        fixed (byte* ptr = utf8)
        {
            nint str = MsgSend_IntPtr_Bytes_Nuint_Ulong(
                alloc,
                RegisterSelector("initWithBytes:length:encoding:"),
                ptr,
                (nuint)utf8.Length,
                4UL);
            return str != 0 ? MsgSend_IntPtr(str, RegisterSelector("autorelease")) : 0;
        }
    }
}
