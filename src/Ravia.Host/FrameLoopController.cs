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

    /// <summary>Re-renders cached GPU instances using the current theme palette without relayout.</summary>
    RaviaRenderStats RedrawCached();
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
/// Pure demand-driven frame loop state machine guaranteeing 0 idle renders when clean and
/// O(1) theme swaps without Flexbox relayout.
/// </summary>
public sealed class FrameLoopController
{
    private readonly IRaviaScene _scene;
    private readonly FrameArena _arena;
    private readonly IFrameRenderer _renderer;
    private ViewportMetrics _metrics;
    private ThemePalette _activePalette;
    private bool _hasRenderedInitialFrame;
    private bool _layoutDirty;
    private bool _themeDirty;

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

    /// <summary>True when either layout or theme state is dirty and requires a frame.</summary>
    public bool IsDirty => !_hasRenderedInitialFrame || _layoutDirty || _themeDirty;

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

    /// <summary>Dispatches a key-down event to the scene and merges any requested invalidations.</summary>
    public bool HandleKeyDown(KeyCode key)
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnKeyDown(key, ref invalidation);
        if (invalidation.LayoutDirty)
        {
            _layoutDirty = true;
        }

        if (invalidation.ThemeDirty)
        {
            _activePalette = invalidation.PendingPalette;
            _themeDirty = true;
        }

        return handled;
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
        if (!_hasRenderedInitialFrame || _layoutDirty)
        {
            if (_themeDirty)
            {
                _renderer.SetTheme(in _activePalette);
                _themeDirty = false;
            }

            FrameBuilder builder = _arena.BeginFrame(
                _metrics.LogicalWidth,
                _metrics.LogicalHeight,
                _metrics.DpiScale);
            _scene.Render(ref builder, _metrics);
            RaviaRenderStats stats = _renderer.RenderFrame(_arena);
            _layoutDirty = false;
            _hasRenderedInitialFrame = true;
            FullRenderCount++;
            return new FrameStepResult(FrameStepKind.FullRender, stats);
        }

        if (_themeDirty)
        {
            _renderer.SetTheme(in _activePalette);
            RaviaRenderStats stats = _renderer.RedrawCached();
            _themeDirty = false;
            CachedRedrawCount++;
            return new FrameStepResult(FrameStepKind.CachedThemeRedraw, stats);
        }

        return new FrameStepResult(FrameStepKind.Idle, default);
    }
}
