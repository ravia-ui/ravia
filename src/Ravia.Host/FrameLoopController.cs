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
}

/// <summary>
/// Result of <see cref="FrameLoopController.StepIfDirty"/>.
/// </summary>
public readonly record struct FrameStepResult(FrameStepKind Kind, RaviaRenderStats Stats);

/// <summary>
/// Pure demand-driven frame loop state machine guaranteeing 0 idle renders when clean,
/// O(1) theme swaps without Flexbox relayout, reactive input routing, and spring ticking.
/// </summary>
public sealed class FrameLoopController : IImeHostTarget, IAccessibilityHostTarget
{
    private readonly IRaviaScene _scene;
    private readonly FrameArena _arena;
    private readonly IFrameRenderer _renderer;
    private ViewportMetrics _metrics;
    private ThemePalette _activePalette;
    private bool _hasRenderedInitialFrame;
    private bool _layoutDirty;
    private bool _themeDirty;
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
        _activePalette = scene.InitialPalette;
        _layoutDirty = true;
        _themeDirty = true;
    }

    /// <summary>Current per-window viewport metrics.</summary>
    public ViewportMetrics CurrentMetrics => _metrics;

    /// <summary>Total full layout+render frames executed.</summary>
    public int FullRenderCount { get; private set; }

    /// <summary>Total O(1) cached theme redraws executed without relayout.</summary>
    public int CachedRedrawCount { get; private set; }

    /// <summary>Total frames presented (full + cached).</summary>
    public int TotalPresentedFrames => FullRenderCount + CachedRedrawCount;

    /// <summary>True when layout, theme, component state, or Hot Reload invalidations require a frame.</summary>
    public bool IsDirty => !_hasRenderedInitialFrame || _layoutDirty || _themeDirty || _scene.HasPendingUpdates;

    /// <summary>True while at least one spring animation in the scene is still converging.</summary>
    public bool HasActiveAnimations => _scene.HasActiveAnimations;

    /// <summary>Marks the scene dirty for a full rebuild and Flexbox relayout on the next step.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>Queues an O(1) theme palette swap without marking layout dirty.</summary>
    public void SwapThemePalette(in ThemePalette palette)
    {
        _activePalette = palette;
        _themeDirty = true;
    }

    /// <summary>Dispatches a key-down event with <see cref="KeyModifiers.None"/> to the scene.</summary>
    public bool HandleKeyDown(KeyCode key) => HandleKeyDown(key, KeyModifiers.None);

    /// <summary>Dispatches a key-down event with <paramref name="modifiers"/> to the scene and merges invalidations.</summary>
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers)
    {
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

    /// <summary>Advances active scene spring animations by <paramref name="deltaTimeSeconds"/>.</summary>
    /// <returns><c>true</c> if any animation stepped.</returns>
    public bool TickAnimations(float deltaTimeSeconds)
    {
        SceneInvalidation invalidation = default;
        bool stepped = _scene.TickAnimations(deltaTimeSeconds, ref invalidation);
        MergeInvalidation(in invalidation);
        return stepped;
    }

    /// <summary>
    /// Handles a synchronous window resize or DPI backing change, immediately resizing the
    /// swapchain and presenting an updated frame so live resizing has zero lag or flicker.
    /// </summary>
    public FrameStepResult HandleResize(ViewportMetrics newMetrics)
    {
        bool changed =
            newMetrics.PhysicalWidth != _metrics.PhysicalWidth ||
            newMetrics.PhysicalHeight != _metrics.PhysicalHeight ||
            MathF.Abs(newMetrics.LogicalWidth - _metrics.LogicalWidth) > 0.001f ||
            MathF.Abs(newMetrics.LogicalHeight - _metrics.LogicalHeight) > 0.001f ||
            MathF.Abs(newMetrics.DpiScale - _metrics.DpiScale) > 0.0001f;

        _metrics = newMetrics;
        if (!changed)
        {
            return new FrameStepResult(FrameStepKind.Idle, default);
        }

        _renderer.Resize(newMetrics.PhysicalWidth, newMetrics.PhysicalHeight);
        _layoutDirty = true;
        return StepIfDirty();
    }

    /// <summary>
    /// Executes at most one frame if dirty, or returns <see cref="FrameStepKind.Idle"/> (0 GPU work)
    /// when the scene is clean.
    /// </summary>
    public FrameStepResult StepIfDirty()
    {
        if (!_hasRenderedInitialFrame || _layoutDirty || _scene.HasPendingUpdates)
        {
            // Mark layout dirty before _scene.Render drains pending updates so a transient
            // RenderFailed (e.g. occluded/minimized swapchain) preserves dirty state for retry.
            _layoutDirty = true;

            if (_themeDirty)
            {
                _renderer.SetTheme(in _activePalette);
            }

            FrameBuilder builder = _arena.BeginFrame(
                _metrics.LogicalWidth,
                _metrics.LogicalHeight,
                _metrics.DpiScale);
            _scene.Render(ref builder, _metrics);

            // Bounded Frame-1 pre-present layout-settle pass (max 2 layout-only passes) so newly mounted
            // variable-height <Virtualize> / <ScrollView> / OverlayFocusTrap scenes converge before the first GPU present
            // without running any extra layout/Render work on simple scenes.
            if (!_hasRenderedInitialFrame && _scene.NeedsInitialLayoutSettle(_arena))
            {
                const int MaxInitialSettlePasses = 2;
                for (int settle = 0; settle < MaxInitialSettlePasses; settle++)
                {
                    if (!_renderer.ComputeLayoutOnly(_arena))
                    {
                        break;
                    }

                    _scene.OnAfterRender(_arena);
                    if (!_scene.HasPendingUpdates)
                    {
                        break;
                    }

                    FrameBuilder settleBuilder = _arena.BeginFrame(
                        _metrics.LogicalWidth,
                        _metrics.LogicalHeight,
                        _metrics.DpiScale);
                    _scene.Render(ref settleBuilder, _metrics);
                }
            }

            RaviaRenderStats stats = _renderer.RenderFrame(_arena);
            _scene.OnAfterRender(_arena);
            _themeDirty = false;
            _layoutDirty = false;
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

            return new FrameStepResult(FrameStepKind.FullRender, stats);
        }

        if (_themeDirty)
        {
            _renderer.SetTheme(in _activePalette);
            if (_renderer.TryRedrawCached(out RaviaRenderStats stats))
            {
                _themeDirty = false;
                CachedRedrawCount++;
                return new FrameStepResult(FrameStepKind.CachedThemeRedraw, stats);
            }

            // Cached batches were invalidated (e.g., aggressive image cache trim); fall back to full render.
            _layoutDirty = true;
            return StepIfDirty();
        }

        return new FrameStepResult(FrameStepKind.Idle, default);
    }

    private void MergeInvalidation(in SceneInvalidation invalidation)
    {
        if (invalidation.LayoutDirty)
        {
            _layoutDirty = true;
        }

        if (invalidation.ThemeDirty)
        {
            _activePalette = invalidation.PendingPalette;
            _themeDirty = true;
        }
    }
}
