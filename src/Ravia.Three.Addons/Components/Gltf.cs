using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using THREE = Ravia.Three;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Shows a glTF or GLB model (drei <c>&lt;Gltf&gt;</c>). <c>&lt;Gltf Src="asset://App/models/pump.glb" /&gt;</c> loads it in the
/// background and shows it when it is ready; <see cref="Fallback"/> stands in until then and after an error.
/// </summary>
/// <remarks>
/// A changed <see cref="Src"/> releases the old model before the new one loads. Unmounting cancels the load and releases the
/// model. Two elements with the same source get independent scenes.
/// </remarks>
public sealed class Gltf : Object3DElement
{
    private const uint FallbackCascadeCallSite = 2u;

    private readonly THREE.Group _object = new();
    private readonly GltfSlot _slot;
    private GltfScene? _shown;
    private GltfLoadException? _noDispatcher;
    private bool? _castShadow;
    private bool? _receiveShadow;

    /// <summary>Creates the element.</summary>
    public Gltf() => _slot = new GltfSlot(StateHasChanged)
    {
        Loaded = asset =>
        {
            ApplyShadows(asset.Scene, CastShadow, ReceiveShadow);
            if (OnLoad.HasValue) OnLoad.Invoke(asset);
        },
        Failed = error =>
        {
            if (OnError.HasValue) OnError.Invoke(error);
        },
    };

    /// <summary>
    /// The model: <c>asset://package/path</c>, or http(s) with a <see cref="Loader"/> that has a client. Without
    /// <see cref="Loader"/> and <see cref="Assets"/>, a literal may also be a path of this project, and the compiler reports one
    /// that names no asset. Null or empty loads nothing; <see cref="Fallback"/> stays.
    /// </summary>
    [Parameter]
    public string? Src { get; set; }

    /// <summary>
    /// A loader of your own, for http(s) sources or progress. It must stay the same between renders. By default the elements of
    /// a canvas share one that reads this project's assets.
    /// </summary>
    [Parameter]
    public GLTFLoader? Loader { get; set; }

    /// <summary>
    /// Opens the assets of the shared loader. The compiler passes this project's resolver if neither this nor
    /// <see cref="Loader"/> is given. Pass a method, not a lambda that captures local variables: that is a new delegate in every
    /// render, loads the model again and keeps one more loader until the canvas closes.
    /// </summary>
    [Parameter]
    public ModelAssetOpen? Assets { get; set; }

    /// <summary>3D elements shown while there is no model.</summary>
    [Parameter]
    public RenderFragment Fallback { get; set; }

    /// <summary>
    /// Runs once per loaded model, before it is drawn: change materials here. If it throws, the model is still shown.
    /// </summary>
    [Parameter]
    public RaviaCallback<GltfAsset> OnLoad { get; set; }

    /// <summary>Runs once per failed load.</summary>
    [Parameter]
    public RaviaCallback<GltfLoadException> OnError { get; set; }

    /// <summary>The group that holds the model (R3F <c>ref.current</c>). It stays the same when the model changes.</summary>
    public THREE.Group Object => _object;

    /// <summary>The loaded model, with its materials, cameras and animations. The element owns it.</summary>
    public GltfAsset? Asset => _slot.Asset;

    /// <summary>Why the last load failed. <c>NoDispatcher</c>: the canvas was rendered without a UI thread to return to.</summary>
    public GltfLoadException? Error => _noDispatcher ?? _slot.Error;

    /// <summary>Whether the model is loading or waits for its turn.</summary>
    public bool IsLoading => _slot.IsLoading;

    /// <inheritdoc />
    protected override Object3D? Target => _object;

    /// <inheritdoc />
    private protected override bool IsAccessible => true;

    /// <summary>Loads the model again, also after an error.</summary>
    public void Reload() => _slot.Reload();

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        _slot.Update(FindLoader(), Src);
        GltfScene? scene = _slot.Scene;
        if (!ReferenceEquals(_shown, scene))
        {
            // The old scene left the group when it was released. The fallback goes or comes in this same pass.
            if (scene is not null) _ = _object.Add(scene);
            _shown = scene;
            InvalidateCanvas();
        }

        if (scene is null && Fallback.HasValue)
        {
            Object3D target = _object;
            using CascadingValueScope<Object3D> scope = b.PushCascadingValue(b.OwnerId, FallbackCascadeCallSite, 0u, in target, isFixed: true);
            Fallback.Invoke(ref b);
        }

        base.Render(ref b);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        base.OnUnmount();
        _slot.Dispose();
        _shown = null;
    }

    /// <inheritdoc />
    private protected override bool ApplyElementParameters(bool fresh)
    {
        bool? cast = CastShadow == _castShadow ? null : CastShadow;
        bool? receive = ReceiveShadow == _receiveShadow ? null : ReceiveShadow;
        _castShadow = CastShadow;
        _receiveShadow = ReceiveShadow;
        if (_slot.Scene is not { } scene || (cast is null && receive is null)) return false;
        ApplyShadows(scene, cast, receive);
        return true;
    }

    private static void ApplyShadows(GltfScene scene, bool? cast, bool? receive)
    {
        if (cast is null && receive is null) return;
        scene.Traverse(node =>
        {
            if (node is not THREE.Mesh) return;
            if (cast is { } casts) node.CastShadow = casts;
            if (receive is { } receives) node.ReceiveShadow = receives;
        });
    }

    private GLTFLoader? FindLoader()
    {
        GLTFLoader? loader = null;
        bool noDispatcher = false;
        if (State is { IsDisposed: false } state)
        {
            loader = Loader;
            if (loader is null && Assets is { } assets)
            {
                loader = GltfCanvasLoader.For(state, assets);
                noDispatcher = loader is null && !string.IsNullOrEmpty(Src);
            }
        }

        _noDispatcher = noDispatcher ? _noDispatcher ?? new GltfLoadException("NoDispatcher", "model") : null;
        return loader;
    }
}
