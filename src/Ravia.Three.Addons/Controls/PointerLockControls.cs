// Look formula from three.js r186 (examples/jsm/controls/PointerLockControls.js, onMouseMove), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three.Addons.Controls;

/// <summary>Turns a camera by mouse distances: left and right without end, up and down as far as straight up and down.</summary>
internal sealed class PointerLockControls
{
    private const float RadiansPerPoint = .002f;

    private Vector2 _pending;
    private Euler _angles = new(0, 0, 0, EulerOrder.YXZ);
    private Quaternion _written = new();

    internal float PointerSpeed { get; set; } = 1;

    internal bool Pending => _pending.X != 0 || _pending.Y != 0;

    internal void Look(float dx, float dy)
    {
        if (!float.IsFinite(dx + dy)) return;
        _pending.X += dx;
        _pending.Y += dy;
    }

    internal void Cancel() => _pending = default;

    /// <summary>Applies everything since the last frame at once. Keeps the camera's roll.</summary>
    internal bool Update(Camera camera)
    {
        if (!Pending) return false;
        float unit = RadiansPerPoint * PointerSpeed;

        // Straight up or down, single precision cannot read the yaw back from the rotation. So it is read only when someone
        // else turned the camera.
        Euler angles = _angles;
        if (!_written.Equals(camera.Quaternion)) angles.SetFromQuaternion(camera.Quaternion, EulerOrder.YXZ);
        float yaw = angles.Y - (_pending.X * unit), pitch = angles.X - (_pending.Y * unit);
        _pending = default;
        if (!float.IsFinite(yaw + pitch)) return false;
        angles.Y = yaw;
        angles.X = Math.Clamp(pitch, -MathF.PI / 2, MathF.PI / 2);
        _angles = angles;
        camera.Quaternion = _written.SetFromEuler(angles);
        return true;
    }
}
