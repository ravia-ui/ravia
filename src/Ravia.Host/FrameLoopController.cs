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

    /// <summary>Reconfigures render target physical dimensions and logical-to-physical DPI scale.</summary>
    void Resize(uint physicalWidth, uint physicalHeight, float dpiScale) => Resize(physicalWidth, physicalHeight);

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

    /// <summary>Queries live GPU image cache VRAM telemetry when backed by a native GPU renderer.</summary>
    bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        stats = default;
        return false;
    }

    /// <summary>Queries static renderer backend, requested mode, and fallback metadata (0 B GC).</summary>
    RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;

    /// <summary>
    /// Number of active CPU pixel buffers held by a built-in CPU software renderer (producer + optional presenter backing),
    /// or <c>0</c> when running on a GPU backend (0 B GC).
    /// </summary>
    int ActiveCpuPixelBufferCount => 0;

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
    /// <summary>No frame presented because the scene was clean, the step was declined or a retry expired.</summary>
    Idle = 0,

    /// <summary>Full scene render + Flexbox layout + GPU submission occurred.</summary>
    FullRender = 1,

    /// <summary>O(1) theme palette UBO swap + cached GPU redraw occurred (0 relayouts).</summary>
    CachedThemeRedraw = 2,

    /// <summary>Offscreen <c>&lt;GpuViewport&gt;</c> pass + cached GPU UI composite occurred (0 relayouts, 0 B GC).</summary>
    CachedViewportRedraw = 3,

    /// <summary>Decoded <c>&lt;Video&gt;</c> frame upload + cached GPU UI composite occurred (0 relayouts, 0 B GC).</summary>
    CachedVideoRedraw = 4,

    /// <summary>Surface acquisition timed out. No frame was presented.</summary>
    SurfaceTimeout = 5,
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
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private bool _hasSyncedInitialAccessibilityPreferences;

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
        _arena.SetDisplayFeature(initialMetrics.HasDisplayFeature, initialMetrics.PrimaryDisplayFeature);
        ApplyThemePalette(scene.InitialPalette);
        _layoutDirty = true;
    }

    /// <summary>Current OS accessibility and appearance preferences synchronized into the scene and arena.</summary>
    public AccessibilityPreferences AccessibilityPreferences => _accessibilityPreferences;

    /// <summary>
    /// Updates OS accessibility &amp; appearance preferences, cascading to components and syncing
    /// <see cref="FramePacket.FrameFlags"/> and <see cref="FramePacket.OsTextScale"/>.
    /// When only <see cref="SystemColorScheme"/> changes and no component reads <see cref="AccessibilityPreferences"/>,
    /// takes the O(1) <see cref="FrameStepKind.CachedThemeRedraw"/> path (0 relayouts).
    /// </summary>
    public FrameStepResult UpdateAccessibilityPreferences(
        in AccessibilityPreferences preferences,
        bool renderIfDirty = true)
    {
        if (_hasSyncedInitialAccessibilityPreferences && preferences.Equals(_accessibilityPreferences))
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        bool flagsOrScaleChanged =
            !_hasRenderedInitialFrame ||
            preferences.ToFramePacketFlags() != _accessibilityPreferences.ToFramePacketFlags() ||
            MathF.Abs(preferences.OsTextScale - _accessibilityPreferences.OsTextScale) > 0.001f ||
            preferences.PrefersReducedMotion != _accessibilityPreferences.PrefersReducedMotion;

        _accessibilityPreferences = preferences;
        _hasSyncedInitialAccessibilityPreferences = true;
        _arena.SetAccessibilityPreferences(in preferences);
        NotifyAppearanceOsColorSchemeChanged(preferences.SystemColorScheme);

        SceneInvalidation invalidation = default;
        _scene.OnAccessibilityPreferencesChanged(in preferences, ref invalidation);
        MergeInvalidation(in invalidation);

        if (flagsOrScaleChanged)
        {
            _layoutDirty = true;
        }

        return renderIfDirty && _hasRenderedInitialFrame
            ? StepIfDirty()
            : new FrameStepResult(FrameStepKind.Idle, default);
    }

    /// <summary>
    /// Updates active foldable display features (hinges/folds) at constant viewport dimensions,
    /// triggering a layout frame whenever the primary separating feature changes.
    /// </summary>
    public FrameStepResult UpdateDisplayFeatures(ReadOnlySpan<Ravia.Bridge.DisplayFeatureRect> features) =>
        _zeroSize ? default : HandleResize(_metrics.WithDisplayFeatures(features));

    /// <summary>
    /// Updates the active <see cref="RenderCapabilities"/> mask on the controller's <see cref="FrameArena"/>
    /// and marks the demand-driven loop dirty so an idle host immediately re-renders when capabilities change (0 B GC).
    /// Returns <c>true</c> when the sanitized capability mask changed.
    /// </summary>
    public bool SetRenderCapabilities(RenderCapabilities capabilities)
    {
        uint prevEpoch = _arena.CapabilitiesEpoch;
        _arena.SetRenderCapabilities(capabilities);
        bool changed = _arena.CapabilitiesEpoch != prevEpoch;
        if (changed)
        {
            _layoutDirty = true;
        }

        // Always notify the host with the sanitized requested capabilities so hosts that clamp
        // dynamic capabilities (e.g. SDR display clamping ExtendedDynamicRange) still observe
        // explicit capability disables when the clamped mask already matches.
        _onRenderCapabilitiesChanged?.Invoke(_arena.ActiveCapabilities);
        return changed || _arena.CapabilitiesEpoch != prevEpoch;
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
        !_hidden && !_zeroSize && (!_isolated || _freshBudget) && _surfaceAttached &&
        _lifecycleState != AppLifecycleState.Background &&
        (!_hasRenderedInitialFrame || _layoutDirty || _themeDirty || (_appearanceHandle is { HasPendingVisualWork: true }) || _scene.HasPendingUpdates || _scene.HasPendingViewportRedraws || _scene.HasPendingVideoRedraws);

    /// <summary>True while at least one spring, scroll, viewport animation, or video playback is active and the host is foregrounded with an attached surface.</summary>
    public bool HasActiveAnimations =>
        !_hidden && !_zeroSize && !_isolated && _surfaceAttached &&
        _lifecycleState != AppLifecycleState.Background &&
        (_scene.HasActiveAnimations || _scene.HasActiveViewportAnimations || _scene.HasActiveVideoPlayback);

    /// <summary>True when active pointer capture belongs to a raw <c>OnPointerMove</c> drag target (e.g., <c>&lt;GpuViewport&gt;</c>).</summary>
    public bool HasRawPointerMoveCapture => !InputBlocked && _scene.HasRawPointerMoveCapture;
    internal bool PendingView => _scene is IViewScene { Pending: true };

    /// <summary>
    /// Detaches the active GPU surface (e.g., Android <c>SurfaceHolder.Callback.SurfaceDestroyed</c>),
    /// blocking rendering while preserving dirty layout/theme flags for clean recreation on resume.
    /// </summary>
    public void SuspendSurface()
    {
        Exception? failure = null;
        try { SuspendRecovery(); }
        catch (Exception ex) { failure = ex; }
        try { _activeTouchRecognizer?.Reset(); }
        catch (Exception ex) { failure ??= ex; }
        try { _ = HandlePointerCancel(); }
        catch (Exception ex) { failure ??= ex; }
        _surfaceAttached = false;
        _transparentSwapchainActive = false;
        _transparentSwapchainSupported = true;
        _layoutDirty = true;
        _themeDirty = true;
        _lastRenderedFrameGeneration = 0;
        try { _scene.NotifyGpuDeviceLost(); }
        catch (Exception ex) { failure ??= ex; }
        try { _scene.NotifyVideoDeviceLost(); }
        catch (Exception ex) { failure ??= ex; }
        try { _scene.HideNativeHosts(); }
        catch (Exception ex) { failure ??= ex; }
        // Retire outstanding holds only after the old placements are hidden.
        try { ResetHeldInput(); }
        catch (Exception ex) { failure ??= ex; }
        try { _afterRenderSync?.Invoke(); }
        catch (Exception ex) { failure ??= ex; }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    /// <summary>
    /// Re-attaches a newly created <see cref="IFrameRenderer"/> after <see cref="SuspendSurface"/>
    /// (e.g., Android <c>SurfaceHolder.Callback.SurfaceCreated</c>) and marks layout + theme dirty.
    /// </summary>
    public void ResumeSurface(IFrameRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (!ReferenceEquals(_renderer, renderer) || !_surfaceAttached)
        {
            SuspendRecovery();
            ResetHeldInput();
            NotifyAttachmentChanged();
        }
        _renderer = renderer;
        _surfaceAttached = true;
        RestoreRecovery();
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
        _zeroSize ? default : HandleResize(_metrics.WithSafeArea(safeArea));

    /// <summary>
    /// Handles a host <see cref="AppLifecycleState"/> transition: aggressively trims GPU image caches
    /// and pauses rendering/animations when entering <see cref="AppLifecycleState.Background"/>,
    /// and forces a fresh repaint when returning to <see cref="AppLifecycleState.Active"/>.
    /// </summary>
    public void HandleLifecycleChanged(AppLifecycleState state)
    {
        AppLifecycleState previous = _lifecycleState;
        _lifecycleState = state;
        if (state == AppLifecycleState.Background && previous != state) SuspendRecovery();
        if (state == AppLifecycleState.Active && previous == AppLifecycleState.Background) RestoreRecovery();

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

        RecordLifecycleCrashBreadcrumb(state);
    }

    /// <summary>Handles an OS <see cref="MemoryPressureLevel"/> warning, trimming offscreen GPU image caches on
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

        RecordMemoryPressureCrashBreadcrumb(level);
    }

    /// <inheritdoc />
    public uint AccessibilityVersion => _accessibilityVersion;

    /// <inheritdoc />
    public AccessibilityTree BuildAccessibilityTree() =>
        _isolated ? AccessibilityTree.Empty : _scene.BuildAccessibilityTree(_arena, _accessibilityVersion);

    /// <inheritdoc />
    public bool PerformAccessibilityPress(uint componentId, uint stableKey, ushort eventSlotId)
    {
        if (RequestSurfaceProbe()) return true;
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
        if (_isolated) return false;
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
        if (_isolated) return false;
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
        if (_isolated) return false;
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
        if (_isolated) return false;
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

    /// <summary>Advances active scene spring animations, <c>&lt;GpuViewport&gt;</c> ticks, and playing <c>&lt;Video&gt;</c> slots by <paramref name="deltaTimeSeconds"/>.</summary>
    /// <returns><c>true</c> if any control, viewport, or video stepped.</returns>
    public bool TickAnimations(float deltaTimeSeconds)
    {
        SceneInvalidation invalidation = default;
        if (_isolated || !SurfaceEligible) return false;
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
    public FrameStepResult HandleResize(ViewportMetrics newMetrics) => ResizeSurface(newMetrics, false);

    internal FrameStepResult ResizeSurface(ViewportMetrics newMetrics, bool force)
    {
        if (newMetrics.LogicalWidth <= 0 || newMetrics.LogicalHeight <= 0 ||
            newMetrics.PhysicalWidth == 0 || newMetrics.PhysicalHeight == 0)
        {
            _zeroSize = true;
            SuspendRecovery();
            return default;
        }

        if (_zeroSize)
        {
            _zeroSize = false;
            RestoreRecovery();
            force = true;
        }

        bool sizeChanged = force ||
            newMetrics.PhysicalWidth != _metrics.PhysicalWidth ||
            newMetrics.PhysicalHeight != _metrics.PhysicalHeight ||
            MathF.Abs(newMetrics.LogicalWidth - _metrics.LogicalWidth) > 0.001f ||
            MathF.Abs(newMetrics.LogicalHeight - _metrics.LogicalHeight) > 0.001f ||
            MathF.Abs(newMetrics.DpiScale - _metrics.DpiScale) > 0.0001f;
        SafeAreaInsets currentSafeArea = _metrics.SafeArea;
        bool safeAreaChanged = !newMetrics.SafeArea.ApproximatelyEquals(in currentSafeArea);
        bool displayFeatureChanged =
            newMetrics.HasDisplayFeature != _metrics.HasDisplayFeature ||
            (newMetrics.HasDisplayFeature && !newMetrics.PrimaryDisplayFeature.Equals(_metrics.PrimaryDisplayFeature));

        _metrics = newMetrics;
        if (!sizeChanged && !safeAreaChanged && !displayFeatureChanged)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        _arena.SetDisplayFeature(newMetrics.HasDisplayFeature, newMetrics.PrimaryDisplayFeature);
        if (sizeChanged && _surfaceAttached)
        {
            _renderer.Resize(newMetrics.PhysicalWidth, newMetrics.PhysicalHeight, newMetrics.DpiScale);
        }

        _viewportOrSafeAreaChanged = true;
        _layoutDirty = true;
        return StepIfDirty();
    }

    /// <summary>
    /// Executes at most one frame if dirty, or returns <see cref="FrameStepKind.Idle"/> (0 GPU work)
    /// when the scene is clean, backgrounded, or detached from a live GPU surface.
    /// </summary>
    public FrameStepResult StepIfDirty() => Step(0);

    private FrameStepResult StepCore()
    {
        if (!_surfaceAttached || _lifecycleState == AppLifecycleState.Background)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        FlushPendingAppearanceBeforeStep();
        _isSteppingFrame = true;
        try
        {
            return StepCoreBody();
        }
        finally
        {
            _isSteppingFrame = false;
        }
    }

    private FrameStepResult StepCoreBody()
    {
        long frameStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        if (RaviaDiagnosticsRegistry.IsSupported &&
            _diagnosticsSession is { IsOverlayActive: true } &&
            (_themeDirty || _scene.HasPendingViewportRedraws || _scene.HasPendingVideoRedraws))
        {
            _layoutDirty = true;
        }

        if (!_hasRenderedInitialFrame || _layoutDirty || _scene.HasPendingUpdates)
            return StepFull(frameStartTimestamp);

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
                RestoreDirtyProducers(true, hadVideoDirty);

                _layoutDirty = true;
                return StepFull(frameStartTimestamp);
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
                        return StepFull(frameStartTimestamp);
                    }

                    if (!hadThemeDirty && !hadViewportDirty)
                    {
                        return new FrameStepResult(FrameStepKind.Idle, default);
                    }
                }
            }

            bool cachedOk;
            RaviaRenderStats stats;
            long cachedGpuStart = RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null
                ? System.Diagnostics.Stopwatch.GetTimestamp()
                : 0L;
            try
            {
                cachedOk = PresentCached(out stats);
            }
            catch
            {
                // Run both cleanup hooks without replacing the original presentation/cancellation error.
                try { RestoreDirtyProducers(hadViewportDirty, submittedVideo); }
                catch { }
                throw;
            }

            if (cachedOk && !StepInvalidated)
            {
                long cachedGpuTicks = cachedGpuStart != 0L
                    ? System.Diagnostics.Stopwatch.GetTimestamp() - cachedGpuStart
                    : 0L;
                _themeDirty = false;
                CachedRedrawCount++;
                CompleteAppearanceCachedRedraw();
                if (hadViewportDirty && _scene is IViewScene viewScene) viewScene.Refresh(_arena);
                FrameStepKind stepKind = hadViewportDirty
                    ? FrameStepKind.CachedViewportRedraw
                    : submittedVideo
                        ? FrameStepKind.CachedVideoRedraw
                        : FrameStepKind.CachedThemeRedraw;
                RecordCachedFrameTelemetry(frameStartTimestamp, diagAllocBefore, cachedGpuTicks, stepKind, in stats);
                if (!_suppressAfterRenderSync)
                {
                    _afterRenderSync?.Invoke();
                }

                return new FrameStepResult(stepKind, stats);
            }

            // Cached batches were invalidated or replaced by another host sharing the renderer; fall back to full render.
            RestoreDirtyProducers(hadViewportDirty, submittedVideo);

            if (SubmissionFailed) return default;
            _layoutDirty = true;
            _themeDirty = true;
            return StepFull(frameStartTimestamp);
        }

        return new FrameStepResult(FrameStepKind.Idle, default);
    }

    private FrameStepResult StepFull(long frameStartTimestamp)
    {
        if (StepInvalidated) return default;

        // Mark layout dirty before _scene.Render drains pending updates so a transient
        // RenderFailed (e.g. occluded/minimized swapchain) preserves dirty state for retry.
        _layoutDirty = true;
        bool recordPhaseTimings = RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null;
        long buildTicks = 0L;
        long layoutTicks = 0L;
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
        long buildStart = recordPhaseTimings ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        _scene.Render(ref builder, _metrics);
        if (StepInvalidated) return default;
        if (recordPhaseTimings)
        {
            buildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - buildStart;
        }

        // Bounded pre-present layout-settle pass (max 2 layout-only passes) gated strictly on
        // initial frame, unsettled waiters, pending scroll settle, or viewport/safe-area changes
        // with active waiters — keeping steady-state hover/typing/animation frames at 1x taffy layout.
        bool hasFreshLayout = RunPrePresentSettlePassIfNeeded(
            in activeSafeArea,
            recordPhaseTimings,
            ref buildTicks,
            ref layoutTicks);

        bool windowBackdropActive = EvaluateWindowMaterialBackdropForFrame();
        if (_scene.HasGpuViewports || _scene.HasVideos || _scene.HasNativeHosts)
        {
            if (!hasFreshLayout)
            {
                hasFreshLayout = RunComputeLayoutOnlyTimed(recordPhaseTimings, ref layoutTicks);
            }

            if (_scene.HasGpuViewports)
            {
                _preparedViewports = true;
                _scene.PrepareGpuViewports(_arena);
            }

            if (_scene.HasVideos)
            {
                _preparedVideos = true;
                _scene.PrepareVideos(_arena);
            }

            if (StepInvalidated) return default;
            ReconcileNativeHostsAndSwapchainTransparency(windowBackdropActive);
        }
        else if (windowBackdropActive || _transparentSwapchainActive)
        {
            if (StepInvalidated) return default;
            ReconcileNativeHostsAndSwapchainTransparency(windowBackdropActive);
        }

        if (_scene.HasCurrentFrameFlipLayoutTargets && !hasFreshLayout)
        {
            hasFreshLayout = RunComputeLayoutOnlyTimed(recordPhaseTimings, ref layoutTicks);
        }

        if (_scene.HasAnyFlipLayoutTargets)
        {
            _scene.ApplyPostLayoutFlip(_arena, hasFreshLayout, snapToLayout: _viewportOrSafeAreaChanged);
        }

        bool hasHeroTargets = _scene.HasCurrentFrameHeroTargets;
        if (hasHeroTargets && !hasFreshLayout)
        {
            hasFreshLayout = RunComputeLayoutOnlyTimed(recordPhaseTimings, ref layoutTicks);
        }

        if (hasHeroTargets)
        {
            _scene.ApplyPostLayoutHero(_arena);
        }

        RaviaRenderStats stats;
        long renderedFrameGen;
        long diagFrameAllocBytes;
        try
        {
            stats = RenderFrameWithDiagnosticsOverlayIfActive(
                hasFreshLayout,
                frameStartTimestamp,
                diagAllocBefore,
                buildTicks,
                layoutTicks,
                out renderedFrameGen,
                out diagFrameAllocBytes);
        }
        catch when (hasHeroTargets)
        {
            try { _scene.RestorePostLayoutHero(_arena); }
            catch { /* Preserve the original submission or cancellation error. */ }
            throw;
        }

        if (hasHeroTargets) _scene.RestorePostLayoutHero(_arena);
        if (SubmissionFailed || !TryCommitRecovery()) return default;
        _preparedVideos = _preparedViewports = false;
        _lastRenderedFrameGeneration = renderedFrameGen;
        _scene.OnAfterRender(_arena);
        NativeOverlaySink?.OnFramePresented();
        _themeDirty = false;
        _layoutDirty = false;
        _viewportOrSafeAreaChanged = false;
        _hasRenderedInitialFrame = true;
        FullRenderCount++;
        CompleteAppearanceFullRender();
        NotifyDiagnosticsAfterFrame(in stats, diagFrameAllocBytes);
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

    /// <summary>
    /// Optional Lane-D interactive overlay sink (set by platform hosts whose native-host backend supports
    /// <c>INativeHostLayerSurface</c> overlays). <c>null</c> keeps the legacy underlay-only behaviour byte-identical.
    /// </summary>
    public INativeOverlayFrameSink? NativeOverlaySink { get; set; }

    private bool WantTransparentSwapchain(INativeOverlayFrameSink? sink, bool anyVisibleHost) =>
        PlacementManager is { Staging: true } manager ? anyVisibleHost && manager.DesiredUnderlays > 0 :
        sink is null ? anyVisibleHost : anyVisibleHost && sink.VisibleTrueUnderlayCount > 0;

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
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            _scene.DiagnosticsComponentHost?.NotifyThemeChanged();
        }

        if (_scene.HasActiveColorAnimations)
        {
            _scene.OnThemePaletteSwapped();
            _layoutDirty = true;
        }
    }
}
