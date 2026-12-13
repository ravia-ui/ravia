// Ported from three.js r186 (src/materials/MeshBasicMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps arrive in M10b and are omitted: map, lightMap/lightMapIntensity, aoMap/aoMapIntensity, specularMap,
// alphaMap, envMap/envMapRotation, combine. Not ported: isMeshBasicMaterial, setValues (use object initializers).

namespace Ravia.Three;

/// <summary>A material for drawing geometries in a simple shaded (flat or wireframe) way, unaffected by lights (three.js <c>MeshBasicMaterial</c>).</summary>
public class MeshBasicMaterial : Material
{
    private Color _color = new();
    private bool _wireframe;

    /// <inheritdoc />
    public override string Type => "MeshBasicMaterial";

    /// <summary>The color of the material (default white). Returned by reference: <c>material.Color = 0xff0000</c> and <c>material.Color.SetHex(…)</c> both work.</summary>
    public ref Color Color => ref _color;

    /// <summary>Whether the geometry is rendered as wireframe (default <see langword="false"/>). Bumps <see cref="Material.Version"/> on change.</summary>
    public bool Wireframe
    {
        get => _wireframe;
        set => SetPipelineKey(ref _wireframe, value);
    }

    /// <summary>The wireframe line thickness (default 1; most platforms only support 1).</summary>
    public float WireframeLinewidth { get; set; } = 1;

    /// <summary>The wireframe line-cap style: <c>"butt"</c>, <c>"round"</c> (default) or <c>"square"</c>.</summary>
    public string WireframeLinecap { get; set; } = "round";

    /// <summary>The wireframe line-join style: <c>"round"</c> (default), <c>"bevel"</c> or <c>"miter"</c>.</summary>
    public string WireframeLinejoin { get; set; } = "round";

    /// <summary>Whether the material is affected by fog (default <see langword="true"/>).</summary>
    public bool Fog { get; set; } = true;

    /// <summary>How much the environment map affects the surface (default 1).</summary>
    public float Reflectivity { get; set; } = 1;

    /// <summary>The index of refraction of air divided by the material's (default 0.98).</summary>
    public float RefractionRatio { get; set; } = 0.98f;

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshBasicMaterial m)
        {
            _color = m._color;
            Reflectivity = m.Reflectivity;
            RefractionRatio = m.RefractionRatio;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            WireframeLinecap = m.WireframeLinecap;
            WireframeLinejoin = m.WireframeLinejoin;
            Fog = m.Fog;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshBasicMaterial Clone() => (MeshBasicMaterial)new MeshBasicMaterial().Copy(this);
}
