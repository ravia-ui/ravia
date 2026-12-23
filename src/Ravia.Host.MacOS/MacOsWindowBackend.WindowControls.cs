using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const nuint NsWindowStyleMaskBorderless = 0;
    private const nuint NsWindowStyleMaskTitled = 1 << 0;
    private const nuint NsWindowStyleMaskClosable = 1 << 1;
    private const nuint NsWindowStyleMaskMiniaturizable = 1 << 2;
    private const nuint NsWindowStyleMaskResizable = 1 << 3;
    private const nuint NsWindowStyleMaskFullScreen = 1 << 14;
    private const nuint NsWindowStyleMaskFullSizeContentView = 1 << 15;
    private const nint NsWindowTitleHidden = 1;

    private WindowTitleBarStyle _titleBarStyle = WindowTitleBarStyle.Default;
    private WindowConstraints _constraints;
    private WindowState _windowState = WindowState.Normal;
    private float _titleBarInsetHeight;
    private Action? _onCloseRequested;
    private Action? _onQuitRequested;
    private Action<WindowState>? _onStateChanged;
    private Action? _onBecameKey;
    private Action? _onPointerCancel;
    private Action? _onExpose;
    private Func<float, float, bool>? _isInteractiveHitTest;

    internal nint WindowHandle => _window;
    internal nint ViewHandle => _view;
    internal nint ApplicationHandle => _nsApp;
    internal nint DefaultRunLoopMode => _defaultRunLoopMode;
    internal nint SelNextEvent => _selNextEvent;
    internal nint SelSendEvent => _selSendEvent;
    internal nint SelUpdateWindows => _selUpdateWindows;
    internal nint SelDistantFuture => _selDistantFuture;
    internal nint SelDateWithInterval => _selDateWithInterval;
    internal nint ClsNSDate => _clsNSDate;
    internal bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
    internal CancellationToken ShutdownToken => _shutdownToken;

    public float TitleBarInsetHeight => _titleBarInsetHeight;

    public WindowState WindowState => _windowState;

    public WindowTitleBarStyle TitleBarStyle => _titleBarStyle;

    public WindowBounds LogicalBounds
    {
        get
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
            {
                return new WindowBounds(0f, 0f, _metrics.LogicalWidth, _metrics.LogicalHeight);
            }

            ObjCRuntime.CGRect frame = ObjCRuntime.MsgSend_CGRect(_window, ObjCRuntime.RegisterSelector("frame"));
            double screenHeight = QueryPrimaryScreenHeight();
            float topLeftY = ConvertAppKitFrameToTopLeftLogicalY(frame.Origin.Y, frame.Size.Height, screenHeight);
            return new WindowBounds((float)frame.Origin.X, topLeftY, _metrics.LogicalWidth, _metrics.LogicalHeight);
        }
    }

    internal static float ConvertAppKitFrameToTopLeftLogicalY(
        double frameOriginY,
        double frameHeight,
        double primaryScreenHeight) =>
        primaryScreenHeight > 0.0
            ? (float)(primaryScreenHeight - (frameOriginY + frameHeight))
            : (float)frameOriginY;

    internal static double ConvertTopLeftLogicalYToAppKitTopLeftY(
        float logicalY,
        double primaryScreenHeight) =>
        primaryScreenHeight > 0.0
            ? primaryScreenHeight - logicalY
            : logicalY;

    internal static bool ShouldStartCustomTitlebarInteraction(
        WindowTitleBarStyle style,
        float titleBarInsetHeight,
        float logicalY,
        byte clickCount,
        bool isCtrlSecondary,
        bool hitInteractiveControl) =>
        !isCtrlSecondary &&
        !hitInteractiveControl &&
        style == WindowTitleBarStyle.InsetCustom &&
        titleBarInsetHeight > 0f &&
        logicalY >= 0f &&
        logicalY < titleBarInsetHeight &&
        (clickCount == 1 || clickCount == 2);

    internal void ClearWakeupPending() => Interlocked.Exchange(ref _wakeupPending, 0);

    public void SetQuitAndHitTestCallbacks(
        Action? onQuitRequested,
        Func<float, float, bool>? isInteractiveHitTest)
    {
        _onQuitRequested = onQuitRequested;
        _isInteractiveHitTest = isInteractiveHitTest;
    }

    public void SetWindowLifecycleCallbacks(
        Action? onCloseRequested,
        Action<WindowState>? onStateChanged,
        Action? onBecameKey = null,
        Action? onPointerCancel = null,
        Action? onExpose = null)
    {
        _onCloseRequested = onCloseRequested;
        _onStateChanged = onStateChanged;
        _onBecameKey = onBecameKey;
        _onPointerCancel = onPointerCancel;
        _onExpose = onExpose;
    }

    internal static nuint BuildWindowStyleMask(WindowOptions options)
    {
        if (options.TitleBarStyle == WindowTitleBarStyle.Borderless)
        {
            return options.Resizable ? NsWindowStyleMaskResizable : NsWindowStyleMaskBorderless;
        }

        nuint mask = NsWindowStyleMaskTitled | NsWindowStyleMaskClosable | NsWindowStyleMaskMiniaturizable;
        if (options.Resizable)
        {
            mask |= NsWindowStyleMaskResizable;
        }

        if (options.TitleBarStyle == WindowTitleBarStyle.InsetCustom)
        {
            mask |= NsWindowStyleMaskFullSizeContentView;
        }

        return mask;
    }

    private void ApplyInitialWindowOptions(WindowOptions options)
    {
        _titleBarStyle = options.TitleBarStyle;
        _constraints = options.Constraints;

        if (_titleBarStyle == WindowTitleBarStyle.InsetCustom)
        {
            ObjCRuntime.MsgSend_Void_Bool(_window, ObjCRuntime.RegisterSelector("setTitlebarAppearsTransparent:"), true);
            ObjCRuntime.MsgSend_Void_Nint(_window, ObjCRuntime.RegisterSelector("setTitleVisibility:"), NsWindowTitleHidden);
        }

        ApplyConstraintsToWindow(_constraints);
        ConfigureFileDrop(options.EnableFileDrop);

        if (options.InitialX.HasValue && options.InitialY.HasValue)
        {
            SetPosition(options.InitialX.Value, options.InitialY.Value);
        }
        else
        {
            ObjCRuntime.MsgSend_Void(_window, ObjCRuntime.RegisterSelector("center"));
        }

        RefreshTitleBarInsetHeight();
    }

    private void ApplyInitialWindowState(WindowOptions options)
    {
        if (options.SmokeCheckMode)
        {
            return;
        }

        switch (options.InitialState)
        {
            case WindowState.Minimized:
                Minimize();
                break;
            case WindowState.Maximized:
                Maximize();
                break;
            case WindowState.Fullscreen:
                SetFullscreen(true);
                break;
        }
    }

    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("setTitle:"), ObjCRuntime.CreateNSString(title));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    public void SetPosition(float logicalX, float logicalY)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0 ||
            !float.IsFinite(logicalX) || !float.IsFinite(logicalY))
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            double appKitTopLeftY = ConvertTopLeftLogicalYToAppKitTopLeftY(logicalY, QueryPrimaryScreenHeight());
            ObjCRuntime.MsgSend_Void_CGPoint(
                _window,
                ObjCRuntime.RegisterSelector("setFrameTopLeftPoint:"),
                new ObjCRuntime.CGPoint(logicalX, appKitTopLeftY));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private static double QueryPrimaryScreenHeight()
    {
        nint screenCls = ObjCRuntime.GetClass("NSScreen");
        if (screenCls == 0)
        {
            return 0.0;
        }

        nint screens = ObjCRuntime.MsgSend_IntPtr(screenCls, ObjCRuntime.RegisterSelector("screens"));
        if (screens != 0 && ObjCRuntime.MsgSend_Ulong(screens, ObjCRuntime.RegisterSelector("count")) > 0)
        {
            nint primary = ObjCRuntime.MsgSend_IntPtr_Ulong(screens, ObjCRuntime.RegisterSelector("objectAtIndex:"), 0);
            if (primary != 0)
            {
                ObjCRuntime.CGRect screenFrame = ObjCRuntime.MsgSend_CGRect(primary, ObjCRuntime.RegisterSelector("frame"));
                return screenFrame.Size.Height;
            }
        }

        nint mainScreen = ObjCRuntime.MsgSend_IntPtr(screenCls, ObjCRuntime.RegisterSelector("mainScreen"));
        if (mainScreen != 0)
        {
            ObjCRuntime.CGRect screenFrame = ObjCRuntime.MsgSend_CGRect(mainScreen, ObjCRuntime.RegisterSelector("frame"));
            return screenFrame.Size.Height;
        }

        return 0.0;
    }

    public void SetConstraints(WindowConstraints constraints)
    {
        _constraints = constraints;
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            ApplyConstraintsToWindow(constraints);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void ApplyConstraintsToWindow(WindowConstraints constraints)
    {
        if (constraints.MinWidth > 0f || constraints.MinHeight > 0f)
        {
            var minSize = new ObjCRuntime.CGSize(
                Math.Max(1.0, constraints.MinWidth),
                Math.Max(1.0, constraints.MinHeight));
            ObjCRuntime.MsgSend_Void_CGSize(_window, ObjCRuntime.RegisterSelector("setContentMinSize:"), minSize);
        }

        if (constraints.MaxWidth > 0f || constraints.MaxHeight > 0f)
        {
            var maxSize = new ObjCRuntime.CGSize(
                constraints.MaxWidth > 0f ? constraints.MaxWidth : 100_000.0,
                constraints.MaxHeight > 0f ? constraints.MaxHeight : 100_000.0);
            ObjCRuntime.MsgSend_Void_CGSize(_window, ObjCRuntime.RegisterSelector("setContentMaxSize:"), maxSize);
        }
    }

    public void Minimize()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("miniaturize:"), 0);
        UpdateWindowState(WindowState.Minimized);
    }

    public void Maximize()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        if (!ObjCRuntime.MsgSend_Bool(_window, ObjCRuntime.RegisterSelector("isZoomed")))
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("zoom:"), 0);
        }

        UpdateWindowState(WindowState.Maximized);
    }

    public void Restore()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        if (_windowState == WindowState.Fullscreen)
        {
            SetFullscreen(false);
            return;
        }

        if (ObjCRuntime.MsgSend_Bool(_window, ObjCRuntime.RegisterSelector("isMiniaturized")))
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("deminiaturize:"), 0);
        }
        else if (ObjCRuntime.MsgSend_Bool(_window, ObjCRuntime.RegisterSelector("isZoomed")))
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("zoom:"), 0);
        }

        UpdateWindowState(WindowState.Normal);
    }

    public void SetFullscreen(bool fullscreen)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        bool isFullscreen = (ObjCRuntime.MsgSend_Ulong(_window, ObjCRuntime.RegisterSelector("styleMask")) & NsWindowStyleMaskFullScreen) != 0;
        if (isFullscreen != fullscreen)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("toggleFullScreen:"), 0);
        }
    }

    public void Focus()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0)
        {
            return;
        }

        ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("makeKeyAndOrderFront:"), 0);
        if (_nsApp != 0)
        {
            ObjCRuntime.MsgSend_Void_Bool(_nsApp, ObjCRuntime.RegisterSelector("activateIgnoringOtherApps:"), true);
        }
    }

    public void BeginDrag()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _window == 0 || _nsApp == 0)
        {
            return;
        }

        nint currentEvent = ObjCRuntime.MsgSend_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("currentEvent"));
        if (currentEvent != 0)
        {
            BeginNativeWindowDrag(currentEvent);
        }
    }

    internal void RefreshTitleBarInsetHeight()
    {
        if (_titleBarStyle != WindowTitleBarStyle.InsetCustom || _window == 0 || _view == 0 || _windowState == WindowState.Fullscreen)
        {
            _titleBarInsetHeight = 0f;
            return;
        }

        ObjCRuntime.CGRect viewBounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        ObjCRuntime.CGRect contentLayout = ObjCRuntime.MsgSend_CGRect(_window, ObjCRuntime.RegisterSelector("contentLayoutRect"));
        double inset = Math.Max(0.0, viewBounds.Size.Height - contentLayout.Size.Height);
        _titleBarInsetHeight = (float)inset;
    }

    internal bool IsPointInNativeTitlebarWidget(ObjCRuntime.CGPoint windowPt)
    {
        if (_titleBarStyle != WindowTitleBarStyle.InsetCustom || _window == 0 || _view == 0)
        {
            return false;
        }

        nint superview = ObjCRuntime.MsgSend_IntPtr(_view, ObjCRuntime.RegisterSelector("superview"));
        if (superview != 0)
        {
            nint hit = ObjCRuntime.MsgSend_IntPtr_CGPoint(superview, ObjCRuntime.RegisterSelector("hitTest:"), windowPt);
            if (hit != 0 && hit != _view && !IsDescendantOfRaviaView(hit))
            {
                return true;
            }
        }

        // Belt-and-suspenders check on Close(0)/Miniaturize(1)/Zoom(2) standard window buttons.
        nint selStdBtn = ObjCRuntime.RegisterSelector("standardWindowButton:");
        nint selFrame = ObjCRuntime.RegisterSelector("frame");
        for (nint btnIdx = 0; btnIdx <= 2; btnIdx++)
        {
            nint btn = ObjCRuntime.MsgSend_IntPtr_Nint(_window, selStdBtn, btnIdx);
            if (btn == 0)
            {
                continue;
            }

            nint btnSuper = ObjCRuntime.MsgSend_IntPtr(btn, ObjCRuntime.RegisterSelector("superview"));
            ObjCRuntime.CGRect btnFrame = ObjCRuntime.MsgSend_CGRect(btn, selFrame);
            ObjCRuntime.CGRect winRect = btnSuper != 0
                ? ObjCRuntime.MsgSend_CGRect_CGRect_IntPtr(btnSuper, _selConvertRectToView, btnFrame, 0)
                : btnFrame;
            if (windowPt.X >= winRect.Origin.X && windowPt.X <= winRect.Origin.X + winRect.Size.Width &&
                windowPt.Y >= winRect.Origin.Y && windowPt.Y <= winRect.Origin.Y + winRect.Size.Height)
            {
                return true;
            }
        }

        return false;
    }

    internal bool TryHandleCustomTitlebarMouseDown(nint ev, float logicalY, byte clickCount)
    {
        if (_titleBarStyle != WindowTitleBarStyle.InsetCustom ||
            _titleBarInsetHeight <= 0f ||
            logicalY < 0f ||
            logicalY >= _titleBarInsetHeight)
        {
            return false;
        }

        if (clickCount == 2)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("performZoom:"), 0);
            return true;
        }

        if (clickCount == 1)
        {
            BeginNativeWindowDrag(ev);
            return true;
        }

        return false;
    }

    private void BeginNativeWindowDrag(nint ev)
    {
        // Reset latched press state and emit PointerCancel before AppKit enters its modal drag loop
        // (which consumes the matching LeftMouseUp directly).
        _primaryPressed = false;
        _secondaryPressed = false;
        _ctrlSecondaryClickActive = false;
        if (_imeTarget is FrameLoopController loop) _pointerRouting.HandOffWindowDrag(loop);
        _onPointerCancel?.Invoke();
        _onPointer?.Invoke(new PointerInputEvent(PointerEventKind.Leave));
        Interlocked.Exchange(ref _wakeupPending, 0);
        ObjCRuntime.MsgSend_Void_IntPtr(_window, ObjCRuntime.RegisterSelector("performWindowDragWithEvent:"), ev);
        Interlocked.Exchange(ref _wakeupPending, 0);
    }

    internal static HostWindowLifecycleEvent? ResolveWindowStateLifecycleEvent(WindowState previous, WindowState next)
    {
        if (next == WindowState.Minimized)
        {
            return HostWindowLifecycleEvent.Minimized;
        }

        if ((previous == WindowState.Minimized && next != WindowState.Minimized) ||
            (previous == WindowState.Maximized && next == WindowState.Normal))
        {
            return HostWindowLifecycleEvent.Restored;
        }

        return null;
    }

    private void UpdateWindowState(WindowState next)
    {
        if (_windowState == next)
        {
            return;
        }

        WindowState previous = _windowState;
        _windowState = next;
        RefreshTitleBarInsetHeight();
        try
        {
            HostWindowLifecycleEvent? lifecycleEvent = ResolveWindowStateLifecycleEvent(previous, next);
            if (lifecycleEvent.HasValue)
            {
                PublishLifecycleEvent(lifecycleEvent.Value);
            }
        }
        finally
        {
            _onStateChanged?.Invoke(next);
        }
    }

    internal void NotifyQuitRequestedFromAppKit()
    {
        if (_onQuitRequested is not null)
        {
            _onQuitRequested();
        }
        else
        {
            NotifyCloseRequestedFromAppKit();
        }
    }

    internal void RequestGuardedCloseFromContext()
    {
        if (IsMainThread)
        {
            NotifyCloseRequestedFromAppKit();
            return;
        }

        _ = TryPostMainThreadAction(NotifyCloseRequestedFromAppKit);
    }

    internal void NotifyCloseRequestedFromAppKit()
    {
        if (_onCloseRequested is not null)
        {
            _onCloseRequested();
        }
        else
        {
            RequestClose();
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

    private static void RegisterWindowLifecycleDelegateMethods(nint delegateCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, nint, byte> closeImp = &WindowShouldCloseImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> resignKeyImp = &WindowDidResignKeyImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> becameKeyImp = &WindowDidBecomeKeyImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> enterFsImp = &WindowDidEnterFullScreenImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> exitFsImp = &WindowDidExitFullScreenImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> miniImp = &WindowDidMiniaturizeImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> deminiImp = &WindowDidDeminiaturizeImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> exposeImp = &WindowDidExposeImp;

        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowShouldClose:"), (nint)closeImp, "B@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidResignKey:"), (nint)resignKeyImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidBecomeKey:"), (nint)becameKeyImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidEnterFullScreen:"), (nint)enterFsImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidExitFullScreen:"), (nint)exitFsImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidMiniaturize:"), (nint)miniImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidDeminiaturize:"), (nint)deminiImp, "v@:@");
        _ = ObjCRuntime.AddMethod(delegateCls, ObjCRuntime.RegisterSelector("windowDidExpose:"), (nint)exposeImp, "v@:@");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte WindowShouldCloseImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst) ||
                MacOsWindowRegistry.TryGetByWindow(sender, out inst))
            {
                inst.NotifyCloseRequestedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }

        // Return NO (0) so AppKit does not destroy NSWindow/CAMetalLayer before close-guard & RaviaGpuSurface disposal.
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidResignKeyImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyWindowResignKeyFromAppKit();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidBecomeKeyImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                try
                {
                    inst.PublishLifecycleEvent(HostWindowLifecycleEvent.Activated);
                }
                finally
                {
                    inst._onBecameKey?.Invoke();
                }
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidEnterFullScreenImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.UpdateWindowState(WindowState.Fullscreen);
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidExitFullScreenImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.UpdateWindowState(WindowState.Normal);
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidMiniaturizeImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.UpdateWindowState(WindowState.Minimized);
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidDeminiaturizeImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.UpdateWindowState(WindowState.Normal);
                inst._onExpose?.Invoke();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowDidExposeImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst._onExpose?.Invoke();
            }
        }
        catch
        {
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
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyResizeFromAppKit();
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
            var superInfo = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = s_nsViewClass };
            ObjCRuntime.MsgSendSuper_Void(&superInfo, cmd);
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyResizeFromAppKit();
            }
        }
        catch
        {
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
