using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>Registers a camera controller with the enclosing canvas.</summary>
public class OrbitControls : RaviaComponent, ICameraController
{
    private ThreeState? _state;
    private Controls.OrbitControls? _controls;
    private Vector3 _target;
    internal Vector3 CurrentTarget => _controls?.Target ?? Target;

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
    /// <summary>Configures MinDistance on the mounted controller.</summary>
    [Parameter] public float MinDistance { get; set; } = 0;
    /// <summary>Configures MaxDistance on the mounted controller.</summary>
    [Parameter] public float MaxDistance { get; set; } = float.PositiveInfinity;

    internal virtual Controls.OrbitControls Create(Camera camera) => new(camera);

    /// <inheritdoc/>
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(null, out ThreeState? state);
        if (ReferenceEquals(_state, state)) return false;
        Detach();
        _state = state;
        if (state != null)
        {
            _controls = Create(state.Camera);
            _controls.Target = _target = Target;
            _controls.Save();
            state.AddControl(this);
        }
        return true;
    }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (_controls is not { } c) return;
        if (!_target.Equals(Target)) c.Target = _target = Target;
        if (c.Enabled != Enabled) _state?.Invalidate();
        c.Enabled = Enabled;
        c.EnableDamping = EnableDamping;
        c.DampingFactor = DampingFactor;
        c.EnableRotate = EnableRotate;
        c.EnablePan = EnablePan;
        c.EnableZoom = EnableZoom;
        c.MinDistance = MinDistance;
        c.MaxDistance = MaxDistance;
        if (!Enabled) c.Cancel();
    }

    /// <summary>Restores the original pose and requests one frame.</summary>
    public void Reset()
    {
        _controls?.Reset();
        _state?.Invalidate();
    }

    bool ICameraController.Active => Enabled && _controls != null;
    bool ICameraController.CanPinch => Enabled && (EnableZoom || (_controls?.Ground == true ? EnableRotate : EnablePan));
    bool ICameraController.Pending => _controls?.Pending == true;
    void ICameraController.Bind(Camera camera) => _controls?.Bind(camera);
    bool ICameraController.Update(double dt) => _controls?.Update(dt) == true;
    void ICameraController.Cancel() => _controls?.Cancel();
    bool ICameraController.Drag(float x, float y, float width, float height, bool secondary) => _controls?.Drag(x, y, height, secondary, width) == true;
    float ICameraController.Zoom(float delta) => _controls?.Zoom(delta) ?? 0;

    /// <inheritdoc/>
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }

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
