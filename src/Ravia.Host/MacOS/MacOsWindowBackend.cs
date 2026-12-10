using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host.MacOS;

/// <summary>
/// Thin raw macOS AppKit + <c>CAMetalLayer</c> window host with per-turn autorelease pools,
/// 0.0% idle CPU sleep, synchronous 120 Hz modal live-resize callbacks, pointer/scroll/keyboard
/// forwarding, and thread-safe coalesced run-loop wakeups.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe partial class MacOsWindowBackend : INativeWindowBackend
{
    private const ulong NsEventMaskAny = ulong.MaxValue;
    private const nuint NsWindowStyleMask = (1 << 0) | (1 << 1) | (1 << 2) | (1 << 3); // Titled|Closable|Miniaturizable|Resizable
    private const nuint NsBackingStoreBuffered = 2;
    private const nint NsApplicationActivationPolicyRegular = 0;
    private const nint NsViewLayerContentsRedrawDuringViewResize = 2;
    private const nuint NsTrackingOptions = 0x01 | 0x04 | 0x80 | 0x200; // MouseEnteredAndExited | CursorUpdate | ActiveAlways | InVisibleRect

    private static bool s_classesRegistered;
    private static nint s_nsViewClass;
    private static MacOsWindowBackend? s_activeInstance;

    private readonly nint _nsApp;
    private readonly nint _window;
    private readonly nint _view;
    private readonly nint _delegate;
    private readonly nint _rootLayer;
    private readonly nint _underlayLayer;
    private readonly nint _metalLayer;
    private readonly nint _trackingArea;
    private readonly nint _defaultRunLoopMode;
    private nint _defaultMainMenu;
    private nint _defaultMenuActionTarget;

    private readonly nint _selNextEvent;
    private readonly nint _selSendEvent;
    private readonly nint _selPostEvent;
    private readonly nint _selUpdateWindows;
    private readonly nint _selDistantFuture;
    private readonly nint _selDateWithInterval;
    private readonly nint _selType;
    private readonly nint _selWindow;
    private readonly nint _selModifierFlags;
    private readonly nint _selKeyCode;
    private readonly nint _selClickCount;
    private readonly nint _selLocationInWindow;
    private readonly nint _selConvertPointFromView;
    private readonly nint _selHasPreciseScrollingDeltas;
    private readonly nint _selScrollingDeltaX;
    private readonly nint _selScrollingDeltaY;
    private readonly nint _selPhase;
    private readonly nint _selMomentumPhase;
    private readonly nint _selCharacters;
    private readonly nint _selUtf8String;
    private readonly nint _selOtherEvent;
    private readonly nint _selBounds;
    private readonly nint _selBackingScaleFactor;
    private readonly nint _selSetContentsScale;
    private readonly nint _selMainMenu;
    private readonly nint _selPerformKeyEquivalent;
    private readonly nint _clsNSDate;
    private readonly nint _clsNSEvent;
    private readonly int _mainThreadId;
    private readonly string _applicationTitle;
    private readonly Lock _mainThreadQueueLock = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly CancellationToken _shutdownToken;
    private Queue<Action>? _mainThreadActions;
    private int _hasPendingMainThreadActions;
    private readonly MacOsBridgeHostContext _bridgeHostContext;

    private Action<ViewportMetrics>? _onResize;
    private Func<KeyCode, KeyModifiers, bool>? _onKeyDown;
    private TextInputCallback? _onTextInput;
    private Action<PointerInputEvent>? _onPointer;
    private Action? _onWindowResignKey;
    private ViewportMetrics _metrics;
    private volatile bool _shouldClose;
    private bool _primaryPressed;
    private bool _secondaryPressed;
    private bool _ctrlSecondaryClickActive;
    private int _disposedFlag;
    private int _wakeupPending;

    public MacOsWindowBackend(WindowOptions options)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        EnsureCustomClassesRegistered();

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _clsNSDate = ObjCRuntime.GetClass("NSDate");
            _clsNSEvent = ObjCRuntime.GetClass("NSEvent");
            _selNextEvent = ObjCRuntime.RegisterSelector("nextEventMatchingMask:untilDate:inMode:dequeue:");
            _selSendEvent = ObjCRuntime.RegisterSelector("sendEvent:");
            _selPostEvent = ObjCRuntime.RegisterSelector("postEvent:atStart:");
            _selUpdateWindows = ObjCRuntime.RegisterSelector("updateWindows");
            _selDistantFuture = ObjCRuntime.RegisterSelector("distantFuture");
            _selDateWithInterval = ObjCRuntime.RegisterSelector("dateWithTimeIntervalSinceNow:");
            _selType = ObjCRuntime.RegisterSelector("type");
            _selWindow = ObjCRuntime.RegisterSelector("window");
            _selModifierFlags = ObjCRuntime.RegisterSelector("modifierFlags");
            _selKeyCode = ObjCRuntime.RegisterSelector("keyCode");
            _selClickCount = ObjCRuntime.RegisterSelector("clickCount");
            _selLocationInWindow = ObjCRuntime.RegisterSelector("locationInWindow");
            _selConvertPointFromView = ObjCRuntime.RegisterSelector("convertPoint:fromView:");
            _selHasPreciseScrollingDeltas = ObjCRuntime.RegisterSelector("hasPreciseScrollingDeltas");
            _selScrollingDeltaX = ObjCRuntime.RegisterSelector("scrollingDeltaX");
            _selScrollingDeltaY = ObjCRuntime.RegisterSelector("scrollingDeltaY");
            _selPhase = ObjCRuntime.RegisterSelector("phase");
            _selMomentumPhase = ObjCRuntime.RegisterSelector("momentumPhase");
            _selCharacters = ObjCRuntime.RegisterSelector("characters");
            _selUtf8String = ObjCRuntime.RegisterSelector("UTF8String");
            _selOtherEvent = ObjCRuntime.RegisterSelector("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:");
            _selBounds = ObjCRuntime.RegisterSelector("bounds");
            _selBackingScaleFactor = ObjCRuntime.RegisterSelector("backingScaleFactor");
            _selSetContentsScale = ObjCRuntime.RegisterSelector("setContentsScale:");
            _selMainMenu = ObjCRuntime.RegisterSelector("mainMenu");
            _selPerformKeyEquivalent = ObjCRuntime.RegisterSelector("performKeyEquivalent:");
            _mainThreadId = Environment.CurrentManagedThreadId;
            _applicationTitle = options.Title;
            _shutdownToken = _shutdownCts.Token;
            InitializeImeSelectors();
            InitializeAccessibilitySelectors();
            InitializeNativeHostSelectors();

            nint nsAppClass = ObjCRuntime.GetClass("NSApplication");
            _nsApp = ObjCRuntime.MsgSend_IntPtr(nsAppClass, ObjCRuntime.RegisterSelector("sharedApplication"));
            _appleHostHooks = new MacOsAppleHostHooks(this);
            AttachAppDelegateBeforeFinishLaunching();
            _ = ObjCRuntime.MsgSend_Bool_Nint(
                _nsApp,
                ObjCRuntime.RegisterSelector("setActivationPolicy:"),
                options.SmokeCheckMode ? 1 : NsApplicationActivationPolicyRegular);

            // Install the default macOS Application menu BEFORE finishLaunching: on modern macOS,
            // finishLaunching synthesizes a non-null NSMenu whose index-0 submenu has 0 items, which
            // would both hide Quit <AppName> Cmd+Q and make a post-launch null check skip installation.
            if (!options.SmokeCheckMode)
            {
                nint existingMainMenu = ObjCRuntime.MsgSend_IntPtr(_nsApp, _selMainMenu);
                if (ShouldInstallDefaultAppMenu(
                    options.SmokeCheckMode,
                    existingMainMenu,
                    CountApplicationSubmenuItems(existingMainMenu)))
                {
                    _defaultMenuActionTarget = Bridge.MacOsMenuBuilder.CreateActionTarget(sender =>
                    {
                        if (sender == 0 || Volatile.Read(ref _disposedFlag) != 0)
                        {
                            return;
                        }

                        long tag = ObjCRuntime.MsgSend_Nint(sender, ObjCRuntime.RegisterSelector("tag"));
                        if (tag == Bridge.MacOsMenuBar.QuitMenuItemTag)
                        {
                            RequestClose();
                        }
                    });
                    _defaultMainMenu = Bridge.MacOsMenuBar.CreateRetainedDefaultMainMenu(
                        _applicationTitle,
                        _nsApp,
                        _defaultMenuActionTarget,
                        Bridge.MacOsMenuBar.QuitMenuItemTag);
                    if (_defaultMainMenu != 0)
                    {
                        ObjCRuntime.MsgSend_Void_IntPtr(
                            _nsApp,
                            ObjCRuntime.RegisterSelector("setMainMenu:"),
                            _defaultMainMenu);
                    }
                }
            }

            ObjCRuntime.MsgSend_Void(_nsApp, ObjCRuntime.RegisterSelector("finishLaunching"));
            MarkAppFinishedLaunching();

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
            ObjCRuntime.MsgSend_Void_Bool(_window, ObjCRuntime.RegisterSelector("setAcceptsMouseMovedEvents:"), true);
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

            // Attach NSTrackingArea so NSMouseExited fires reliably when pointer leaves window content.
            nint trackingCls = ObjCRuntime.GetClass("NSTrackingArea");
            nint allocTrack = ObjCRuntime.MsgSend_IntPtr(trackingCls, ObjCRuntime.RegisterSelector("alloc"));
            _trackingArea = ObjCRuntime.MsgSend_IntPtr_CGRect_Ulong_IntPtr_IntPtr(
                allocTrack,
                ObjCRuntime.RegisterSelector("initWithRect:options:owner:userInfo:"),
                new ObjCRuntime.CGRect(0, 0, 0, 0),
                NsTrackingOptions,
                _view,
                0);
            if (_trackingArea != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_view, ObjCRuntime.RegisterSelector("addTrackingArea:"), _trackingArea);
            }

            // Sibling CoreAnimation layer hierarchy inside a plain root CALayer:
            //   rootLayer
            //     ├── _underlayLayer (zPosition = 0, masksToBounds = YES) — hosts <NativeHost> / DRM AVPlayerLayer
            //     └── _metalLayer    (zPosition = 1, opaque = YES unless underlay active) — Ravia GPU swapchain
            // Sublayers of CAMetalLayer always render in front of the Metal drawable on macOS/iOS,
            // so _underlayLayer MUST be a sibling behind _metalLayer.
            _rootLayer = ObjCRuntime.MsgSend_IntPtr(_view, ObjCRuntime.RegisterSelector("layer"));
            double scale = ObjCRuntime.MsgSend_Double(_window, _selBackingScaleFactor);
            if (scale <= 0.0 || !double.IsFinite(scale))
            {
                scale = 1.0;
            }

            nint caLayerCls = ObjCRuntime.GetClass("CALayer");
            nint caMetalLayerCls = ObjCRuntime.GetClass("CAMetalLayer");
            nint selLayer = ObjCRuntime.RegisterSelector("layer");
            nint selRetain = ObjCRuntime.RegisterSelector("retain");
            nint selAddSublayer = ObjCRuntime.RegisterSelector("addSublayer:");
            nint selSetZPosition = ObjCRuntime.RegisterSelector("setZPosition:");
            nint selSetMasksToBounds = ObjCRuntime.RegisterSelector("setMasksToBounds:");
            nint selSetOpaque = ObjCRuntime.RegisterSelector("setOpaque:");
            nint selSetFrame = ObjCRuntime.RegisterSelector("setFrame:");

            _underlayLayer = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(caLayerCls, selLayer),
                selRetain);
            ObjCRuntime.MsgSend_Void_Double(_underlayLayer, selSetZPosition, 0.0);
            ObjCRuntime.MsgSend_Void_Bool(_underlayLayer, selSetMasksToBounds, true);
            ObjCRuntime.MsgSend_Void_CGRect(_underlayLayer, selSetFrame, rect);
            ObjCRuntime.MsgSend_Void_IntPtr(_rootLayer, selAddSublayer, _underlayLayer);

            _metalLayer = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(caMetalLayerCls, selLayer),
                selRetain);
            ObjCRuntime.MsgSend_Void_Double(_metalLayer, selSetZPosition, 1.0);
            ObjCRuntime.MsgSend_Void_Bool(_metalLayer, selSetOpaque, true);
            ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, scale);
            ObjCRuntime.MsgSend_Void_CGRect(_metalLayer, selSetFrame, rect);
            ObjCRuntime.MsgSend_Void_IntPtr(_rootLayer, selAddSublayer, _metalLayer);

            _nativeHostBackend = new MacOsNativeHostBackend(this);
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
            InitM5b1Selectors();
            InitializeAccessibilityPreferencesObserver();
            _bridgeHostContext = new MacOsBridgeHostContext(this);
            s_activeInstance = this;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public IBridgeHostContext BridgeHostContext => _bridgeHostContext;

    public nint NativeSurfaceHandle => _metalLayer;

    public INativeHostBackend? NativeHostBackend => _nativeHostBackend;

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
        _onKeyDown = onKeyDown is null ? null : (key, _) => { onKeyDown(key); return true; };
        _onTextInput = null;
        _onPointer = null;
        _onWindowResignKey = null;
    }

    public void SetInputCallbacks(
        Action<ViewportMetrics>? onResize,
        Action<KeyCode, KeyModifiers>? onKeyDown,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null)
    {
        _onResize = onResize;
        _onKeyDown = onKeyDown is null ? null : (key, mods) => { onKeyDown(key, mods); return true; };
        _onTextInput = null;
        _onPointer = onPointer;
        _onWindowResignKey = onWindowResignKey;
    }

    public void SetInteractiveCallbacks(
        Action<ViewportMetrics>? onResize,
        Func<KeyCode, KeyModifiers, bool>? onKeyDown,
        TextInputCallback? onTextInput,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null)
    {
        _onResize = onResize;
        _onKeyDown = onKeyDown;
        _onTextInput = onTextInput;
        _onPointer = onPointer;
        _onWindowResignKey = onWindowResignKey;
    }

    public void WaitAndPumpEvents(double? timeoutSeconds)
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint untilDate = timeoutSeconds.HasValue
                ? ObjCRuntime.MsgSend_IntPtr_Double(_clsNSDate, _selDateWithInterval, timeoutSeconds.Value)
                : ObjCRuntime.MsgSend_IntPtr(_clsNSDate, _selDistantFuture);

            // First call blocks at 0.0% idle CPU until an OS/wakeup event arrives (or timeout expires).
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

            if (!_shouldClose)
            {
                DrainMainThreadActions();
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);

    public bool TryPostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (Volatile.Read(ref _disposedFlag) != 0 || _shouldClose)
        {
            return false;
        }

        lock (_mainThreadQueueLock)
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _shouldClose)
            {
                return false;
            }

            _mainThreadActions ??= new Queue<Action>(4);
            _mainThreadActions.Enqueue(action);
            Volatile.Write(ref _hasPendingMainThreadActions, 1);
        }

        PostWakeup();
        return true;
    }

    public void DrainMainThreadActions()
    {
        if (Volatile.Read(ref _hasPendingMainThreadActions) == 0 || _shouldClose)
        {
            return;
        }

        while (!_shouldClose && Volatile.Read(ref _disposedFlag) == 0)
        {
            Action? next = null;
            lock (_mainThreadQueueLock)
            {
                if (_mainThreadActions is not null && _mainThreadActions.Count > 0)
                {
                    next = _mainThreadActions.Dequeue();
                }

                if (_mainThreadActions is null || _mainThreadActions.Count == 0)
                {
                    Volatile.Write(ref _hasPendingMainThreadActions, 0);
                }
            }

            if (next is null)
            {
                break;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                next();
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
                // Reset coalesced wakeup flag in case next() ran a nested AppKit modal loop (e.g., NSOpenPanel.runModal).
                Interlocked.Exchange(ref _wakeupPending, 0);
            }
        }
    }

    public void RequestClose()
    {
        _shouldClose = true;
        TryCancelShutdownToken();
        PostWakeup();
    }

    public void SetContentSize(float logicalWidth, float logicalHeight)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0 ||
            !float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) ||
            logicalWidth < 1f || logicalHeight < 1f)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            var size = new ObjCRuntime.CGSize(logicalWidth, logicalHeight);
            ObjCRuntime.MsgSend_Void_CGSize(_window, ObjCRuntime.RegisterSelector("setContentSize:"), size);
            if (MathF.Abs(_metrics.LogicalWidth - logicalWidth) > 0.5f ||
                MathF.Abs(_metrics.LogicalHeight - logicalHeight) > 0.5f)
            {
                NotifyResizeFromAppKit();
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public AutoreleasePoolScope EnterAutoreleasePool() => new(ObjCRuntime.AutoreleasePoolPush());

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
        {
            return;
        }

        _shouldClose = true;
        TryCancelShutdownToken();
        lock (_mainThreadQueueLock)
        {
            _mainThreadActions?.Clear();
            Volatile.Write(ref _hasPendingMainThreadActions, 0);
        }

        if (ReferenceEquals(s_activeInstance, this))
        {
            s_activeInstance = null;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (_view != 0 && _trackingArea != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_view, ObjCRuntime.RegisterSelector("removeTrackingArea:"), _trackingArea);
                ObjCRuntime.MsgSend_Void(_trackingArea, ObjCRuntime.RegisterSelector("release"));
            }

            ReleaseAccessibilityPreferencesObserver();

            if (_window != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("setDelegate:"), 0);
                ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("close"));
                ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("release"));
            }

            ReleaseNativeHostResources();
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

            if (_view != 0)
            {
                ObjCRuntime.MsgSend_Void(_view, ObjCRuntime.RegisterSelector("release"));
            }

            if (_delegate != 0)
            {
                ObjCRuntime.MsgSend_Void(_delegate, ObjCRuntime.RegisterSelector("release"));
            }

            if (_defaultMainMenu != 0)
            {
                if (_nsApp != 0 && ObjCRuntime.MsgSend_IntPtr(_nsApp, _selMainMenu) == _defaultMainMenu)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("setMainMenu:"), 0);
                }

                ObjCRuntime.MsgSend_Void(_defaultMainMenu, ObjCRuntime.RegisterSelector("release"));
                _defaultMainMenu = 0;
            }

            if (_defaultMenuActionTarget != 0)
            {
                Bridge.MacOsMenuBuilder.ReleaseActionTarget(_defaultMenuActionTarget);
                _defaultMenuActionTarget = 0;
            }

            if (_defaultRunLoopMode != 0)
            {
                ObjCRuntime.MsgSend_Void(_defaultRunLoopMode, ObjCRuntime.RegisterSelector("release"));
            }

            ReleaseAccessibilityResources();
            ReleaseImeResources();
            ReleaseCachedCursors();
            DetachAndReleaseAppDelegate();
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    internal static bool ShouldInstallDefaultAppMenu(
        bool smokeCheckMode,
        nint existingMainMenu,
        nint existingAppSubmenuItemCount) =>
        !smokeCheckMode && (existingMainMenu == 0 || existingAppSubmenuItemCount <= 0);

    private static nint CountApplicationSubmenuItems(nint mainMenu)
    {
        if (mainMenu == 0)
        {
            return 0;
        }

        nint selNumberOfItems = ObjCRuntime.RegisterSelector("numberOfItems");
        if (ObjCRuntime.MsgSend_Nint(mainMenu, selNumberOfItems) <= 0)
        {
            return 0;
        }

        nint appItem = ObjCRuntime.MsgSend_IntPtr_Nint(
            mainMenu,
            ObjCRuntime.RegisterSelector("itemAtIndex:"),
            0);
        if (appItem == 0)
        {
            return 0;
        }

        nint subMenu = ObjCRuntime.MsgSend_IntPtr(appItem, ObjCRuntime.RegisterSelector("submenu"));
        return subMenu == 0 ? 0 : ObjCRuntime.MsgSend_Nint(subMenu, selNumberOfItems);
    }

    private void TryCancelShutdownToken()
    {
        if (!_shutdownCts.IsCancellationRequested)
        {
            _shutdownCts.Cancel();
        }
    }

    private sealed class MacOsBridgeHostContext : IBridgeHostContext
    {
        private readonly MacOsWindowBackend _owner;

        public MacOsBridgeHostContext(MacOsWindowBackend owner) => _owner = owner;

        public nint WindowHandle => Volatile.Read(ref _owner._disposedFlag) != 0 ? 0 : _owner._window;
        public nint ViewHandle => Volatile.Read(ref _owner._disposedFlag) != 0 ? 0 : _owner._view;
        public nint ApplicationHandle => Volatile.Read(ref _owner._disposedFlag) != 0 ? 0 : _owner._nsApp;
        public string ApplicationTitle => _owner._applicationTitle;
        public bool IsMainThread => Environment.CurrentManagedThreadId == _owner._mainThreadId;
        public CancellationToken ShutdownToken => _owner._shutdownToken;

        public void PostMainThreadAction(Action action) => _owner.PostMainThreadAction(action);

        public bool TryPostMainThreadAction(Action action) => _owner.TryPostMainThreadAction(action);

        public void RequestClose() => _owner.RequestClose();

        public void GetLogicalContentSize(out float width, out float height)
        {
            ViewportMetrics m = _owner._metrics;
            width = m.LogicalWidth;
            height = m.LogicalHeight;
        }

        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (_owner._appleHostHooks is TExtension appleHooks)
            {
                extension = appleHooks;
                return true;
            }

            if (_owner._appleCoordinator is TExtension deepLinkSource)
            {
                extension = deepLinkSource;
                return true;
            }

            if (_owner._externalTextureHost is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            extension = null;
            return false;
        }
    }

    private ViewportMetrics QueryCurrentMetrics()
    {
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        double scale = ObjCRuntime.MsgSend_Double(_window, _selBackingScaleFactor);
        if (scale <= 0.0 || !double.IsFinite(scale))
        {
            scale = 1.0;
        }

        SyncSiblingLayerFrames(bounds, scale);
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

    private void NotifyWindowResignKeyFromAppKit()
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _primaryPressed = false;
            _secondaryPressed = false;
            _ctrlSecondaryClickActive = false;
            _onWindowResignKey?.Invoke();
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
            delegate* unmanaged[Cdecl]<nint, nint, nint, void> resignKeyImp = &WindowDidResignKeyImp;
            _ = ObjCRuntime.AddMethod(
                delegateCls,
                ObjCRuntime.RegisterSelector("windowShouldClose:"),
                (nint)closeImp,
                "B@:@");
            _ = ObjCRuntime.AddMethod(
                delegateCls,
                ObjCRuntime.RegisterSelector("windowDidResignKey:"),
                (nint)resignKeyImp,
                "v@:@");
            RegisterPreferencesDelegateMethods(delegateCls);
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

            _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("makeBackingLayer"), (nint)makeLayerImp, "@@:");
            _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("setFrameSize:"), (nint)setFrameImp, "v@:{CGSize=dd}");
            _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("viewDidChangeBackingProperties"), (nint)backingPropsImp, "v@:");
            _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("acceptsFirstResponder"), (nint)acceptsFirstImp, "B@:");
            _ = ObjCRuntime.AddMethod(viewCls, ObjCRuntime.RegisterSelector("keyDown:"), (nint)keyDownImp, "v@:@");
            RegisterImeProtocolAndMethods(viewCls);
            RegisterAccessibilityMethods(viewCls);
            RegisterCursorUpdateMethod(viewCls);
            RegisterPreferencesViewMethods(viewCls);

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
                s_activeInstance.RequestClose();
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
    private static void WindowDidResignKeyImp(nint self, nint cmd, nint notification)
    {
        _ = self;
        _ = cmd;
        _ = notification;
        try
        {
            s_activeInstance?.NotifyWindowResignKeyFromAppKit();
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint MakeBackingLayerImp(nint self, nint cmd)
    {
        _ = self;
        _ = cmd;
        try
        {
            nint layerCls = ObjCRuntime.GetClass("CALayer");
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
        _ = self;
        _ = cmd;
        _ = ev;
    }
}
