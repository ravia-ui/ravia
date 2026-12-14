// Ported from three.js r186 (src/scenes/Fog.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isFog (use `is Fog`), toJSON.

namespace Ravia.Three;

/// <summary>Linear fog: density grows linearly between <see cref="Near"/> and <see cref="Far"/> (three.js <c>Fog</c>).</summary>
public class Fog : FogBase
{
    /// <summary>Creates a linear fog (near 1, far 1000 by default).</summary>
    public Fog(Color color, float near = 1, float far = 1000)
        : base(color)
    {
        Near = near;
        Far = far;
    }

    /// <summary>Distance (view-space depth) where fog starts (default 1).</summary>
    public float Near { get; set; }

    /// <summary>Distance where fog is fully opaque (default 1000).</summary>
    public float Far { get; set; }

    /// <inheritdoc />
    public override Fog Clone() => new(Color, Near, Far) { Name = Name };
}
