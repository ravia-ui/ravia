// Ported from three.js r186 (src/materials/MeshNormalMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (bumpMap/bumpScale, normalMap/normalMapType/normalScale, displacementMap/displacementScale/displacementBias)
// are stored only in M10b F2b (plan D6: drawing them counts one error; wired in F2d). Not ported: isMeshNormalMaterial, setValues.
// The classic three.js class has no fog property, but r186 WebGPURenderer node materials default fog to true, so
// normal materials are fogged there (plan m10b A9); Ravia follows WebGPURenderer.

namespace Ravia.Three;

/// <summary>A material that maps normal vectors to RGB colors (three.js <c>MeshNormalMaterial</c>).</summary>
public class MeshNormalMaterial : Material
{
    private bool _wireframe;
    private bool _flatShading;
    private Texture? _bumpMap;
    private Texture? _normalMap;
    private NormalMapType _normalMapType = NormalMapType.TangentSpace;
    private Vector2 _normalScale = new(1, 1);
    private Texture? _displacementMap;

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

    /// <summary>
    /// The bump map: a height field (red channel) that perturbs the shading normal; ignored when a normal map is set (non-colour data) (three.js <c>bumpMap</c>; default <see langword="null"/>). Stored only in F2b (drawing it counts one error; wired in F2d). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? BumpMap
    {
        get => _bumpMap;
        set => SetMap(ref _bumpMap, value);
    }

    /// <summary>How much the bump map affects the material (default 1).</summary>
    public float BumpScale { get; set; } = 1;

    /// <summary>
    /// The tangent-space normal map that perturbs the shading normal (non-colour data) (three.js <c>normalMap</c>; default <see langword="null"/>). Stored only in F2b (drawing it counts one error; wired in F2d). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? NormalMap
    {
        get => _normalMap;
        set => SetMap(ref _normalMap, value);
    }

    /// <summary>The type of normal map (default <see cref="Three.NormalMapType.TangentSpace"/>; object space renders as tangent space and counts one error, plan m10b F2b). Bumps <see cref="Material.Version"/> on change.</summary>
    public NormalMapType NormalMapType
    {
        get => _normalMapType;
        set => SetPipelineKey(ref _normalMapType, value);
    }

    /// <summary>How much the normal map affects the material, per axis (default (1, 1)). Returned by reference.</summary>
    public ref Vector2 NormalScale => ref _normalScale;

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
        if (source is MeshNormalMaterial m)
        {
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            FlatShading = m.FlatShading;
            Fog = m.Fog;
            BumpMap = m.BumpMap;
            BumpScale = m.BumpScale;
            NormalMap = m.NormalMap;
            NormalMapType = m.NormalMapType;
            _normalScale = m._normalScale;
            DisplacementMap = m.DisplacementMap;
            DisplacementScale = m.DisplacementScale;
            DisplacementBias = m.DisplacementBias;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshNormalMaterial Clone() => (MeshNormalMaterial)new MeshNormalMaterial().Copy(this);
}
