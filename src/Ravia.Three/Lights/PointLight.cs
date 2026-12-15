// Ported from three.js r186 (src/lights/PointLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>A light emitted from a single point in all directions (three.js <c>PointLight</c>). Intensity is in candela.</summary>
public class PointLight : Light
{
    /// <summary>Creates a point light (default white, intensity 1, infinite range, physically correct decay 2).</summary>
    public PointLight(Color? color = null, float intensity = 1, float distance = 0, float decay = 2)
        : base(color, intensity)
    {
        Distance = distance;
        Decay = decay;
    }

    /// <summary>Projection and filter settings owned by this light.</summary>
    public PointLightShadow Shadow { get; } = new();

    /// <inheritdoc />
    public override string Type => "PointLight";

    /// <summary>Maximum range of the light; 0 means no limit (default 0).</summary>
    public float Distance { get; set; }

    /// <summary>How the light dims along the distance (default 2, physically correct).</summary>
    public float Decay { get; set; }

    /// <summary>The luminous power in lumens: <c>Intensity × 4π</c>.</summary>
    public float Power
    {
        get => Intensity * 4 * MathF.PI;
        set => Intensity = value / (4 * MathF.PI);
    }

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is PointLight light)
        {
            Shadow.Copy(light.Shadow);
            Distance = light.Distance;
            Decay = light.Decay;
        }

        return this;
    }

    /// <inheritdoc />
    public override PointLight Clone(bool recursive = true) => (PointLight)new PointLight().Copy(this, recursive);
}
