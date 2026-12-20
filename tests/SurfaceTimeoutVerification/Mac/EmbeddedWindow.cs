#if EMBEDDED
using System.Runtime.InteropServices;
using Ravia.Host;

namespace Ravia.Verification.Timeout;

/// <summary>
/// Brownfield macOS AppKit demo launched via <c>--embedded-view</c>: creates a native <c>NSWindow</c>
/// hosting a native AppKit <c>NSTextField</c> above a live <see cref="RaviaView"/> (<see cref="RecoveryRoot"/>),
/// proving native/Ravia focus handoff, dead-key/IME input, non-zero subview hit-testing, and 0.0% idle CPU.
/// </summary>
internal static unsafe partial class EmbeddedWindow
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

    public static int Run(bool twoPanels)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("--embedded-view requires macOS AppKit.");
            return 1;
        }

        _ = NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
        nint pool = AutoreleasePoolPush();
        nint window = 0, closeDelegate = 0, textField = 0;
        try
        {
            nint nsApp = MsgSend_IntPtr(GetClass("NSApplication"), RegisterSelector("sharedApplication"));
            _ = MsgSend_Bool_Nint(nsApp, RegisterSelector("setActivationPolicy:"), 0);

            nint winAlloc = MsgSend_IntPtr(GetClass("NSWindow"), RegisterSelector("alloc"));
            window = MsgSend_IntPtr_CGRect_Ulong_Ulong_Bool(
                winAlloc,
                RegisterSelector("initWithContentRect:styleMask:backing:defer:"),
                new CGRect(120, 120, twoPanels ? 1100 : 560, 620),
                WindowStyleMask,
                2,
                false);
            MsgSend_Void_Bool(window, RegisterSelector("setReleasedWhenClosed:"), false);
            closeDelegate = CreateCloseDelegate();
            MsgSend_Void_IntPtr(window, RegisterSelector("setDelegate:"), closeDelegate);
            MsgSend_Void_IntPtr(window, RegisterSelector("setTitle:"), CreateNSString("Timeout verification"));

            nint contentView = MsgSend_IntPtr(window, RegisterSelector("contentView"));

            // Native AppKit NSTextField at top of the window to verify native <-> Ravia focus handoff.
            nint tfAlloc = MsgSend_IntPtr(GetClass("NSTextField"), RegisterSelector("alloc"));
            textField = MsgSend_IntPtr_CGRect(tfAlloc, RegisterSelector("initWithFrame:"), new CGRect(20, 568, 520, 28));
            MsgSend_Void_IntPtr(textField, RegisterSelector("setPlaceholderString:"), CreateNSString("Native AppKit NSTextField — click here or in RaviaView below"));
            MsgSend_Void_IntPtr(contentView, RegisterSelector("addSubview:"), textField);

            using RaviaView raviaView = RaviaView.Create<RecoveryRoot>(
                logicalWidth: 520f,
                logicalHeight: 532f,
                options: new RaviaViewOptions(EnableNativeHostUnderlay: true));
            raviaView.SetFrame(20f, 20f, 520f, 532f);
            raviaView.AttachToSuperview(contentView);

            using RaviaView? sibling = twoPanels
                ? RaviaView.Create<RecoveryRoot>(520f, 532f, options: new RaviaViewOptions(EnableNativeHostUnderlay: true))
                : null;
            sibling?.SetFrame(560, 20, 520, 532);
            sibling?.AttachToSuperview(contentView);
            MsgSend_Void_IntPtr(window, RegisterSelector("makeKeyAndOrderFront:"), 0);
            MsgSend_Void_Bool(nsApp, RegisterSelector("activateIgnoringOtherApps:"), true);
            try
            {
                MsgSend_Void(nsApp, RegisterSelector("run"));
            }
            finally
            {
                sibling?.Pause();
                sibling?.DetachFromSuperview();
                raviaView.Pause();
                raviaView.DetachFromSuperview();
            }
            return 0;
        }
        finally
        {
            MsgSend_Void_IntPtr(window, RegisterSelector("setDelegate:"), 0);
            MsgSend_Void(textField, RegisterSelector("release"));
            MsgSend_Void(closeDelegate, RegisterSelector("release"));
            MsgSend_Void(window, RegisterSelector("release"));
            AutoreleasePoolPop(pool);
        }
    }

    private static nint CreateCloseDelegate()
    {
        nint cls = AllocateClass(GetClass("NSObject"), "RaviaTimeoutWindowDelegate", 0);
        if (cls == 0 || !AddMethod(cls, RegisterSelector("windowWillClose:"), &StopLoop, "v@:@"))
            throw new InvalidOperationException("Cannot register fixture window delegate.");
        RegisterClass(cls);
        return MsgSend_IntPtr(cls, RegisterSelector("new"));
    }

    [UnmanagedCallersOnly]
    private static void StopLoop(nint self, nint command, nint notification)
    {
        nint app = MsgSend_IntPtr(GetClass("NSApplication"), RegisterSelector("sharedApplication"));
        MsgSend_Void_IntPtr(app, RegisterSelector("stop:"), self);
    }

    [LibraryImport(LibObjc, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint AllocateClass(nint parent, string name, nuint bytes);

    [LibraryImport(LibObjc, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool AddMethod(nint cls, nint selector, delegate* unmanaged<nint, nint, nint, void> imp, string types);

    [LibraryImport(LibObjc, EntryPoint = "objc_registerClassPair")]
    private static partial void RegisterClass(nint cls);

    internal static void Reattach(RaviaView panel, nint content)
    {
        panel.Pause();
        panel.DetachFromSuperview();
        panel.SetFrame(20, 20, 0, 0);
        panel.AttachToSuperview(content);
        panel.SetFrame(20, 20, 520, 532);
        panel.Resume();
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
#endif
