// Ported from three.js r186 (src/lights/AmbientLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>Illuminates every object in the scene equally; it has no direction and casts no shadows (three.js <c>AmbientLight</c>).</summary>
public class AmbientLight : Light
{
    /// <summary>Creates an ambient light (default white, intensity 1).</summary>
    public AmbientLight(Color? color = null, float intensity = 1)
        : base(color, intensity)
    {
    }

    /// <inheritdoc />
    public override string Type => "AmbientLight";

    /// <inheritdoc />
    public override AmbientLight Clone(bool recursive = true) => (AmbientLight)new AmbientLight().Copy(this, recursive);
}
