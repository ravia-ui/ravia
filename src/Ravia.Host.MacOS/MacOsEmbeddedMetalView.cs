using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

[ExcludeFromCodeCoverage]
internal static class MacOsEmbeddedViewRegistry
{
    private static readonly Lock s_lock = new();
    private static readonly Dictionary<nint, MacOsEmbeddedMetalView> s_views = new();

    public static void Register(nint viewHandle, MacOsEmbeddedMetalView instance)
    {
        lock (s_lock)
        {
            s_views[viewHandle] = instance;
        }
    }

    public static void Unregister(nint viewHandle)
    {
        lock (s_lock)
        {
            _ = s_views.Remove(viewHandle);
        }
    }

    public static bool TryGet(nint viewHandle, [MaybeNullWhen(false)] out MacOsEmbeddedMetalView instance)
    {
        lock (s_lock)
        {
            return s_views.TryGetValue(viewHandle, out instance);
        }
    }
}

/// <summary>
/// Dedicated Objective-C <c>NSView</c> subclass (<c>"RaviaEmbeddedMetalView"</c>) backing brownfield
/// macOS <see cref="RaviaView"/> instances with isolated <see cref="MacOsEmbeddedViewRegistry"/> dispatch,
/// sibling <c>_underlayLayer</c>/<c>_metalLayer</c> hierarchy, subview coordinate conversion + Y-flip,
/// <c>NSTrackingArea</c>, full <c>NSTextInputClient</c> IME, first-responder handoff, and
/// <c>NSRunLoopCommonModes</c> demand-driven scheduling at 0.0% idle CPU.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe partial class MacOsEmbeddedMetalView : IDisposable
{
    private const string LibObjc = "/usr/lib/libobjc.A.dylib";
    private const ulong NsEventModifierFlagShift = 1UL << 17;
    private const ulong NsEventModifierFlagControl = 1UL << 18;
    private const ulong NsEventModifierFlagOption = 1UL << 19;
    private const ulong NsEventModifierFlagCommand = 1UL << 20;
    private const nuint NsTrackingOptions = 0x01 | 0x02 | 0x20 | 0x200; // EnteredExited | MouseMoved | ActiveInKeyWindow | InVisibleRect
    private const nint NsViewLayerContentsRedrawDuringViewResize = 2;
    private const float DiscreteScrollLineScale = 40f;

    private static readonly Lock s_classLock = new();
    private static nint s_viewClass;

    private readonly nint _view;
    private readonly nint _rootLayer;
    private readonly nint _underlayLayer;
    private readonly nint _metalLayer;
    private readonly nint _trackingArea;
    private readonly nint _commonModeStr;
    private readonly nint _commonModesArray;
    private readonly nint _selLocationInWindow;
    private readonly nint _selConvertPointFromView;
    private readonly nint _selBounds;
    private readonly nint _selFrame;
    private readonly nint _selSetFrame;
    private readonly nint _selWindow;
    private readonly nint _selFirstResponder;
    private readonly nint _selBackingScaleFactor;
    private readonly nint _selSetContentsScale;
    private readonly nint _selModifierFlags;
    private readonly nint _selKeyCode;
    private readonly nint _selIsARepeat;
    private readonly nint _selCharacters;
    private readonly nint _selUtf8String;
    private readonly nint _selHasPreciseScrollingDeltas;
    private readonly nint _selScrollingDeltaX;
    private readonly nint _selScrollingDeltaY;
    private readonly nint _selPhase;
    private readonly nint _selMomentumPhase;
    private readonly nint _selMakeFirstResponder;
    private readonly nint _selPerformOnMainThread;
    private readonly nint _selDrainWakeup;
    private readonly nint _selAnimationTick;
    private readonly nint _selInvalidate;
    private readonly nint _selSetOpaque;
    private readonly nint _selRetain;
    private readonly nint _selRelease;
    private readonly nint _selRespondsToSelector;
    private readonly nint _selDisplayLinkWithTarget;
    private readonly nint _selAddToRunLoopForMode;
    private readonly nint _selMainRunLoop;
    private readonly nint _selAddTimerForMode;

    private readonly Action<ViewportMetrics> _onResize;
    private readonly Action<bool> _onWindowAttachedChanged;
    private readonly Action<bool> _onVisibilityChanged;
    private readonly Action _onStepFrame;
    private readonly Action<float> _onAnimationTick;
    private readonly Func<bool> _needsAnimationTimer;
    private FrameLoopController? _controller;

    private readonly Lock _wakeupLock = new();
    private nint _animationTimer;
    private long _lastTickTimestamp;
    private int _wakeupPending;
    private int _disposedFlag;

    public MacOsEmbeddedMetalView(
        float logicalWidth,
        float logicalHeight,
        Action<ViewportMetrics> onResize,
        Action<bool> onWindowAttachedChanged,
        Action<bool> onVisibilityChanged,
        Action onStepFrame,
        Action<float> onAnimationTick,
        Func<bool> needsAnimationTimer)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        EnsureClassRegistered();

        _onResize = onResize;
        _onWindowAttachedChanged = onWindowAttachedChanged;
        _onVisibilityChanged = onVisibilityChanged;
        _onStepFrame = onStepFrame;
        _onAnimationTick = onAnimationTick;
        _needsAnimationTimer = needsAnimationTimer;

        _selLocationInWindow = ObjCRuntime.RegisterSelector("locationInWindow");
        _selConvertPointFromView = ObjCRuntime.RegisterSelector("convertPoint:fromView:");
        _selBounds = ObjCRuntime.RegisterSelector("bounds");
        _selFrame = ObjCRuntime.RegisterSelector("frame");
        _selSetFrame = ObjCRuntime.RegisterSelector("setFrame:");
        _selWindow = ObjCRuntime.RegisterSelector("window");
        _selFirstResponder = ObjCRuntime.RegisterSelector("firstResponder");
        _selBackingScaleFactor = ObjCRuntime.RegisterSelector("backingScaleFactor");
        _selSetContentsScale = ObjCRuntime.RegisterSelector("setContentsScale:");
        _selModifierFlags = ObjCRuntime.RegisterSelector("modifierFlags");
        _selKeyCode = ObjCRuntime.RegisterSelector("keyCode");
        _selIsARepeat = ObjCRuntime.RegisterSelector("isARepeat");
        _selCharacters = ObjCRuntime.RegisterSelector("characters");
        _selUtf8String = ObjCRuntime.RegisterSelector("UTF8String");
        _selHasPreciseScrollingDeltas = ObjCRuntime.RegisterSelector("hasPreciseScrollingDeltas");
        _selScrollingDeltaX = ObjCRuntime.RegisterSelector("scrollingDeltaX");
        _selScrollingDeltaY = ObjCRuntime.RegisterSelector("scrollingDeltaY");
        _selPhase = ObjCRuntime.RegisterSelector("phase");
        _selMomentumPhase = ObjCRuntime.RegisterSelector("momentumPhase");
        _selMakeFirstResponder = ObjCRuntime.RegisterSelector("makeFirstResponder:");
        _selPerformOnMainThread = ObjCRuntime.RegisterSelector("performSelectorOnMainThread:withObject:waitUntilDone:modes:");
        _selDrainWakeup = ObjCRuntime.RegisterSelector("raviaEmbeddedDrainWakeup:");
        _selAnimationTick = ObjCRuntime.RegisterSelector("raviaEmbeddedAnimationTick:");
        _selInvalidate = ObjCRuntime.RegisterSelector("invalidate");
        _selSetOpaque = ObjCRuntime.RegisterSelector("setOpaque:");
        _selRetain = ObjCRuntime.RegisterSelector("retain");
        _selRelease = ObjCRuntime.RegisterSelector("release");
        _selRespondsToSelector = ObjCRuntime.RegisterSelector("respondsToSelector:");
        _selDisplayLinkWithTarget = ObjCRuntime.RegisterSelector("displayLinkWithTarget:selector:");
        _selAddToRunLoopForMode = ObjCRuntime.RegisterSelector("addToRunLoop:forMode:");
        _selMainRunLoop = ObjCRuntime.RegisterSelector("mainRunLoop");
        _selAddTimerForMode = ObjCRuntime.RegisterSelector("addTimer:forMode:");

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            InitializeImeSelectors();

            var rect = new ObjCRuntime.CGRect(0, 0, Math.Max(0, logicalWidth), Math.Max(0, logicalHeight));
            nint alloc = ObjCRuntime.MsgSend_IntPtr(s_viewClass, ObjCRuntime.RegisterSelector("alloc"));
            _view = ObjCRuntime.MsgSend_IntPtr_CGRect(alloc, ObjCRuntime.RegisterSelector("initWithFrame:"), rect);
            ObjCRuntime.MsgSend_Void_Bool(_view, ObjCRuntime.RegisterSelector("setWantsLayer:"), true);
            ObjCRuntime.MsgSend_Void_Nint(_view, ObjCRuntime.RegisterSelector("setLayerContentsRedrawPolicy:"), NsViewLayerContentsRedrawDuringViewResize);

            nint trackingCls = ObjCRuntime.GetClass("NSTrackingArea");
            nint allocTrack = ObjCRuntime.MsgSend_IntPtr(trackingCls, ObjCRuntime.RegisterSelector("alloc"));
            _trackingArea = ObjCRuntime.MsgSend_IntPtr_CGRect_Ulong_IntPtr_IntPtr(
                allocTrack,
                ObjCRuntime.RegisterSelector("initWithRect:options:owner:userInfo:"),
                default,
                NsTrackingOptions,
                _view,
                0);
            if (_trackingArea != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_view, ObjCRuntime.RegisterSelector("addTrackingArea:"), _trackingArea);
            }

            // Plain root CALayer with sibling _underlayLayer (z=0) and _metalLayer (z=1).
            _rootLayer = ObjCRuntime.MsgSend_IntPtr(_view, ObjCRuntime.RegisterSelector("layer"));
            nint caLayerCls = ObjCRuntime.GetClass("CALayer");
            nint caMetalLayerCls = ObjCRuntime.GetClass("CAMetalLayer");
            nint selLayer = ObjCRuntime.RegisterSelector("layer");
            nint selAddSublayer = ObjCRuntime.RegisterSelector("addSublayer:");
            nint selSetZPosition = ObjCRuntime.RegisterSelector("setZPosition:");
            nint selSetMasksToBounds = ObjCRuntime.RegisterSelector("setMasksToBounds:");

            _underlayLayer = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.MsgSend_IntPtr(caLayerCls, selLayer), _selRetain);
            ObjCRuntime.MsgSend_Void_Double(_underlayLayer, selSetZPosition, 0.0);
            ObjCRuntime.MsgSend_Void_Bool(_underlayLayer, selSetMasksToBounds, true);
            ObjCRuntime.MsgSend_Void_CGRect(_underlayLayer, _selSetFrame, rect);
            ObjCRuntime.MsgSend_Void_IntPtr(_rootLayer, selAddSublayer, _underlayLayer);

            _metalLayer = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.MsgSend_IntPtr(caMetalLayerCls, selLayer), _selRetain);
            ObjCRuntime.MsgSend_Void_Double(_metalLayer, selSetZPosition, 1.0);
            ObjCRuntime.MsgSend_Void_Bool(_metalLayer, _selSetOpaque, true);
            ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, ResolveScale());
            ObjCRuntime.MsgSend_Void_CGRect(_metalLayer, _selSetFrame, rect);
            ObjCRuntime.MsgSend_Void_IntPtr(_rootLayer, selAddSublayer, _metalLayer);

            // Common modes are a CoreFoundation sentinel. An equal NSString can register a private mode
            // that the main run loop never enters, stranding the first recovery display link.
            nint coreFoundation = NativeLibrary.Load("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation");
            try
            {
                nint commonMode = *(nint*)NativeLibrary.GetExport(coreFoundation, "kCFRunLoopCommonModes");
                _commonModeStr = ObjCRuntime.MsgSend_IntPtr(commonMode, _selRetain);
            }
            finally
            {
                NativeLibrary.Free(coreFoundation);
            }
            nint modesArr = _commonModeStr != 0 ? ObjCRuntime.MsgSend_IntPtr_IntPtr(_clsNSArray, _selArrayWithObject, _commonModeStr) : 0;
            _commonModesArray = modesArr != 0 ? ObjCRuntime.MsgSend_IntPtr(modesArr, _selRetain) : 0;

            InitializePreferencesObserver();
            MacOsEmbeddedViewRegistry.Register(_view, this);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void AttachController(FrameLoopController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        _controller = controller;
        _imeTarget = controller;
    }

    public nint ViewHandle => _view;

    public nint MetalLayerHandle => _metalLayer;

    public nint UnderlayLayerHandle => _underlayLayer;

    public nint WindowHandle => _view != 0 ? ObjCRuntime.MsgSend_IntPtr(_view, _selWindow) : 0;

    public void SetFrame(float x, float y, float logicalWidth, float logicalHeight)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            var rect = new ObjCRuntime.CGRect(x, y, Math.Max(0, logicalWidth), Math.Max(0, logicalHeight));
            ObjCRuntime.MsgSend_Void_CGRect(_view, _selSetFrame, rect);
            SyncLayerFramesAndNotifyResize();
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void AttachToSuperview(nint superviewHandle)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || superviewHandle == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            ObjCRuntime.MsgSend_Void_IntPtr(superviewHandle, ObjCRuntime.RegisterSelector("addSubview:"), _view);
            SyncLayerFramesAndNotifyResize();
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void DetachFromSuperview()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            StopAnimationTimer();
            ObjCRuntime.MsgSend_Void(_view, ObjCRuntime.RegisterSelector("removeFromSuperview"));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void SetMetalLayerOpaque(bool opaque)
    {
        if (Volatile.Read(ref _disposedFlag) == 0 && _metalLayer != 0)
        {
            ObjCRuntime.MsgSend_Void_Bool(_metalLayer, _selSetOpaque, opaque);
        }
    }

    public ViewportMetrics QueryCurrentMetrics()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return default;
        }

        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        float scale = (float)ResolveScale();
        if (bounds.Size.Width <= 0 || bounds.Size.Height <= 0)
            return new ViewportMetrics(0, 0, (float)scale, 0, 0);
        return ViewportMetrics.FromLogical(
            MathF.Max(0f, (float)bounds.Size.Width),
            MathF.Max(0f, (float)bounds.Size.Height),
            scale,
            initialModality: InputModality.Pointer);
    }

    public void PostWakeup()
    {
        lock (_wakeupLock)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || _commonModesArray == 0)
            {
                return;
            }

            if (Interlocked.Exchange(ref _wakeupPending, 1) != 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                MsgSend_Void_IntPtr_IntPtr_Bool_IntPtr(_view, _selPerformOnMainThread, _selDrainWakeup, 0, false, _commonModesArray);
            }
            catch
            {
                Volatile.Write(ref _wakeupPending, 0);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    private bool _delayWake;

    internal void RequestRecovery(long ticket, long due)
    {
        if (_controller?.Recovery.Ticket != ticket) return;
        StopAnimationTimer();
        SyncAnimationTimer();
    }

    public void SyncAnimationTimer()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            StopAnimationTimer();
            return;
        }

        if (_needsAnimationTimer() || _controller?.Recovery.Ticket is > 0)
        {
            StartAnimationTimer();
        }
        else
        {
            StopAnimationTimer();
        }
    }

    public void StopAnimationTimer()
    {
        nint timer = _animationTimer;
        if (timer != 0)
        {
            _animationTimer = 0;
            ObjCRuntime.MsgSend_Void(timer, _selInvalidate);
            ObjCRuntime.MsgSend_Void(timer, ObjCRuntime.RegisterSelector("release"));
        }
    }

    public void Dispose()
    {
        // Synchronize disposal barrier with PostWakeup() so any off-main notification thread
        // (e.g. NSProcessInfoPowerStateDidChangeNotification) finishes its non-blocking
        // performSelectorOnMainThread send before _commonModesArray and _view are released.
        lock (_wakeupLock)
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
            {
                return;
            }
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            StopAnimationTimer();
            DiscardImeMarkedText();
            ReleasePreferencesObserver();
            ObserveWindow(0);
            MacOsEmbeddedViewRegistry.Unregister(_view);
            if (_view != 0)
            {
                ObjCRuntime.MsgSend_Void(_view, ObjCRuntime.RegisterSelector("removeFromSuperview"));
            }

            if (_trackingArea != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_view, ObjCRuntime.RegisterSelector("removeTrackingArea:"), _trackingArea);
                ObjCRuntime.MsgSend_Void(_trackingArea, ObjCRuntime.RegisterSelector("release"));
            }

            if (_metalLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(_metalLayer, ObjCRuntime.RegisterSelector("removeFromSuperlayer"));
                ObjCRuntime.MsgSend_Void(_metalLayer, ObjCRuntime.RegisterSelector("release"));
            }

            if (_underlayLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(_underlayLayer, ObjCRuntime.RegisterSelector("removeFromSuperlayer"));
                ObjCRuntime.MsgSend_Void(_underlayLayer, ObjCRuntime.RegisterSelector("release"));
            }

            if (_commonModesArray != 0)
            {
                ObjCRuntime.MsgSend_Void(_commonModesArray, _selRelease);
            }

            if (_commonModeStr != 0)
            {
                ObjCRuntime.MsgSend_Void(_commonModeStr, _selRelease);
            }

            ReleaseImeResources();
            if (_view != 0)
            {
                ObjCRuntime.MsgSend_Void(_view, _selRelease);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void StartAnimationTimer()
    {
        if (_animationTimer != 0 || Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || _commonModeStr == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint mainRunLoop = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.GetClass("NSRunLoop"), _selMainRunLoop);
            if (mainRunLoop == 0)
            {
                return;
            }

            // macOS 14+ native ProMotion-aware CADisplayLink attached to NSView; fall back to NSTimer on macOS 13.
            int delay = _controller?.Recovery.DelayMilliseconds ?? 0;
            _delayWake = delay > 0;
            if (!_delayWake && ObjCRuntime.MsgSend_Bool_IntPtr(_view, _selRespondsToSelector, _selDisplayLinkWithTarget))
            {
                nint displayLink = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr(_view, _selDisplayLinkWithTarget, _view, _selAnimationTick);
                if (displayLink != 0)
                {
                    _animationTimer = ObjCRuntime.MsgSend_IntPtr(displayLink, _selRetain);
                    _lastTickTimestamp = Stopwatch.GetTimestamp();
                    ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(_animationTimer, _selAddToRunLoopForMode, mainRunLoop, _commonModeStr);
                    return;
                }
            }

            nint timerCls = ObjCRuntime.GetClass("NSTimer");
            nint selTimer = ObjCRuntime.RegisterSelector("timerWithTimeInterval:target:selector:userInfo:repeats:");
            nint timer = MsgSend_IntPtr_Double_IntPtr_IntPtr_IntPtr_Bool(timerCls, selTimer, _delayWake ? delay / 1000.0 : 1.0 / 120.0, _view, _selAnimationTick, 0, !_delayWake);
            if (timer == 0)
            {
                return;
            }

            _animationTimer = ObjCRuntime.MsgSend_IntPtr(timer, _selRetain);
            _lastTickTimestamp = Stopwatch.GetTimestamp();
            ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(mainRunLoop, _selAddTimerForMode, _animationTimer, _commonModeStr);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private double ResolveScale()
    {
        nint win = WindowHandle;
        double scale = win != 0 ? ObjCRuntime.MsgSend_Double(win, _selBackingScaleFactor) : 0.0;
        if (scale <= 0.0 || !double.IsFinite(scale))
        {
            nint mainScreen = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.GetClass("NSScreen"), ObjCRuntime.RegisterSelector("mainScreen"));
            scale = mainScreen != 0 ? ObjCRuntime.MsgSend_Double(mainScreen, _selBackingScaleFactor) : 1.0;
        }

        return scale > 0.0 && double.IsFinite(scale) ? scale : 1.0;
    }

    private void SyncLayerFramesAndNotifyResize()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return;
        }

        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        double scale = ResolveScale();
        ObjCRuntime.MsgSend_Void_CGRect(_underlayLayer, _selSetFrame, bounds);
        ObjCRuntime.MsgSend_Void_CGRect(_metalLayer, _selSetFrame, bounds);
        ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, scale);
        _onResize(QueryCurrentMetrics());
        SyncAnimationTimer();
    }

    private static void EnsureClassRegistered()
    {
        lock (s_classLock)
        {
            if (s_viewClass != 0)
            {
                return;
            }

            nint existing = ObjCRuntime.GetClass("RaviaEmbeddedMetalView");
            if (existing != 0)
            {
                s_viewClass = existing;
                return;
            }

            nint nsView = ObjCRuntime.GetClass("NSView");
            nint cls = ObjCRuntime.AllocateClassPair(nsView, "RaviaEmbeddedMetalView", 0);
            RegisterViewMethods(cls);
            RegisterPreferencesMethods(cls);
            RegisterImeProtocolAndMethods(cls);
            ObjCRuntime.RegisterClassPair(cls);
            s_viewClass = cls;
        }
    }

    private static void RegisterViewMethods(nint cls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, byte> acceptsFirstImp = &AcceptsFirstResponderImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> becomeFirstImp = &BecomeFirstResponderImp;
        delegate* unmanaged[Cdecl]<nint, nint, byte> resignFirstImp = &ResignFirstResponderImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> mouseDownImp = &MouseDownImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> mouseUpImp = &MouseUpImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> mouseDraggedImp = &MouseDraggedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> rightMouseDownImp = &RightMouseDownImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> rightMouseUpImp = &RightMouseUpImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> rightMouseDraggedImp = &RightMouseDraggedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> mouseMovedImp = &MouseMovedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> mouseExitedImp = &MouseExitedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> scrollWheelImp = &ScrollWheelImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint> accessibilityLabel = &AccessibilityLabelImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("accessibilityLabel"), (nint)accessibilityLabel, "@@:");
        delegate* unmanaged[Cdecl]<nint, nint, nint> accessibilityRole = &AccessibilityRoleImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("accessibilityRole"), (nint)accessibilityRole, "@@:");
        delegate* unmanaged[Cdecl]<nint, nint, byte> accessibilityPerformPress = &AccessibilityPerformPressImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("accessibilityPerformPress"), (nint)accessibilityPerformPress, "B@:");
        delegate* unmanaged[Cdecl]<nint, nint, byte> isAccessibilityElement = &IsAccessibilityElementImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("isAccessibilityElement"), (nint)isAccessibilityElement, "B@:");
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> flagsImp = &FlagsChangedImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("flagsChanged:"), (nint)flagsImp, "v@:@");
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> keyUpImp = &KeyUpImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("keyUp:"), (nint)keyUpImp, "v@:@");
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> keyDownImp = &KeyDownImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, byte> performKeyEqImp = &PerformKeyEquivalentImp;
        delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGSize, void> setFrameSizeImp = &SetFrameSizeImp;
        delegate* unmanaged[Cdecl]<nint, nint, void> backingChangedImp = &ViewDidChangeBackingPropertiesImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> keyLost = &WindowResignedImp;
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("raviaWindowResigned:"), (nint)keyLost, "v@:@");
        delegate* unmanaged[Cdecl]<nint, nint, void> movedToWindowImp = &ViewDidMoveToWindowImp;
        delegate* unmanaged[Cdecl]<nint, nint, void> didHideImp = &ViewDidHideImp;
        delegate* unmanaged[Cdecl]<nint, nint, void> didUnhideImp = &ViewDidUnhideImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> drainWakeupImp = &DrainWakeupImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> animationTickImp = &AnimationTickImp;

        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("acceptsFirstResponder"), (nint)acceptsFirstImp, "B@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("becomeFirstResponder"), (nint)becomeFirstImp, "B@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("resignFirstResponder"), (nint)resignFirstImp, "B@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("mouseDown:"), (nint)mouseDownImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("mouseUp:"), (nint)mouseUpImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("mouseDragged:"), (nint)mouseDraggedImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("rightMouseDown:"), (nint)rightMouseDownImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("rightMouseUp:"), (nint)rightMouseUpImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("rightMouseDragged:"), (nint)rightMouseDraggedImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("mouseMoved:"), (nint)mouseMovedImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("mouseExited:"), (nint)mouseExitedImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("scrollWheel:"), (nint)scrollWheelImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("keyDown:"), (nint)keyDownImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("performKeyEquivalent:"), (nint)performKeyEqImp, "B@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("setFrameSize:"), (nint)setFrameSizeImp, "v@:{CGSize=dd}");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("viewDidChangeBackingProperties"), (nint)backingChangedImp, "v@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("viewDidMoveToWindow"), (nint)movedToWindowImp, "v@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("viewDidHide"), (nint)didHideImp, "v@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("viewDidUnhide"), (nint)didUnhideImp, "v@:");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("raviaEmbeddedDrainWakeup:"), (nint)drainWakeupImp, "v@:@");
        _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("raviaEmbeddedAnimationTick:"), (nint)animationTickImp, "v@:@");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AcceptsFirstResponderImp(nint self, nint cmd) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte BecomeFirstResponderImp(nint self, nint cmd) => 1;

    private nint _observedWindow;

    private void ObserveWindow(nint window)
    {
        if (window == _observedWindow) return;
        nint center = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.GetClass("NSNotificationCenter"),
            ObjCRuntime.RegisterSelector("defaultCenter"));
        nint name = ObjCRuntime.CreateNSString("NSWindowDidResignKeyNotification");
        if (_observedWindow != 0)
        {
            ObjCRuntime.MsgSend_Void_Nint_IntPtr_IntPtr(center, ObjCRuntime.RegisterSelector("removeObserver:name:object:"),
                _view, name, _observedWindow);
            _controller?.ResetHeldInput();
        }

        _observedWindow = window;
        if (window != 0)
            ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(center, ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
                _view, ObjCRuntime.RegisterSelector("raviaWindowResigned:"), name, window);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowResignedImp(nint self, nint cmd, nint notification)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view))
                view._controller?.ResetHeldInput();
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ResignFirstResponderImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view))
            {
                if (view._controller is { InputBlocked: false } loop) loop.HandleWindowResignKey();
                view.DiscardImeMarkedText();
                view._onStepFrame();
                view.SyncAnimationTimer();
            }
        }
        catch
        {
        }

        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetFrameSizeImp(nint self, nint cmd, ObjCRuntime.CGSize size)
    {
        try
        {
            var sup = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = ObjCRuntime.ClassGetSuperclass(s_viewClass) };
            ObjCRuntime.MsgSendSuper_Void_CGSize(&sup, cmd, size);
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v.SyncLayerFramesAndNotifyResize();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidChangeBackingPropertiesImp(nint self, nint cmd)
    {
        try
        {
            var sup = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = ObjCRuntime.ClassGetSuperclass(s_viewClass) };
            ObjCRuntime.MsgSendSuper_Void(&sup, cmd);
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v.SyncLayerFramesAndNotifyResize();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidMoveToWindowImp(nint self, nint cmd)
    {
        try
        {
            var sup = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = ObjCRuntime.ClassGetSuperclass(s_viewClass) };
            ObjCRuntime.MsgSendSuper_Void(&sup, cmd);
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                if (v._observedWindow != 0 && v.WindowHandle != 0 && v._observedWindow != v.WindowHandle)
                    v._onWindowAttachedChanged(false);
                v.ObserveWindow(v.WindowHandle);
                bool attached = v.WindowHandle != 0;
                v._onWindowAttachedChanged(attached);
                if (attached)
                {
                    v.NotifyAccessibilityPreferencesChangedFromAppKit();
                    v.SyncLayerFramesAndNotifyResize();
                }
                else
                {
                    v.StopAnimationTimer();
                }
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidHideImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v.StopAnimationTimer();
                v._onVisibilityChanged(false);
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidUnhideImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v._onVisibilityChanged(true);
                v.SyncAnimationTimer();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DrainWakeupImp(nint self, nint cmd, nint arg)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                Interlocked.Exchange(ref v._wakeupPending, 0);
                v.DrainPendingPreferencesRefresh();
                v._onStepFrame();
                v.SyncAnimationTimer();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AnimationTickImp(nint self, nint cmd, nint timer)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                if (timer != v._animationTimer) return;
                if (v._controller is { } controller && controller.Recovery.Ticket is > 0 and var ticket)
                {
                    bool delayed = v._delayWake;
                    v.StopAnimationTimer();
                    if (!delayed)
                    {
                        controller.StepScheduledFrame(ticket);
                        if (controller.IsDirty) v.PostWakeup();
                    }
                    v.SyncAnimationTimer();
                    return;
                }

                long now = Stopwatch.GetTimestamp();
                float dt = v._lastTickTimestamp != 0
                    ? Math.Clamp((float)((now - v._lastTickTimestamp) / (double)Stopwatch.Frequency), 0.001f, 0.05f)
                    : 1f / 60f;
                v._lastTickTimestamp = now;
                v._onAnimationTick(dt);
                v._onStepFrame();
                if (!v._needsAnimationTimer() && v._controller?.Recovery.Ticket is not > 0)
                {
                    v.StopAnimationTimer();
                }
            }
        }
        catch
        {
        }
    }

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial void MsgSend_Void_IntPtr_IntPtr_Bool_IntPtr(
        nint receiver,
        nint selector,
        nint selArg,
        nint objArg,
        [MarshalAs(UnmanagedType.U1)] bool waitUntilDone,
        nint modesArray);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_Double_IntPtr_IntPtr_IntPtr_Bool(
        nint receiver,
        nint selector,
        double interval,
        nint target,
        nint actionSel,
        nint userInfo,
        [MarshalAs(UnmanagedType.U1)] bool repeats);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte IsAccessibilityElementImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) &&
                view._controller is { IsSurfaceIsolated: true } loop) return 1;
            nint implementation = ObjCRuntime.MsgSend_IntPtr_IntPtr(ObjCRuntime.ClassGetSuperclass(s_viewClass),
                ObjCRuntime.RegisterSelector("instanceMethodForSelector:"), cmd);
            if (implementation == 0) return 0;
            return ((delegate* unmanaged[Cdecl]<nint, nint, byte>)implementation)(self, cmd);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AccessibilityPerformPressImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) &&
                view._controller is { IsSurfaceIsolated: true } loop) return loop.RequestSurfaceProbe() ? (byte)1 : (byte)0;
            nint implementation = ObjCRuntime.MsgSend_IntPtr_IntPtr(ObjCRuntime.ClassGetSuperclass(s_viewClass),
                ObjCRuntime.RegisterSelector("instanceMethodForSelector:"), cmd);
            if (implementation == 0) return 0;
            return ((delegate* unmanaged[Cdecl]<nint, nint, byte>)implementation)(self, cmd);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AccessibilityRoleImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) &&
                view._controller is { IsSurfaceIsolated: true } loop) return ObjCRuntime.CreateNSString("AXButton");
            nint implementation = ObjCRuntime.MsgSend_IntPtr_IntPtr(ObjCRuntime.ClassGetSuperclass(s_viewClass),
                ObjCRuntime.RegisterSelector("instanceMethodForSelector:"), cmd);
            if (implementation == 0) return 0;
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)implementation)(self, cmd);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AccessibilityLabelImp(nint self, nint cmd)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) &&
                view._controller is { IsSurfaceIsolated: true } loop) return ObjCRuntime.CreateNSString("Retry display");
            nint implementation = ObjCRuntime.MsgSend_IntPtr_IntPtr(ObjCRuntime.ClassGetSuperclass(s_viewClass),
                ObjCRuntime.RegisterSelector("instanceMethodForSelector:"), cmd);
            if (implementation == 0) return 0;
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)implementation)(self, cmd);
        }
        catch { return 0; }
    }
}
