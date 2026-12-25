namespace Ravia.Three.Addons.Controls;

/// <summary>Owner-thread spherical navigation. Input is accumulated until Update.</summary>
public class OrbitControls : IDisposable
{
    private Camera _camera;
    private Vector3 _start, _initialTarget, _pan;
    private Quaternion _orientation;
    private float _initialZoom, _azimuth, _polar, _logZoom, _factor = .05f;
    private bool _disposed;
    internal bool Pending => _azimuth != 0 || _polar != 0 || _logZoom != 0 || _pan.LengthSq() > 0;
    internal virtual bool Ground => false;

    /// <summary>Captures the initial camera pose for Reset.</summary>
    public OrbitControls(Camera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        _camera = camera;
        Save();
    }

    internal void Bind(Camera camera)
    {
        if (ReferenceEquals(camera, _camera)) return;
        Cancel();
        _camera = camera;
        Save();
    }

    internal void Save()
    {
        _start = _camera.Position;
        _orientation = _camera.Quaternion;
        _initialTarget = Target;
        _initialZoom = (_camera as OrthographicCamera)?.Zoom ?? 1;
    }

    /// <summary>Navigation setting for Enabled.</summary>
    public bool Enabled
    {
        get;
        set
        {
            field = value;
            if (!value) Cancel();
        }
    } = true;
    /// <summary>Navigation setting for Target.</summary>
    public Vector3 Target { get; set; } = default;
    /// <summary>Navigation setting for EnableDamping.</summary>
    public bool EnableDamping { get; set; } = false;
    /// <summary>Navigation setting for EnableRotate.</summary>
    public bool EnableRotate { get; set; } = true;
    /// <summary>Navigation setting for EnablePan.</summary>
    public bool EnablePan { get; set; } = true;
    /// <summary>Navigation setting for EnableZoom.</summary>
    public bool EnableZoom { get; set; } = true;
    /// <summary>Navigation setting for MinDistance.</summary>
    public float MinDistance { get; set; } = 0;
    /// <summary>Navigation setting for MaxDistance.</summary>
    public float MaxDistance { get; set; } = float.PositiveInfinity;
    /// <summary>Fraction of residual motion applied in one 60 Hz tick.</summary>
    public float DampingFactor
    {
        get => _factor;
        set => _factor = value > 0 && value <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    internal bool Drag(float dx, float dy, float height, bool secondary, float width = 0)
    {
        if (!Enabled || _disposed || !(height > 0) || !float.IsFinite(dx + dy + height)) return false;
        if (secondary == Ground)
        {
            if (!EnableRotate) return false;
            _azimuth -= MathF.Tau * dx / height;
            _polar -= MathF.Tau * dy / height;
        }
        else
        {
            if (!EnablePan) return false;
            return ControlMath.Pan(_camera, Target, dx, dy, width, height, Ground, ref _pan);
        }
        return true;
    }

    internal float Zoom(float delta)
    {
        if (!Enabled || !EnableZoom || _disposed) return 0;
        return ControlMath.Zoom(_camera, Target, MinDistance, MaxDistance, delta, ref _logZoom);
    }

    /// <summary>Advances the pending motion and reports whether the camera changed.</summary>
    public bool Update(double deltaSeconds)
    {
        if (!Enabled || _disposed || !Pending || !double.IsFinite(deltaSeconds)) return false;
        if (EnableDamping && deltaSeconds <= 0) return false;
        float a = EnableDamping ? ControlMath.Share(_factor, deltaSeconds) : 1;
        // A positive tick below float resolution cannot reduce the residual.
        if (1 - a == 1) { Cancel(); return false; }
        Vector3 before = _camera.Position, offset = before, up = _camera.Up;
        offset.Sub(Target);
        Quaternion basis = default;
        basis.SetFromUnitVectors(up.Normalize(), new Vector3(0, 1, 0));
        offset.ApplyQuaternion(basis);
        float radius = offset.Length();
        float theta = MathF.Atan2(offset.X, offset.Z) + a * _azimuth;
        float requestedPhi = MathF.Atan2(MathF.Sqrt(offset.X * offset.X + offset.Z * offset.Z), offset.Y) + a * _polar;
        float phi = Math.Clamp(requestedPhi, 1e-6f, MathF.PI - 1e-6f);
        bool zoomed = ControlMath.ZoomLens(_camera, a * _logZoom);
        if (_camera is not OrthographicCamera) radius *= MathF.Exp(a * _logZoom);
        Vector3 target = Target;
        target.AddScaledVector(_pan, a);
        Target = target;
        if (_azimuth != 0 || _polar != 0 || (!zoomed && _logZoom != 0))
            offset.SetFromSphericalCoords(radius, phi, theta);
        offset.ApplyQuaternion(basis.Invert());
        _camera.Position.AddVectors(Target, offset);
        _camera.LookAt(Target);
        _azimuth = ControlMath.Decay(_azimuth, a);
        _polar = requestedPhi == phi ? ControlMath.Decay(_polar, a) : 0;
        _logZoom = ControlMath.Decay(_logZoom, a);
        if (_pan.MultiplyScalar(1 - a).LengthSq() < 1e-10f) _pan = default;
        return zoomed || !before.Equals(_camera.Position);
    }

    internal void Cancel()
    {
        _pan = default;
        _azimuth = _polar = _logZoom = 0;
    }

    /// <summary>Restores the bound pose, target and zoom.</summary>
    public void Reset()
    {
        Cancel();
        Target = _initialTarget;
        _camera.Position = _start;
        _camera.Quaternion = _orientation;
        if (_camera is OrthographicCamera o)
        {
            o.Zoom = _initialZoom;
            o.UpdateProjectionMatrix();
        }
    }

    /// <summary>Discards pending input.</summary>
    public void Dispose()
    {
        _disposed = true;
        Cancel();
        GC.SuppressFinalize(this);
    }
}
