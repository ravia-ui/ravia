// Ported from three.js r186 (src/materials/MeshToonMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (map, lightMap, aoMap, emissiveMap, bumpMap, normalMap, displacementMap, alphaMap, envMap, …) arrive in
// M10b F2b and are omitted. gradientMap arrives with textures in F2b. Not ported: isMeshToonMaterial, setValues (use object initializers), defines.

namespace Ravia.Three;

/// <summary>A material implementing toon shading (three.js <c>MeshToonMaterial</c>). Without a gradient map it renders the r186 two-tone default.</summary>
public class MeshToonMaterial : Material
{
    private Color _color = new();
    private Color _emissive = new(0x000000);
    private bool _wireframe;

    /// <inheritdoc />
    public override string Type => "MeshToonMaterial";

    /// <summary>The colour of the material (default white). Returned by reference: <c>material.Color = 0xff0000</c> works.</summary>
    public ref Color Color => ref _color;

    /// <summary>The emissive (light) colour of the material, unaffected by lighting (default black). Returned by reference.</summary>
    public ref Color Emissive => ref _emissive;

    /// <summary>The intensity of the emissive light (default 1).</summary>
    public float EmissiveIntensity { get; set; } = 1;

    /// <summary>Whether the geometry is rendered as wireframe (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool Wireframe
    {
        get => _wireframe;
        set => SetPipelineKey(ref _wireframe, value);
    }

    /// <summary>The wireframe line thickness (default 1; most platforms only support 1).</summary>
    public float WireframeLinewidth { get; set; } = 1;

    /// <summary>Whether the material is affected by fog (default <see langword="true"/>).</summary>
    public bool Fog { get; set; } = true;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshToonMaterial m)
        {
            _color = m._color;
            _emissive = m._emissive;
            EmissiveIntensity = m.EmissiveIntensity;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            Fog = m.Fog;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshToonMaterial Clone() => (MeshToonMaterial)new MeshToonMaterial().Copy(this);
}
