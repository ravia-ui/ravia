// Ported from three.js r186 (src/cameras/PerspectiveCamera.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A10. Not ported: isPerspectiveCamera (use `is PerspectiveCamera`), toJSON. Like three.js, changing a property
// requires UpdateProjectionMatrix().

namespace Ravia.Three;

/// <summary>A camera with perspective projection, mimicking the human eye (three.js <c>PerspectiveCamera</c>).</summary>
public class PerspectiveCamera : Camera
{
    /// <summary>Constructs a perspective camera and computes its projection matrix.</summary>
    /// <param name="fov">The vertical field of view in degrees.</param>
    /// <param name="aspect">The aspect ratio (width / height).</param>
    /// <param name="near">The near clipping plane distance.</param>
    /// <param name="far">The far clipping plane distance.</param>
    public PerspectiveCamera(float fov = 50, float aspect = 1, float near = 0.1f, float far = 2000)
    {
        Fov = fov;
        Aspect = aspect;
        Near = near;
        Far = far;
        UpdateProjectionMatrix();
    }

    /// <inheritdoc />
    public override string Type => "PerspectiveCamera";

    /// <summary>The vertical field of view, bottom to top, in degrees (default 50).</summary>
    public float Fov { get; set; }

    /// <summary>The zoom factor (default 1).</summary>
    public float Zoom { get; set; } = 1;

    /// <summary>The near clipping plane distance (default 0.1).</summary>
    public float Near { get; set; }

    /// <summary>The far clipping plane distance (default 2000).</summary>
    public float Far { get; set; }

    /// <summary>The object distance used for stereoscopy and depth-of-field effects (default 10).</summary>
    public float Focus { get; set; } = 10;

    /// <summary>The aspect ratio, usually canvas width / height (default 1).</summary>
    public float Aspect { get; set; }

    /// <summary>The view-offset window, or <see langword="null"/> (default) when <see cref="SetViewOffset"/> was never called.</summary>
    public CameraView? View { get; set; }

    /// <summary>The film size used for the larger axis, in millimetres (default 35).</summary>
    public float FilmGauge { get; set; } = 35;

    /// <summary>The horizontal off-center offset in the same unit as <see cref="FilmGauge"/> (default 0).</summary>
    public float FilmOffset { get; set; }

    /// <summary>Sets the FOV from the focal length in millimetres for the current <see cref="FilmGauge"/> (35 mm by default).</summary>
    public void SetFocalLength(float focalLength)
    {
        float vExtentSlope = 0.5f * GetFilmHeight() / focalLength;
        Fov = MathUtils.RAD2DEG * 2 * MathF.Atan(vExtentSlope);
        UpdateProjectionMatrix();
    }

    /// <summary>Returns the focal length in millimetres for the current FOV and <see cref="FilmGauge"/>.</summary>
    public float GetFocalLength()
    {
        float vExtentSlope = MathF.Tan(MathUtils.DEG2RAD * 0.5f * Fov);
        return 0.5f * GetFilmHeight() / vExtentSlope;
    }

    /// <summary>Returns the vertical FOV in degrees with <see cref="Zoom"/> applied.</summary>
    public float GetEffectiveFOV() => MathUtils.RAD2DEG * 2 * MathF.Atan(MathF.Tan(MathUtils.DEG2RAD * 0.5f * Fov) / Zoom);

    /// <summary>Returns the width of the image on the film (the film gauge for aspect ≥ 1).</summary>
    public float GetFilmWidth() => FilmGauge * MathF.Min(Aspect, 1);

    /// <summary>Returns the height of the image on the film (the film gauge for aspect ≤ 1).</summary>
    public float GetFilmHeight() => FilmGauge / MathF.Max(Aspect, 1);

    /// <summary>Computes the 2D bounds of the camera's viewable rectangle at the given distance along the viewing direction.</summary>
    public void GetViewBounds(float distance, ref Vector2 minTarget, ref Vector2 maxTarget)
    {
        Vector3 v3 = new(-1, -1, 0.5f);
        v3.ApplyMatrix4(ProjectionMatrixInverse);
        minTarget.Set(v3.X, v3.Y).MultiplyScalar(-distance / v3.Z);
        v3.Set(1, 1, 0.5f).ApplyMatrix4(ProjectionMatrixInverse);
        maxTarget.Set(v3.X, v3.Y).MultiplyScalar(-distance / v3.Z);
    }

    /// <summary>Writes the width and height of the camera's viewable rectangle at the given distance into <paramref name="target"/>.</summary>
    public ref Vector2 GetViewSize(float distance, ref Vector2 target)
    {
        Vector2 min = default;
        Vector2 max = default;
        GetViewBounds(distance, ref min, ref max);
        return ref target.SubVectors(max, min);
    }

    /// <summary>
    /// Sets an offset in a larger frustum (multi-window or multi-monitor setups): the sub-camera covers the
    /// <paramref name="width"/> × <paramref name="height"/> window at (<paramref name="x"/>, <paramref name="y"/>) of a
    /// <paramref name="fullWidth"/> × <paramref name="fullHeight"/> view.
    /// </summary>
    public void SetViewOffset(float fullWidth, float fullHeight, float x, float y, float width, float height)
    {
        Aspect = fullWidth / fullHeight;
        View = new CameraView(true, fullWidth, fullHeight, x, y, width, height);
        UpdateProjectionMatrix();
    }

    /// <summary>Removes the view offset set by <see cref="SetViewOffset"/>.</summary>
    public void ClearViewOffset()
    {
        if (View is { } view)
        {
            View = view with { Enabled = false };
        }

        UpdateProjectionMatrix();
    }

    /// <summary>Recomputes the projection matrix (and its inverse); call after changing any camera parameter.</summary>
    public void UpdateProjectionMatrix()
    {
        float near = Near;
        float top = near * MathF.Tan(MathUtils.DEG2RAD * 0.5f * Fov) / Zoom;
        float height = 2 * top;
        float width = Aspect * height;
        float left = -0.5f * width;
        if (View is { Enabled: true } view)
        {
            float fullWidth = view.FullWidth, fullHeight = view.FullHeight;
            left += view.OffsetX * width / fullWidth;
            top -= view.OffsetY * height / fullHeight;
            width *= view.Width / fullWidth;
            height *= view.Height / fullHeight;
        }

        float skew = FilmOffset;
        if (skew != 0)
        {
            left += near * skew / GetFilmWidth();
        }

        ProjectionMatrix.MakePerspective(left, left + width, top, top - height, near, Far, CoordinateSystem, ReversedDepth);
        ProjectionMatrixInverse = ProjectionMatrix;
        ProjectionMatrixInverse.Invert();
    }

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is PerspectiveCamera camera)
        {
            Fov = camera.Fov;
            Zoom = camera.Zoom;
            Near = camera.Near;
            Far = camera.Far;
            Focus = camera.Focus;
            Aspect = camera.Aspect;
            View = camera.View;
            FilmGauge = camera.FilmGauge;
            FilmOffset = camera.FilmOffset;
        }

        return this;
    }

    /// <inheritdoc />
    public override PerspectiveCamera Clone(bool recursive = true) => (PerspectiveCamera)new PerspectiveCamera().Copy(this, recursive);
}
