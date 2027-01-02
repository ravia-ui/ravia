using Ravia.Three.Components;
using THREE = Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// The M10b "Textures" route: a Standard sphere with colour, normal and packed ORM maps, a Phong box with specular,
/// bump and emissive maps, a Toon torus with a <see cref="THREE.DataTexture"/> gradient, a Matcap knot, a plane whose
/// texture's wrap modes, minification filter and repeat are switched by buttons (its offset scrolls while animating)
/// and an alpha-mapped plane cut by <c>AlphaTest</c>. <em>Purge textures</em> drops every GPU texture of the canvas
/// (they re-upload lazily); the stats line shows <see cref="THREE.RendererMemoryInfo"/>'s texture count and bytes.
/// The canvas uses <see cref="THREE.FrameLoop.Demand"/> (0 % CPU when idle) unless <em>Animate</em> is on.
/// </summary>
public partial class Textures
{
    private const double MiB = 1024.0 * 1024.0;

    private static readonly int[] Wraps =
    [
        THREE.ThreeConstants.RepeatWrapping, THREE.ThreeConstants.ClampToEdgeWrapping, THREE.ThreeConstants.MirroredRepeatWrapping,
    ];

    private static readonly string[] WrapNames = ["Repeat", "ClampToEdge", "MirroredRepeat"];

    private static readonly int[] MinFilters =
    [
        THREE.ThreeConstants.LinearMipmapLinearFilter, THREE.ThreeConstants.LinearFilter,
        THREE.ThreeConstants.NearestFilter, THREE.ThreeConstants.NearestMipmapNearestFilter,
    ];

    private static readonly string[] FilterNames = ["LinearMipmapLinear", "Linear", "Nearest", "NearestMipmapNearest"];
    private static readonly float[] Repeats = [4, 1, 2, 8];
    private static readonly float[] AlphaTests = [0.5f, 0.25f, 0.75f];
    private static readonly THREE.Color Sky = 0xbcd4ff;
    private static readonly THREE.Color Ground = 0x302820;
    private static readonly THREE.Color Grey = 0x666666;
    private static readonly THREE.Color Glow = 0xffaa33;
    private static readonly THREE.Color ToonBlue = 0x049ef4;
    private static readonly THREE.Color Orange = 0xff8040;
    private static readonly THREE.Color Backdrop = 0x14181c;

    // drei useTexture style: cached process-wide by source, so the sphere and the box share one uv_grid texture and
    // switching routes never loads an image twice. Colour images opt into sRGB; data maps stay NoColorSpace.
    private readonly THREE.Texture _grid = ThreeHooks.UseTexture(Asset("uv_grid"), static t => t.ColorSpace = THREE.ColorSpace.SRGB);
    private readonly THREE.Texture _normal = ThreeHooks.UseTexture(Asset("normal_bumps"));
    private readonly THREE.Texture _orm = ThreeHooks.UseTexture(Asset("orm"));
    private readonly THREE.Texture _rings = ThreeHooks.UseTexture(Asset("ao_rings"));
    private readonly THREE.Texture _height = ThreeHooks.UseTexture(Asset("height_bumps"));
    private readonly THREE.Texture _dots = ThreeHooks.UseTexture(Asset("emissive_dots"), static t => t.ColorSpace = THREE.ColorSpace.SRGB);
    private readonly THREE.Texture _matcap = ThreeHooks.UseTexture(Asset("matcap_clay"), static t => t.ColorSpace = THREE.ColorSpace.SRGB);
    private readonly THREE.Texture _checker = ThreeHooks.UseTexture(Asset("checker_alpha"));

    // A three-band toon ramp (three.js webgl_materials_toon style): a user-owned array, nearest-filtered by default.
    private readonly THREE.DataTexture _gradient = new(new byte[] { 80, 160, 255 }, 3, 1, THREE.ThreeConstants.RedFormat);

    // The wrap/filter demo mutates its texture, so it gets its own (not the shared cached uv_grid).
    private readonly THREE.Texture _uvDemo;

    private bool _animate;
    private int _wrapS;
    private int _wrapT;
    private int _minFilter;
    private int _repeat;
    private int _alphaTest;
    private long _shownTextures = -1;
    private long _shownBytes = -1;
    private int _purges;

    // Cached once: subscribing per frame (or per Created) would allocate a delegate each time.
    private readonly Action<THREE.WebGPURenderer> _textureReady;
    private THREE.WebGPURenderer? _subscribed;
    private bool _statsPending;

    /// <summary>Creates the route and starts loading its own UV-demo texture.</summary>
    public Textures()
    {
        _textureReady = OnTextureReady;
        _uvDemo = new THREE.TextureLoader().Load(Asset("uv_grid"));
        _uvDemo.ColorSpace = THREE.ColorSpace.SRGB;
        _uvDemo.Anisotropy = 16;
        ApplySampler();
    }

    /// <summary>The canvas (tests).</summary>
    public ThreeCanvas? Canvas;

    /// <summary>True while the repeat offset scrolls and the objects spin (<see cref="THREE.FrameLoop.Always"/>).</summary>
    public bool Animating => _animate;

    /// <summary>Always while animating, otherwise Demand.</summary>
    public THREE.FrameLoop Loop => _animate ? THREE.FrameLoop.Always : THREE.FrameLoop.Demand;

    /// <summary>The UV-demo texture (tests).</summary>
    public THREE.Texture UvDemo => _uvDemo;

    /// <summary>The current UV-demo repeat (both axes).</summary>
    public float Repeat => Repeats[_repeat];

    /// <summary>The alpha-mapped plane's <c>AlphaTest</c>.</summary>
    public float AlphaTest => AlphaTests[_alphaTest];

    /// <summary>How many times <see cref="Purge"/> ran.</summary>
    public int Purges => _purges;

    private string Status => Canvas?.State?.Renderer.IsAvailable == false
        ? "Ravia.Three renderer unavailable (native engine missing): the scene updates but nothing is drawn."
        : _animate
            ? "Animating: FrameLoop.Always; the UV-demo offset scrolls through Texture.Offset (0 B per frame)."
            : "Top: Standard (map + normal + ORM), Phong (specular + bump + emissive), Toon (DataTexture gradient). Bottom: Matcap, UV transform demo, alpha map + alphaTest. FrameLoop.Demand: 0 % CPU when idle.";

    private string Stats
    {
        get
        {
            long budget = THREE.WebGPURenderer.MaxTextureBytes;
            string purged = _purges == 0 ? string.Empty : $" · purged {_purges}×";
            return Canvas?.State is { IsDisposed: false } state
                ? $"textures {state.Renderer.Info.Memory.Textures} · {state.Renderer.Info.Memory.TextureBytes / MiB:0.00} MiB of the {budget / MiB:0} MiB process budget{(state.Renderer.Info.Memory.TexturesOverBudget ? " · over budget" : string.Empty)}{purged}"
                : $"textures 0 · budget {budget / MiB:0} MiB";
        }
    }

    /// <summary>Starts or stops the animation (Always / Demand).</summary>
    public void ToggleAnimate()
    {
        _animate = !_animate;
        StateHasChanged();
    }

    /// <summary>Cycles the UV-demo texture's horizontal wrapping (Repeat, ClampToEdge, MirroredRepeat).</summary>
    public void NextWrapS()
    {
        _wrapS = (_wrapS + 1) % Wraps.Length;
        ApplySampler();
    }

    /// <summary>Cycles the UV-demo texture's vertical wrapping.</summary>
    public void NextWrapT()
    {
        _wrapT = (_wrapT + 1) % Wraps.Length;
        ApplySampler();
    }

    /// <summary>Cycles the UV-demo texture's minification filter.</summary>
    public void NextMinFilter()
    {
        _minFilter = (_minFilter + 1) % MinFilters.Length;
        ApplySampler();
    }

    /// <summary>Cycles the UV-demo repeat (4, 1, 2, 8).</summary>
    public void NextRepeat()
    {
        _repeat = (_repeat + 1) % Repeats.Length;
        ApplySampler();
    }

    /// <summary>Cycles the alpha-mapped plane's <c>AlphaTest</c> (0.5, 0.25, 0.75).</summary>
    public void NextAlphaTest()
    {
        _alphaTest = (_alphaTest + 1) % AlphaTests.Length;
        StateHasChanged();
    }

    /// <summary>
    /// Drops every GPU texture of the canvas's renderer (what <c>&lt;ThreeCanvas&gt;</c> does when the app is backgrounded
    /// or memory is critical); it asks for a frame itself, so the drawn textures re-upload lazily, data textures from
    /// their array and loaded ones after re-reading and re-decoding their image.
    /// </summary>
    public void Purge()
    {
        if (Canvas?.State is { IsDisposed: false } state)
        {
            state.Renderer.PurgeTextures();
            _purges++;
        }

        StateHasChanged();
    }

    private static ImageSource Asset(string name) =>
        ImageSource.FromEmbedded(typeof(Textures).Assembly, $"Assets/{name}.png");

    // Sampler changes (wrap, filter) need NeedsUpdate (a state-only update, no re-upload); Repeat/Offset reach the GPU
    // through Texture.Matrix every frame. Element parameters did not change, so ask the canvas for a frame.
    private void ApplySampler()
    {
        _uvDemo.WrapS = Wraps[_wrapS];
        _uvDemo.WrapT = Wraps[_wrapT];
        _uvDemo.MinFilter = MinFilters[_minFilter];
        _uvDemo.Repeat.Set(Repeat, Repeat);
        _uvDemo.NeedsUpdate = true;
        Canvas?.State?.Invalidate();
        StateHasChanged();
    }

    private void Spin(FrameState s)
    {
        RefreshStats(s.State);
        if (_animate)
        {
            s.Object.Rotation.Y += s.Delta * 0.6f;
        }
    }

    private void Scroll(FrameState s)
    {
        if (_animate)
        {
            THREE.Texture texture = _uvDemo;
            texture.Offset.X = (float)(s.Elapsed * 0.1 % 1.0);
            texture.Offset.Y = (float)(s.Elapsed * 0.05 % 1.0);
        }
    }

    // The memory counters change after a frame uploads or purges textures: show them, and render once more so the
    // line catches the upload of the frame that is being drawn (stops as soon as nothing changes; 0 % idle CPU).
    private void RefreshStats(ThreeState state)
    {
        THREE.RendererMemoryInfo memory = state.Renderer.Info.Memory;
        if (memory.Textures == _shownTextures && memory.TextureBytes == _shownBytes)
        {
            if (_statsPending)
            {
                // A texture became ready: this frame uploads it, so render once more to read the new counters.
                _statsPending = false;
                state.Invalidate();
            }

            return;
        }

        _shownTextures = memory.Textures;
        _shownBytes = memory.TextureBytes;
        state.Invalidate();
        StateHasChanged();
    }

    // The status and stats lines read the canvas state, which exists only after the first render. A loaded texture
    // that becomes ready later is uploaded by a frame whose Spin already read the counters: TextureReady marks the
    // stats pending, so that frame asks for one more and the line catches the upload.
    private void Created(ThreeState state)
    {
        if (!ReferenceEquals(_subscribed, state.Renderer))
        {
            Unsubscribe();
            state.Renderer.TextureReady += _textureReady;
            _subscribed = state.Renderer;
        }

        StateHasChanged();
    }

    // Raised on the UI thread: DecodeScheduler applies finished decodes there (through the loading context when it
    // runs on the loading thread, otherwise at the start of the next render), so StateHasChanged is safe here.
    private void OnTextureReady(THREE.WebGPURenderer renderer)
    {
        _ = renderer;
        _statsPending = true;
        StateHasChanged();
    }

    private void Unsubscribe()
    {
        if (_subscribed is { } renderer)
        {
            renderer.TextureReady -= _textureReady;
            _subscribed = null;
        }
    }

    /// <summary>Stops listening for texture-ready events when the route unmounts.</summary>
    public override void OnUnmount()
    {
        Unsubscribe();
        base.OnUnmount();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factory for the textures route.</summary>
public static class M10TexturesPreviews
{
    /// <summary>Builds the textures page.</summary>
    [RaviaPreview(Name = "M10Textures", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateTextures() => new Textures();
}
