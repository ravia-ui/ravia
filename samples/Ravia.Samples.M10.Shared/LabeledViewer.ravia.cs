using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Samples.M10.Shared;

/// <summary>Labels and keyboard access on an imported model and its clone (route 303).</summary>
public partial class LabeledViewer
{
    private GltfAsset? _asset;
    private GltfScene? _left;
    private GltfScene? _right;
    private bool _leftOpen;
    private bool _rightOpen;
    private LoadingManager? _manager;
    private GLTFLoader? _loader;
    private CancellationTokenSource? _pending;
    private string _status = "Loading scene.glb…";

    /// <summary>The canvas, for observing the camera (tests).</summary>
    public ThreeCanvas? Canvas { get; private set; }

    private void Created(ThreeState state)
    {
        _manager = new LoadingManager(state, CancellationToken.None);
        _loader = new GLTFLoader(GeneratedAssets.ModelAssets.Open, _manager);
        Reload();
    }

    private void Reload()
    {
        if (_loader is null) return;
        _pending?.Cancel();
        _status = "Loading scene.glb…";
        RunAsync(LoadAsync);
    }

    private async Task LoadAsync()
    {
        using var source = new CancellationTokenSource();
        _pending = source;
        try
        {
            GltfAsset asset = await _loader!.LoadAsync("asset://Ravia.Samples.M10.Shared/Assets/scene.glb", source.Token);
            if (_pending != source || IsUnmounted)
            {
                asset.Dispose();
                return;
            }

            Unload();
            _asset = asset;
            _left = asset.Scene;
            _right = asset.Scene.Clone();
            _leftOpen = _rightOpen = true;
            _status = "Two panels with labels";
        }
        catch (OperationCanceledException)
        {
            if (_pending == source) _status = "Cancelled";
        }
        catch (GltfLoadException e)
        {
            if (_pending == source) _status = $"Failed · {e.Code} {e.Pointer}";
        }
        finally
        {
            if (_pending == source && !IsUnmounted)
            {
                _pending = null;
                StateHasChanged();
            }
        }
    }

    private void Remove()
    {
        _pending?.Cancel();
        _pending = null;
        Unload();
        _status = "Both panels removed";
        StateHasChanged();
    }

    private void Unload()
    {
        _right?.Dispose();
        _left = _right = null;
        _asset?.Dispose();
        _asset = null;
    }

    private void ToggleLeft(ThreePointerEvent e)
    {
        e.StopPropagation();
        _leftOpen = !_leftOpen;
        Report("Left panel", _leftOpen, e);
    }

    private void ToggleRight(ThreePointerEvent e)
    {
        e.StopPropagation();
        _rightOpen = !_rightOpen;
        Report("Right panel", _rightOpen, e);
    }

    private void Report(string panel, bool open, in ThreePointerEvent e)
    {
        _status = $"{panel} {(open ? "labeled" : "label hidden")} · {(e.IsKeyboard ? "keyboard" : "pointer")}";
        StateHasChanged();
    }

    private void HideLeft()
    {
        _leftOpen = false;
        _status = "Left panel label hidden · button";
        StateHasChanged();
    }

    private void HideRight()
    {
        _rightOpen = false;
        _status = "Right panel label hidden · button";
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _pending?.Cancel();
        _pending = null;
        Unload();
        _manager?.Dispose();
        base.OnUnmount();
    }
}
