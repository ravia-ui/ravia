// Ported from three.js r186 (src/materials/MeshDepthMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (map, alphaMap, displacementMap/displacementScale/displacementBias) are stored only in M10b F2b (plan D6:
// drawing them counts one error; wired in F2d). Not ported: isMeshDepthMaterial, setValues. Ravia also bumps Version when DepthPacking changes (shader key).

namespace Ravia.Three;

/// <summary>A material for drawing geometry by depth: near is white, far is black (three.js <c>MeshDepthMaterial</c>).</summary>
public class MeshDepthMaterial : Material
{
    private DepthPacking _depthPacking = DepthPacking.Basic;
    private bool _wireframe;
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _displacementMap;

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

    /// <summary>
    /// The colour map (colour data: assign <see cref="ColorSpace.SRGB"/>); multiplied by the material colour (three.js <c>map</c>; default <see langword="null"/>). Stored only in F2b (drawing it counts one error; wired in F2d). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? Map
    {
        get => _map;
        set => SetMap(ref _map, value);
    }

    /// <summary>
    /// The alpha map: its first channel scales the opacity (non-colour data) (three.js <c>alphaMap</c>; default <see langword="null"/>). Stored only in F2b (drawing it counts one error; wired in F2d). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? AlphaMap
    {
        get => _alphaMap;
        set => SetMap(ref _alphaMap, value);
    }

    /// <summary>
    /// The displacement map: moves vertices along their normals by its red channel (non-colour data) (three.js <c>displacementMap</c>; default <see langword="null"/>). Stored only in F2b (drawing it counts one error; wired in F2d). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? DisplacementMap
    {
        get => _displacementMap;
        set => SetMap(ref _displacementMap, value);
    }

    /// <summary>How much the displacement map moves vertices (default 1).</summary>
    public float DisplacementScale { get; set; } = 1;

    /// <summary>Offset added to the displacement map value (default 0).</summary>
    public float DisplacementBias { get; set; }

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshDepthMaterial m)
        {
            DepthPacking = m.DepthPacking;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            Map = m.Map;
            AlphaMap = m.AlphaMap;
            DisplacementMap = m.DisplacementMap;
            DisplacementScale = m.DisplacementScale;
            DisplacementBias = m.DisplacementBias;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshDepthMaterial Clone() => (MeshDepthMaterial)new MeshDepthMaterial().Copy(this);
}
