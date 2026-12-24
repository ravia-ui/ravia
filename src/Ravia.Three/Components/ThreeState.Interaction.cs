namespace Ravia.Three.Components;

public sealed partial class ThreeState
{
    internal PointerDispatcher? Input { get; private set; }
    /// <summary>Labels and accessible meshes; created with the first one.</summary>
    internal OverlayRegistry? Overlay { get; private set; }

    /// <summary>Counts the canvas's renders, see <see cref="OverlayEpoch"/>.</summary>
    internal uint RenderEpoch { get; set; }

    internal OverlayRegistry EnsureOverlay() => Overlay ??= new OverlayRegistry(this);

    private readonly List<ICameraController> _controls = [];
    private ICameraController? _active;
    private Camera? _bound;

    internal PointerDispatcher EnsureInput()
    {
        _ = Picking;
        return Input ??= new PointerDispatcher(this);
    }

    internal void AddControl(ICameraController control)
    {
        EnsureInput();
        if (_controls.Count >= InteractionRegistry.Limit) throw new InvalidOperationException("Canvas controller limit exceeded.");
        _controls.Add(control);
        Invalidate();
    }

    internal void RemoveControl(ICameraController control)
    {
        _controls.Remove(control);
        if (_active == control) CancelRoute();
        Invalidate();
    }

    internal ICameraController? Control
    {
        get
        {
            for (int i = _controls.Count - 1; i >= 0; i--)
                if (_controls[i].Active) return _controls[i];
            return null;
        }
    }

    private void CancelRoute()
    {
        if (View != null) View.CancelRoute();
        else Input?.Cancel();
    }

    private void StepControl(double delta)
    {
        var next = Control;
        if (_bound != Camera || next != _active)
        {
            _active?.Cancel();
            if (_bound != null) CancelRoute();
            _bound = Camera;
            _active = next;
            next?.Bind(Camera);
        }
        if (next == null) return;
        next.Update(delta);
        if (next.Pending) Invalidate();
    }
}
