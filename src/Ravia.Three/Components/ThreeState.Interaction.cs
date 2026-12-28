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
    private readonly List<ICameraController> _resets = [];
    private bool _aimWaits;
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
        _resets.Remove(control);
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
        if (_resets.Count > 0 && !HoldsCamera)
        {
            foreach (ICameraController control in _resets) control.Reset();
            _resets.Clear();
        }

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
        // After PointerLockControls the view stays where the user turned it.
        bool takesOver = _active != null && _active != next && _active is not ILookControl;
        _bound = Camera;
        _active = next;
        next?.Bind(Camera, takesOver);
    }

    /// <summary>Whether the camera must stay for now, because the pointer holds an object. The end of the press asks for a frame.</summary>
    internal bool DefersAim() => _aimWaits = Input?.HoldsEdit == true;

    /// <summary>Whether the user turns the camera with a captured mouse or holds an object, so that nothing else may move the view.</summary>
    private bool HoldsCamera => _looker != null || Input?.HoldsEdit == true;

    /// <summary>Resets a control when the user lets go, even if it is not the one in use. False if it can happen now.</summary>
    internal bool ResetLater(ICameraController control)
    {
        if (!HoldsCamera) return false;
        if (!_resets.Contains(control)) _resets.Add(control);
        return true;
    }

    /// <summary>The pointer let go of an object, perhaps without having moved it.</summary>
    internal void EndHold()
    {
        if (!_aimWaits && _resets.Count == 0) return;
        _aimWaits = false;
        Invalidate();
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
