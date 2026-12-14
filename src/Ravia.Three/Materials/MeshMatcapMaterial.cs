// Ported from three.js r186 (src/materials/MeshMatcapMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (map, lightMap, aoMap, emissiveMap, bumpMap, normalMap, displacementMap, alphaMap, envMap, …) arrive in
// M10b F2b and are omitted. matcap arrives with textures in F2b. Not ported: isMeshMatcapMaterial, setValues (use object initializers), defines.

namespace Ravia.Three;

/// <summary>A material defined by a MatCap (lit sphere) texture, unaffected by lights (three.js <c>MeshMatcapMaterial</c>). Without a matcap it renders the r186 default gradient.</summary>
public class MeshMatcapMaterial : Material
{
    private Color _color = new();
    private bool _wireframe;
    private bool _flatShading;

    /// <inheritdoc />
    public override string Type => "MeshMatcapMaterial";

    /// <summary>The colour of the material (default white). Returned by reference: <c>material.Color = 0xff0000</c> works.</summary>
    public ref Color Color => ref _color;

    /// <summary>Whether the geometry is rendered as wireframe (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool Wireframe
    {
        get => _wireframe;
        set => SetPipelineKey(ref _wireframe, value);
    }

    /// <summary>The wireframe line thickness (default 1; most platforms only support 1).</summary>
    public float WireframeLinewidth { get; set; } = 1;

    /// <summary>Whether the material is rendered with flat shading (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool FlatShading
    {
        get => _flatShading;
        set => SetPipelineKey(ref _flatShading, value);
    }

    /// <summary>Whether the material is affected by fog (default <see langword="true"/>).</summary>
    public bool Fog { get; set; } = true;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshMatcapMaterial m)
        {
            _color = m._color;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            FlatShading = m.FlatShading;
            Fog = m.Fog;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshMatcapMaterial Clone() => (MeshMatcapMaterial)new MeshMatcapMaterial().Copy(this);
}
