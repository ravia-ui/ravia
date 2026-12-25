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
    private readonly List<EditControl> _editors = [];
    internal List<EditControl> Editors => _editors;

    /// <summary>Whether an editor wants the pointer.</summary>
    internal bool HasActiveEditor
    {
        get
        {
            for (int i = 0; i < _editors.Count; i++)
                if (_editors[i].Active) return true;
            return false;
        }
    }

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

    internal void AddEditor(EditControl editor)
    {
        EnsureInput();
        if (_editors.Count >= InteractionRegistry.Limit) throw new InvalidOperationException("Canvas controller limit exceeded.");
        _editors.Add(editor);
        Invalidate();
    }

    /// <summary>Removes an editor; an object it holds goes back first.</summary>
    internal void RemoveEditor(EditControl editor)
    {
        try { editor.CancelEdit(); }
        finally
        {
            _editors.Remove(editor);
            Invalidate();
        }
    }

    /// <summary>Ends the press if <paramref name="editor"/> holds it.</summary>
    internal void CancelEdit(EditControl editor)
    {
        if (Input?.Holds(editor) == true) CancelRoute();
    }

    internal void RemoveControl(ICameraController control)
    {
        _controls.Remove(control);
        // An app may take the camera controls away while an object is dragged. StepControl drops them.
        if (_active == control && Input?.HoldsEdit != true) CancelRoute();
        Invalidate();
    }

    internal ICameraController? Control
    {
        get
        {
            if (_looker != null) return _looker;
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
        // The mouse was captured to turn a camera that is no longer shown.
        if (_looker != null && _bound != Camera) UnlockPointer();
        var next = Control;
        if (_bound != Camera || next != _active) SwitchControl(next);
        if (next == null) return;
        next.Update(delta);
        if (next.Pending) Invalidate();
    }

    /// <summary>Makes a controller the active one. An edit goes on, unless the camera it is measured with changed.</summary>
    private void SwitchControl(ICameraController? next)
    {
        _active?.Cancel();
        if (_bound != null && (_bound != Camera || Input?.HoldsEdit != true)) CancelRoute();
        _bound = Camera;
        _active = next;
        next?.Bind(Camera);
    }

    /// <summary>The scene of things drawn over the user's, such as handles. Not part of <see cref="Scene"/>.</summary>
    internal Object3D Helpers
    {
        get
        {
            Renderer.HelperScene = Scene;
            return Renderer.HelperRoot ??= new Object3D();
        }
    }

    /// <summary>Puts the handles where the frame about to be drawn shows them.</summary>
    private void PlaceEditors()
    {
        for (int i = 0; i < _editors.Count; i++) _editors[i].Place();
    }
}
