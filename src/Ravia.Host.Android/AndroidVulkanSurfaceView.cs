using System.Runtime.InteropServices;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;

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

    internal void AttachRuntime(
        TouchScrollGestureRecognizer touchRecognizer,
        AndroidChoreographerDriver choreographer,
        IAccessibilityHostTarget accessibilityTarget)
    {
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
                uint w = (uint)Math.Max(1, Width);
                uint h = (uint)Math.Max(1, Height);
                _onSurfaceCreated(_nativeWindow, w, h, DpiScale);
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
        if (width > 0 && height > 0)
        {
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

        if (e.ActionMasked == MotionEventActions.Cancel)
        {
            // ACTION_CANCEL cancels all active pointers regardless of ActionIndex.
            _touchRecognizer.Reset();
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
