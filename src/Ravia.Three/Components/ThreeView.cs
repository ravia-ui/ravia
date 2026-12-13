using System.Diagnostics;

namespace Ravia.Three;

/// <summary>
/// Shows a <see cref="WebGPURenderer"/> inside a Ravia layout (plan F1b B9): a <c>&lt;GpuViewport&gt;</c> whose
/// native producer is the renderer, replacing three.js <c>document.body.appendChild(renderer.domElement)</c>.
/// Sizes the renderer from layout (<see cref="AutoSize"/>), keeps a perspective camera's aspect in sync
/// (<see cref="AutoAspect"/>) and runs the renderer's animation loop from Ravia's demand-driven frame loop.
/// </summary>
/// <remarks>
/// Usage: <c>&lt;ThreeView Renderer="@renderer" Camera="@camera" Class="flex-1" /&gt;</c>. A renderer is shown by one
/// view at a time. The view never disposes the renderer (apps do). Steady-state frames allocate 0 bytes.
/// </remarks>
public sealed class ThreeView : RaviaComponent, IGpuViewport
{
    private const uint ViewportStableKey = 0x5448_5656u; // 'THVV'

    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private IGpuViewportInvalidationHost? _host;
    private WebGPURenderer? _boundRenderer;
    private WebGPURenderer? _attachedRenderer;
    private long _producerSubmit = -1;
    private float _lastWidth = -1;
    private float _lastHeight = -1;
    private float _lastDpi = -1;
    private uint _lastEpoch = uint.MaxValue;

    /// <summary>The renderer to show (required).</summary>
    [Parameter]
    public WebGPURenderer? Renderer { get; set; }

    /// <summary>The camera whose aspect follows the view size when <see cref="AutoAspect"/> is set.</summary>
    [Parameter]
    public Camera? Camera { get; set; }

    /// <summary>
    /// Whether a <see cref="PerspectiveCamera"/> <see cref="Camera"/> gets <c>Aspect = width / height</c> and an
    /// updated projection on every size change (default <see langword="true"/>; orthographic cameras are untouched).
    /// </summary>
    [Parameter]
    public bool AutoAspect { get; set; } = true;

    /// <summary>
    /// Whether the renderer's size and pixel ratio follow the view's layout size and the host pixel ratio
    /// (capped at <see cref="Dpr"/>, default 2) (default <see langword="true"/>).
    /// </summary>
    [Parameter]
    public bool AutoSize { get; set; } = true;

    /// <summary>When the view renders (default <see cref="Three.FrameLoop.Demand"/>).</summary>
    [Parameter]
    public FrameLoop FrameLoop { get; set; } = FrameLoop.Demand;

    /// <summary>Maximum pixel ratio applied with <see cref="AutoSize"/> (default 2).</summary>
    [Parameter]
    public float? Dpr { get; set; }

    /// <summary>Optional <c>Class</c>/<c>Style</c> override of the viewport (default fills its parent).</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>The viewport target: 1×, no depth, premultiplied alpha (the renderer owns its own MSAA/depth targets).</summary>
    GpuViewportOptions IGpuViewport.Options { get; } = new(flags: GpuViewportFlags.PremultipliedAlpha);

    /// <summary>
    /// Ticks while mounted with a native renderer and either <see cref="Three.FrameLoop.Always"/> or an animation
    /// loop is set (never with <see cref="Three.FrameLoop.Never"/>): 0 % idle CPU otherwise.
    /// </summary>
    bool IGpuViewport.WantsAnimationTick =>
        _host is not null &&
        Renderer is { IsAvailable: true, IsDisposed: false } renderer &&
        FrameLoop != FrameLoop.Never &&
        (FrameLoop == FrameLoop.Always || renderer.HasAnimationLoop);

    /// <summary>Asks the host for a redraw of this view (no relayout): renders the last flushed frame again.</summary>
    public void Invalidate() => _host?.RequestRedraw(this);

    /// <inheritdoc />
    protected override void OnParametersSet() => BindRenderer();

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        BindRenderer();
        global::Ravia.Style style = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Overflow = OverflowMode.Clip,
        };
        Style?.ApplyTo(ref style);
        uint node = b.OpenGpuViewport(in style, this, selfId.Value, ViewportStableKey, InteractionFlags.None, ElementNode.NoEventSlot, AriaLabel);
        if (!string.IsNullOrEmpty(TestId))
        {
            b.SetTestId(node, selfId.Value, ViewportStableKey, TestId);
        }

        b.CloseGpuViewport();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Unbind();
        base.OnUnmount();
    }

    /// <inheritdoc />
    void IGpuViewport.AttachInvalidationHost(IGpuViewportInvalidationHost? host)
    {
        _host = host;
        if (host is null)
        {
            Unbind();
            _attachedRenderer = null;
        }
        else
        {
            BindRenderer();
        }
    }

    /// <inheritdoc />
    void IGpuViewport.Tick(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;
        _host?.RequestRedraw(this);
    }

    /// <inheritdoc />
    void IGpuViewport.OnGpuDeviceLost() => _attachedRenderer = null;

    /// <inheritdoc />
    void IGpuViewport.Render(ref GpuViewportRenderContext context)
    {
        WebGPURenderer? renderer = Renderer;
        if (renderer is null || renderer.IsDisposed)
        {
            // F0b contract: a disposed renderer's attached producer keeps its last frame (no pass work recorded).
            if (!context.IsNativeProducerAttached)
            {
                context.Clear(0f, 0f, 0f, 0f);
            }

            return;
        }

        if (renderer.Native is not { } native)
        {
            context.Clear(0f, 0f, 0f, 0f);
            return;
        }

        bool attachedNow = false;
        if (!context.IsNativeProducerAttached || !ReferenceEquals(_attachedRenderer, renderer))
        {
            if (!native.TryAttach(ref context))
            {
                _attachedRenderer = null;
                context.Clear(0f, 0f, 0f, 0f);
                return;
            }

            _attachedRenderer = renderer;
            attachedNow = true;
        }

        bool resized = ApplySize(renderer, in context);
        RendererInfo info = renderer.Info;
        if (info.AutoReset)
        {
            info.Reset();
        }

        info.Frame++;
        bool faulted = false;
        if (FrameLoop != FrameLoop.Never)
        {
            try
            {
                _ = renderer.InvokeAnimationLoop(Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"THREE.ThreeView: the animation loop threw and was cleared: {ex}");
                renderer.SetAnimationLoop(null);
                info.Render.LoopFaulted = true;
                faulted = true;
            }
        }

        bool submitted = renderer.SubmitCount != _producerSubmit;
        if (!faulted && (submitted || attachedNow || resized || FrameLoop == FrameLoop.Always))
        {
            _producerSubmit = renderer.SubmitCount;
            context.RenderNativeProducer();
        }
    }

    private bool ApplySize(WebGPURenderer renderer, in GpuViewportRenderContext context)
    {
        float width = context.LogicalWidth;
        float height = context.LogicalHeight;
        float dpi = context.DpiScale;
        if (width == _lastWidth && height == _lastHeight && dpi == _lastDpi && context.DeviceEpoch == _lastEpoch)
        {
            return false;
        }

        _lastWidth = width;
        _lastHeight = height;
        _lastDpi = dpi;
        _lastEpoch = context.DeviceEpoch;
        if (AutoSize)
        {
            renderer.SetSize(width, height, false);
            float cap = Dpr is { } dpr && dpr > 0 ? dpr : 2f;
            renderer.SetPixelRatio(MathF.Min(dpi > 0 ? dpi : 1f, cap));
        }

        if (AutoAspect && Camera is PerspectiveCamera perspective && width > 0 && height > 0)
        {
            perspective.Aspect = width / height;
            perspective.UpdateProjectionMatrix();
        }

        return true;
    }

    private void BindRenderer()
    {
        WebGPURenderer? renderer = _host is null ? null : Renderer;
        if (ReferenceEquals(renderer, _boundRenderer))
        {
            return;
        }

        Unbind();
        if (renderer is not null)
        {
            renderer.View = this;
            _boundRenderer = renderer;
        }
    }

    private void Unbind()
    {
        if (_boundRenderer is not null && ReferenceEquals(_boundRenderer.View, this))
        {
            _boundRenderer.View = null;
        }

        _boundRenderer = null;
    }
}
