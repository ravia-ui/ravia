using System.Runtime.InteropServices;
using Ravia.Host;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// Brownfield macOS AppKit demo launched via <c>--embedded-view</c>: creates a native <c>NSWindow</c>
/// hosting a native AppKit <c>NSTextField</c> above a live <see cref="RaviaView"/> (<see cref="EmbeddedWidget"/>),
/// proving native/Ravia focus handoff, dead-key/IME input, non-zero subview hit-testing, and 0.0% idle CPU.
/// </summary>
internal static unsafe partial class EmbeddedMacDemo
{
    private const string LibObjc = "/usr/lib/libobjc.A.dylib";
    private const nuint WindowStyleMask = 1 | 2 | 4 | 8; // Titled | Closable | Miniaturizable | Resizable

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGPoint(double x, double y)
    {
        public readonly double X = x;
        public readonly double Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGSize(double width, double height)
    {
        public readonly double Width = width;
        public readonly double Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGRect(double x, double y, double width, double height)
    {
        public readonly CGPoint Origin = new(x, y);
        public readonly CGSize Size = new(width, height);
    }

    public static int Run()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("--embedded-view requires macOS AppKit.");
            return 1;
        }

        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
        nint pool = AutoreleasePoolPush();
        try
        {
            nint nsApp = MsgSend_IntPtr(GetClass("NSApplication"), RegisterSelector("sharedApplication"));
            _ = MsgSend_Bool_Nint(nsApp, RegisterSelector("setActivationPolicy:"), 0);

            nint winAlloc = MsgSend_IntPtr(GetClass("NSWindow"), RegisterSelector("alloc"));
            nint window = MsgSend_IntPtr_CGRect_Ulong_Ulong_Bool(
                winAlloc,
                RegisterSelector("initWithContentRect:styleMask:backing:defer:"),
                new CGRect(120, 120, 560, 420),
                WindowStyleMask,
                2,
                false);
            MsgSend_Void_IntPtr(window, RegisterSelector("setTitle:"), CreateNSString("Ravia Brownfield Add-to-App Demo (AppKit + RaviaView)"));

            nint contentView = MsgSend_IntPtr(window, RegisterSelector("contentView"));

            // Native AppKit NSTextField at top of the window to verify native <-> Ravia focus handoff.
            nint tfAlloc = MsgSend_IntPtr(GetClass("NSTextField"), RegisterSelector("alloc"));
            nint textField = MsgSend_IntPtr_CGRect(tfAlloc, RegisterSelector("initWithFrame:"), new CGRect(20, 368, 520, 28));
            MsgSend_Void_IntPtr(textField, RegisterSelector("setPlaceholderString:"), CreateNSString("Native AppKit NSTextField — click here or in RaviaView below"));
            MsgSend_Void_IntPtr(contentView, RegisterSelector("addSubview:"), textField);

            using RaviaView raviaView = RaviaView.Create<EmbeddedWidget>(
                logicalWidth: 520f,
                logicalHeight: 332f,
                configure: static b => b.UseTheme(followMode: ThemeFollowMode.System),
                options: new RaviaViewOptions(MaxImageCacheBytes: 12UL * 1024 * 1024));
            raviaView.SetFrame(20f, 20f, 520f, 332f);
            raviaView.AttachToSuperview(contentView);

            MsgSend_Void_IntPtr(window, RegisterSelector("makeKeyAndOrderFront:"), 0);
            MsgSend_Void_Bool(nsApp, RegisterSelector("activateIgnoringOtherApps:"), true);
            MsgSend_Void(nsApp, RegisterSelector("run"));
            return 0;
        }
        finally
        {
            AutoreleasePoolPop(pool);
        }
    }

    private static nint CreateNSString(string text)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* ptr = utf8)
        {
            return MsgSend_IntPtr_Utf8(GetClass("NSString"), RegisterSelector("stringWithUTF8String:"), ptr);
        }
    }

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint AutoreleasePoolPush();

    [LibraryImport(LibObjc, EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void AutoreleasePoolPop(nint pool);

    [LibraryImport(LibObjc, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(LibObjc, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_CGRect(nint receiver, nint selector, CGRect rect);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_CGRect_Ulong_Ulong_Bool(
        nint receiver,
        nint selector,
        CGRect rect,
        nuint styleMask,
        nuint backing,
        [MarshalAs(UnmanagedType.U1)] bool defer);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_Utf8(nint receiver, nint selector, byte* utf8);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool MsgSend_Bool_Nint(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_IntPtr(nint receiver, nint selector, nint arg0);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_Bool(nint receiver, nint selector, [MarshalAs(UnmanagedType.U1)] bool arg0);
}
