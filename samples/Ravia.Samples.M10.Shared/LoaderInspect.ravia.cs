using Ravia.Three;
using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Samples.M10.Shared;

/// <summary>Exercises the package resolver and owner-thread loader on all three heads.</summary>
public partial class LoaderInspect
{
    private ThreeState? _state;
    private GltfAsset? _model;
    private GltfScene? _copy;
    private LoadingManager? _manager;
    private GLTFLoader? _loader;
    private CancellationTokenSource? _pending;
    private string _result = "Opening the packaged model…";
    private Gltf? _tag;
    private bool _showTag;
    private bool _broken;
    private string _tagResult = "";

    private void Created(ThreeState state)
    {
        Cancel();
        DisposePair();
        _manager?.Dispose();
        _state = state;
        state.Camera.Position.Set(0, 0, 6);
        _manager = new LoadingManager(state, CancellationToken.None);
        _loader = new GLTFLoader(GeneratedAssets.ModelAssets.Open, _manager);
        Inspect();
    }

    private void Cancel() => _pending?.Cancel();

    private void DisposePair()
    {
        _model?.Dispose();
        _model = null;
        _copy?.Dispose();
        _copy = null;
    }

    private void UnloadOriginal()
    {
        if (_model is null) return;
        _model.Dispose();
        _model = null;
        Removed(_copy is null ? "Both models removed" : "Clone on the right");
    }

    private void UnloadCopy()
    {
        if (_copy is null) return;
        _copy.Dispose();
        _copy = null;
        Removed(_model is null ? "Both models removed" : "Original on the left");
    }

    private void Removed(string status)
    {
        if (IsUnmounted || _state is not { IsDisposed: false } state) return;
        state.Invalidate();
        if (_pending is not null) return;
        _result = status;
        StateHasChanged();
    }

    private string TagSource => _broken
        ? "asset://Ravia.Samples.M10.Shared/Assets/missing.glb"
        : "asset://Ravia.Samples.M10.Shared/Assets/scene.glb";

    private void ToggleTag()
    {
        _showTag = !_showTag;
        _tagResult = _showTag ? "Loading…" : "";
        StateHasChanged();
    }

    private void ReloadTag()
    {
        if (!_showTag || _tag is null) return;
        _tagResult = "Loading…";
        _tag.Reload();
        StateHasChanged();
    }

    private void BreakTag()
    {
        _broken = !_broken;
        if (_showTag) _tagResult = "Loading…";
        StateHasChanged();
    }

    private void TagLoaded(GltfAsset asset)
    {
        _tagResult = $"Loaded · Materials {asset.Materials.Count}";
        StateHasChanged();
    }

    private void TagFailed(GltfLoadException error)
    {
        _tagResult = $"Failed · {error.Code}";
        StateHasChanged();
    }

    private void LoadScene()
    {
        if (_loader is null) return;
        Cancel();
        _result = "Loading scene.glb…";
        RunAsync(LoadPairAsync);
    }

    private async Task LoadPairAsync()
    {
        using var source = new CancellationTokenSource();
        _pending = source;
        GltfAsset? model = null;
        GltfScene? copy = null;
        try
        {
            model = await _loader!.LoadAsync("asset://Ravia.Samples.M10.Shared/Assets/scene.glb", source.Token);
            if (_pending != source || IsUnmounted || _state is not { IsDisposed: false } state) return;
            copy = model.Scene.Clone();
            DisposePair();
            model.Scene.Position.X = -1.15f;
            copy.Position.X = 1.15f;
            state.Scene.Add(model.Scene, copy);
            _model = model;
            _copy = copy;
            model = null;
            copy = null;
            _result = "Original on the left · independent clone on the right";
            state.Invalidate();
        }
        catch (OperationCanceledException)
        {
            if (_pending == source) _result = "Cancelled";
        }
        catch (GltfLoadException e)
        {
            if (_pending == source) _result = $"Failed · {e.Code} {e.Pointer}";
        }
        finally
        {
            copy?.Dispose();
            model?.Dispose();
            if (_pending == source && !IsUnmounted)
            {
                _pending = null;
                StateHasChanged();
            }
        }
    }

    private void Inspect()
    {
        if (_loader is null) return;
        Cancel();
        _result = "Reading the document…";
        RunAsync(ReadAsync);
    }

    private async Task ReadAsync()
    {
        using var source = new CancellationTokenSource();
        _pending = source;
        string result;
        try
        {
            using var doc = await _loader!.ParseAsync("asset://Ravia.Samples.M10.Shared/Assets/inspect.gltf", source.Token);
            result = $"Validated · Scenes {doc.SceneCount} · Nodes {doc.NodeCount} · Warnings {doc.Warnings.Count}";
        }
        catch (OperationCanceledException)
        {
            result = "Cancelled";
        }
        catch (GltfLoadException e)
        {
            result = $"Failed · {e.Code} {e.Pointer}";
        }

        if (_pending != source || IsUnmounted) return;
        _pending = null;
        _result = result;
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Cancel();
        _pending = null;
        DisposePair();
        _state = null;
        _manager?.Dispose();
        base.OnUnmount();
    }
}
