// Ported from three.js r186 (src/constants.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>Blending modes of a material (three.js <c>*Blending</c> constants). Rendering arrives in F1b.</summary>
public enum Blending
{
    /// <summary>No blending (three.js <c>NoBlending = 0</c>).</summary>
    NoBlending = 0,

    /// <summary>Standard alpha blending, the default (three.js <c>NormalBlending = 1</c>).</summary>
    NormalBlending = 1,

    /// <summary>Additive blending (three.js <c>AdditiveBlending = 2</c>).</summary>
    AdditiveBlending = 2,

    /// <summary>Subtractive blending (three.js <c>SubtractiveBlending = 3</c>).</summary>
    SubtractiveBlending = 3,

    /// <summary>Multiply blending (three.js <c>MultiplyBlending = 4</c>).</summary>
    MultiplyBlending = 4,

    /// <summary>Custom blending through the blend factors and equations (three.js <c>CustomBlending = 5</c>).</summary>
    CustomBlending = 5,
}

/// <summary>Depth comparison functions of a material (three.js <c>*Depth</c> constants).</summary>
public enum DepthFunc
{
    /// <summary>Never passes (three.js <c>NeverDepth = 0</c>).</summary>
    Never = 0,

    /// <summary>Always passes (three.js <c>AlwaysDepth = 1</c>).</summary>
    Always = 1,

    /// <summary>Passes if the incoming depth is less than the stored one (three.js <c>LessDepth = 2</c>).</summary>
    Less = 2,

    /// <summary>Passes if less than or equal, the default (three.js <c>LessEqualDepth = 3</c>).</summary>
    LessEqual = 3,

    /// <summary>Passes if equal (three.js <c>EqualDepth = 4</c>).</summary>
    Equal = 4,

    /// <summary>Passes if greater than or equal (three.js <c>GreaterEqualDepth = 5</c>).</summary>
    GreaterEqual = 5,

    /// <summary>Passes if greater (three.js <c>GreaterDepth = 6</c>).</summary>
    Greater = 6,

    /// <summary>Passes if not equal (three.js <c>NotEqualDepth = 7</c>).</summary>
    NotEqual = 7,
}
