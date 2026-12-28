namespace Ravia.Three.Addons.Controls;

/// <summary>Panning, zoom limits and fading that every camera control shares.</summary>
internal static class ControlMath
{
    /// <summary>Adds a drag in pixels to a pan in world units, so that the target's plane follows the pointer.</summary>
    /// <param name="camera">The camera that moves.</param>
    /// <param name="target">What it looks at; sets the depth.</param>
    /// <param name="dx">Drag to the right.</param>
    /// <param name="dy">Drag downwards.</param>
    /// <param name="width">View width.</param>
    /// <param name="height">View height.</param>
    /// <param name="ground">Whether to move along the ground instead of the screen.</param>
    /// <param name="pan">The pending pan.</param>
    /// <returns>False when the view has no size.</returns>
    internal static bool Pan(Camera camera, in Vector3 target, float dx, float dy, float width, float height, bool ground, ref Vector3 pan)
    {
        float unit = camera switch
        {
            PerspectiveCamera p => 2 * p.Position.DistanceTo(target) * MathF.Tan(p.GetEffectiveFOV() * MathF.PI / 360) / height,
            OrthographicCamera o => (o.Top - o.Bottom) / (o.Zoom * height),
            _ => 0
        };
        if (!(unit > 0) || !float.IsFinite(unit)) return false;
        float horizontal = camera is OrthographicCamera ortho
            ? (ortho.Right - ortho.Left) / (ortho.Zoom * width) : unit;
        if (!(horizontal > 0) || !float.IsFinite(horizontal)) return false;
        Vector3 right = new(1, 0, 0), up = new(0, 1, 0);
        right.ApplyQuaternion(camera.Quaternion);
        if (ground) up.CrossVectors(camera.Up, right).Normalize();
        else up.ApplyQuaternion(camera.Quaternion);
        pan.AddScaledVector(right, -dx * horizontal).AddScaledVector(up, dy * unit);
        return true;
    }

    /// <summary>Adds a wheel step to a pending zoom (in natural logarithms) within the limits. Returns how much of it was used.</summary>
    internal static float Zoom(Camera camera, in Vector3 target, float minDistance, float maxDistance, float delta, ref float logZoom)
    {
        if (!float.IsFinite(delta) || delta == 0) return 0;
        bool ortho = camera is OrthographicCamera;
        float radius = camera is OrthographicCamera o ? 1 / o.Zoom : camera.Position.DistanceTo(target);
        if (!(radius > 0) || !float.IsFinite(radius)) return 0;
        float min = ortho ? 1e-6f : MathF.Max(1e-6f, minDistance);
        float max = ortho ? 1e6f : maxDistance;
        if (!(max >= min) || !float.IsFinite(min) || min > MathF.Exp(80)) return 0;
        float current = MathF.Log(radius) + logZoom;
        float requested = current - .001f * delta;
        float bounded = Math.Clamp(requested, MathF.Log(min), MathF.Min(80, MathF.Log(max)));
        float accepted = bounded - current;
        if (accepted * delta >= 0) return 0;
        logZoom += accepted;
        return bounded == requested ? delta : MathF.CopySign(MathF.Min(MathF.Abs(delta), MathF.Abs(accepted) * 1000), delta);
    }

    /// <summary>Turns the camera to the target, after moving it within the distance limits (r186 <c>update()</c>).</summary>
    internal static void Aim(Camera camera, in Vector3 target, float minDistance, float maxDistance)
    {
        Vector3 offset = camera.Position;
        float radius = offset.Sub(target).Length(), limited = radius;
        // The tolerance keeps a camera at a limit from creeping: positions far from the origin are coarser than the
        // distance itself. A minimum above the maximum wins, as in r186.
        float coarse = 4e-7f * (target.Length() + camera.Position.Length());
        if (limited > maxDistance + (1e-6f * maxDistance) + coarse) limited = maxDistance;
        if ((radius == 0 || limited < minDistance - (1e-6f * minDistance) - coarse) && minDistance > limited && float.IsFinite(minDistance)) limited = minDistance;
        if (limited != radius)
        {
            if (radius > 0)
            {
                offset.MultiplyScalar(limited / radius);
            }
            else
            {
                // At the target there is no direction to keep. r186's OrbitControls then looks down from above.
                Vector3 up = camera.Up;
                Quaternion tilt = default;
                tilt.SetFromUnitVectors(new Vector3(0, 1, 0), up.Normalize());
                offset.SetFromSphericalCoords(limited, 1e-6f, 0).ApplyQuaternion(tilt);
            }

            camera.Position.AddVectors(target, offset);
        }

        camera.LookAt(target);
    }

    /// <summary>Whether the camera is somewhere else, or looks elsewhere, than before.</summary>
    internal static bool Moved(Camera camera, in Vector3 position, in Quaternion orientation)
    {
        if (!position.Equals(camera.Position)) return true;

        // By component, because the dot product cannot tell small turns apart; q and -q are the same turn.
        Quaternion q = camera.Quaternion;
        float sign = orientation.Dot(q) < 0 ? -1 : 1;
        float x = orientation.X - (sign * q.X), y = orientation.Y - (sign * q.Y);
        float z = orientation.Z - (sign * q.Z), w = orientation.W - (sign * q.W);
        return (x * x) + (y * y) + (z * z) + (w * w) > 1e-12f;
    }

    /// <summary>Zooms an orthographic camera, which has no distance to change. False for every other camera.</summary>
    internal static bool ZoomLens(Camera camera, float amount)
    {
        if (camera is not OrthographicCamera o || amount == 0) return false;
        float previous = o.Zoom;
        o.Zoom *= MathF.Exp(-amount);
        o.UpdateProjectionMatrix();
        return previous != o.Zoom;
    }

    /// <summary>The part of the pending motion to apply after this much time; the factor is per 60 Hz tick.</summary>
    internal static float Share(float factor, double deltaSeconds) =>
        (float)(1 - Math.Pow(1d - factor, 60 * Math.Min(.05, deltaSeconds)));

    /// <summary>What is left after applying a share, zero once it no longer matters.</summary>
    internal static float Decay(float value, float amount)
    {
        value *= 1 - amount;
        return MathF.Abs(value) < 1e-5f ? 0 : value;
    }
}
