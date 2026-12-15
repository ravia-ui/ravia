using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Samples.M10.Shared;

/// <summary>Exercises the package resolver and owner-thread loader on all three heads.</summary>
public partial class LoaderInspect
{
    private LoadingManager? _manager;
    private GLTFLoader? _loader;
    private CancellationTokenSource? _pending;
    private string _result = "Opening the packaged model…";

    private void Created(ThreeState state)
    {
        _manager?.Dispose();
        _manager = new LoadingManager(state, CancellationToken.None);
        _loader = new GLTFLoader(GeneratedAssets.ModelAssets.Open, _manager);
        Inspect();
    }

    private void Cancel() => _pending?.Cancel();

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
        _manager?.Dispose();
        base.OnUnmount();
    }
}
