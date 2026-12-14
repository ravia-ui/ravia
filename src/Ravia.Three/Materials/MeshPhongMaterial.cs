// Ported from three.js r186 (src/materials/MeshPhongMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (map, lightMap, aoMap, emissiveMap, bumpMap, normalMap, displacementMap, alphaMap, envMap, …) arrive in
// M10b F2b and are omitted. Not ported: isMeshPhongMaterial, setValues (use object initializers), defines.

namespace Ravia.Three;

/// <summary>A material for shiny surfaces with specular highlights (Blinn-Phong, three.js <c>MeshPhongMaterial</c>).</summary>
public class MeshPhongMaterial : Material
{
    private Color _color = new();
    private Color _emissive = new(0x000000);
    private Color _specular = new(0x111111);
    private bool _wireframe;
    private bool _flatShading;

    /// <inheritdoc />
    public override string Type => "MeshPhongMaterial";

    /// <summary>The colour of the material (default white). Returned by reference: <c>material.Color = 0xff0000</c> works.</summary>
    public ref Color Color => ref _color;

    /// <summary>The emissive (light) colour of the material, unaffected by lighting (default black). Returned by reference.</summary>
    public ref Color Emissive => ref _emissive;

    /// <summary>The intensity of the emissive light (default 1).</summary>
    public float EmissiveIntensity { get; set; } = 1;

    /// <summary>The specular colour of the material (default <c>0x111111</c>). Returned by reference.</summary>
    public ref Color Specular => ref _specular;

    /// <summary>How shiny the specular highlight is; higher is sharper (default 30).</summary>
    public float Shininess { get; set; } = 30;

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

    /// <summary>How much the environment map affects the surface (default 1; environment maps arrive in F2d).</summary>
    public float Reflectivity { get; set; } = 1;

    /// <summary>The index of refraction of air divided by the material's (default 0.98).</summary>
    public float RefractionRatio { get; set; } = 0.98f;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshPhongMaterial m)
        {
            _color = m._color;
            _emissive = m._emissive;
            EmissiveIntensity = m.EmissiveIntensity;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            _specular = m._specular;
            Shininess = m.Shininess;
            FlatShading = m.FlatShading;
            Fog = m.Fog;
            Reflectivity = m.Reflectivity;
            RefractionRatio = m.RefractionRatio;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshPhongMaterial Clone() => (MeshPhongMaterial)new MeshPhongMaterial().Copy(this);
}
