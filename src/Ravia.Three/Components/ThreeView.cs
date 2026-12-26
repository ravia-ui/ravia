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
/// With <see cref="Three.FrameLoop.Demand"/> (default) and no animation loop the view draws only when something
/// changed: a <c>renderer.Render</c> call, <see cref="Invalidate"/>, a size or pixel-ratio change, a device change
/// or a re-attach (the last three re-render the renderer's last <c>(scene, camera)</c> so the slot is never blank);
/// otherwise it records no producer work at all (0 % idle CPU).
/// </remarks>
public sealed partial class ThreeView : RaviaComponent, IViewTarget, IViewLifetime, IGpuViewport
{
    private const uint ViewportStableKey = 0x5448_5656u; // 'THVV'

    /// <summary>Frames a view retries attaching while the renderer's previous view still holds it (remount).</summary>
    internal const int MaxAttachRetries = 10;

    /// <summary>Frames a view keeps retrying a throwing re-render while uploads are pending, before going idle.</summary>
    internal const int MaxRerenderRetries = 3;

    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private IGpuViewportInvalidationHost? _host;
    private WebGPURenderer? _boundRenderer;
    private WebGPURenderer? _attachedRenderer;
    private long _producerSubmit = -1;
    private float _lastWidth = -1;
    private float _lastHeight = -1;
    private float _lastDpi = -1;
    private uint _lastEpoch = uint.MaxValue;
    private uint _lastResyncEpoch;
    private int _attachRetries;
    private int _rerenderFailures;
    private bool _invalidated;
    private int _remoteInvalidated;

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
    /// (capped at <see cref="Dpr"/>, default 2 on desktop and 1.5 on iOS/Android) (default <see langword="true"/>).
    /// </summary>
    [Parameter]
    public bool AutoSize { get; set; } = true;

    /// <summary>When the view renders (default <see cref="Three.FrameLoop.Demand"/>).</summary>
    [Parameter]
    public FrameLoop FrameLoop { get; set; } = FrameLoop.Demand;

    /// <summary>Maximum pixel ratio applied with <see cref="AutoSize"/> (default 2 on desktop, 1.5 on iOS/Android).</summary>
    [Parameter]
    public float? Dpr { get; set; }

    /// <summary>Optional <c>Class</c>/<c>Style</c> override of the viewport (default fills its parent).</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility label; <see cref="AccessibilityLabel"/> takes precedence.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>What a screen reader calls the view (the same as <see cref="AriaLabel"/>, over which it takes precedence).</summary>
    [Parameter]
    public string? AccessibilityLabel { get; set; }

    /// <summary>The viewport target: 1×, no depth, premultiplied alpha (the renderer owns its own MSAA/depth targets).</summary>
    GpuViewportOptions IGpuViewport.Options { get; } = new(flags: GpuViewportFlags.PremultipliedAlpha);

    /// <summary>
    /// Ticks while mounted with a native renderer and either <see cref="Three.FrameLoop.Always"/> or an animation
    /// loop is set (never with <see cref="Three.FrameLoop.Never"/>, nor in <see cref="Three.FrameLoop.Demand"/> after
    /// attaching failed): 0 % idle CPU otherwise.
    /// </summary>
    bool IGpuViewport.WantsAnimationTick =>
        _host is not null &&
        Renderer is { IsAvailable: true, IsDisposed: false } renderer &&
        FrameLoop != FrameLoop.Never &&
        !(AttachFailed && FrameLoop != FrameLoop.Always) &&
        (FrameLoop == FrameLoop.Always || renderer.HasAnimationLoop || renderer.WantsVideoTick);

    /// <summary>
    /// Asks for a redraw of this view (no relayout): without an animation loop submitting this frame, the
    /// renderer's last <c>(scene, camera)</c> is rendered again (use it after mutating the scene in
    /// <see cref="Three.FrameLoop.Demand"/> mode without calling <c>renderer.Render</c>).
    /// </summary>
    public void Invalidate()
    {
        if (AttachFailed)
        {
            // An explicit change gives a view that gave up attaching another round of retries.
            _attachRetries = 0;
        }

        _invalidated = true;
        _host?.RequestRedraw(this);
    }

    /// <summary>
    /// <see cref="Invalidate"/> for any thread (a decode finished on a worker): sets an atomic flag read by the next
    /// frame and wakes the host (its redraw request is thread-safe).
    /// </summary>
    internal void InvalidateFromAnyThread()
    {
        Volatile.Write(ref _remoteInvalidated, 1);
        Volatile.Read(ref _host)?.RequestRedraw(this);
    }

    /// <summary>The canvas state owning this view (internal <c>&lt;ThreeCanvas&gt;</c> view only).</summary>
    internal Components.ThreeState? OwnerState { get; set; }

    /// <summary>
    /// True once attaching failed <see cref="MaxAttachRetries"/> times (the renderer stays attached to another view).
    /// With <see cref="Three.FrameLoop.Demand"/> the view then stops ticking, so a pending animation loop doesn't
    /// request frames forever (F1c C4); <see cref="Three.FrameLoop.Always"/> keeps ticking and retrying, as in F1b, so
    /// the view attaches as soon as the other view releases the renderer. <see cref="Invalidate"/> or a new
    /// host/renderer starts another round.
    /// </summary>
    internal bool AttachFailed => _attachRetries > MaxAttachRetries;

    /// <summary>The host's pixel ratio as of the last frame, not capped by <see cref="Dpr"/>.</summary>
    internal float HostPixelRatio => _lastDpi;

    /// <summary>Number of times the renderer was attached to a viewport slot (tests: wrapping the canvas keeps the slot).</summary>
    internal int Attachments { get; private set; }

    /// <summary>Number of producer renders this view requested (tests: Demand issues none without changes).</summary>
    internal long ProducerRenders { get; private set; }

    /// <summary>Default maximum pixel ratio when <see cref="Dpr"/> is <see langword="null"/>: 1.5 on mobile, else 2.</summary>
    internal static float DefaultMaxPixelRatio(bool mobile) => mobile ? 1.5f : 2f;

    /// <summary>Asks the host for a frame without forcing a re-render (a pending submit or a loop change).</summary>
    internal void RequestFrame() => _host?.RequestRedraw(this);

    /// <inheritdoc />
    protected override void OnParametersSet() => BindRenderer();

    /// <summary>
    /// Plan F2b D10: <see cref="AppLifecycleState.Background"/> purges the renderer's GPU textures (they re-upload lazily);
    /// <see cref="AppLifecycleState.Active"/> lets textures whose re-fetch failed retry once.
    /// </summary>
    /// <param name="state">The new lifecycle state.</param>
    protected override void OnLifecycleChanged(AppLifecycleState state)
    {
        if (state == AppLifecycleState.Background) _route?.Reset();
        TextureLifecycle.OnLifecycleChanged(Renderer, state);
    }

    /// <summary>
    /// Plan F2b D9/D10: <see cref="MemoryPressureLevel.Critical"/> purges the renderer's GPU textures;
    /// <see cref="MemoryPressureLevel.Warning"/> releases textures not drawn for 120 renders. Both free unclaimed decoded images.
    /// </summary>
    /// <param name="level">The memory pressure level.</param>
    protected override void OnMemoryPressure(MemoryPressureLevel level) => TextureLifecycle.OnMemoryPressure(Renderer, level);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        BindRenderer();
        global::Ravia.Style style = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Overflow = OverflowMode.Clip,
        };
        Style?.ApplyTo(ref style);
        uint node = b.OpenGpuViewport(in style, this, selfId.Value, ViewportStableKey, InteractionFlags.None, OwnerState == null ? ElementNode.NoEventSlot : (ushort)1, AccessibilityLabel ?? AriaLabel);
        if (OwnerState != null) b.RegisterView(_route ??= new ViewRoute(this), selfId, node, ViewportStableKey);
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
            _attachRetries = 0;
            BindRenderer();
        }
    }

    /// <inheritdoc />
    void IGpuViewport.Tick(float deltaTimeSeconds)
    {
        if (FrameLoop == FrameLoop.Never || Renderer is not { IsDisposed: false } renderer) return;
        bool videoChanged = renderer.TickVideo(deltaTimeSeconds);
        _invalidated |= videoChanged;
        if (videoChanged || FrameLoop == FrameLoop.Always || renderer.HasAnimationLoop)
        {
            _host?.RequestRedraw(this);
        }
    }

    /// <inheritdoc />
    void IGpuViewport.OnGpuDeviceLost()
    {
        _attachedRenderer = null;

        // Drop the native GPU state now: later submits defer their uploads instead of writing to the lost device,
        // and the epoch bump makes the next frame re-render the last scene.
        Renderer?.ResetGpuState();
    }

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
                RetryAttachLater();
                context.Clear(0f, 0f, 0f, 0f);
                return;
            }

            _attachedRenderer = renderer;
            _attachRetries = 0;
            Attachments++;
            attachedNow = true;
        }

        bool resized = ApplySize(renderer, in context);
        if ((resized || attachedNow) && OwnerState is { IsDisposed: false } owner)
        {
            // <ThreeCanvas> (AutoAspect=false): the camera follows the new drawing size even when no OnFrame frame runs.
            owner.SyncCameraToSize();
        }

        _ = renderer.SyncNativeState();
        OwnerState?.ReportDevice();
        bool resynced = renderer.ResyncEpoch != _lastResyncEpoch;
        _lastResyncEpoch = renderer.ResyncEpoch;
        _invalidated |= Interlocked.Exchange(ref _remoteInvalidated, 0) != 0;
        bool externalChange = _invalidated || renderer.SubmitCount != _producerSubmit;
        bool invalidated = _invalidated || renderer.UploadsPending;
        _invalidated = false;
        RendererInfo info = renderer.Info;
        if (info.AutoReset)
        {
            info.Reset();
        }

        info.Frame++;
        long submitsBefore = renderer.SubmitCount;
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

        bool changed = attachedNow || resized || resynced;
        if (changed || externalChange)
        {
            // Every change from outside (Invalidate, renderer.Render, resize, resync, attach) gets the full retries.
            _rerenderFailures = 0;
        }

        // Retries exhausted: stay idle (no re-render, no self-requested frame) until an outside change resets the count.
        bool rerenderFailed = _rerenderFailures > MaxRerenderRetries;
        if (!faulted && _rerenderFailures <= MaxRerenderRetries && renderer.SubmitCount == submitsBefore && (changed || invalidated))
        {
            // Plan B9: a resized, re-attached or resynced slot would otherwise show a stale or blank frame.
            if (RenderLastSafely(renderer, out bool drawn))
            {
                _rerenderFailures = 0;
                OwnerState?.OnRedraw(drawn);
            }
            else
            {
                rerenderFailed = ++_rerenderFailures > MaxRerenderRetries;
            }
        }

        bool submitted = renderer.SubmitCount != _producerSubmit;
        if (!faulted && (submitted || changed || FrameLoop == FrameLoop.Always))
        {
            _producerSubmit = renderer.SubmitCount;
            ProducerRenders++;
            context.RenderNativeProducer();
        }

        // A re-render that keeps throwing is retried for MaxRerenderRetries frames, not at display rate forever: the
        // next external change (Render, Invalidate, resize) tries again.
        if (attachedNow || (renderer.UploadsPending && !rerenderFailed))
        {
            // The native renderer notices a new device (and caches it for deferred uploads) only while rendering this
            // frame: look again next frame, so a resync or deferred upload re-renders instead of leaving the slot blank.
            _host?.RequestRedraw(this);
        }
    }

    /// <summary>
    /// Re-renders the last scene; returns <see langword="false"/> when it threw (logged). <paramref name="drawn"/> is false
    /// when there is none yet.
    /// </summary>
    private static bool RenderLastSafely(WebGPURenderer renderer, out bool drawn)
    {
        drawn = false;
        try
        {
            drawn = renderer.RenderLast();
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"THREE.ThreeView: re-rendering the last scene failed: {ex}");
            return false;
        }
    }

    /// <summary>
    /// The renderer is still attached to its previous view (remount: the old slot detaches a frame later): retry on
    /// the next frames, up to <see cref="MaxAttachRetries"/>, then give up with one log line.
    /// </summary>
    private void RetryAttachLater()
    {
        if (_attachRetries < MaxAttachRetries)
        {
            _attachRetries++;
            _host?.RequestRedraw(this);
        }
        else if (_attachRetries == MaxAttachRetries)
        {
            _attachRetries++;
            Debug.WriteLine("THREE.ThreeView: the renderer is attached to another view; this view stays empty.");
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
            float cap = Dpr is { } dpr && dpr > 0 ? dpr : DefaultMaxPixelRatio(WebGPURenderer.IsMobilePlatform);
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
        _attachRetries = 0;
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
            _boundRenderer.SuspendVideo();
            _boundRenderer.CancelReopenWake();
            _boundRenderer.View = null;
        }

        _boundRenderer = null;
    }
}
