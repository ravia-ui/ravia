// Ported from three.js r186 (src/math/Matrix3.js, src/math/Matrix4.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Runtime.CompilerServices;

namespace Ravia.Three;

/// <summary>
/// Fixed nine-float inline buffer backing <see cref="Matrix3.Elements"/> (column-major, like three.js
/// <c>Matrix3.elements</c>). Indexable (<c>m.Elements[4]</c>) and implicitly convertible to <see cref="Span{T}"/>.
/// </summary>
[InlineArray(Length)]
public struct FloatBuffer9
{
    /// <summary>Number of elements (9).</summary>
    public const int Length = 9;

    private float _element0;
}

/// <summary>
/// Fixed sixteen-float inline buffer backing <see cref="Matrix4.Elements"/> (column-major, like three.js
/// <c>Matrix4.elements</c>). Indexable (<c>m.Elements[12]</c>) and implicitly convertible to <see cref="Span{T}"/>.
/// </summary>
[InlineArray(Length)]
public struct FloatBuffer16
{
    /// <summary>Number of elements (16).</summary>
    public const int Length = 16;

    private float _element0;
}
