// Ported from three.js r186 (src/materials/MeshNormalMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps arrive in M10b and are omitted: bumpMap/bumpScale, normalMap/normalMapType/normalScale,
// displacementMap/displacementScale/displacementBias. Not ported: isMeshNormalMaterial, setValues.
// The classic three.js class has no fog property, but r186 WebGPURenderer node materials default fog to true, so
// normal materials are fogged there (plan m10b A9); Ravia follows WebGPURenderer.

namespace Ravia.Three;

/// <summary>A material that maps normal vectors to RGB colors (three.js <c>MeshNormalMaterial</c>).</summary>
public class MeshNormalMaterial : Material
{
    private bool _wireframe;
    private bool _flatShading;

    /// <inheritdoc />
    public override string Type => "MeshNormalMaterial";

    /// <summary>Whether the geometry is rendered as wireframe (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool Wireframe
    {
        get => _wireframe;
        set => SetPipelineKey(ref _wireframe, value);
    }

    /// <summary>The wireframe line thickness (default 1).</summary>
    public float WireframeLinewidth { get; set; } = 1;

    /// <summary>Whether the material is rendered with flat shading (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool FlatShading
    {
        get => _flatShading;
        set => SetPipelineKey(ref _flatShading, value);
    }

    /// <summary>Whether the material is affected by fog (default <see langword="true"/>, as r186 <c>WebGPURenderer</c> node materials).</summary>
    public bool Fog { get; set; } = true;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshNormalMaterial m)
        {
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            FlatShading = m.FlatShading;
            Fog = m.Fog;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshNormalMaterial Clone() => (MeshNormalMaterial)new MeshNormalMaterial().Copy(this);
}
