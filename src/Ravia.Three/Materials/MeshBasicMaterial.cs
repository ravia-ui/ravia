// Ported from three.js r186 (src/materials/MeshBasicMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (M10b F2b): map, lightMap/lightMapIntensity, aoMap/aoMapIntensity, specularMap (environment only),
// alphaMap. Map presence bumps Version (pipeline key).
// Not ported: isMeshBasicMaterial, setValues (use object initializers).

namespace Ravia.Three;

/// <summary>A material for drawing geometries in a simple shaded (flat or wireframe) way, unaffected by lights (three.js <c>MeshBasicMaterial</c>).</summary>
public class MeshBasicMaterial : Material
{
    private Texture? _envMap;
    private Euler _envMapRotation = new();

    /// <summary>Explicit reflection or refraction source. The material borrows this texture.</summary>
    public Texture? EnvMap
    {
        get => _envMap;
        set => SetMap(ref _envMap, value);
    }

    /// <summary>World-space orientation of the explicit environment, in radians.</summary>
    public ref Euler EnvMapRotation => ref _envMapRotation;

    /// <summary>Reflection combination operation. Defaults to multiplication.</summary>
    public int Combine { get; set; }

    private Color _color = new();
    private bool _wireframe;
    private Texture? _map;
    private Texture? _lightMap;
    private Texture? _aoMap;
    private Texture? _specularMap;
    private Texture? _alphaMap;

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

    /// <summary>
    /// The colour map (colour data: assign <see cref="ColorSpace.SRGB"/>); multiplied by the material colour (three.js <c>map</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? Map
    {
        get => _map;
        set => SetMap(ref _map, value);
    }

    /// <summary>
    /// The light map: pre-baked illuminance added to the indirect diffuse light; requires a second UV set (<see cref="Texture.Channel"/> 1) (three.js <c>lightMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? LightMap
    {
        get => _lightMap;
        set => SetMap(ref _lightMap, value);
    }

    /// <summary>Intensity of the baked light (default 1).</summary>
    public float LightMapIntensity { get; set; } = 1;

    /// <summary>
    /// The ambient occlusion map; its red channel occludes indirect light (non-colour data) (three.js <c>aoMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? AoMap
    {
        get => _aoMap;
        set => SetMap(ref _aoMap, value);
    }

    /// <summary>Intensity of the ambient occlusion effect: 0 is none, 1 is full (default 1).</summary>
    public float AoMapIntensity { get; set; } = 1;

    /// <summary>
    /// The specular map; its red channel scales the specular highlight (Phong) or the environment reflection (Basic, Lambert) (three.js <c>specularMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? SpecularMap
    {
        get => _specularMap;
        set => SetMap(ref _specularMap, value);
    }

    /// <summary>
    /// The alpha map: its first channel scales the opacity (non-colour data) (three.js <c>alphaMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? AlphaMap
    {
        get => _alphaMap;
        set => SetMap(ref _alphaMap, value);
    }

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshBasicMaterial m)
        {
            EnvMap = m.EnvMap;
            _envMapRotation = m._envMapRotation;
            Combine = m.Combine;
            _color = m._color;
            Reflectivity = m.Reflectivity;
            RefractionRatio = m.RefractionRatio;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            WireframeLinecap = m.WireframeLinecap;
            WireframeLinejoin = m.WireframeLinejoin;
            Fog = m.Fog;
            Map = m.Map;
            LightMap = m.LightMap;
            LightMapIntensity = m.LightMapIntensity;
            AoMap = m.AoMap;
            AoMapIntensity = m.AoMapIntensity;
            SpecularMap = m.SpecularMap;
            AlphaMap = m.AlphaMap;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshBasicMaterial Clone() => (MeshBasicMaterial)new MeshBasicMaterial().Copy(this);
}
