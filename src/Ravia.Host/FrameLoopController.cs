using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Renderer seam used by <see cref="FrameLoopController"/> so demand-driven invalidation logic is
/// 100% unit-testable without requiring a live OS swapchain.
/// </summary>
public interface IFrameRenderer
{
    /// <summary>Reconfigures render target physical dimensions.</summary>
    void Resize(uint physicalWidth, uint physicalHeight);

    /// <summary>Uploads a new <see cref="ThemePalette"/> UBO in O(1).</summary>
    void SetTheme(in ThemePalette palette);

    /// <summary>Runs Flexbox layout and submits a single-pass frame from <paramref name="arena"/>.</summary>
    RaviaRenderStats RenderFrame(FrameArena arena);

    /// <summary>
    /// Runs Flexbox layout and submits a single-pass frame from <paramref name="arena"/>, outputting
    /// a monotonic <paramref name="cachedFrameGeneration"/> identifying this host's cached scene when
    /// the underlying GPU renderer may be shared across multiple hosts (or <c>0</c> when unshared).
    /// </summary>
    RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
    {
        cachedFrameGeneration = 0;
        return RenderFrame(arena);
    }

    /// <summary>
    /// Runs Flexbox layout and submits a single-pass frame from <paramref name="arena"/> while
    /// atomically applying the owning host's <paramref name="palette"/> and outputting
    /// <paramref name="cachedFrameGeneration"/> so shared renderers never inherit another host's palette.
    /// </summary>
    RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration) =>
        RenderFrame(arena, out cachedFrameGeneration);

    /// <summary>
    /// Optionally computes Flexbox layout into <paramref name="arena"/> without presenting a GPU frame
    /// (used for bounded Frame-1 convergence of variable-height <c>&lt;Virtualize&gt;</c> and focus traps).
    /// </summary>
    bool ComputeLayoutOnly(FrameArena arena)
    {
        _ = arena;
        return false;
    }

    /// <summary>Re-renders cached GPU instances using the current theme palette without relayout.</summary>
    RaviaRenderStats RedrawCached();

    /// <summary>
    /// Attempts cached GPU redraw; returns <c>false</c> when cached GPU batches were invalidated
    /// (e.g., aggressive image cache trim) and require a full render instead.
    /// </summary>
    bool TryRedrawCached(out RaviaRenderStats stats)
    {
        stats = RedrawCached();
        return true;
    }

    /// <summary>
    /// Attempts cached GPU redraw only when the underlying renderer's cached scene still matches
    /// <paramref name="expectedFrameGeneration"/> (preventing a shared renderer from redrawing another
    /// host's cached scene). Returns <c>false</c> when the cache was replaced or invalidated.
    /// </summary>
    bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
    {
        _ = expectedFrameGeneration;
        return TryRedrawCached(out stats);
    }

    /// <summary>
    /// Atomically verifies <paramref name="expectedFrameGeneration"/>, applies the owning host's
    /// <paramref name="palette"/>, and re-renders cached GPU instances without relayout.
    /// </summary>
    bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats) =>
        TryRedrawCached(expectedFrameGeneration, out stats);

    /// <summary>
    /// Dynamically toggles transparent swapchain compositing for sibling <c>&lt;NativeHost&gt;</c>
    /// underlays (returns <c>true</c> when applied or on headless/mock renderers; returns <c>false</c>
    /// when the active swapchain does not support transparent alpha compositing).
    /// </summary>
    bool SetTransparentSwapchain(bool enabled)
    {
        _ = enabled;
        return true;
    }

    /// <summary>Queries the currently configured physical render target dimensions (<c>0, 0</c> if unconfigured).</summary>
    void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight)
    {
        physicalWidth = 0;
        physicalHeight = 0;
    }

    /// <summary>
    /// Captures the most recently rendered scene into <paramref name="rgbaOutput"/> as tightly packed <c>Rgba8Unorm</c>.
    /// </summary>
    RaviaStatus TryCaptureRgba8(
        Span<byte> rgbaOutput,
        out uint physicalWidth,
        out uint physicalHeight,
        out RaviaRenderStats stats)
    {
        _ = rgbaOutput;
        physicalWidth = 0;
        physicalHeight = 0;
        stats = default;
        return RaviaStatus.UnsupportedFormat;
    }
}

/// <summary>
/// Outcome of a single <see cref="FrameLoopController.StepIfDirty"/> evaluation.
/// </summary>
public enum FrameStepKind
{
    /// <summary>Scene was clean; 0 GPU frames rendered (0.0% idle CPU).</summary>
    Idle = 0,

    /// <summary>Full scene render + Flexbox layout + GPU submission occurred.</summary>
    FullRender = 1,

    /// <summary>O(1) theme palette UBO swap + cached GPU redraw occurred (0 relayouts).</summary>
    CachedThemeRedraw = 2,

    /// <summary>Offscreen <c>&lt;GpuViewport&gt;</c> pass + cached GPU UI composite occurred (0 relayouts, 0 B GC).</summary>
    CachedViewportRedraw = 3,

    /// <summary>Decoded <c>&lt;Video&gt;</c> frame upload + cached GPU UI composite occurred (0 relayouts, 0 B GC).</summary>
    CachedVideoRedraw = 4,
}

/// <summary>
/// Result of <see cref="FrameLoopController.StepIfDirty"/>.
/// </summary>
public readonly record struct FrameStepResult(FrameStepKind Kind, RaviaRenderStats Stats);

/// <summary>
/// Pure demand-driven frame loop state machine guaranteeing 0 idle renders when clean,
/// O(1) theme swaps without Flexbox relayout, reactive input routing, and spring ticking.
/// </summary>
public sealed partial class FrameLoopController : IImeHostTarget, IAccessibilityHostTarget
{
    private readonly IRaviaScene _scene;
    private readonly FrameArena _arena;
    private IFrameRenderer _renderer;
    private ViewportMetrics _metrics;
    private ThemePalette _activePalette;
    private bool _hasRenderedInitialFrame;
    private long _lastRenderedFrameGeneration;
    private bool _layoutDirty;
    private bool _themeDirty;
    private bool _viewportOrSafeAreaChanged;
    private InputModality _activeInputModality;
    private bool _surfaceAttached = true;
    private bool _transparentSwapchainActive;
    private bool _transparentSwapchainSupported = true;
    private AppLifecycleState _lifecycleState = AppLifecycleState.Active;
    private Action? _afterRenderSync;
    private uint _accessibilityVersion;
    private Action<AccessibilityNotificationKind>? _a11yNotify;
    private uint _lastA11yFocusedComp;
    private uint _lastA11yFocusedKey;

    /// <summary>Creates a demand-driven frame loop controller.</summary>
    public FrameLoopController(
        IRaviaScene scene,
        FrameArena arena,
        IFrameRenderer renderer,
        ViewportMetrics initialMetrics)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(renderer);
        _scene = scene;
        _arena = arena;
        _renderer = renderer;
        _metrics = initialMetrics;
        _activeInputModality = initialMetrics.InitialModality;
        ApplyThemePalette(scene.InitialPalette);
        _layoutDirty = true;
    }

    /// <summary>Current per-window viewport metrics.</summary>
    public ViewportMetrics CurrentMetrics => _metrics;

    /// <summary>Current host application foreground/background lifecycle state.</summary>
    public AppLifecycleState CurrentLifecycleState => _lifecycleState;

    /// <summary>True when a live GPU swapchain surface is currently attached and safe to render into.</summary>
    public bool IsSurfaceAttached => _surfaceAttached;

    /// <summary>True when transparent swapchain compositing is currently active for visible <c>&lt;NativeHost&gt;</c> underlays.</summary>
    public bool IsTransparentSwapchainActive => _transparentSwapchainActive;

    /// <summary>False when the active GPU swapchain rejected transparent compositing (<c>UnsupportedFormat</c>).</summary>
    public bool IsTransparentSwapchainSupported => _transparentSwapchainSupported;

    /// <summary>Current active GPU <see cref="ThemePalette"/>.</summary>
    public ThemePalette ActivePalette => _activePalette;

    /// <summary>Total full layout+render frames executed.</summary>
    public int FullRenderCount { get; private set; }

    /// <summary>Total O(1) cached theme redraws executed without relayout.</summary>
    public int CachedRedrawCount { get; private set; }

    /// <summary>Total frames presented (full + cached).</summary>
    public int TotalPresentedFrames => FullRenderCount + CachedRedrawCount;

    /// <summary>True when layout, theme, component state, viewport redraw, video redraw, or Hot Reload invalidations require a frame.</summary>
    public bool IsDirty =>
        _surfaceAttached &&
        _lifecycleState != AppLifecycleState.Background &&
        (!_hasRenderedInitialFrame || _layoutDirty || _themeDirty || _scene.HasPendingUpdates || _scene.HasPendingViewportRedraws || _scene.HasPendingVideoRedraws);

    /// <summary>True while at least one spring, scroll, viewport animation, or video playback is active and the host is foregrounded with an attached surface.</summary>
    public bool HasActiveAnimations =>
        _surfaceAttached &&
        _lifecycleState != AppLifecycleState.Background &&
        (_scene.HasActiveAnimations || _scene.HasActiveViewportAnimations || _scene.HasActiveVideoPlayback);

    /// <summary>True when active pointer capture belongs to a raw <c>OnPointerMove</c> drag target (e.g., <c>&lt;GpuViewport&gt;</c>).</summary>
    public bool HasRawPointerMoveCapture => _scene.HasRawPointerMoveCapture;

    /// <summary>
    /// Detaches the active GPU surface (e.g., Android <c>SurfaceHolder.Callback.SurfaceDestroyed</c>),
    /// blocking rendering while preserving dirty layout/theme flags for clean recreation on resume.
    /// </summary>
    public void SuspendSurface()
    {
        _surfaceAttached = false;
        _transparentSwapchainActive = false;
        _transparentSwapchainSupported = true;
        _layoutDirty = true;
        _themeDirty = true;
        _lastRenderedFrameGeneration = 0;
        _scene.NotifyGpuDeviceLost();
        _scene.NotifyVideoDeviceLost();
        _scene.HideNativeHosts();
        _afterRenderSync?.Invoke();
    }

    /// <summary>
    /// Re-attaches a newly created <see cref="IFrameRenderer"/> after <see cref="SuspendSurface"/>
    /// (e.g., Android <c>SurfaceHolder.Callback.SurfaceCreated</c>) and marks layout + theme dirty.
    /// </summary>
    public void ResumeSurface(IFrameRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _renderer = renderer;
        _surfaceAttached = true;
        _transparentSwapchainActive = false;
        _transparentSwapchainSupported = true;
        _lastRenderedFrameGeneration = 0;
        _layoutDirty = true;
        _themeDirty = true;
    }

    /// <summary>
    /// Updates safe-area and software keyboard insets without reconfiguring the GPU swapchain.
    /// </summary>
    public FrameStepResult HandleSafeAreaChanged(SafeAreaInsets safeArea) =>
        HandleResize(_metrics.WithSafeArea(safeArea));

    /// <summary>
    /// Handles a host <see cref="AppLifecycleState"/> transition: aggressively trims GPU image caches
    /// and pauses rendering/animations when entering <see cref="AppLifecycleState.Background"/>,
    /// and forces a fresh repaint when returning to <see cref="AppLifecycleState.Active"/>.
    /// </summary>
    public void HandleLifecycleChanged(AppLifecycleState state)
    {
        AppLifecycleState previous = _lifecycleState;
        _lifecycleState = state;

        SceneInvalidation invalidation = default;
        _scene.OnLifecycleChanged(state, ref invalidation);
        MergeInvalidation(in invalidation);

        if (state == AppLifecycleState.Background)
        {
            _scene.TrimImageCache(aggressive: true);
            _scene.PurgeGpuViewports(aggressive: true);
            _scene.PurgeVideos(aggressive: true);
            _scene.HideNativeHosts();
            _ = SetTransparentSwapchainIfChanged(false);
            _layoutDirty = true;
            _themeDirty = true;
            _afterRenderSync?.Invoke();
        }
        else if (state == AppLifecycleState.Active && previous == AppLifecycleState.Background)
        {
            _layoutDirty = true;
        }
    }

    /// <summary>
    /// Handles an OS <see cref="MemoryPressureLevel"/> warning, trimming offscreen GPU image caches on
    /// <see cref="MemoryPressureLevel.Warning"/> or purging 100% of GPU image, viewport, and video textures on
    /// <see cref="MemoryPressureLevel.Critical"/>.
    /// </summary>
    public void HandleMemoryPressure(MemoryPressureLevel level)
    {
        SceneInvalidation invalidation = default;
        _scene.OnMemoryPressure(level, ref invalidation);
        MergeInvalidation(in invalidation);

        if (level == MemoryPressureLevel.Warning)
        {
            _scene.TrimImageCache(aggressive: false);
            _scene.PurgeVideos(aggressive: false);
        }
        else if (level == MemoryPressureLevel.Critical)
        {
            _scene.TrimImageCache(aggressive: true);
            _scene.PurgeGpuViewports(aggressive: true);
            _scene.PurgeVideos(aggressive: true);
            _layoutDirty = true;
        }
    }

    /// <summary>Cancels active pointer press/hover/capture without firing click or blurring focus.</summary>
    public bool HandlePointerCancel()
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPointerCancel(ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Launches a mobile touch fling velocity at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public bool HandleTouchFling(float x, float y, float velocityX, float velocityY)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnTouchFling(x, y, velocityX, velocityY, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Enables or disables opt-in mobile pooled native <c>&lt;TextInput&gt;</c> overlay suppression on the scene.</summary>
    public void SetUseNativeTextInputOverlay(bool enabled) => _scene.SetUseNativeTextInputOverlay(enabled);

    /// <summary>Temporarily suppresses mobile native <c>&lt;TextInput&gt;</c> focus activation and GPU text hiding during touch-slop disambiguation.</summary>
    public void SetSuppressNativeOverlayActivation(bool suppress)
    {
        SceneInvalidation invalidation = default;
        _scene.SetSuppressNativeOverlayActivation(suppress, ref invalidation);
        MergeInvalidation(in invalidation);
    }

    /// <summary>Records the currently visible pooled native mobile <c>&lt;TextInput&gt;</c> overlay target (<c>0, 0</c> when hidden).</summary>
    public void SetActiveNativeOverlayTarget(uint componentId, uint stableKey)
    {
        SceneInvalidation invalidation = default;
        _scene.SetActiveNativeOverlayTarget(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
    }

    /// <summary>Registers an optional callback invoked after each full render (used by <c>NativeTextInputOverlayCoordinator</c>).</summary>
    public void SetAfterRenderSyncHandler(Action? handler) => _afterRenderSync = handler;

    /// <summary>Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> for the focused <c>&lt;TextInput&gt;</c>.</summary>
    public bool TryGetNativeTextInputOverlaySpec(out NativeTextInputOverlaySpec spec) =>
        _scene.TryGetNativeTextInputOverlaySpec(in _activePalette, out spec);

    /// <summary>Decodes focused <c>&lt;TextInput&gt;</c> text and optional placeholder strictly on target switch or revision mismatch.</summary>
    public bool TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? placeholder) =>
        _scene.TryGetFocusedTextInputTextAndPlaceholder(out text, out placeholder);

    /// <summary>Applies a UTF-8 edit from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlayEdit(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlayEdit(
            componentId,
            stableKey,
            utf8,
            selectionStartUtf16,
            selectionLengthUtf16,
            out newRevision,
            ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Handles a target-scoped blur from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlayBlur(uint componentId, uint stableKey)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlayBlur(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Handles a return/submit key from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlaySubmit(uint componentId, uint stableKey)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlaySubmit(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Marks the scene dirty for a full rebuild and Flexbox relayout on the next step.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>Queues an O(1) theme palette swap without marking layout dirty unless color transitions are active.</summary>
    public void SwapThemePalette(in ThemePalette palette) => ApplyThemePalette(in palette);

    /// <summary>Dispatches a key-down event with <see cref="KeyModifiers.None"/> to the scene.</summary>
    public bool HandleKeyDown(KeyCode key) => HandleKeyDown(key, KeyModifiers.None);

    /// <summary>Dispatches a key-down event with <paramref name="modifiers"/> to the scene and merges invalidations.</summary>
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers)
    {
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null && _diagnosticsSession.HandleKeyDown(key, modifiers, this))
        {
            return true;
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnKeyDown(key, modifiers, ref invalidation, _arena);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Dispatches printable UTF-8 text input to the scene and merges invalidations.</summary>
    public bool HandleTextInput(ReadOnlySpan<byte> utf8)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnTextInput(utf8, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public ImeFocusState GetImeFocusState() => _scene.GetImeFocusState();

    /// <inheritdoc />
    public bool TryGetImeCaretRect(out float x, out float y, out float width, out float height) =>
        _scene.TryGetImeCaretRect(out x, out y, out width, out height);

    /// <inheritdoc />
    public bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16) =>
        _scene.TryGetImeSelectionUtf16(out locationUtf16, out lengthUtf16);

    /// <inheritdoc />
    public bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16) =>
        _scene.TryGetImeMarkedRangeUtf16(out locationUtf16, out lengthUtf16);

    /// <inheritdoc />
    public bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16) =>
        _scene.TryCopyImeSubstringUtf8(
            locationUtf16,
            lengthUtf16,
            destination,
            out bytesWritten,
            out actualLocationUtf16,
            out actualLengthUtf16);

    /// <inheritdoc />
    public bool HandleImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeSetMarkedText(
            utf8,
            selectedLocationUtf16,
            selectedLengthUtf16,
            replaceLocationUtf16,
            replaceLengthUtf16,
            ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool HandleImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeCommitText(utf8, replaceLocationUtf16, replaceLengthUtf16, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool HandleImeUnmarkText()
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeUnmarkText(ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Registers the host callback discarding OS IME marked text when focus/programmatic edits interrupt composition.</summary>
    public void SetDiscardImeHandler(Action? handler) => _scene.SetDiscardImeHandler(handler);

    /// <inheritdoc />
    public uint AccessibilityVersion => _accessibilityVersion;

    /// <inheritdoc />
    public AccessibilityTree BuildAccessibilityTree() =>
        _scene.BuildAccessibilityTree(_arena, _accessibilityVersion);

    /// <inheritdoc />
    public bool PerformAccessibilityPress(uint componentId, uint stableKey, ushort eventSlotId)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnAccessibilityPress(componentId, stableKey, eventSlotId, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled)
        {
            BumpAccessibilityVersion();
            _a11yNotify?.Invoke(AccessibilityNotificationKind.LayoutChanged);
        }

        return handled;
    }

    /// <inheritdoc />
    public bool PerformAccessibilityAdjust(uint componentId, uint stableKey, ushort eventSlotId, bool increment)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnAccessibilityAdjust(componentId, stableKey, eventSlotId, increment, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled)
        {
            BumpAccessibilityVersion();
            _a11yNotify?.Invoke(AccessibilityNotificationKind.ValueChanged);
        }

        return handled;
    }

    /// <inheritdoc />
    public bool PerformAccessibilityFocus(uint componentId, uint stableKey)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnAccessibilityFocus(componentId, stableKey, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled)
        {
            _scene.GetFocusedAccessibilityTarget(out _lastA11yFocusedComp, out _lastA11yFocusedKey);
            BumpAccessibilityVersion();
            _a11yNotify?.Invoke(AccessibilityNotificationKind.FocusChanged);
        }

        return handled;
    }

    /// <inheritdoc />
    public bool PerformAccessibilitySetValue(uint componentId, uint stableKey, string value)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnAccessibilitySetValue(componentId, stableKey, value, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled)
        {
            BumpAccessibilityVersion();
            _a11yNotify?.Invoke(AccessibilityNotificationKind.ValueChanged);
        }

        return handled;
    }

    /// <inheritdoc />
    public bool PerformAccessibilitySetSelectedTextRange(uint componentId, uint stableKey, int locationUtf16, int lengthUtf16)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnAccessibilitySetSelectedTextRange(
            componentId,
            stableKey,
            locationUtf16,
            lengthUtf16,
            _arena,
            ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled)
        {
            BumpAccessibilityVersion();
            _a11yNotify?.Invoke(AccessibilityNotificationKind.ValueChanged);
        }

        return handled;
    }

    /// <inheritdoc />
    public void SetAccessibilityNotificationHandler(Action<AccessibilityNotificationKind>? handler)
    {
        _a11yNotify = handler;
        if (handler is not null)
        {
            _scene.GetFocusedAccessibilityTarget(out _lastA11yFocusedComp, out _lastA11yFocusedKey);
        }
    }

    private void BumpAccessibilityVersion()
    {
        unchecked
        {
            _accessibilityVersion++;
            if (_accessibilityVersion == 0)
            {
                _accessibilityVersion = 1;
            }
        }
    }

    /// <summary>Dispatches a pointer or scroll event to the scene against the active laid-out arena.</summary>
    public bool HandlePointerEvent(in PointerInputEvent e)
    {
        UpdateActiveInputModality(e.Modality);
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null && _diagnosticsSession.InterceptPointerEvent(in e, this, _arena))
        {
            return true;
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPointerEvent(in e, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Notifies the scene that the host window resigned key focus.</summary>
    public void HandleWindowResignKey()
    {
        SceneInvalidation invalidation = default;
        _scene.OnWindowResignKey(ref invalidation);
        MergeInvalidation(in invalidation);
    }

    /// <summary>Advances active scene spring animations, <c>&lt;GpuViewport&gt;</c> ticks, and playing <c>&lt;Video&gt;</c> slots by <paramref name="deltaTimeSeconds"/>.</summary>
    /// <returns><c>true</c> if any control, viewport, or video stepped.</returns>
    public bool TickAnimations(float deltaTimeSeconds)
    {
        SceneInvalidation invalidation = default;
        bool stepped = _scene.TickAnimations(deltaTimeSeconds, ref invalidation);
        MergeInvalidation(in invalidation);
        stepped |= _scene.TickGpuViewports(deltaTimeSeconds);
        stepped |= _scene.TickVideos(deltaTimeSeconds);
        return stepped;
    }

    /// <summary>
    /// Handles a synchronous window resize or DPI backing change, immediately resizing the
    /// swapchain and presenting an updated frame so live resizing has zero lag or flicker.
    /// </summary>
    public FrameStepResult HandleResize(ViewportMetrics newMetrics)
    {
        bool sizeChanged =
            newMetrics.PhysicalWidth != _metrics.PhysicalWidth ||
            newMetrics.PhysicalHeight != _metrics.PhysicalHeight ||
            MathF.Abs(newMetrics.LogicalWidth - _metrics.LogicalWidth) > 0.001f ||
            MathF.Abs(newMetrics.LogicalHeight - _metrics.LogicalHeight) > 0.001f ||
            MathF.Abs(newMetrics.DpiScale - _metrics.DpiScale) > 0.0001f;
        SafeAreaInsets currentSafeArea = _metrics.SafeArea;
        bool safeAreaChanged = !newMetrics.SafeArea.ApproximatelyEquals(in currentSafeArea);

        _metrics = newMetrics;
        if (!sizeChanged && !safeAreaChanged)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        if (sizeChanged && _surfaceAttached)
        {
            _renderer.Resize(newMetrics.PhysicalWidth, newMetrics.PhysicalHeight);
        }

        _viewportOrSafeAreaChanged = true;
        _layoutDirty = true;
        return StepIfDirty();
    }

    /// <summary>
    /// Executes at most one frame if dirty, or returns <see cref="FrameStepKind.Idle"/> (0 GPU work)
    /// when the scene is clean, backgrounded, or detached from a live GPU surface.
    /// </summary>
    public FrameStepResult StepIfDirty()
    {
        if (!_surfaceAttached || _lifecycleState == AppLifecycleState.Background)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        long frameStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        if (RaviaDiagnosticsRegistry.IsSupported &&
            _diagnosticsSession is { IsOverlayActive: true } &&
            (_themeDirty || _scene.HasPendingViewportRedraws || _scene.HasPendingVideoRedraws))
        {
            _layoutDirty = true;
        }

        if (!_hasRenderedInitialFrame || _layoutDirty || _scene.HasPendingUpdates)
        {
            // Mark layout dirty before _scene.Render drains pending updates so a transient
            // RenderFailed (e.g. occluded/minimized swapchain) preserves dirty state for retry.
            _layoutDirty = true;
            long diagAllocBefore = SampleDiagnosticsThreadAllocBeforeFrame();

            if (_themeDirty)
            {
                _renderer.SetTheme(in _activePalette);
            }

            SafeAreaInsets activeSafeArea = _metrics.SafeArea;
            FrameBuilder builder = _arena.BeginFrame(
                _metrics.LogicalWidth,
                _metrics.LogicalHeight,
                _metrics.DpiScale,
                in activeSafeArea,
                _activeInputModality);
            _scene.Render(ref builder, _metrics);

            // Bounded pre-present layout-settle pass (max 2 layout-only passes) gated strictly on
            // initial frame, unsettled waiters, pending scroll settle, or viewport/safe-area changes
            // with active waiters — keeping steady-state hover/typing/animation frames at 1x taffy layout.
            bool hasFreshLayout = RunPrePresentSettlePassIfNeeded(in activeSafeArea);

            if (_scene.HasGpuViewports || _scene.HasVideos || _scene.HasNativeHosts)
            {
                if (!hasFreshLayout)
                {
                    _ = _renderer.ComputeLayoutOnly(_arena);
                }

                if (_scene.HasGpuViewports)
                {
                    _scene.PrepareGpuViewports(_arena);
                }

                if (_scene.HasVideos)
                {
                    _scene.PrepareVideos(_arena);
                }

                if (!_transparentSwapchainSupported)
                {
                    _ = _scene.SyncNativeHosts(_arena, hostVisible: false);
                }
                else
                {
                    bool anyVisibleUnderlay = _scene.SyncNativeHosts(_arena, hostVisible: true);
                    if (!SetTransparentSwapchainIfChanged(anyVisibleUnderlay) && anyVisibleUnderlay)
                    {
                        // Swapchain rejected transparent compositing (UnsupportedFormat): deactivate underlays
                        // immediately instead of leaving invisible native views active behind an opaque swapchain.
                        _ = _scene.SyncNativeHosts(_arena, hostVisible: false);
                    }
                }
            }
            else if (_transparentSwapchainActive)
            {
                bool anyVisibleUnderlay = _scene.SyncNativeHosts(_arena, hostVisible: true);
                _ = SetTransparentSwapchainIfChanged(anyVisibleUnderlay);
            }

            RaviaRenderStats stats = RenderFrameWithDiagnosticsOverlayIfActive(
                hasFreshLayout,
                frameStartTimestamp,
                diagAllocBefore,
                out long renderedFrameGen);
            _lastRenderedFrameGeneration = renderedFrameGen;
            _scene.OnAfterRender(_arena);
            _themeDirty = false;
            _layoutDirty = false;
            _viewportOrSafeAreaChanged = false;
            _hasRenderedInitialFrame = true;
            FullRenderCount++;
            BumpAccessibilityVersion();
            if (_a11yNotify is not null)
            {
                _a11yNotify(AccessibilityNotificationKind.LayoutChanged);
                _scene.GetFocusedAccessibilityTarget(out uint focComp, out uint focKey);
                if (focComp != _lastA11yFocusedComp || focKey != _lastA11yFocusedKey)
                {
                    _lastA11yFocusedComp = focComp;
                    _lastA11yFocusedKey = focKey;
                    _a11yNotify(AccessibilityNotificationKind.FocusChanged);
                }
            }

            if (!_suppressAfterRenderSync)
            {
                _afterRenderSync?.Invoke();
            }

            SyncCanHandleBack();
            return new FrameStepResult(FrameStepKind.FullRender, stats);
        }

        if (_themeDirty || _scene.HasPendingViewportRedraws || _scene.HasPendingVideoRedraws)
        {
            long diagAllocBefore = SampleDiagnosticsThreadAllocBeforeFrame();
            bool hadThemeDirty = _themeDirty;
            bool hadViewportDirty = _scene.HasPendingViewportRedraws;
            bool hadVideoDirty = _scene.HasPendingVideoRedraws;
            if (hadThemeDirty)
            {
                _renderer.SetTheme(in _activePalette);
            }

            if (hadViewportDirty && !_scene.RenderDirtyGpuViewportsOnly())
            {
                _scene.RestoreViewportDirtyAfterFailedRedraw();
                if (hadVideoDirty)
                {
                    _scene.RestoreVideoDirtyAfterFailedRedraw();
                }

                _layoutDirty = true;
                return StepIfDirty();
            }

            bool submittedVideo = false;
            if (hadVideoDirty)
            {
                submittedVideo = _scene.SubmitDirtyVideosOnly();
                if (!submittedVideo)
                {
                    if (_scene.HasVideosNeedingPrepare)
                    {
                        if (hadViewportDirty)
                        {
                            _scene.RestoreViewportDirtyAfterFailedRedraw();
                        }

                        _layoutDirty = true;
                        return StepIfDirty();
                    }

                    if (!hadThemeDirty && !hadViewportDirty)
                    {
                        return new FrameStepResult(FrameStepKind.Idle, default);
                    }
                }
            }

            bool cachedOk;
            RaviaRenderStats stats;
            try
            {
                cachedOk = _renderer.TryRedrawCached(_lastRenderedFrameGeneration, in _activePalette, out stats);
            }
            catch
            {
                if (hadViewportDirty)
                {
                    _scene.RestoreViewportDirtyAfterFailedRedraw();
                }

                if (submittedVideo)
                {
                    _scene.RestoreVideoDirtyAfterFailedRedraw();
                }

                throw;
            }

            if (cachedOk)
            {
                _themeDirty = false;
                CachedRedrawCount++;
                RecordCachedFrameTelemetry(frameStartTimestamp, diagAllocBefore, in stats);
                if (!_suppressAfterRenderSync)
                {
                    _afterRenderSync?.Invoke();
                }

                FrameStepKind stepKind = hadViewportDirty
                    ? FrameStepKind.CachedViewportRedraw
                    : submittedVideo
                        ? FrameStepKind.CachedVideoRedraw
                        : FrameStepKind.CachedThemeRedraw;
                return new FrameStepResult(stepKind, stats);
            }

            // Cached batches were invalidated or replaced by another host sharing the renderer; fall back to full render.
            if (hadViewportDirty)
            {
                _scene.RestoreViewportDirtyAfterFailedRedraw();
            }

            if (submittedVideo)
            {
                _scene.RestoreVideoDirtyAfterFailedRedraw();
            }

            _layoutDirty = true;
            _themeDirty = true;
            return StepIfDirty();
        }

        return new FrameStepResult(FrameStepKind.Idle, default);
    }

    private bool SetTransparentSwapchainIfChanged(bool enabled)
    {
        if (enabled == _transparentSwapchainActive)
        {
            return !enabled || _transparentSwapchainSupported;
        }

        if (enabled && !_transparentSwapchainSupported)
        {
            return false;
        }

        if (!_renderer.SetTransparentSwapchain(enabled))
        {
            if (enabled)
            {
                _transparentSwapchainSupported = false;
                _transparentSwapchainActive = false;
            }

            return false;
        }

        _transparentSwapchainActive = enabled;
        return true;
    }

    private void MergeInvalidation(in SceneInvalidation invalidation)
    {
        if (invalidation.LayoutDirty)
        {
            _layoutDirty = true;
        }

        if (invalidation.ThemeDirty)
        {
            ThemePalette pending = invalidation.PendingPalette;
            ApplyThemePalette(in pending);
        }
    }

    private void ApplyThemePalette(in ThemePalette palette)
    {
        _activePalette = palette;
        _arena.SetActivePalette(in _activePalette);
        _themeDirty = true;
        if (_scene.HasActiveColorAnimations)
        {
            _scene.OnThemePaletteSwapped();
            _layoutDirty = true;
        }
    }
}
