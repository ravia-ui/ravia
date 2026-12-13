// Ported from three.js r186 (src/cameras/Camera.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A10. Not ported: isCamera (use `is Camera`), toJSON. ReversedDepth is read-only publicly (set by the renderer,
// as r186's _reversedDepth). Clone(recursive) honours its argument (three.js Camera.clone ignores it and always
// copies recursively). CameraView is three.js's untyped `view` object.

namespace Ravia.Three;

/// <summary>
/// The view-offset window of a camera (three.js <c>camera.view</c>), set by
/// <see cref="PerspectiveCamera.SetViewOffset"/> / <see cref="OrthographicCamera.SetViewOffset"/>.
/// </summary>
/// <param name="Enabled">Whether the view offset is applied.</param>
/// <param name="FullWidth">The full width of the multi-view setup.</param>
/// <param name="FullHeight">The full height of the multi-view setup.</param>
/// <param name="OffsetX">The horizontal offset of the sub-camera.</param>
/// <param name="OffsetY">The vertical offset of the sub-camera.</param>
/// <param name="Width">The width of the sub-camera.</param>
/// <param name="Height">The height of the sub-camera.</param>
public record struct CameraView(bool Enabled, float FullWidth, float FullHeight, float OffsetX, float OffsetY, float Width, float Height);

/// <summary>Abstract-in-spirit base class for cameras (three.js <c>Camera</c>).</summary>
public class Camera : Object3D
{
    private Matrix4 _matrixWorldInverse = new();
    private Matrix4 _projectionMatrix = new();
    private Matrix4 _projectionMatrixInverse = new();

    /// <inheritdoc />
    public override string Type => "Camera";

    /// <summary>The inverse of <see cref="Object3D.MatrixWorld"/> without scale (the view matrix). Returned by reference.</summary>
    public ref Matrix4 MatrixWorldInverse => ref _matrixWorldInverse;

    /// <summary>The projection matrix. Returned by reference.</summary>
    public ref Matrix4 ProjectionMatrix => ref _projectionMatrix;

    /// <summary>The inverse of <see cref="ProjectionMatrix"/>. Returned by reference.</summary>
    public ref Matrix4 ProjectionMatrixInverse => ref _projectionMatrixInverse;

    /// <summary>The coordinate system the projection targets (default <see cref="CoordinateSystem.WebGL"/>, like three.js).</summary>
    public CoordinateSystem CoordinateSystem { get; set; } = CoordinateSystem.WebGL;

    /// <summary>Whether the projection uses reversed depth (three.js r186 <c>reversedDepth</c>; set by the renderer).</summary>
    public bool ReversedDepth { get; internal set; }

    /// <inheritdoc />
    protected override bool IsLookAtInverted => true;

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is Camera camera)
        {
            _matrixWorldInverse = camera._matrixWorldInverse;
            _projectionMatrix = camera._projectionMatrix;
            _projectionMatrixInverse = camera._projectionMatrixInverse;
            CoordinateSystem = camera.CoordinateSystem;
        }

        return this;
    }

    /// <summary>Writes the world-space direction the camera looks at (its negative z axis) into <paramref name="target"/>.</summary>
    public override ref Vector3 GetWorldDirection(ref Vector3 target) => ref base.GetWorldDirection(ref target).Negate();

    /// <inheritdoc />
    public override void UpdateMatrixWorld(bool force = false)
    {
        base.UpdateMatrixWorld(force);
        UpdateMatrixWorldInverse();
    }

    /// <inheritdoc />
    public override void UpdateWorldMatrix(bool updateParents, bool updateChildren, bool force = false)
    {
        base.UpdateWorldMatrix(updateParents, updateChildren, force);
        UpdateMatrixWorldInverse();
    }

    /// <inheritdoc />
    public override Camera Clone(bool recursive = true) => (Camera)new Camera().Copy(this, recursive);

    private void UpdateMatrixWorldInverse()
    {
        Vector3 position = default;
        Quaternion quaternion = new();
        Vector3 scale = default;
        MatrixWorld.Decompose(ref position, ref quaternion, ref scale);
        if (scale.X == 1 && scale.Y == 1 && scale.Z == 1)
        {
            _matrixWorldInverse = MatrixWorld;
            _matrixWorldInverse.Invert();
        }
        else
        {
            _matrixWorldInverse.Compose(position, quaternion, scale.Set(1, 1, 1)).Invert();
        }
    }
}
