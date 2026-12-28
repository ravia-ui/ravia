using System.Diagnostics;
using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// The declarative 3D surface (R3F <c>&lt;Canvas&gt;</c>; named <c>ThreeCanvas</c> because Ravia's <c>&lt;Canvas&gt;</c> is the 2D
/// draw list). It creates a <see cref="WebGPURenderer"/>, a <see cref="Three.Scene"/> and a default camera, shows them
/// through a <see cref="ThreeView"/>, and cascades the scene and its <see cref="ThreeState"/> to the elements in its
/// content (<c>&lt;Mesh&gt;</c>, <c>&lt;Group&gt;</c>, …), which add no layout nodes. Renders on demand by default: a
/// parameter change renders one frame, then the canvas idles at 0 % CPU.
/// </summary>
public sealed partial class ThreeCanvas : RaviaComponent
{
    private const uint ViewCallSite = 1u;
    private const uint SceneCascadeCallSite = 2u;
    private const uint StateCascadeCallSite = 3u;

    private ThreeState? _state;
    private bool _created;
    private bool _createdNotified;
    private bool _warnedCreationTime;
    private bool _antialias;
    private bool _alpha;
    private CanvasCamera? _camera;
    private SceneBackground? _appliedBackground;
    private bool _backgroundApplied;
    private ToneMapping? _appliedToneMapping;

    /// <summary>Enable depth maps for shadow-casting lights.</summary>
    [Parameter]
    public bool Shadows { get; set; }

    /// <summary>Shadow filter shared by all lights.</summary>
    [Parameter]
    public ShadowMapType ShadowMapType { get; set; } = ShadowMapType.PCF;

    /// <summary>The default camera (R3F <c>camera</c>); <see langword="null"/> uses <c>new CanvasCamera()</c>. Read once.</summary>
    [Parameter]
    public CanvasCamera? Camera { get; set; }

    /// <summary>When the canvas renders (R3F <c>frameloop</c>; default <see cref="Three.FrameLoop.Demand"/>, unlike R3F's <c>"always"</c>).</summary>
    [Parameter]
    public FrameLoop FrameLoop { get; set; } = FrameLoop.Demand;

    /// <summary>Maximum device pixel ratio (R3F <c>dpr</c>); <see langword="null"/> = 1.5 on phones, 2 elsewhere.</summary>
    [Parameter]
    public float? Dpr { get; set; }

    /// <summary>4× MSAA when the budget allows (R3F <c>gl.antialias</c>, default true). Read once.</summary>
    [Parameter]
    public bool Antialias { get; set; } = true;

    /// <summary>Transparent clear so the page shows through (R3F <c>gl.alpha</c>, default true). Read once.</summary>
    [Parameter]
    public bool Alpha { get; set; } = true;

    /// <summary>Scene background colour or texture (<c>scene.background</c>); <see langword="null"/> keeps it clear.</summary>
    [Parameter]
    public SceneBackground? Background { get; set; }

    /// <summary>
    /// Output tone mapping (R3F v9 default <see cref="THREE.ToneMapping.ACESFilmic"/>). As in r186 the whole HDR image is
    /// tone-mapped, so a <see cref="Background"/> colour shifts too; use <see cref="Flat"/> for exact colours.
    /// </summary>
    [Parameter]
    public ToneMapping ToneMapping { get; set; } = ToneMapping.ACESFilmic;

    /// <summary>R3F <c>flat</c>: turns tone mapping off (<see cref="THREE.ToneMapping.None"/>), overriding <see cref="ToneMapping"/>.</summary>
    [Parameter]
    public bool Flat { get; set; }

    /// <summary>Called once at the end of the first render, after the content's elements attached (R3F <c>onCreated</c>).</summary>
    [Parameter]
    public RaviaCallback<ThreeState> OnCreated { get; set; }

    /// <summary>The 3D elements.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Layout style (<c>Class="…"</c> compiles into it). The canvas fills its parent by default.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Test id of the viewport node.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Accessibility label of the canvas; <see cref="AccessibilityLabel"/> takes precedence.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>
    /// What a screen reader calls the canvas. Once the canvas holds <c>&lt;Html&gt;</c> labels or labeled clickable meshes it
    /// names the group around them; until then it names the viewport.
    /// </summary>
    [Parameter]
    public string? AccessibilityLabel { get; set; }

    /// <summary>The canvas state (created on the first render).</summary>
    public ThreeState? State => _state;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_state is null)
        {
            return;
        }

        if (!_warnedCreationTime && (Antialias != _antialias || Alpha != _alpha || Camera != _camera))
        {
            _warnedCreationTime = true;
            Debug.WriteLine("THREE.ThreeCanvas: Antialias, Alpha and Camera are read once when the canvas is created; later changes are ignored.");
        }

        // Only a change of the canvas's own parameters asks for a frame; child elements invalidate for themselves.
        bool changed = false;
        if (FrameLoop != _state.FrameLoop)
        {
            _state.SetFrameLoop(FrameLoop);
            changed = true;
        }

        changed |= ApplyBackground(_state);
        changed |= ApplyToneMapping(_state);
        changed |= ApplyShadows(_state);
        if (changed)
        {
            _state.Invalidate();
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        ThreeState state = _state ??= Create();
        state.Host = b.ComponentHost as ComponentHost;
        if (!b.TryGetChild(selfId, ViewCallSite, 0u, out ThreeView? view, out ComponentId viewId))
        {
            view = new ThreeView { AutoAspect = false };
            viewId = b.MountChild(selfId, ViewCallSite, 0u, view);
            state.View = view;
            view.OwnerState = state;
        }

        bool changed = false;
        if (!ReferenceEquals(view.Renderer, state.Renderer))
        {
            view.Renderer = state.Renderer;
            changed = true;
        }

        if (!ReferenceEquals(view.Camera, state.Camera))
        {
            view.Camera = state.Camera;
            changed = true;
        }

        if (view.FrameLoop != FrameLoop)
        {
            view.FrameLoop = FrameLoop;
            changed = true;
        }

        if (view.Dpr != Dpr)
        {
            view.Dpr = Dpr;
            changed = true;
        }

        BeginOverlay(ref b, state, selfId);
        changed |= SyncViewIdentity(view);
        b.RenderChild(view, viewId, changed);

        Object3D root = state.Scene;
        using (CascadingValueScope<Object3D> sceneScope = b.PushCascadingValue(selfId, SceneCascadeCallSite, 0u, in root, isFixed: true))
        using (CascadingValueScope<ThreeState> stateScope = b.PushCascadingValue(selfId, StateCascadeCallSite, 0u, in state, isFixed: true))
        using (CascadingValueScope<OverlayEpoch> epochScope = b.PushCascadingValue(selfId, EpochCascadeCallSite, 0u, new OverlayEpoch(state.RenderEpoch), isFixed: false))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        EndOverlay(ref b, state, selfId);

        if (!_createdNotified)
        {
            _createdNotified = true;
            state.SetFrameLoop(FrameLoop);
            if (OnCreated.HasValue)
            {
                OnCreated.Invoke(state);
            }
        }
        else if (FrameLoop == FrameLoop.Always)
        {
            // Re-arms an Always loop that the view cleared after it threw (a no-op while it runs).
            state.Invalidate();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_state is { } state)
        {
            // Dispose directly: the host's post-prune queue is dropped on a full teardown (plan C9). The content's
            // elements are mounted next to the canvas and unmount after it; they see IsDisposed.
            Exception? failure = null;
            try { state.MarkDisposed(); }
            catch (Exception ex) { failure = ex; }
            if (state.View is { } view)
            {
                view.OwnerState = null;
            }

            state.View = null;
            if (_created)
            {
                state.Renderer.Dispose();
            }
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }

        base.OnUnmount();
    }

    private ThreeState Create()
    {
        _antialias = Antialias;
        _alpha = Alpha;
        _camera = Camera;
        CanvasCamera description = Camera ?? new CanvasCamera();
        var renderer = new WebGPURenderer(new WebGPURendererParameters { Antialias = _antialias, Alpha = _alpha });
        Camera camera;
        if (description.Orthographic)
        {
            var orthographic = new THREE.OrthographicCamera(-1, 1, 1, -1, description.Near, description.Far) { Zoom = description.Zoom };
            orthographic.UpdateProjectionMatrix();
            camera = orthographic;
        }
        else
        {
            var perspective = new THREE.PerspectiveCamera(description.Fov, 1, description.Near, description.Far) { Zoom = description.Zoom };
            perspective.UpdateProjectionMatrix();
            camera = perspective;
        }

        camera.Position.Copy(description.Position);
        camera.LookAt(0, 0, 0); // R3F: camera options without a rotation face the origin.
        var state = new ThreeState(renderer, new Scene(), camera, defaultManual: false, FrameLoop.Never);
        _created = true;
        _ = ApplyBackground(state);
        _ = ApplyToneMapping(state);
        _ = ApplyShadows(state);
        return state;
    }

    private bool ApplyShadows(ThreeState state)
    {
        ShadowMapSettings settings = state.Renderer.ShadowMap;
        ShadowMapType type = ShadowMapType == ShadowMapType.PCFSoft ? ShadowMapType.PCF : ShadowMapType;
        if (settings.Enabled == Shadows && settings.Type == type) return false;
        settings.Enabled = Shadows;
        settings.Type = type;
        return true;
    }

    private bool ApplyToneMapping(ThreeState state)
    {
        ToneMapping effective = Flat ? ToneMapping.None : ToneMapping;
        if (_appliedToneMapping == effective)
        {
            return false;
        }

        _appliedToneMapping = effective;
        state.Renderer.ToneMapping = effective;
        return true;
    }


    private Texture? _appliedEnvironment;
    /// <summary>Sets <see cref="Scene.Environment"/> on the canvas scene.</summary>
    [Parameter]
    public Texture? Environment { get; set; }

    private float _appliedBackgroundBlurriness;
    /// <summary>Sets <see cref="Scene.BackgroundBlurriness"/> on the canvas scene.</summary>
    [Parameter]
    public float BackgroundBlurriness { get; set; }

    private float _appliedBackgroundIntensity;
    /// <summary>Sets <see cref="Scene.BackgroundIntensity"/> on the canvas scene.</summary>
    [Parameter]
    public float BackgroundIntensity { get; set; } = 1;

    private float _appliedEnvironmentIntensity;
    /// <summary>Sets <see cref="Scene.EnvironmentIntensity"/> on the canvas scene.</summary>
    [Parameter]
    public float EnvironmentIntensity { get; set; } = 1;

    private Euler _appliedBackgroundRotation;
    /// <summary>Sets <see cref="Scene.BackgroundRotation"/> on the canvas scene.</summary>
    [Parameter]
    public Euler BackgroundRotation { get; set; } = new();

    private Euler _appliedEnvironmentRotation;
    /// <summary>Sets <see cref="Scene.EnvironmentRotation"/> on the canvas scene.</summary>
    [Parameter]
    public Euler EnvironmentRotation { get; set; } = new();

    private bool ApplyBackground(ThreeState state)
    {
        bool changed = false;
        if (!_backgroundApplied || !Nullable.Equals(_appliedBackground, Background))
        {
            state.Scene.Background = _appliedBackground = Background;
            changed = true;
        }
        if (!_backgroundApplied || !ReferenceEquals(_appliedEnvironment, Environment))
        {
            state.Scene.Environment = _appliedEnvironment = Environment;
            changed = true;
        }
        if (!_backgroundApplied || !_appliedBackgroundBlurriness.Equals(BackgroundBlurriness))
        {
            state.Scene.BackgroundBlurriness = _appliedBackgroundBlurriness = BackgroundBlurriness;
            changed = true;
        }
        if (!_backgroundApplied || !_appliedBackgroundIntensity.Equals(BackgroundIntensity))
        {
            state.Scene.BackgroundIntensity = _appliedBackgroundIntensity = BackgroundIntensity;
            changed = true;
        }
        if (!_backgroundApplied || !_appliedEnvironmentIntensity.Equals(EnvironmentIntensity))
        {
            state.Scene.EnvironmentIntensity = _appliedEnvironmentIntensity = EnvironmentIntensity;
            changed = true;
        }
        if (!_backgroundApplied || !_appliedBackgroundRotation.Equals(BackgroundRotation))
        {
            state.Scene.BackgroundRotation = _appliedBackgroundRotation = BackgroundRotation;
            changed = true;
        }
        if (!_backgroundApplied || !_appliedEnvironmentRotation.Equals(EnvironmentRotation))
        {
            state.Scene.EnvironmentRotation = _appliedEnvironmentRotation = EnvironmentRotation;
            changed = true;
        }
        _backgroundApplied = true;
        return changed;
    }
}
