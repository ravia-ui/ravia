// Ported from three.js r186 (src/lights/HemisphereLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>
/// A light above the scene fading from the sky colour to the ground colour (three.js <c>HemisphereLight</c>). The sky
/// direction is the light's normalised world position (default <see cref="Object3D.DefaultUp"/>).
/// </summary>
public class HemisphereLight : Light
{
    private Color _groundColor;

    /// <summary>Creates a hemisphere light (sky and ground default white, intensity 1) positioned at <see cref="Object3D.DefaultUp"/>.</summary>
    public HemisphereLight(Color? skyColor = null, Color? groundColor = null, float intensity = 1)
        : base(skyColor, intensity)
    {
        _groundColor = groundColor ?? new Color();
        Position.Copy(DefaultUp);
        UpdateMatrix();
    }

    /// <inheritdoc />
    public override string Type => "HemisphereLight";

    /// <summary>The ground colour. Returned by reference.</summary>
    public ref Color GroundColor => ref _groundColor;

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is HemisphereLight light)
        {
            _groundColor = light._groundColor;
        }

        return this;
    }

    /// <inheritdoc />
    public override HemisphereLight Clone(bool recursive = true) => (HemisphereLight)new HemisphereLight().Copy(this, recursive);
}
