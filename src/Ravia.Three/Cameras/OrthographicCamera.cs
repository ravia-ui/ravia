// Ported from three.js r186 (src/cameras/OrthographicCamera.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A10. Not ported: isOrthographicCamera (use `is OrthographicCamera`), toJSON. Like three.js, changing a property
// requires UpdateProjectionMatrix().

namespace Ravia.Three;

/// <summary>A camera with orthographic projection: object size is independent of distance (three.js <c>OrthographicCamera</c>).</summary>
public class OrthographicCamera : Camera
{
    /// <summary>Constructs an orthographic camera and computes its projection matrix.</summary>
    /// <param name="left">The left plane of the frustum.</param>
    /// <param name="right">The right plane of the frustum.</param>
    /// <param name="top">The top plane of the frustum.</param>
    /// <param name="bottom">The bottom plane of the frustum.</param>
    /// <param name="near">The near clipping plane distance.</param>
    /// <param name="far">The far clipping plane distance.</param>
    public OrthographicCamera(float left = -1, float right = 1, float top = 1, float bottom = -1, float near = 0.1f, float far = 2000)
    {
        Left = left;
        Right = right;
        Top = top;
        Bottom = bottom;
        Near = near;
        Far = far;
        UpdateProjectionMatrix();
    }

    /// <inheritdoc />
    public override string Type => "OrthographicCamera";

    /// <summary>The zoom factor (default 1).</summary>
    public float Zoom { get; set; } = 1;

    /// <summary>The view-offset window, or <see langword="null"/> (default) when <see cref="SetViewOffset"/> was never called.</summary>
    public CameraView? View { get; set; }

    /// <summary>The left plane of the frustum (default -1).</summary>
    public float Left { get; set; }

    /// <summary>The right plane of the frustum (default 1).</summary>
    public float Right { get; set; }

    /// <summary>The top plane of the frustum (default 1).</summary>
    public float Top { get; set; }

    /// <summary>The bottom plane of the frustum (default -1).</summary>
    public float Bottom { get; set; }

    /// <summary>The near clipping plane distance (default 0.1).</summary>
    public float Near { get; set; }

    /// <summary>The far clipping plane distance (default 2000).</summary>
    public float Far { get; set; }

    /// <summary>
    /// Sets an offset in a larger frustum (multi-window or multi-monitor setups): the sub-camera covers the
    /// <paramref name="width"/> × <paramref name="height"/> window at (<paramref name="x"/>, <paramref name="y"/>) of a
    /// <paramref name="fullWidth"/> × <paramref name="fullHeight"/> view.
    /// </summary>
    public void SetViewOffset(float fullWidth, float fullHeight, float x, float y, float width, float height)
    {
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
        float dx = (Right - Left) / (2 * Zoom);
        float dy = (Top - Bottom) / (2 * Zoom);
        float cx = (Right + Left) / 2;
        float cy = (Top + Bottom) / 2;
        float left = cx - dx;
        float right = cx + dx;
        float top = cy + dy;
        float bottom = cy - dy;
        if (View is { Enabled: true } view)
        {
            float scaleW = (Right - Left) / view.FullWidth / Zoom;
            float scaleH = (Top - Bottom) / view.FullHeight / Zoom;
            left += scaleW * view.OffsetX;
            right = left + (scaleW * view.Width);
            top -= scaleH * view.OffsetY;
            bottom = top - (scaleH * view.Height);
        }

        ProjectionMatrix.MakeOrthographic(left, right, top, bottom, Near, Far, CoordinateSystem, ReversedDepth);
        ProjectionMatrixInverse = ProjectionMatrix;
        ProjectionMatrixInverse.Invert();
    }

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is OrthographicCamera camera)
        {
            Left = camera.Left;
            Right = camera.Right;
            Top = camera.Top;
            Bottom = camera.Bottom;
            Near = camera.Near;
            Far = camera.Far;
            Zoom = camera.Zoom;
            View = camera.View;
        }

        return this;
    }

    /// <inheritdoc />
    public override OrthographicCamera Clone(bool recursive = true) => (OrthographicCamera)new OrthographicCamera().Copy(this, recursive);
}
