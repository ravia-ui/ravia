using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Shows handles on an object that move, turn or resize it (three.js <c>TransformControls</c>). The handles keep their size on
/// screen, are drawn over everything, and are not part of the scene. Escape or Back during a drag puts the object back.
/// </summary>
/// <remarks>The object must be in the canvas's scene and keep <see cref="Object3D.MatrixAutoUpdate"/>.</remarks>
public sealed class TransformControls : RaviaComponent
{
    private ThreeState? _state;
    private Controls.TransformControls? _controls;
    private Object3D? _object;

    /// <summary>Whether the handles are shown and usable (default true). Turning it off puts a held object back.</summary>
    [Parameter] public bool Enabled { get; set; } = true;

    /// <summary>The object to edit, or null for none. A change replaces what <see cref="Attach"/> or <see cref="Detach"/> chose.</summary>
    [Parameter] public Object3D? Object { get; set; }

    /// <summary>Whether the handles move, turn or resize (default <see cref="TransformMode.Translate"/>).</summary>
    [Parameter] public TransformMode Mode { get; set; }

    /// <summary>The axes to work along (default <see cref="TransformSpace.World"/>). Resizing always uses the object's own axes.</summary>
    [Parameter] public TransformSpace Space { get; set; }

    /// <summary>The size of the handles (default 1, about a quarter of the canvas height).</summary>
    [Parameter] public float Size { get; set; } = 1;

    /// <summary>Steps for moving, in scene units. Null, zero, negative and non-finite values mean no steps.</summary>
    [Parameter] public float? TranslationSnap { get; set; }

    /// <summary>Steps for turning, in radians. Null, zero, negative and non-finite values mean no steps.</summary>
    [Parameter] public float? RotationSnap { get; set; }

    /// <summary>Steps for the scale factors. Null, zero, negative and non-finite values mean no steps.</summary>
    [Parameter] public float? ScaleSnap { get; set; }

    /// <summary>Called when a handle is pressed.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnStart { get; set; }

    /// <summary>Called whenever the object changed.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnChange { get; set; }

    /// <summary>Called once at the end of an edit; see <see cref="ObjectEditEvent.Cancelled"/>.</summary>
    [Parameter] public RaviaCallback<ObjectEditEvent> OnEnd { get; set; }

    /// <summary>Edits <paramref name="target"/> until <see cref="Object"/> changes.</summary>
    public void Attach(Object3D target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_controls != null) _controls.Object = target;
    }

    /// <summary>Hides the handles until <see cref="Object"/> changes. A held object goes back.</summary>
    public void Detach()
    {
        if (_controls != null) _controls.Object = null;
    }

    internal Controls.TransformControls? Controller => _controls;

    /// <inheritdoc/>
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(null, out ThreeState? state);
        if (ReferenceEquals(_state, state)) return false;
        Release();
        _state = state;
        if (state != null)
        {
            _controls = new(state) { Object = _object = Object, Dirty = new(this, static o => ((TransformControls)o).StateHasChanged()) };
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
        c.Configure(Mode, Space, Size, new(TranslationSnap ?? 0, RotationSnap ?? 0, ScaleSnap ?? 0));
        c.Enabled = Enabled;
        if (ReferenceEquals(_object, Object)) return;
        c.Object = _object = Object;
    }

    /// <inheritdoc/>
    public override void Render(scoped ref FrameBuilder b) { }

    /// <inheritdoc/>
    public override void OnUnmount()
    {
        try { Release(); }
        finally { base.OnUnmount(); }
    }

    private void Release()
    {
        if (_controls is not { } controls) return;
        _controls = null;
        UnregisterBackHandler(controls);
        ThreeState? state = _state;
        _state = null;
        try { state?.RemoveEditor(controls); }
        finally { controls.Dispose(); }
    }
}
