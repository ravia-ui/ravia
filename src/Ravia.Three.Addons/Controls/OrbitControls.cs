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
            float unit = _camera switch
            {
                PerspectiveCamera p => 2 * p.Position.DistanceTo(Target) * MathF.Tan(p.GetEffectiveFOV() * MathF.PI / 360) / height,
                OrthographicCamera o => (o.Top - o.Bottom) / (o.Zoom * height),
                _ => 0
            };
            if (!(unit > 0) || !float.IsFinite(unit)) return false;
            float horizontal = _camera is OrthographicCamera ortho
                ? (ortho.Right - ortho.Left) / (ortho.Zoom * width) : unit;
            if (!(horizontal > 0) || !float.IsFinite(horizontal)) return false;
            Vector3 right = new(1, 0, 0), up = new(0, 1, 0);
            right.ApplyQuaternion(_camera.Quaternion);
            if (Ground) up.CrossVectors(_camera.Up, right).Normalize();
            else up.ApplyQuaternion(_camera.Quaternion);
            _pan.AddScaledVector(right, -dx * horizontal).AddScaledVector(up, dy * unit);
        }
        return true;
    }

    internal float Zoom(float delta)
    {
        if (!Enabled || !EnableZoom || _disposed || !float.IsFinite(delta) || delta == 0) return 0;
        bool ortho = _camera is OrthographicCamera;
        float radius = _camera is OrthographicCamera o ? 1 / o.Zoom : _camera.Position.DistanceTo(Target);
        if (!(radius > 0) || !float.IsFinite(radius)) return 0;
        float min = ortho ? 1e-6f : MathF.Max(1e-6f, MinDistance);
        float max = ortho ? 1e6f : MaxDistance;
        if (!(max >= min) || !float.IsFinite(min) || min > MathF.Exp(80)) return 0;
        float current = MathF.Log(radius) + _logZoom;
        float requested = current - .001f * delta;
        float bounded = Math.Clamp(requested, MathF.Log(min), MathF.Min(80, MathF.Log(max)));
        float accepted = bounded - current;
        if (accepted * delta >= 0) return 0;
        _logZoom += accepted;
        return bounded == requested ? delta : MathF.CopySign(MathF.Min(MathF.Abs(delta), MathF.Abs(accepted) * 1000), delta);
    }

    /// <summary>Advances the pending motion and reports whether the camera changed.</summary>
    public bool Update(double deltaSeconds)
    {
        if (!Enabled || _disposed || !Pending || !double.IsFinite(deltaSeconds)) return false;
        if (EnableDamping && deltaSeconds <= 0) return false;
        float a = EnableDamping ? (float)(1 - Math.Pow(1d - _factor, 60 * Math.Min(.05, deltaSeconds))) : 1;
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
        bool zoomed = false;
        if (_camera is OrthographicCamera o && _logZoom != 0)
        {
            float previousZoom = o.Zoom;
            o.Zoom *= MathF.Exp(-a * _logZoom);
            o.UpdateProjectionMatrix();
            zoomed = previousZoom != o.Zoom;
        }
        else if (_logZoom != 0) radius *= MathF.Exp(a * _logZoom);
        Vector3 target = Target;
        target.AddScaledVector(_pan, a);
        Target = target;
        if (_azimuth != 0 || _polar != 0 || (!zoomed && _logZoom != 0))
            offset.SetFromSphericalCoords(radius, phi, theta);
        offset.ApplyQuaternion(basis.Invert());
        _camera.Position.AddVectors(Target, offset);
        _camera.LookAt(Target);
        _azimuth = Decay(_azimuth, a);
        _polar = requestedPhi == phi ? Decay(_polar, a) : 0;
        _logZoom = Decay(_logZoom, a);
        if (_pan.MultiplyScalar(1 - a).LengthSq() < 1e-10f) _pan = default;
        return zoomed || !before.Equals(_camera.Position);
    }

    private static float Decay(float value, float amount)
    {
        value *= 1 - amount;
        return MathF.Abs(value) < 1e-5f ? 0 : value;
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
