// Ported from three.js r186 (src/materials/MeshDepthMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps arrive in M10b and are omitted: map, alphaMap, displacementMap/displacementScale/displacementBias.
// Not ported: isMeshDepthMaterial, setValues. Ravia also bumps Version when DepthPacking changes (shader key).

namespace Ravia.Three;

/// <summary>A material for drawing geometry by depth: near is white, far is black (three.js <c>MeshDepthMaterial</c>).</summary>
public class MeshDepthMaterial : Material
{
    private DepthPacking _depthPacking = DepthPacking.Basic;
    private bool _wireframe;

    /// <inheritdoc />
    public override string Type => "MeshDepthMaterial";

    /// <summary>The depth packing (default <see cref="DepthPacking.Basic"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public DepthPacking DepthPacking
    {
        get => _depthPacking;
        set => SetPipelineKey(ref _depthPacking, value);
    }

    /// <summary>Whether the geometry is rendered as wireframe (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool Wireframe
    {
        get => _wireframe;
        set => SetPipelineKey(ref _wireframe, value);
    }

    /// <summary>The wireframe line thickness (default 1).</summary>
    public float WireframeLinewidth { get; set; } = 1;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshDepthMaterial m)
        {
            DepthPacking = m.DepthPacking;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshDepthMaterial Clone() => (MeshDepthMaterial)new MeshDepthMaterial().Copy(this);
}
