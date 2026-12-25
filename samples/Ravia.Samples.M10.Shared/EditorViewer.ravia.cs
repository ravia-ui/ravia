using Ravia.Controls;
using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using Addons = Ravia.Three.Addons.Components;

namespace Ravia.Samples.M10.Shared;

/// <summary>Moves, turns and resizes objects, and looks around with a captured mouse (route 304).</summary>
public partial class EditorViewer
{
    private const string HandleHint = "Select a part, then drag its handles.";

    private Addons.OrbitControls? _orbit;
    private Addons.TrackballControls? _ball;
    private Addons.PointerLockControls? _look;
    private Ravia.Three.Components.Mesh? _teal, _blue, _red;
    private ThreeCanvas? _canvas;
    private LoadingManager? _manager;
    private GltfAsset? _asset;
    private GltfScene? _panel;
    private Object3D? _selected;
    private Object3D[] _cubes = [], _parts = [];
    private TransformSpace _space;
    private string _tool = "Move";
    private bool _snap, _trackball, _menuOpen;
    private RaviaMenuItem[] _options = OptionsFor(false, false, false);
    private string _status = HandleHint;

    private readonly Object3D _stand = new() { Position = new(-.7f, 0, 0), Rotation = new(0, .5f, 0), Scale = new(1.1f, 1.1f, 1.1f) };

    private bool Dragging => _tool == "Drag";

    private string Hint => Dragging ? "Drag any part." : HandleHint;

    private TransformMode Mode => _tool switch { "Turn" => TransformMode.Rotate, "Resize" => TransformMode.Scale, _ => TransformMode.Translate };

    private static readonly SelectOption[] s_tools = [new("Move", "Move"), new("Turn", "Turn"), new("Resize", "Resize"), new("Drag", "Drag")];

    private void Created(ThreeState state)
    {
        _parts = _cubes = [_teal!.Object, _blue!.Object, _red!.Object];
        Arrange();
        _manager = new LoadingManager(state, CancellationToken.None);
        RunAsync(LoadAsync);
    }

    private async Task LoadAsync()
    {
        try
        {
            GltfAsset asset = await new GLTFLoader(GeneratedAssets.ModelAssets.Open, _manager!).LoadAsync("asset://Ravia.Samples.M10.Shared/Assets/scene.glb");
            if (IsUnmounted)
            {
                asset.Dispose();
                return;
            }

            // Only the clone is shown and edited; the loaded scene stays as it is.
            _asset = asset;
            _panel = asset.Scene.Clone();
            _panel.Name = "Imported panel";
            _parts = [.. _cubes, _panel];
            PlacePanel();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (GltfLoadException e)
        {
            _status = $"Failed · {e.Code} {e.Pointer}";
        }

        if (!IsUnmounted) StateHasChanged();
    }

    /// <summary>Puts every part where it started.</summary>
    private void Arrange()
    {
        for (int i = 0; i < _cubes.Length; i++) Put(_cubes[i], new(1.1f * (i - 1), .4f * (i % 2), .3f * i));
        PlacePanel();
        _canvas?.State?.Invalidate();
    }

    private void PlacePanel()
    {
        if (_panel != null) Put(_panel, new(1.5f, .3f, 0));
    }

    private static void Put(Object3D part, Vector3 position)
    {
        part.Position = position;
        part.Rotation = new Euler();
        part.Scale = new(1, 1, 1);
    }

    private void Select(ThreePointerEvent e)
    {
        e.StopPropagation();
        _selected = e.EventObject;
        Show($"{_selected.Name} selected");
    }

    private void Use(string? tool)
    {
        _tool = tool ?? _tool;
        Show(Hint);
    }

    private void ToggleMenu()
    {
        // The button keeps the focus while the mouse is captured, and the space bar would press it.
        if (_look?.IsLocked == true) return;
        _menuOpen = !_menuOpen;
        StateHasChanged();
    }

    private void Choose(string option)
    {
        switch (option)
        {
            case "own": _space = _space == TransformSpace.World ? TransformSpace.Local : TransformSpace.World; break;
            case "steps": _snap = !_snap; break;
            case "trackball": _trackball = !_trackball; break;
            case "look": LookAround(); break;
            default: Reset(); break;
        }

        _options = OptionsFor(_space == TransformSpace.Local, _snap, _trackball);
        StateHasChanged();
    }

    /// <summary>A check mark shows what is on.</summary>
    private static RaviaMenuItem[] OptionsFor(bool own, bool steps, bool trackball) =>
    [
        new("own", "Own axes", own ? RaviaIcon.Check : null),
        new("steps", "Steps", steps ? RaviaIcon.Check : null),
        new("trackball", "Trackball camera", trackball ? RaviaIcon.Check : null),
        new("look", "Look around"),
        new("reset", "Reset"),
    ];

    private void LookAround()
    {
        if (_look?.Lock() != true)
            Show(_look?.IsSupported == true ? "The mouse could not be captured. Try again." : "Looking around with the mouse works on macOS only.");
    }

    private void LockChanged(bool locked) => Show(locked ? "Move the mouse to look around. Press Escape to stop." : Hint);

    private void Started(ObjectEditEvent e) => Show($"{e.Object.Name} · {_tool}");

    private void Ended(ObjectEditEvent e)
    {
        Vector3 at = e.Object.Position;
        Show(e.Cancelled ? $"{e.Object.Name} put back" : $"{e.Object.Name} at {at.X:0.00}, {at.Y:0.00}, {at.Z:0.00}");
    }

    private void Reset()
    {
        _selected = null;
        Arrange();

        // Trackball last: only it brings back which way is up.
        _orbit?.Reset();
        _ball?.Reset();
        Show(Hint);
    }

    private void Show(string status)
    {
        _status = status;
        StateHasChanged();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _panel?.Dispose();
        _asset?.Dispose();
        _manager?.Dispose();
        base.OnUnmount();
    }
}
