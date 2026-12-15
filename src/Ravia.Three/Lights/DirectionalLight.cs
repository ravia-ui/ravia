// Ported from three.js r186 (src/lights/DirectionalLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>
/// A light infinitely far away whose rays are parallel, shining from its position towards <see cref="Target"/>
/// (three.js <c>DirectionalLight</c>). Intensity is in lux.
/// </summary>
public class DirectionalLight : Light
{
    /// <summary>Creates a directional light (default white, intensity 1) positioned at <see cref="Object3D.DefaultUp"/>.</summary>
    public DirectionalLight(Color? color = null, float intensity = 1)
        : base(color, intensity)
    {
        Position.Copy(DefaultUp);
        UpdateMatrix();
    }

    /// <summary>Projection and filter settings owned by this light.</summary>
    public DirectionalLightShadow Shadow { get; } = new();

    /// <inheritdoc />
    public override string Type => "DirectionalLight";

    /// <summary>
    /// The object the light points at (default at the origin). As in three.js, the renderer reads its
    /// <see cref="Object3D.MatrixWorld"/>: add it to the scene (or call <c>Target.UpdateMatrixWorld()</c>) after moving it.
    /// </summary>
    public Object3D Target { get; set; } = new();

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is DirectionalLight light)
        {
            Shadow.Copy(light.Shadow);
            Target = light.Target.Clone();
        }

        return this;
    }

    /// <inheritdoc />
    public override DirectionalLight Clone(bool recursive = true) => (DirectionalLight)new DirectionalLight().Copy(this, recursive);
}
