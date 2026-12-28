using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Orbits the camera without a fixed "up": dragging over the pole keeps turning, which tilts <see cref="Object3D.Up"/> of the
/// camera (three.js <c>TrackballControls</c>). The tilt stays when the control is removed, so that the view does not jump.
/// The camera faces <see cref="Target"/> from the first frame, and again when the target, a distance limit or the camera
/// changes or the control is turned on.
/// </summary>
public sealed class TrackballControls : RaviaComponent, ICameraController
{
    private ThreeState? _state;
    private Controls.TrackballControls? _controls;
    private Vector3 _target;
    private bool _aim;
    private bool _movedOn;

    /// <summary>Configures Enabled on the mounted controller.</summary>
    [Parameter] public bool Enabled { get; set; } = true;
    /// <summary>Configures Target on the mounted controller.</summary>
    [Parameter] public Vector3 Target { get; set; } = default;
    /// <summary>Configures EnableDamping on the mounted controller.</summary>
    [Parameter] public bool EnableDamping { get; set; } = false;
    /// <summary>Configures DampingFactor on the mounted controller.</summary>
    [Parameter] public float DampingFactor { get; set; } = .05f;
    /// <summary>Configures EnableRotate on the mounted controller.</summary>
    [Parameter] public bool EnableRotate { get; set; } = true;
    /// <summary>Configures EnablePan on the mounted controller.</summary>
    [Parameter] public bool EnablePan { get; set; } = true;
    /// <summary>Configures EnableZoom on the mounted controller.</summary>
    [Parameter] public bool EnableZoom { get; set; } = true;
    /// <summary>Configures RotateSpeed on the mounted controller.</summary>
    [Parameter] public float RotateSpeed { get; set; } = 1;
    /// <summary>Configures MinDistance on the mounted controller.</summary>
    [Parameter] public float MinDistance { get; set; } = 0;
    /// <summary>Configures MaxDistance on the mounted controller.</summary>
    [Parameter] public float MaxDistance { get; set; } = float.PositiveInfinity;

    /// <inheritdoc/>
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(null, out ThreeState? state);
        if (ReferenceEquals(_state, state)) return false;
        Detach();
        _state = state;
        if (state != null)
        {
            _controls = new(state.Camera, aim: false);
            _controls.Target = _target = Target;
            _controls.Save();
            _aim = true;
            state.AddControl(this);
        }
        return true;
    }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (_controls is not { } c) return;
        if (!_target.Equals(Target))
        {
            c.Target = _target = Target;
            _movedOn = true;
            Aim();
        }

        if (!c.MinDistance.Equals(MinDistance) || !c.MaxDistance.Equals(MaxDistance) || c.Enabled != Enabled) Aim();
        c.Enabled = Enabled;
        c.EnableDamping = EnableDamping;
        c.DampingFactor = DampingFactor;
        c.EnableRotate = EnableRotate;
        c.RotateSpeed = RotateSpeed;
        c.EnablePan = EnablePan;
        c.EnableZoom = EnableZoom;
        c.MinDistance = MinDistance;
        c.MaxDistance = MaxDistance;
        if (!Enabled) c.Cancel();
    }

    /// <summary>Faces the target in the next frame in which this control is in use.</summary>
    private void Aim()
    {
        _aim = true;
        _state?.Invalidate();
    }

    /// <summary>
    /// Follows input, and faces the target once after each change. In between, the camera stays as the app or
    /// <see cref="PointerLockControls"/> turned it. While an object is dragged the camera must not move.
    /// </summary>
    private bool Step(double dt)
    {
        if (_controls is not { } c) return false;
        bool aim = _aim && _state?.DefersAim() != true;
        if (!aim && !c.Pending) return false;
        if (aim) _aim = false;
        return c.Update(dt);
    }

    /// <summary>Restores the original pose, including the up direction, and requests one frame. While the mouse is captured or holds an object, this
    /// waits for the end.</summary>
    public void Reset()
    {
        _movedOn = false;
        if (_state?.ResetLater(this) == true) return;
        Restore();
        _state?.Invalidate();
    }

    private void Restore()
    {
        _controls?.Reset();
        // A target that was set while the reset had to wait is the later wish.
        if (_movedOn && _controls != null) _controls.Target = _target;
        _aim = true;
    }

    bool ICameraController.Active => Enabled && _controls != null;
    bool ICameraController.CanPinch => Enabled && (EnableZoom || EnablePan);
    bool ICameraController.Pending => _controls?.Pending == true;
    void ICameraController.Bind(Camera camera, bool takesOver) => _aim |= _controls?.Bind(camera) == true || takesOver;
    bool ICameraController.Update(double dt) => Step(dt);
    void ICameraController.Reset() => Restore();
    void ICameraController.Cancel() => _controls?.Cancel();
    bool ICameraController.Drag(float x, float y, float width, float height, bool secondary) => _controls?.Drag(x, y, width, height, secondary) == true;
    float ICameraController.Zoom(float delta) => _controls?.Zoom(delta) ?? 0;

    /// <inheritdoc/>
    public override void Render(scoped ref FrameBuilder b) { }

    private void Detach()
    {
        _state?.RemoveControl(this);
        _controls?.Dispose();
        _controls = null;
        _state = null;
    }

    /// <inheritdoc/>
    public override void OnUnmount()
    {
        Detach();
        base.OnUnmount();
    }
}
