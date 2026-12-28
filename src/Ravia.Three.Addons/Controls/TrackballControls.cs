// Turning formula from three.js r186 (examples/jsm/controls/TrackballControls.js, _rotateCamera), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three.Addons.Controls;

/// <summary>
/// Turns a camera around a point without a fixed up direction: dragging over the pole keeps turning, and
/// <see cref="Object3D.Up"/> of the camera turns along. Input is accumulated until <see cref="Update"/>. The camera faces
/// <see cref="Target"/> from the start; call <see cref="Update"/> after changing the target or moving the camera. Owner
/// thread only.
/// </summary>
public sealed class TrackballControls : IDisposable
{
    private Camera _camera;
    private Vector3 _start, _startUp, _startTarget, _pan;
    private Vector2 _spin;
    private float _startZoom, _logZoom, _factor = .05f;
    private bool _disposed;

    /// <summary>Captures the initial camera pose for <see cref="Reset"/>, then turns the camera to the origin, the first target.</summary>
    public TrackballControls(Camera camera) : this(camera, aim: true) { }

    /// <summary>Without <paramref name="aim"/>, the camera stays as it is until the first <see cref="Update"/>.</summary>
    internal TrackballControls(Camera camera, bool aim)
    {
        ArgumentNullException.ThrowIfNull(camera);
        _camera = camera;
        Save();
        if (aim) Aim();
    }

    /// <summary>Whether input moves the camera (default true). Turning it off drops the pending motion.</summary>
    public bool Enabled
    {
        get;
        set
        {
            field = value;
            if (!value) Cancel();
        }
    } = true;

    /// <summary>The point the camera faces and turns around. <see cref="Update"/> applies a change.</summary>
    public Vector3 Target { get; set; }

    /// <summary>Whether motion fades out over several updates (default false).</summary>
    public bool EnableDamping { get; set; }

    /// <summary>Whether dragging turns the camera (default true).</summary>
    public bool EnableRotate { get; set; } = true;

    /// <summary>Whether the secondary button and two fingers move the target (default true).</summary>
    public bool EnablePan { get; set; } = true;

    /// <summary>Whether the wheel and pinching zoom (default true).</summary>
    public bool EnableZoom { get; set; } = true;

    /// <summary>Turning speed (default 1: dragging across half the view turns by one radian).</summary>
    public float RotateSpeed { get; set; } = 1;

    /// <summary>Closest distance to the target for a perspective camera (default 0).</summary>
    public float MinDistance { get; set; }

    /// <summary>Farthest distance to the target for a perspective camera (default unlimited).</summary>
    public float MaxDistance { get; set; } = float.PositiveInfinity;

    /// <summary>Fraction of the pending motion applied in one 60 Hz tick (default 0.05).</summary>
    public float DampingFactor
    {
        get => _factor;
        set => _factor = value > 0 && value <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    internal bool Pending => _spin.X != 0 || _spin.Y != 0 || _logZoom != 0 || _pan.LengthSq() > 0;

    /// <summary>Moves on to another camera. False if it is the same one.</summary>
    internal bool Bind(Camera camera)
    {
        if (ReferenceEquals(camera, _camera)) return false;
        Cancel();
        _camera = camera;
        Save();
        return true;
    }

    internal void Save()
    {
        _start = _camera.Position;
        _startUp = _camera.Up;
        _startTarget = Target;
        _startZoom = (_camera as OrthographicCamera)?.Zoom ?? 1;
    }

    internal bool Drag(float dx, float dy, float width, float height, bool secondary)
    {
        if (!Enabled || _disposed || !(width > 0) || !(height > 0) || !float.IsFinite(dx + dy + width + height)) return false;
        if (secondary) return EnablePan && ControlMath.Pan(_camera, Target, dx, dy, width, height, ground: false, ref _pan);
        if (!EnableRotate) return false;
        _spin.X += 2 * dx / width;
        _spin.Y -= 2 * dy / width;
        return true;
    }

    internal float Zoom(float delta) => !Enabled || !EnableZoom || _disposed
        ? 0 : ControlMath.Zoom(_camera, Target, MinDistance, MaxDistance, delta, ref _logZoom);

    /// <summary>
    /// Advances the pending motion, faces <see cref="Target"/> within the distance limits, and reports whether the camera
    /// changed. Facing the target is never damped. A disabled control does nothing.
    /// </summary>
    public bool Update(double deltaSeconds)
    {
        if (!Enabled || _disposed || !double.IsFinite(deltaSeconds)) return false;
        Vector3 before = _camera.Position;
        Quaternion orientation = _camera.Quaternion;
        bool zoomed = Pending && Advance(deltaSeconds);
        Aim();
        return zoomed || ControlMath.Moved(_camera, before, orientation);
    }

    /// <summary>Faces the target. Only a perspective camera has distance limits (r186 <c>_checkDistances</c>).</summary>
    private void Aim()
    {
        bool limited = _camera is not OrthographicCamera;
        ControlMath.Aim(_camera, Target, limited ? MinDistance : 0, limited ? MaxDistance : float.PositiveInfinity);
    }

    /// <summary>Moves the camera by the share of the pending motion that is due. True if the lens zoomed.</summary>
    private bool Advance(double deltaSeconds)
    {
        if (EnableDamping && deltaSeconds <= 0) return false;
        float share = EnableDamping ? ControlMath.Share(_factor, deltaSeconds) : 1;

        // A positive tick below float resolution cannot reduce the rest.
        if (1 - share == 1) { Cancel(); return false; }
        Vector3 eye = _camera.Position, target = Target;
        eye.Sub(target);
        bool zoomed = ControlMath.ZoomLens(_camera, share * _logZoom);
        if (_camera is not OrthographicCamera) eye.MultiplyScalar(MathF.Exp(share * _logZoom));
        if (_spin.X != 0 || _spin.Y != 0) Turn(ref eye, share);
        Target = target.AddScaledVector(_pan, share);
        _camera.Position.AddVectors(target, eye);
        _spin.X = ControlMath.Decay(_spin.X, share);
        _spin.Y = ControlMath.Decay(_spin.Y, share);
        _logZoom = ControlMath.Decay(_logZoom, share);
        if (_pan.MultiplyScalar(1 - share).LengthSq() < 1e-10f) _pan = default;
        return zoomed;
    }

    /// <summary>Restores the bound position, up direction, target and zoom, and faces that target.</summary>
    public void Reset()
    {
        Cancel();
        Target = _startTarget;
        _camera.Position = _start;
        _camera.Up = _startUp;
        _camera.LookAt(Target);
        if (_camera is not OrthographicCamera o) return;
        o.Zoom = _startZoom;
        o.UpdateProjectionMatrix();
    }

    /// <summary>Discards pending input.</summary>
    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }

    internal void Cancel()
    {
        _spin = default;
        _pan = default;
        _logZoom = 0;
    }

    /// <summary>Turns by the length of the drag, around the axis across the drag and the line of sight.</summary>
    private void Turn(ref Vector3 eye, float share)
    {
        Vector3 up = _camera.Up, side = default, axis = default;
        side.CrossVectors(up.Normalize(), eye);
        if (side.LengthSq() <= 1e-10f * eye.LengthSq())
        {
            // Looking along "up": what is up on the screen takes its place.
            up.Set(0, 1, 0).ApplyQuaternion(_camera.Quaternion);
            side.CrossVectors(up, eye);
        }

        Vector3 along = side.Normalize();
        along.MultiplyScalar(_spin.X).AddScaledVector(up, _spin.Y);
        axis.CrossVectors(along, eye).Normalize();
        Quaternion turn = default;
        turn.SetFromAxisAngle(axis, share * _spin.Length() * RotateSpeed);
        eye.ApplyQuaternion(turn);
        _camera.Up = up.ApplyQuaternion(turn).Normalize();
    }
}
