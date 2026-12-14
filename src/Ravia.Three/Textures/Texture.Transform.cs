// Ported from three.js r186 (src/textures/Texture.js: updateMatrix, transformUv), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

public partial class Texture
{
    /// <summary>
    /// Recomputes <see cref="Matrix"/> from <see cref="Offset"/>, <see cref="Repeat"/>, <see cref="Rotation"/> and
    /// <see cref="Center"/> (three.js <c>updateMatrix</c>). Renderers call it before drawing while
    /// <see cref="MatrixAutoUpdate"/> is set. Allocation-free.
    /// </summary>
    public void UpdateMatrix() =>
        _matrix.SetUvTransform(_offset.X, _offset.Y, _repeat.X, _repeat.Y, Rotation, _center.X, _center.Y);

    /// <summary>
    /// Transforms <paramref name="uv"/> the way the texture samples it (three.js <c>transformUv</c>): applies
    /// <see cref="Matrix"/>, wraps coordinates outside [0, 1] by <see cref="WrapS"/>/<see cref="WrapT"/> and flips V
    /// when <see cref="FlipY"/> is set. Non-UV mappings return <paramref name="uv"/> unchanged. Used by raycasting.
    /// </summary>
    /// <returns>A reference to <paramref name="uv"/>.</returns>
    public ref Vector2 TransformUv(ref Vector2 uv)
    {
        if (Mapping != ThreeConstants.UVMapping)
        {
            return ref uv;
        }

        uv.ApplyMatrix3(_matrix);
        if (uv.X < 0 || uv.X > 1)
        {
            uv.X = Wrap(uv.X, WrapS);
        }

        if (uv.Y < 0 || uv.Y > 1)
        {
            uv.Y = Wrap(uv.Y, WrapT);
        }

        if (FlipY)
        {
            uv.Y = 1 - uv.Y;
        }

        return ref uv;
    }

    private static float Wrap(float x, int mode) => mode switch
    {
        ThreeConstants.RepeatWrapping => x - MathF.Floor(x),
        ThreeConstants.ClampToEdgeWrapping => x < 0 ? 0 : 1,
        ThreeConstants.MirroredRepeatWrapping => MathF.Abs(MathF.Floor(x) % 2) == 1 ? MathF.Ceiling(x) - x : x - MathF.Floor(x),
        _ => x,
    };
}
