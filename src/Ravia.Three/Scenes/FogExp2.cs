// Ported from three.js r186 (src/scenes/FogExp2.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isFogExp2 (use `is FogExp2`), toJSON.

namespace Ravia.Three;

/// <summary>Exponential squared fog: <c>1 − exp(−(density·depth)²)</c> (three.js <c>FogExp2</c>).</summary>
public class FogExp2 : FogBase
{
    /// <summary>Creates an exponential fog (density 0.00025 by default).</summary>
    public FogExp2(Color color, float density = 0.00025f)
        : base(color) => Density = density;

    /// <summary>How fast the fog grows dense (default 0.00025).</summary>
    public float Density { get; set; }

    /// <inheritdoc />
    public override FogExp2 Clone() => new(Color, Density) { Name = Name };
}
