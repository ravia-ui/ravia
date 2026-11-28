using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Thin raw macOS AppKit + <c>CAMetalLayer</c> window host with per-turn autorelease pools,
/// 0.0% idle CPU sleep, and synchronous 120 Hz modal live-resize callbacks.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class MacOsWindowBackend : INativeWindowBackend
{
    private const ulong NsEventMaskAny = ulong.MaxValue;
    private const ulong NsEventTypeKeyDown = 10;
    private const ulong NsEventModifierFlagControl = 1UL << 18;
    private const ulong NsEventModifierFlagCommand = 1UL << 20;
    private const nuint NsWindowStyleMask = (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3); // Titled|Closable|Miniaturizable|Resizable
    private const nuint NsBackingStoreBuffered = 2;
    private const nint NsApplicationActivationPolicyRegular = 0;
    private const nint NsViewLayerContentsRedrawDuringViewResize = 2;

    private static bool s_classesRegistered;
    private static nint s_nsViewClass;
    private static MacOsWindowBackend? s_activeInstance;

    private readonly nint _nsApp;
    private readonly nint _window;
    private readonly nint _view;
    private readonly nint _delegate;
    private readonly nint _metalLayer;
    private readonly nint _defaultRunLoopMode;

    private readonly nint _selNextEvent;
    private readonly nint _selSendEvent;
    private readonly nint _selUpdateWindows;
    private readonly nint _selDistantFuture;
    private readonly nint _selDateWithInterval;
    private readonly nint _selType;
    private readonly nint _selModifierFlags;
    private readonly nint _selKeyCode;
    private readonly nint _selBounds;
    private readonly nint _selBackingScaleFactor;
    private readonly nint _selSetContentsScale;
    private readonly nint _clsNSDate;

    private Action<ViewportMetrics>? _onResize;
    private Action<KeyCode>? _onKeyDown;
    private ViewportMetrics _metrics;
    private bool _shouldClose;
    private bool _disposed;

    public MacOsWindowBackend(WindowOptions options)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        EnsureCustomClassesRegistered();

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _clsNSDate = ObjCRuntime.GetClass("NSDate");
            _selNextEvent = ObjCRuntime.RegisterSelector("nextEventMatchingMask:untilDate:inMode:dequeue:");
            _selSendEvent = ObjCRuntime.RegisterSelector("sendEvent:");
            _selUpdateWindows = ObjCRuntime.RegisterSelector("updateWindows");
            _selDistantFuture = ObjCRuntime.RegisterSelector("distantFuture");
            _selDateWithInterval = ObjCRuntime.RegisterSelector("dateWithTimeIntervalSinceNow:");
            _selType = ObjCRuntime.RegisterSelector("type");
            _selModifierFlags = ObjCRuntime.RegisterSelector("modifierFlags");
            _selKeyCode = ObjCRuntime.RegisterSelector("keyCode");
            _selBounds = ObjCRuntime.RegisterSelector("bounds");
            _selBackingScaleFactor = ObjCRuntime.RegisterSelector("backingScaleFactor");
            _selSetContentsScale = ObjCRuntime.RegisterSelector("setContentsScale:");

            nint nsAppClass = ObjCRuntime.GetClass("NSApplication");
            _nsApp = ObjCRuntime.MsgSend_IntPtr(nsAppClass, ObjCRuntime.RegisterSelector("sharedApplication"));
            _ = ObjCRuntime.MsgSend_Bool_Nint(
                _nsApp,
                ObjCRuntime.RegisterSelector("setActivationPolicy:"),
                options.SmokeCheckMode ? 1 : NsApplicationActivationPolicyRegular);
            ObjCRuntime.MsgSend_Void(_nsApp, ObjCRuntime.RegisterSelector("finishLaunching"));

            // Retain NSDefaultRunLoopMode string for zero-alloc event pumping.
            _defaultRunLoopMode = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.CreateNSString("kCFRunLoopDefaultMode"),
                ObjCRuntime.RegisterSelector("retain"));

            var rect = new ObjCRuntime.CGRect(0, 0, options.LogicalWidth, options.LogicalHeight);
            nint nsWindowClass = ObjCRuntime.GetClass("NSWindow");
            nint allocWin = ObjCRuntime.MsgSend_IntPtr(nsWindowClass, ObjCRuntime.RegisterSelector("alloc"));
            _window = ObjCRuntime.MsgSend_IntPtr_CGRect_Ulong_Ulong_Bool(
                allocWin,
                ObjCRuntime.RegisterSelector("initWithContentRect:styleMask:backing:defer:"),
                rect,
                NsWindowStyleMask,
                NsBackingStoreBuffered,
                true);

            ObjCRuntime.MsgSend_Void_Bool(_window, ObjCRuntime.RegisterSelector("setReleasedWhenClosed:"), false);
            ObjCRuntime.MsgSend_Void_Bool(_window, ObjCRuntime.RegisterSelector("setOpaque:"), true);
            ObjCRuntime.MsgSend_Void_IntPtr(
                _window,
                ObjCRuntime.RegisterSelector("setTitle:"),
                ObjCRuntime.CreateNSString(options.Title));

            nint delegateClass = ObjCRuntime.GetClass("RaviaWindowDelegate");
            _delegate = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(delegateClass, ObjCRuntime.RegisterSelector("alloc")),
                ObjCRuntime.RegisterSelector("init"));
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("setDelegate:"), _delegate);

            nint viewClass = ObjCRuntime.GetClass("RaviaMetalView");
            nint allocView = ObjCRuntime.MsgSend_IntPtr(viewClass, ObjCRuntime.RegisterSelector("alloc"));
            _view = ObjCRuntime.MsgSend_IntPtr_CGRect(
                allocView,
                ObjCRuntime.RegisterSelector("initWithFrame:"),
                rect);

            ObjCRuntime.MsgSend_Void_Bool(_view, ObjCRuntime.RegisterSelector("setWantsLayer:"), true);
            ObjCRuntime.MsgSend_Void_Nint(
                _view,
                ObjCRuntime.RegisterSelector("setLayerContentsRedrawPolicy:"),
                NsViewLayerContentsRedrawDuringViewResize);

            _metalLayer = ObjCRuntime.MsgSend_IntPtr(_view, ObjCRuntime.RegisterSelector("layer"));
            double scale = ObjCRuntime.MsgSend_Double(_window, _selBackingScaleFactor);
            if (scale <= 0.0 || !double.IsFinite(scale))
            {
                scale = 1.0;
            }

            ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, scale);
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("setContentView:"), _view);
            ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("center"));
            if (options.SmokeCheckMode)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("orderFront:"), 0);
            }
            else
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("makeKeyAndOrderFront:"), 0);
                _ = ObjCRuntime.MsgSend_IntPtr_IntPtr(_window, ObjCRuntime.RegisterSelector("makeFirstResponder:"), _view);
                ObjCRuntime.MsgSend_Void_Bool(_nsApp, ObjCRuntime.RegisterSelector("activateIgnoringOtherApps:"), true);
            }

            _metrics = QueryCurrentMetrics();
            s_activeInstance = this;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public nint NativeSurfaceHandle => _metalLayer;

    public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.CoreAnimationLayer;

    public ViewportMetrics CurrentMetrics => _metrics;

    public bool ShouldClose => _shouldClose;

    public static bool IsGuiSessionAvailable()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            ObjCRuntime.EnsureFrameworksLoaded();
            if (ObjCRuntime.CGMainDisplayID() == 0)
            {
                return false;
            }

            nint sessionDict = ObjCRuntime.CGSessionCopyCurrentDictionary();
            if (sessionDict == 0)
            {
                return false;
            }

            ObjCRuntime.CFRelease(sessionDict);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown)
    {
        _onResize = onResize;
        _onKeyDown = onKeyDown;
    }

    public void WaitAndPumpEvents(double? timeoutSeconds)
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint untilDate = timeoutSeconds.HasValue
                ? ObjCRuntime.MsgSend_IntPtr_Double(_clsNSDate, _selDateWithInterval, timeoutSeconds.Value)
                : ObjCRuntime.MsgSend_IntPtr(_clsNSDate, _selDistantFuture);

            // First call blocks at 0.0% idle CPU until an OS event arrives (or timeout expires).
            nint ev = ObjCRuntime.MsgSend_NextEvent(_nsApp, _selNextEvent, NsEventMaskAny, untilDate, _defaultRunLoopMode, true);
            bool processedAny = false;
            while (ev != 0)
            {
                processedAny = true;
                DispatchEvent(ev);
                if (_shouldClose)
                {
                    break;
                }

                // Drain remaining queued events non-blocking.
                ev = ObjCRuntime.MsgSend_NextEvent(_nsApp, _selNextEvent, NsEventMaskAny, 0, _defaultRunLoopMode, true);
            }

            if (processedAny)
            {
                ObjCRuntime.MsgSend_Void(_nsApp, _selUpdateWindows);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void RequestClose()
    {
        _shouldClose = true;
    }

    public AutoreleasePoolScope EnterAutoreleasePool() => new(ObjCRuntime.AutoreleasePoolPush());

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (ReferenceEquals(s_activeInstance, this))
        {
            s_activeInstance = null;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (_window != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("setDelegate:"), 0);
                ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("close"));
                ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("release"));
            }

            if (_view != 0)
            {
                ObjCRuntime.MsgSend_Void(_view, ObjCRuntime.RegisterSelector("release"));
            }

            if (_delegate != 0)
            {
                ObjCRuntime.MsgSend_Void(_delegate, ObjCRuntime.RegisterSelector("release"));
            }

            if (_defaultRunLoopMode != 0)
            {
                ObjCRuntime.MsgSend_Void(_defaultRunLoopMode, ObjCRuntime.RegisterSelector("release"));
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void DispatchEvent(nint ev)
    {
        ulong evType = ObjCRuntime.MsgSend_Ulong(ev, _selType);
        if (evType == NsEventTypeKeyDown)
        {
            ulong mods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
            ushort keyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);

            // Cmd+Q terminates cleanly; ignore other Command/Control shortcuts so e.g. Cmd+T does not fire KeyCode.T.
            if ((mods & NsEventModifierFlagCommand) != 0 && keyCode == 12)
            {
                _shouldClose = true;
                return;
            }

            if ((mods & (NsEventModifierFlagCommand | NsEventModifierFlagControl)) == 0)
            {
                KeyCode mapped = keyCode switch
                {
                    17 => KeyCode.T,
                    12 => KeyCode.Q,
                    53 => KeyCode.Escape,
                    49 => KeyCode.Space,
                    36 => KeyCode.Enter,
                    _ => KeyCode.Unknown,
                };

                if (mapped != KeyCode.Unknown)
                {
                    _onKeyDown?.Invoke(mapped);
                    return;
                }
            }
        }

        ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
    }

    private ViewportMetrics QueryCurrentMetrics()
    {
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        double scale = ObjCRuntime.MsgSend_Double(_window, _selBackingScaleFactor);
        if (scale <= 0.0 || !double.IsFinite(scale))
        {
            scale = 1.0;
        }

        ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, scale);
        return ViewportMetrics.FromLogical((float)bounds.Size.Width, (float)bounds.Size.Height, (float)scale);
    }

    private void NotifyResizeFromAppKit()
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _metrics = QueryCurrentMetrics();
            _onResize?.Invoke(_metrics);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static void EnsureCustomClassesRegistered()
    {
        if (s_classesRegistered)
        {
            return;
        }

        nint nsObject = ObjCRuntime.GetClass("NSObject");
        nint delegateCls = ObjCRuntime.AllocateClassPair(nsObject, "RaviaWindowDelegate", 0);
        if (delegateCls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint, byte> closeImp = &WindowShouldCloseImp;
            _ = ObjCRuntime.AddMethod(
                delegateCls,
                ObjCRuntime.RegisterSelector("windowShouldClose:"),
                (nint)closeImp,
                "B@:@");
            ObjCRuntime.RegisterClassPair(delegateCls);
        }

        nint nsView = ObjCRuntime.GetClass("NSView");
        s_nsViewClass = nsView;
        nint viewCls = ObjCRuntime.AllocateClassPair(nsView, "RaviaMetalView", 0);
        if (viewCls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint> makeLayerImp = &MakeBackingLayerImp;
            delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGSize, void> setFrameImp = &SetFrameSizeImp;
            delegate* unmanaged[Cdecl]<nint, nint, void> backingPropsImp = &ViewDidChangeBackingPropertiesImp;
            delegate* unmanaged[Cdecl]<nint, nint, byte> acceptsFirstImp = &AcceptsFirstResponderImp;
            delegate* unmanaged[Cdecl]<nint, nint, nint, void> keyDownImp = &KeyDownNoOpImp;

            _ = ObjCRuntime.AddMethod(
                viewCls,
                ObjCRuntime.RegisterSelector("makeBackingLayer"),
                (nint)makeLayerImp,
                "@@:");
            _ = ObjCRuntime.AddMethod(
                viewCls,
                ObjCRuntime.RegisterSelector("setFrameSize:"),
                (nint)setFrameImp,
                "v@:{CGSize=dd}");
            _ = ObjCRuntime.AddMethod(
                viewCls,
                ObjCRuntime.RegisterSelector("viewDidChangeBackingProperties"),
                (nint)backingPropsImp,
                "v@:");
            _ = ObjCRuntime.AddMethod(
                viewCls,
                ObjCRuntime.RegisterSelector("acceptsFirstResponder"),
                (nint)acceptsFirstImp,
                "B@:");
            _ = ObjCRuntime.AddMethod(
                viewCls,
                ObjCRuntime.RegisterSelector("keyDown:"),
                (nint)keyDownImp,
                "v@:@");

            ObjCRuntime.RegisterClassPair(viewCls);
        }

        s_classesRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte WindowShouldCloseImp(nint self, nint cmd, nint sender)
    {
        _ = self;
        _ = cmd;
        _ = sender;
        try
        {
            if (s_activeInstance is not null)
            {
                s_activeInstance._shouldClose = true;
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }

        // Return NO (0) so AppKit does not destroy NSWindow/CAMetalLayer before RaviaGpuSurface is disposed.
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint MakeBackingLayerImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        try
        {
            nint layerCls = ObjCRuntime.GetClass("CAMetalLayer");
            return ObjCRuntime.MsgSend_IntPtr(layerCls, ObjCRuntime.RegisterSelector("layer"));
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetFrameSizeImp(nint self, nint cmd, ObjCRuntime.CGSize newSize)
    {
        try
        {
            // Always dispatch super to cached `NSView` class to prevent KVO isa-swizzle recursion.
            var superInfo = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = s_nsViewClass };
            ObjCRuntime.MsgSendSuper_Void_CGSize(&superInfo, cmd, newSize);
            s_activeInstance?.NotifyResizeFromAppKit();
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidChangeBackingPropertiesImp(nint self, nint cmd)
    {
        try
        {
            var superInfo = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = s_nsViewClass };
            ObjCRuntime.MsgSendSuper_Void(&superInfo, cmd);
            s_activeInstance?.NotifyResizeFromAppKit();
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AcceptsFirstResponderImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyDownNoOpImp(nint self, nint cmd, nint ev)
    {
        // Swallow unhandled key presses on firstResponder so AppKit does not invoke NSBeep().
        _ = self;
        _ = cmd;
        _ = ev;
    }
}
