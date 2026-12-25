using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Lets the pointer drag objects across the view, at their own depth (three.js <c>DragControls</c>). A press that does not
/// move stays an ordinary tap on the mesh; a drag takes the press from the mesh and from the camera controls.
/// </summary>
public sealed class DragControls : RaviaComponent
{
    private ThreeState? _state;
    private Controls.DragControls? _controls;

    /// <summary>Whether objects can be dragged (default true). Turning it off puts a held object back.</summary>
    [Parameter] public bool Enabled { get; set; } = true;

    /// <summary>
    /// The objects that can be dragged. The array is read by reference: pass a new one to change it. A new array ends a drag
    /// only when it no longer covers the held object. What moves must keep <see cref="Object3D.MatrixAutoUpdate"/>.
    /// </summary>
    [Parameter] public Object3D[]? Objects { get; set; }

    /// <summary>Whether the descendants of <see cref="Objects"/> can be dragged too (default true). The mesh under the pointer moves.</summary>
    [Parameter] public bool Recursive { get; set; } = true;

    /// <summary>Whether to move the outermost <see cref="Group"/> around the mesh under the pointer instead (default false).</summary>
    [Parameter] public bool TransformGroup { get; set; }

    /// <summary>Called when a drag starts, once the pointer moved 4 logical pixels.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnStart { get; set; }

    /// <summary>Called whenever the object moved.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnChange { get; set; }

    /// <summary>Called once at the end of a drag; see <see cref="ObjectEditEvent.Cancelled"/>.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnEnd { get; set; }

    /// <inheritdoc/>
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(null, out ThreeState? state);
        if (ReferenceEquals(_state, state)) return false;
        Detach();
        _state = state;
        if (state != null)
        {
            _controls = new(state) { Dirty = new(this, static o => ((DragControls)o).StateHasChanged()) };
            state.AddEditor(_controls);
            RegisterBackHandler(_controls);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (_controls is not { } c) return;
        (c.OnStart, c.OnChange, c.OnEnd) = (OnStart, OnChange, OnEnd);
        c.TransformGroup = TransformGroup;
        c.SetObjects(Objects, Recursive);
        c.Enabled = Enabled;
    }

    /// <inheritdoc/>
    public override void Render(scoped ref FrameBuilder b) { }

    /// <inheritdoc/>
    public override void OnUnmount()
    {
        try { Detach(); }
        finally { base.OnUnmount(); }
    }

    private void Detach()
    {
        if (_controls is not { } controls) return;
        _controls = null;
        UnregisterBackHandler(controls);
        ThreeState? state = _state;
        _state = null;
        state?.RemoveEditor(controls);
    }
}
