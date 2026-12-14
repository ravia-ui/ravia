// Ported from three.js r186 (src/materials/MeshStandardMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (map, lightMap, aoMap, emissiveMap, bumpMap, normalMap, displacementMap, alphaMap, envMap, …) arrive in
// M10b F2b and are omitted. Not ported: isMeshStandardMaterial, setValues (use object initializers), defines.

namespace Ravia.Three;

/// <summary>A physically based metallic-roughness material (three.js <c>MeshStandardMaterial</c>).</summary>
public class MeshStandardMaterial : Material
{
    private Color _color = new();
    private Color _emissive = new(0x000000);
    private bool _wireframe;
    private bool _flatShading;

    /// <inheritdoc />
    public override string Type => "MeshStandardMaterial";

    /// <summary>The colour of the material (default white). Returned by reference: <c>material.Color = 0xff0000</c> works.</summary>
    public ref Color Color => ref _color;

    /// <summary>How rough the material appears, from 0 (mirror) to 1 (fully diffuse) (default 1).</summary>
    public float Roughness { get; set; } = 1;

    /// <summary>How much the material is like a metal, from 0 to 1 (default 0).</summary>
    public float Metalness { get; set; }

    /// <summary>The emissive (light) colour of the material, unaffected by lighting (default black). Returned by reference.</summary>
    public ref Color Emissive => ref _emissive;

    /// <summary>The intensity of the emissive light (default 1).</summary>
    public float EmissiveIntensity { get; set; } = 1;

    /// <summary>Scales the effect of the environment map (default 1; environment maps arrive in F2d).</summary>
    public float EnvMapIntensity { get; set; } = 1;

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
        if (source is MeshStandardMaterial m)
        {
            _color = m._color;
            _emissive = m._emissive;
            EmissiveIntensity = m.EmissiveIntensity;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            Roughness = m.Roughness;
            Metalness = m.Metalness;
            EnvMapIntensity = m.EnvMapIntensity;
            FlatShading = m.FlatShading;
            Fog = m.Fog;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshStandardMaterial Clone() => (MeshStandardMaterial)new MeshStandardMaterial().Copy(this);
}
