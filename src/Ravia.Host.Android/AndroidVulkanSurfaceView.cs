using System.Runtime.InteropServices;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;
using Ravia.Gpu;

namespace Ravia.Host.Android;

/// <summary>
/// Bare Android <see cref="SurfaceView"/> acquiring an <c>ANativeWindow*</c> via source-generated
/// <c>[LibraryImport("android")]</c> P/Invoke for Vulkan rendering, enforcing teardown before
/// <see cref="ISurfaceHolderCallback.SurfaceDestroyed"/> returns, and forwarding <see cref="WindowInsets"/>
/// safe-area/IME insets and touch gestures into <see cref="FrameLoopController"/>.
/// </summary>
public sealed partial class AndroidVulkanSurfaceView : SurfaceView, ISurfaceHolderCallback
{
    private readonly Action<nint, uint, uint, float> _onSurfaceCreated;
    private readonly Action<uint, uint, float> _onSurfaceChanged;
    private readonly System.Action _onSurfaceDestroyed;
    private readonly Action<SafeAreaInsets> _onSafeAreaChanged;
    private readonly bool _intersectInsetsWithViewBounds;
    private readonly int[] _locationScratch = new int[2];
    private TouchScrollGestureRecognizer? _touchRecognizer;
    private AndroidChoreographerDriver? _choreographer;
    private AndroidAccessibilityProvider? _accessibilityProvider;
    private nint _nativeWindow;
    private bool _translucentOverlay;

    internal void ConfigureUnderlay()
    {
        SetZOrderMediaOverlay(true);
        if (Holder is { } holder)
        {
            holder.SetFormat(Format.Translucent);
            _translucentOverlay = true;
        }
    }

    internal RaviaSurfaceFlags GetWindowFlags(FrameLoopController controller, AndroidNativeHostBackend? backend) =>
        backend is not null && ReferenceEquals(controller.NativeOverlaySink, backend) &&
        ReferenceEquals(controller.HostNativeHosts?.Backend, backend) &&
        _translucentOverlay && OperatingSystem.IsAndroidVersionAtLeast(36) && CompositionOrder == -1
            ? RaviaGpuSurface.AndroidTranslucentWindow
            : RaviaSurfaceFlags.None;

    private SafeAreaInsets _safeArea;

    /// <summary>Creates an <see cref="AndroidVulkanSurfaceView"/>.</summary>
    public AndroidVulkanSurfaceView(
        Context context,
        Action<nint, uint, uint, float> onSurfaceCreated,
        Action<uint, uint, float> onSurfaceChanged,
        System.Action onSurfaceDestroyed,
        Action<SafeAreaInsets> onSafeAreaChanged,
        bool intersectInsetsWithViewBounds = false)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(onSurfaceCreated);
        ArgumentNullException.ThrowIfNull(onSurfaceChanged);
        ArgumentNullException.ThrowIfNull(onSurfaceDestroyed);
        ArgumentNullException.ThrowIfNull(onSafeAreaChanged);
        _onSurfaceCreated = onSurfaceCreated;
        _onSurfaceChanged = onSurfaceChanged;
        _onSurfaceDestroyed = onSurfaceDestroyed;
        _onSafeAreaChanged = onSafeAreaChanged;
        _intersectInsetsWithViewBounds = intersectInsetsWithViewBounds;

        Holder?.AddCallback(this);
        Focusable = true;
        FocusableInTouchMode = true;
    }

    /// <summary>Current logical display density scale factor (<c>DisplayMetrics.Density</c>).</summary>
    public float DpiScale => Resources?.DisplayMetrics?.Density is > 0f and float d ? d : 1f;

    /// <summary>Current logical safe-area and IME insets.</summary>
    public SafeAreaInsets CurrentSafeArea => _safeArea;

    private FrameLoopController? _loop;
    private bool _awaitingSize;

    internal static bool FilterKey(FrameLoopController? loop, KeyEvent? e)
    {
        if (loop is null || e is null || e.KeyCode == global::Android.Views.Keycode.Back) return false;
        long key = ((long)e.DeviceId << 32) | (uint)(e.ScanCode == 0 ? -(int)e.KeyCode : e.ScanCode);
        return loop.FilterHardwareKey(key, !e.IsCanceled && e.Action == KeyEventActions.Down, e.RepeatCount > 0);
    }

    /// <inheritdoc />
    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        if (!hasWindowFocus) _loop?.ResetHeldInput();
    }

    private void OnIsolationChanged()
    {
        SendAccessibilityEvent(EventTypes.WindowContentChanged);
        if (_loop?.IsSurfaceIsolated != true) return;
        FocusableInTouchMode = true;
        RequestFocus();
    }

    internal void AttachRuntime(
        TouchScrollGestureRecognizer touchRecognizer,
        AndroidChoreographerDriver choreographer,
        IAccessibilityHostTarget accessibilityTarget)
    {
        _loop = accessibilityTarget as FrameLoopController;
        if (_loop is not null) _loop.IsolationChanged += OnIsolationChanged;
        _touchRecognizer = touchRecognizer;
        _choreographer = choreographer;
        _accessibilityProvider = new AndroidAccessibilityProvider(this, accessibilityTarget, () => DpiScale, choreographer.RequestFrame);
    }

    /// <inheritdoc />
    public void SurfaceCreated(ISurfaceHolder holder)
    {
        Surface? surface = holder.Surface;
        if (surface is null || !surface.IsValid)
        {
            return;
        }

        if (_nativeWindow != 0)
        {
            _onSurfaceDestroyed();
            NativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
        }

        nint window = NativeWindowFromSurface(JNIEnv.Handle, surface.Handle);
        if (window != 0)
        {
            _nativeWindow = window;
            try
            {
                _awaitingSize = Width <= 0 || Height <= 0;
                if (_awaitingSize) _onSurfaceChanged(0, 0, DpiScale);
                else _onSurfaceCreated(_nativeWindow, (uint)Width, (uint)Height, DpiScale);
            }
            catch
            {
                _onSurfaceDestroyed();
                NativeWindowRelease(_nativeWindow);
                _nativeWindow = 0;
                throw;
            }
        }
    }

    /// <inheritdoc />
    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        if (width <= 0 || height <= 0) _onSurfaceChanged(0, 0, DpiScale);
        if (width > 0 && height > 0)
        {
            if (_awaitingSize && _nativeWindow != 0)
            {
                _awaitingSize = false;
                _onSurfaceCreated(_nativeWindow, (uint)width, (uint)height, DpiScale);
                return;
            }

            _onSurfaceChanged((uint)width, (uint)height, DpiScale);
        }
    }

    /// <inheritdoc />
    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        // Always tear down RaviaGpuSurface (and aggressively trim GPU caches) BEFORE releasing ANativeWindow*.
        _onSurfaceDestroyed();
        if (_nativeWindow != 0)
        {
            NativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
        }
    }

    /// <inheritdoc />
    public override WindowInsets? OnApplyWindowInsets(WindowInsets? insets)
    {
        if (insets is not null && OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            float scale = DpiScale;
            Insets bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            Insets ime = insets.GetInsets(WindowInsets.Type.Ime());
            if (_intersectInsetsWithViewBounds)
            {
                GetLocationInWindow(_locationScratch);
                int viewLeft = _locationScratch[0];
                int viewTop = _locationScratch[1];
                int rootWidth = RootView?.Width ?? Width;
                int rootHeight = RootView?.Height ?? Height;
                _safeArea = RaviaEmbeddedRuntime.ComputeViewIntersectedInsets(
                    viewLeft,
                    viewTop,
                    viewLeft + Width,
                    viewTop + Height,
                    rootWidth,
                    rootHeight,
                    bars.Top,
                    bars.Right,
                    bars.Bottom,
                    bars.Left,
                    ime.Bottom,
                    scale);
            }
            else
            {
                _safeArea = SafeAreaInsets.Sanitize(
                    bars.Top / scale,
                    bars.Right / scale,
                    bars.Bottom / scale,
                    bars.Left / scale,
                    ime.Bottom / scale);
            }

            _onSafeAreaChanged(_safeArea);
        }

        return base.OnApplyWindowInsets(insets);
    }

    /// <inheritdoc />
    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _touchRecognizer is null)
        {
            return base.OnTouchEvent(e);
        }

        bool blocked = _loop?.InputBlocked == true;
        if (e.ActionMasked == MotionEventActions.Cancel)
        {
            // ACTION_CANCEL cancels all active pointers regardless of ActionIndex.
            _loop?.CancelAllTouches();
            _touchRecognizer.Reset();
            if (blocked) return true;
            _choreographer?.RequestFrame();
            _choreographer?.SyncGestureTimer();
            return true;
        }

        TouchEventKind? kind = e.ActionMasked switch
        {
            MotionEventActions.Down or MotionEventActions.PointerDown => TouchEventKind.Down,
            MotionEventActions.Move => TouchEventKind.Move,
            MotionEventActions.Up or MotionEventActions.PointerUp => TouchEventKind.Up,
            _ => null,
        };
        if (!kind.HasValue)
        {
            return base.OnTouchEvent(e);
        }

        float scale = DpiScale;
        double timestampSec = e.EventTime * 0.001;
        bool handled = false;
        if (kind.Value == TouchEventKind.Move)
        {
            int pointerCount = e.PointerCount;
            for (int i = 0; i < pointerCount; i++)
            {
                var moveTouch = new TouchInputEvent(
                    TouchEventKind.Move,
                    e.GetPointerId(i),
                    e.GetX(i) / scale,
                    e.GetY(i) / scale,
                    timestampSec);
                handled |= _touchRecognizer.ProcessTouch(in moveTouch);
            }
        }
        else
        {
            int idx = e.ActionIndex;
            if (idx >= 0 && idx < e.PointerCount)
            {
                var touch = new TouchInputEvent(
                    kind.Value,
                    e.GetPointerId(idx),
                    e.GetX(idx) / scale,
                    e.GetY(idx) / scale,
                    timestampSec);
                handled = _touchRecognizer.ProcessTouch(in touch);
            }
        }

        if (blocked) return true;
        if (handled)
        {
            _choreographer?.RequestFrame();
        }

        _choreographer?.SyncGestureTimer();
        return true;
    }

    /// <inheritdoc />
    public override AccessibilityNodeProvider? AccessibilityNodeProvider
    {
        get
        {
            var mgr = Context?.GetSystemService(Context.AccessibilityService) as AccessibilityManager;
            return mgr is { IsTouchExplorationEnabled: true } ? _accessibilityProvider : null;
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_loop is not null) _loop.IsolationChanged -= OnIsolationChanged;
            Holder?.RemoveCallback(this);
            _accessibilityProvider?.Dispose();
            _accessibilityProvider = null;
        }

        if (_nativeWindow != 0)
        {
            _onSurfaceDestroyed();
            NativeWindowRelease(_nativeWindow);
            _nativeWindow = 0;
        }

        base.Dispose(disposing);
    }

    [LibraryImport("android", EntryPoint = "ANativeWindow_fromSurface")]
    private static partial nint NativeWindowFromSurface(nint jniEnv, nint surfaceHandle);

    [LibraryImport("android", EntryPoint = "ANativeWindow_release")]
    private static partial void NativeWindowRelease(nint nativeWindow);
}
