using CoreAnimation;
using ObjCRuntime;

namespace Ravia.Host.iOS;

/// <summary>
/// Bare <see cref="UIView"/> backed directly by <see cref="CAMetalLayer"/>, forwarding safe-area
/// insets, animated software keyboard overlap, touch gestures, and on-demand VoiceOver queries into
/// <see cref="FrameLoopController"/>.
/// </summary>
[Preserve(AllMembers = true)]
public sealed class IosMetalView : UIView
{
    private FrameLoopController? _controller;
    private TouchScrollGestureRecognizer? _touchRecognizer;
    private IosDisplayLinkDriver? _displayLink;
    private IosAccessibilityProjection? _accessibility;
    private NSObject? _kbWillChangeObserver;
    private NSObject? _kbWillHideObserver;
    private NSObject? _reduceMotionObserver;
    private NSObject? _reduceTransparencyObserver;
    private NSObject? _darkerColorsObserver;
    private NSObject? _invertColorsObserver;
    private NSObject? _powerStateObserver;
    private IUITraitChangeRegistration? _traitChangeRegistration;
    private float _keyboardOverlapPt;
    private readonly NSSetEnumerator _touchEnumerator;
    private TouchEventKind _pendingTouchKind;
    private bool _pendingTouchHandled;
    private readonly nint[] _touchHandles = new nint[32];
    private readonly NSSetEnumerator _pressEnumerator;
    private NSObject? _resignKeyObserver;
    private bool _pressDown;
    private bool _pressRepeat;
    private HardwarePressBatch _pressBatch;
    private readonly NSSetEnumerator _collectSystemPress;
    private nint _systemPresses;
    private MobileWindowAttachment _attachment;
    internal RaviaEmbeddedRuntime? EmbeddedRuntime { get; set; }
    internal Action? EmbeddedWindowChanged { get; set; }

    /// <summary>Creates an <see cref="IosMetalView"/> sized to <paramref name="frame"/>.</summary>
    public IosMetalView(CGRect frame)
        : base(frame)
    {
        IsAccessibilityElement = false;
        MultipleTouchEnabled = true;
        _touchEnumerator = OnEnumerateTouch;
        _pressEnumerator = OnEnumeratePress;
        _collectSystemPress = CollectSystemPress;
        ContentScaleFactor = ResolveScreenScale();
        if (Layer is CAMetalLayer metalLayer)
        {
            metalLayer.ContentsScale = ContentScaleFactor;
        }
    }

    /// <inheritdoc />
    public override void MovedToWindow()
    {
        base.MovedToWindow();
        nfloat scale = ResolveScreenScale();
        if (Math.Abs(ContentScaleFactor - scale) > 0.001)
        {
            ContentScaleFactor = scale;
            if (Layer is CAMetalLayer metalLayer)
            {
                metalLayer.ContentsScale = scale;
            }
        }

        nint window = Window?.Handle.Handle ?? 0;
        if (_controller is null || window == _attachment.Window || EmbeddedRuntime?.IsDisposed == true) return;
        _keyboardOverlapPt = 0;
        Array.Clear(_touchHandles);
        if (window != 0) UpdateDrawableSize();
        _attachment.Move(window, _controller, ComputeMetrics(), EmbeddedRuntime, _touchRecognizer);
        EmbeddedWindowChanged?.Invoke();
        if (window != 0)
        {
            SyncAccessibilityPreferences(renderIfDirty: false);
            OnIsolationChanged();
            _displayLink?.RequestFrame();
        }
    }

    /// <summary>Returns <see cref="CAMetalLayer"/> as the backing Core Animation layer class.</summary>
    [Export("layerClass")]
    public static Class LayerClass => new(typeof(CAMetalLayer));

    /// <summary>Native <c>CAMetalLayer*</c> handle passed to <see cref="Ravia.Gpu.RaviaSurfaceDesc"/>.</summary>
    public nint MetalLayerHandle => Layer.Handle.Handle;

    internal void AttachHost(
        FrameLoopController controller,
        TouchScrollGestureRecognizer touchRecognizer,
        IosDisplayLinkDriver displayLink,
        IosAccessibilityProjection accessibility)
    {
        _controller = controller;
        _attachment = new MobileWindowAttachment(Window?.Handle.Handle ?? 0);
        controller.IsolationChanged += OnIsolationChanged;
        _touchRecognizer = touchRecognizer;
        _displayLink = displayLink;
        _accessibility = accessibility;

        _resignKeyObserver = UIWindow.Notifications.ObserveDidResignKey((_, args) =>
        {
            if (args.Notification.Object == Window) controller.ResetHeldInput();
        });
        _kbWillChangeObserver = UIKeyboard.Notifications.ObserveWillChangeFrame((_, args) =>
        {
            CGRect endFrame = ConvertRectFromView(args.FrameEnd, null);
            CGRect overlapRect = CGRect.Intersect(Bounds, endFrame);
            float overlap = overlapRect.IsEmpty ? 0f : (float)overlapRect.Height;
            UpdateKeyboardOverlap(overlap);
        });
        _kbWillHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, _) => UpdateKeyboardOverlap(0f));
        _reduceMotionObserver = UIApplication.Notifications.ObserveReduceMotionStatusDidChange((_, _) => SyncAccessibilityPreferences());
        _reduceTransparencyObserver = UIApplication.Notifications.ObserveReduceTransparencyStatusDidChange((_, _) => SyncAccessibilityPreferences());
        _darkerColorsObserver = UIApplication.Notifications.ObserveDarkerSystemColorsStatusDidChange((_, _) => SyncAccessibilityPreferences());
        _invertColorsObserver = UIApplication.Notifications.ObserveInvertColorsStatusDidChange((_, _) => SyncAccessibilityPreferences());
        _powerStateObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            NSProcessInfo.PowerStateDidChangeNotification,
            null,
            NSOperationQueue.MainQueue,
            _ => SyncAccessibilityPreferences());

        if (OperatingSystem.IsIOSVersionAtLeast(17))
        {
            _traitChangeRegistration = RegisterForTraitChanges(
                [typeof(UITraitUserInterfaceStyle), typeof(UITraitPreferredContentSizeCategory), typeof(UITraitAccessibilityContrast)],
                (_, _) => SyncAccessibilityPreferences());
        }
    }

    /// <summary>Queries live iOS accessibility, Dynamic Type scale, and Light/Dark appearance preferences.</summary>
    public AccessibilityPreferences QueryAccessibilityPreferences()
    {
        float rawScale = (float)UIFontMetrics.DefaultMetrics.GetScaledValue(16f) / 16f;
        float textScale = float.IsFinite(rawScale) ? Math.Clamp(rawScale, 0.5f, 4.0f) : 1f;
        SystemColorScheme scheme = TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark
            ? SystemColorScheme.Dark
            : SystemColorScheme.Light;

        return new AccessibilityPreferences(
            prefersReducedMotion: UIAccessibility.IsReduceMotionEnabled,
            prefersReducedTransparency: UIAccessibility.IsReduceTransparencyEnabled,
            prefersHighContrast: UIAccessibility.DarkerSystemColorsEnabled || TraitCollection.AccessibilityContrast == UIAccessibilityContrast.High,
            invertColors: UIAccessibility.IsInvertColorsEnabled,
            systemColorScheme: scheme,
            osTextScale: textScale,
            lowPowerMode: NSProcessInfo.ProcessInfo.LowPowerModeEnabled);
    }

    /// <summary>
    /// Configures Apple Metal Extended Dynamic Range (<c>WantsExtendedDynamicRangeContent</c> and
    /// <c>kCGColorSpaceExtendedSRGB</c>) on this view's <see cref="CAMetalLayer"/>. Must be called
    /// before creating <see cref="Ravia.Gpu.RaviaGpuSurface"/> so <c>Rgba16Float</c> gamma matches.
    /// </summary>
    public void ConfigureEdr(bool enableEdr)
    {
        if (!OperatingSystem.IsIOSVersionAtLeast(16) || Layer is not CAMetalLayer metalLayer)
        {
            return;
        }

        metalLayer.WantsExtendedDynamicRangeContent = enableEdr;
        using CGColorSpace? cs = enableEdr
            ? CGColorSpace.CreateWithName(CGColorSpaceNames.ExtendedSrgb)
            : null;
        metalLayer.ColorSpace = cs;
    }

    /// <summary>
    /// Queries the current iOS display EDR headroom multiplier (<c>1.0</c> = SDR, <c>&gt; 1.0</c> = EDR),
    /// sanitized into <c>[1.0, 16.0]</c>.
    /// </summary>
    public float QueryEdrHeadroom()
    {
        if (!OperatingSystem.IsIOSVersionAtLeast(16))
        {
            return 1.0f;
        }

        UIScreen? screen = Window?.WindowScene?.Screen;
        if (screen is not null)
        {
            return AppleMaterialPolicy.SanitizeEdrHeadroom(screen.PotentialEdrHeadroom);
        }

#pragma warning disable CA1422 // Fallback before UIView is attached to a UIWindowScene.
        return AppleMaterialPolicy.SanitizeEdrHeadroom(UIScreen.MainScreen.PotentialEdrHeadroom);
#pragma warning restore CA1422
    }

    internal void SyncAccessibilityPreferences(bool renderIfDirty = true)
    {
        if (_controller is null)
        {
            return;
        }

        AccessibilityPreferences prefs = QueryAccessibilityPreferences();
        _ = _controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty);
        if (renderIfDirty && (_controller.IsDirty || _controller.HasActiveAnimations))
        {
            _displayLink?.RequestFrame();
        }
    }

#pragma warning disable CA1422 // Pre-iOS-17 trait-change fallback; iOS 17+ uses RegisterForTraitChanges above.
    /// <inheritdoc />
    public override void TraitCollectionDidChange(UITraitCollection? previousTraitCollection)
    {
        base.TraitCollectionDidChange(previousTraitCollection);
        if (!OperatingSystem.IsIOSVersionAtLeast(17))
        {
            SyncAccessibilityPreferences();
        }
    }
#pragma warning restore CA1422

    /// <summary>Computes the current per-view logical, physical, and safe-area <see cref="ViewportMetrics"/>.</summary>
    public ViewportMetrics ComputeMetrics()
    {
        float scale = (float)Math.Max(1.0, ContentScaleFactor);
        UIEdgeInsets insets = SafeAreaInsets;
        var safeArea = Ravia.SafeAreaInsets.Sanitize(
            (float)insets.Top,
            (float)insets.Right,
            (float)insets.Bottom,
            (float)insets.Left,
            _keyboardOverlapPt);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return new ViewportMetrics(0, 0, scale, 0, 0);
        return ViewportMetrics.FromLogical((float)Bounds.Width, (float)Bounds.Height, scale, safeArea, InputModality.Touch);
    }

    /// <inheritdoc />
    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        UpdateDrawableSize();
        if (EmbeddedRuntime is { } runtime) runtime.HandleResize(ComputeMetrics());
        else _controller?.HandleResize(ComputeMetrics());
        _displayLink?.RequestFrame();
    }

    private void UpdateDrawableSize()
    {
        if (Layer is CAMetalLayer metalLayer)
        {
            metalLayer.ContentsScale = ContentScaleFactor;
            metalLayer.DrawableSize = new CGSize(
                Math.Max(1.0, Math.Round(Bounds.Width * ContentScaleFactor)),
                Math.Max(1.0, Math.Round(Bounds.Height * ContentScaleFactor)));
        }
    }

    /// <inheritdoc />
    public override void SafeAreaInsetsDidChange()
    {
        base.SafeAreaInsetsDidChange();
        if (EmbeddedRuntime is { } runtime) runtime.HandleResize(ComputeMetrics());
        else _controller?.HandleSafeAreaChanged(ComputeMetrics().SafeArea);
        _displayLink?.RequestFrame();
    }

    /// <inheritdoc />
    public override void TouchesBegan(NSSet touches, UIEvent? evt) => DispatchTouch(touches, TouchEventKind.Down);

    /// <inheritdoc />
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => DispatchTouch(touches, TouchEventKind.Move);

    /// <inheritdoc />
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => DispatchTouch(touches, TouchEventKind.Up);

    /// <inheritdoc />
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => DispatchTouch(touches, TouchEventKind.Cancel);

    /// <summary>Returns the number of on-demand VoiceOver accessibility elements (0 when VoiceOver is inactive).</summary>
    [Export("accessibilityElementCount")]
    public nint GetAccessibilityElementCount() => _accessibility?.GetElements()?.Length ?? 0;

    /// <summary>Returns the VoiceOver accessibility element at <paramref name="index"/>, or <c>null</c> if out of range.</summary>
    [Export("accessibilityElementAtIndex:")]
    public NSObject? GetAccessibilityElementAtIndex(nint index)
    {
        NSObject[]? elements = _accessibility?.GetElements();
        return elements is not null && (nuint)index < (nuint)elements.Length ? elements[index] : null;
    }

    /// <summary>Returns the index of <paramref name="element"/> within the VoiceOver container, or <c>NSNotFound</c>.</summary>
    [Export("indexOfAccessibilityElement:")]
    public nint IndexOfAccessibilityElement(NSObject element)
    {
        NSObject[]? elements = _accessibility?.GetElements();
        if (elements is not null)
        {
            int idx = Array.IndexOf(elements, element);
            if (idx >= 0)
            {
                return idx;
            }
        }

        return nint.MaxValue;
    }

    private nfloat ResolveScreenScale()
    {
        UIScreen? screen = Window?.WindowScene?.Screen;
        if (screen is not null)
        {
            return screen.Scale;
        }

#pragma warning disable CA1422 // Fallback before UIView is attached to a UIWindowScene.
        return UIScreen.MainScreen.Scale;
#pragma warning restore CA1422
    }

    private void UpdateKeyboardOverlap(float overlapPt)
    {
        _keyboardOverlapPt = float.IsFinite(overlapPt) && overlapPt > 0f ? overlapPt : 0f;
        if (EmbeddedRuntime is { } runtime) runtime.HandleResize(ComputeMetrics());
        else _controller?.HandleSafeAreaChanged(ComputeMetrics().SafeArea);
        _displayLink?.RequestFrame();
    }

    /// <inheritdoc />
    public override bool CanBecomeFirstResponder => _controller?.InputBlocked == true || base.CanBecomeFirstResponder;

    private void OnIsolationChanged()
    {
        if (_controller?.IsSurfaceIsolated == true && Window is not null) BecomeFirstResponder();
    }

    internal bool FilterPresses(UIView receiver, NSSet<UIPress> presses, UIPressesEvent evt,
        bool down, bool repeat, string selector)
    {
        if (_controller is null) return false;
        _pressBatch = default;
        _pressDown = down;
        _pressRepeat = repeat;
        presses.Enumerate(_pressEnumerator);
        if (!_pressBatch.Consumed) return false;
        if (_pressBatch.HasSystemPress) ForwardSystemPresses(receiver, presses, evt, selector);
        return true;
    }

    private void OnEnumeratePress(NSObject obj, ref bool stop)
    {
        if (_controller is null || obj is not UIPress press) return;
        long? code = press.Key is { } key ? (long)key.KeyCode : null;
        _pressBatch.Observe(_controller, code == 0 ? (long)press.Handle.Handle : code, _pressDown, _pressRepeat);
    }

    private void CollectSystemPress(NSObject obj, ref bool stop)
    {
        if (obj is UIPress { Key: null })
            IosObjCInterop.MsgSend_Void_IntPtr(_systemPresses, IosObjCInterop.RegisterSelector("addObject:"), obj.Handle);
    }

    // NSMutableSet<T> is not an NSSet<T> in the managed binding. Dispatch the
    // autoreleased subset directly to the UIKit base implementation without a GC copy.
    private unsafe void ForwardSystemPresses(UIView receiver, NSSet<UIPress> presses, UIPressesEvent evt, string selector)
    {
        nint subset = IosObjCInterop.MsgSend_IntPtr(IosObjCInterop.GetClass("NSMutableSet"), IosObjCInterop.RegisterSelector("set"));
        _systemPresses = subset;
        try { presses.Enumerate(_collectSystemPress); }
        finally { _systemPresses = 0; }

        nint baseClass = IosObjCInterop.GetClass(receiver is UITextField ? "UITextField" : receiver is UITextView ? "UITextView" : "UIView");
        nint cmd = IosObjCInterop.RegisterSelector(selector);
        nint implementation = IosObjCInterop.MsgSend_IntPtr_IntPtr(baseClass, IosObjCInterop.RegisterSelector("instanceMethodForSelector:"), cmd);
        ((delegate* unmanaged<nint, nint, nint, nint, void>)implementation)(receiver.Handle, cmd, subset, evt.Handle);
    }

    /// <inheritdoc />
    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!FilterPresses(this, presses, evt, true, false, "pressesBegan:withEvent:")) base.PressesBegan(presses, evt);
    }

    /// <inheritdoc />
    public override void PressesChanged(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!FilterPresses(this, presses, evt, true, true, "pressesChanged:withEvent:")) base.PressesChanged(presses, evt);
    }

    /// <inheritdoc />
    public override void PressesEnded(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!FilterPresses(this, presses, evt, false, false, "pressesEnded:withEvent:")) base.PressesEnded(presses, evt);
    }

    /// <inheritdoc />
    public override void PressesCancelled(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!FilterPresses(this, presses, evt, false, false, "pressesCancelled:withEvent:")) base.PressesCancelled(presses, evt);
    }

    private void DispatchTouch(NSSet touches, TouchEventKind kind)
    {
        if (_touchRecognizer is null || touches.Count == 0)
        {
            return;
        }

        bool blocked = _controller?.InputBlocked == true;
        _pendingTouchKind = kind;
        _pendingTouchHandled = false;
        touches.Enumerate(_touchEnumerator);
        if (blocked) return;
        if (_pendingTouchHandled)
        {
            _displayLink?.RequestFrame();
        }

        _displayLink?.SyncGestureTimer();
    }

    private void OnEnumerateTouch(NSObject obj, ref bool stop)
    {
        _ = stop;
        if (_touchRecognizer is null || obj is not UITouch touch)
        {
            return;
        }

        nint handle = touch.Handle.Handle;
        int pointerId = ResolveTouchPointerId(handle, _pendingTouchKind);
        if (pointerId < 0)
        {
            return;
        }

        CGPoint pt = touch.LocationInView(this);
        var e = new TouchInputEvent(_pendingTouchKind, pointerId, (float)pt.X, (float)pt.Y, touch.Timestamp);
        if (_touchRecognizer.ProcessTouch(in e))
        {
            _pendingTouchHandled = true;
        }

        if (_pendingTouchKind is TouchEventKind.Up or TouchEventKind.Cancel)
        {
            ReleaseTouchPointerId(handle);
        }
    }

    private int ResolveTouchPointerId(nint handle, TouchEventKind kind)
    {
        int index = _touchHandles.AsSpan().IndexOf(handle);
        if (index >= 0 || kind != TouchEventKind.Down) return index;
        index = _touchHandles.AsSpan().IndexOf(0);
        if (index >= 0) _touchHandles[index] = handle;
        return index;
    }

    private void ReleaseTouchPointerId(nint handle)
    {
        int index = _touchHandles.AsSpan().IndexOf(handle);
        if (index >= 0) _touchHandles[index] = 0;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _resignKeyObserver?.Dispose();
            _kbWillChangeObserver?.Dispose();
            _kbWillHideObserver?.Dispose();
            _reduceMotionObserver?.Dispose();
            _reduceTransparencyObserver?.Dispose();
            _darkerColorsObserver?.Dispose();
            _invertColorsObserver?.Dispose();
            if (_powerStateObserver is not null)
            {
                // Raw AddObserver tokens require explicit RemoveObserver before Dispose to avoid retaining this view.
                NSNotificationCenter.DefaultCenter.RemoveObserver(_powerStateObserver);
                _powerStateObserver.Dispose();
                _powerStateObserver = null;
            }
            if (_traitChangeRegistration is not null && OperatingSystem.IsIOSVersionAtLeast(17))
            {
                UnregisterForTraitChanges(_traitChangeRegistration);
            }

            _kbWillChangeObserver = null;
            _kbWillHideObserver = null;
            _reduceMotionObserver = null;
            _reduceTransparencyObserver = null;
            _darkerColorsObserver = null;
            _invertColorsObserver = null;
            _traitChangeRegistration = null;
            if (_controller is not null) _controller.IsolationChanged -= OnIsolationChanged;
            EmbeddedWindowChanged = null;
            EmbeddedRuntime = null;
            _controller = null;
            _touchRecognizer = null;
            _displayLink = null;
            _accessibility = null;
        }

        base.Dispose(disposing);
    }
}
