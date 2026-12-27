using Ravia.Controls;
using Ravia.Three;
using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// Real glTF models with <c>&lt;Gltf&gt;</c> (route 34, plan m10c F3a-4 part 3): loading, cancelling, errors, a texture purge, an
/// independent copy and removal. FlightHelmet and Fox are embedded as <c>tools/ravia-model</c> wrote them.
/// </summary>
public partial class LoaderGallery
{
    private const string Loading = "loading…";
    private const string Missing = "asset://Ravia.Samples.M10.Shared/Models/missing.glb";

    /// <summary>One entry. The transform brings every model to about two units around the origin.</summary>
    private sealed record Model(string Name, string Source, ModelAssetOpen Assets, float Size, Vector3 Position, Euler Rotation, string Note, string Credit)
    {
        public Vector3 Scale { get; } = new(Size, Size, Size);

        // The placeholder sits in the model's own units.
        public Vector3 BoxScale { get; } = new(1.5f / Size, 1.5f / Size, 1.5f / Size);
        public Vector3 BoxPosition { get; } = new(0, -Position.Y / Size, 0);
    }

    private static readonly Model[] s_models =
    [
        new("SciFiHelmet", SciFiHelmet.Uri, SciFiHelmet.Open, 0.8f, new(0, 0, 0), new(0, 0, 0),
            "Four 1024 px ASTC textures, for phones and Macs with Apple silicon. Most other GPUs cannot read them: the status then says UnsupportedFormat, and the other models still work. The file is too large for a phone, so it is opened in parts.",
            "SciFi Helmet, Khronos glTF Sample Assets, CC0 1.0."),
        new("FlightHelmet", "asset://Ravia.Samples.M10.Shared/Models/flight-helmet.glb", GeneratedAssets.ModelAssets.Open, 3, new(0, -1.07f, 0), new(0, 0.3f, 0),
            "Fifteen 512 px Basis textures. The lenses are glass in the original. They look solid here, because Ravia does not draw transmission yet.",
            "Flight Helmet, Khronos glTF Sample Assets, CC0 1.0."),
        new("Fox", "asset://Ravia.Samples.M10.Shared/Models/fox.glb", GeneratedAssets.ModelAssets.Open, 0.017f, new(0, -0.67f, 0), new(0, 0.9f, 0),
            "One 1024 px PNG texture. Clips: Survey, Walk, Run. They are loaded but not played yet.",
            "Model by PixelMannen, CC0 1.0. Rigging and animation by @tomkranis, conversion by @AsoboStudio and @scurest, CC BY 4.0 (creativecommons.org/licenses/by/4.0). Changed: geometry compressed."),
    ];

    private static readonly SelectOption[] s_options = [.. s_models.Select(static m => new SelectOption(m.Name, m.Name))];
    private static readonly Vector3 s_one = new(1, 1, 1);
    private static readonly Vector3 s_half = new(0.5f, 0.5f, 0.5f);
    private static readonly Vector3 s_middle = new(0, 0, 0);
    private static readonly Vector3 s_left = new(-1.2f, 0, 0);
    private static readonly Vector3 s_right = new(1.2f, 0, 0);

    private readonly Action<WebGPURenderer> _texturesChanged;
    private WebGPURenderer? _subscribed;

    // FlightHelmet first: its Basis textures need no ASTC.
    private Model _model = s_models[1];
    private Gltf? _gltf;
    private GltfScene? _copy;
    private bool _mounted = true;
    private bool _broken;
    private bool _stopped;
    private int _textures; // distinct images of the model
    private long _triangles;
    private string? _state = Loading; // null: the model is on screen

    // What the GPU held before the last drawn frame.
    private long _drawnTextures;
    private long _drawnBytes;
    private bool _overBudget;
    private bool _check; // the counters can change in this frame, so one more has to read them

    /// <summary>Creates the page.</summary>
    public LoaderGallery() => _texturesChanged = _ => _check = true;

    /// <summary>The canvas, for observing its frames (tests).</summary>
    public ThreeCanvas? Canvas { get; private set; }

    // Null loads nothing and cancels a running load.
    private string? Source => _stopped ? null : _broken ? Missing : _model.Source;

    // A tap changes only fields; <Gltf> follows in the next render. Until then its model or error is not the wanted one.
    private bool IsCurrent => _mounted && _gltf is { } gltf && gltf.Src == Source;

    private double TextureMiB => _drawnBytes / 1048576.0;

    private string Copies => _copy is null ? "" : "2 × ";

    private string OverBudget => _overBudget ? " · over the texture limit" : "";

    private GltfAsset? Shown => IsCurrent && _gltf is { IsLoading: false } gltf ? gltf.Asset : null;

    private void Pick(string? name)
    {
        foreach (Model model in s_models)
        {
            if (model.Name != name) continue;
            if (model != _model) Start(model, broken: false);
            return;
        }
    }

    private void Load() => Start(_model, broken: false);

    private void Break() => Start(_model, broken: true);

    private void Start(Model model, bool broken)
    {
        DropCopy(); // before the next model: a phone should not hold two
        (_model, _broken, _stopped, _mounted) = (model, broken, false, true);
        if (IsCurrent) _gltf!.Reload(); // a new source loads by itself
        Report(Loading);
    }

    private void Cancel()
    {
        if (!_mounted || _stopped) return;

        // Ended, with a model or an error. After Unmount and Load the reference is still the removed tag, which has neither.
        if (IsCurrent && _gltf is { IsLoading: false } gltf && (gltf.Asset is not null || gltf.Error is not null)) return;
        _stopped = true;
        Report("cancelled");
    }

    private void Purge()
    {
        if (Canvas?.State is not { IsDisposed: false } state) return;
        state.Renderer.PurgeTextures(); // also asks for a frame, which uploads them again
    }

    private void ToggleClone()
    {
        if (Shown is not { } asset) return;
        if (_copy is null) _copy = asset.Scene.Clone();
        else DropCopy();
        StateHasChanged();
    }

    private void Remove()
    {
        if (!_mounted) return;
        DropCopy();
        _mounted = false;
        (_textures, _triangles) = (0, 0);
        Report(null);
    }

    private void DropCopy()
    {
        _copy?.Dispose();
        _copy = null;
    }

    private void Loaded(GltfAsset asset)
    {
        if (!IsCurrent) return; // cancelled, removed or replaced just now

        var images = new HashSet<TextureSource>(ReferenceEqualityComparer.Instance);
        long indices = 0;
        asset.Scene.Traverse(node =>
        {
            if (node is not Ravia.Three.Mesh mesh) return;
            indices += mesh.Geometry.Index?.Count ?? mesh.Geometry.GetAttribute("position")?.Count ?? 0;
            if (mesh.Material is not Ravia.Three.MeshStandardMaterial material) return;
            foreach (Texture? map in new[] { material.Map, material.NormalMap, material.RoughnessMap, material.MetalnessMap, material.AoMap, material.EmissiveMap })
            {
                if (map is not null) _ = images.Add(map.Source);
            }
        });
        (_textures, _triangles) = (images.Count, indices / 3);
        Report(null);
    }

    private void Failed(GltfLoadException error)
    {
        if (IsCurrent) Report($"failed: {error.Code}");
    }

    private void Report(string? state)
    {
        _state = state;
        _check = true; // the next frame draws what changed, and one more reads the counters
        StateHasChanged();
    }

    private void Created(ThreeState state)
    {
        if (ReferenceEquals(_subscribed, state.Renderer)) return;
        Unsubscribe();
        _subscribed = state.Renderer;
        _subscribed.TextureReady += _texturesChanged;
        _subscribed.RedrawRequested += _texturesChanged; // a purge, or room for a texture that did not fit
    }

    private void Unsubscribe()
    {
        if (_subscribed is null) return;
        _subscribed.TextureReady -= _texturesChanged;
        _subscribed.RedrawRequested -= _texturesChanged;
        _subscribed = null;
    }

    /// <summary>
    /// Runs before each drawn frame and reads what the frame before it left on the GPU. It asks for one more frame when
    /// something changed or is about to. Otherwise the canvas rests, also while textures are missing: the renderer draws
    /// again when one arrives or fits.
    /// </summary>
    private void Drawn(FrameState frame)
    {
        WebGPURenderer renderer = frame.State.Renderer;
        RendererMemoryInfo memory = renderer.Info.Memory;
        if (memory.Textures != _drawnTextures || memory.TextureBytes != _drawnBytes || memory.TexturesOverBudget != _overBudget)
        {
            (_drawnTextures, _drawnBytes, _overBudget) = (memory.Textures, memory.TextureBytes, memory.TexturesOverBudget);
            _check = true;
            StateHasChanged();
        }

        if (!_check && !renderer.UploadsPending) return;
        _check = false;
        frame.State.Invalidate();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Unsubscribe();
        DropCopy();
        base.OnUnmount();
    }
}
