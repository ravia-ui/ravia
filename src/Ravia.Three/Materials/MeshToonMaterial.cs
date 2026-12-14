// Ported from three.js r186 (src/materials/MeshToonMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Maps (M10b F2b): map, gradientMap, lightMap, aoMap, emissiveMap, bumpMap, normalMap, displacementMap, alphaMap;
// map presence bumps Version (pipeline key). Not ported: isMeshToonMaterial, setValues (use object initializers), defines.

namespace Ravia.Three;

/// <summary>A material implementing toon shading (three.js <c>MeshToonMaterial</c>). Without a gradient map it renders the r186 two-tone default.</summary>
public class MeshToonMaterial : Material
{
    private Color _color = new();
    private Color _emissive = new(0x000000);
    private bool _wireframe;
    private Texture? _map;
    private Texture? _gradientMap;
    private Texture? _lightMap;
    private Texture? _aoMap;
    private Texture? _emissiveMap;
    private Texture? _bumpMap;
    private Texture? _normalMap;
    private NormalMapType _normalMapType = NormalMapType.TangentSpace;
    private Vector2 _normalScale = new(1, 1);
    private Texture? _displacementMap;
    private Texture? _alphaMap;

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
    /// Gradient map for toon shading, sampled by the light intensity (non-colour data; use <see cref="ThreeConstants.NearestFilter"/> for hard bands) (three.js <c>gradientMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? GradientMap
    {
        get => _gradientMap;
        set => SetMap(ref _gradientMap, value);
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
    /// The emissive map; multiplied by the emissive colour and intensity (colour data: assign <see cref="ColorSpace.SRGB"/>) (three.js <c>emissiveMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? EmissiveMap
    {
        get => _emissiveMap;
        set => SetMap(ref _emissiveMap, value);
    }

    /// <summary>
    /// The bump map: a height field (red channel) that perturbs the shading normal; ignored when a normal map is set (non-colour data) (three.js <c>bumpMap</c>; default <see langword="null"/>). Copied by reference; the material never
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
    /// The tangent-space normal map that perturbs the shading normal (non-colour data) (three.js <c>normalMap</c>; default <see langword="null"/>). Copied by reference; the material never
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
    /// The displacement map: moves vertices along their normals by its red channel (non-colour data) (three.js <c>displacementMap</c>; default <see langword="null"/>). Copied by reference; the material never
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
        if (source is MeshToonMaterial m)
        {
            _color = m._color;
            _emissive = m._emissive;
            EmissiveIntensity = m.EmissiveIntensity;
            Wireframe = m.Wireframe;
            WireframeLinewidth = m.WireframeLinewidth;
            Fog = m.Fog;
            Map = m.Map;
            GradientMap = m.GradientMap;
            LightMap = m.LightMap;
            LightMapIntensity = m.LightMapIntensity;
            AoMap = m.AoMap;
            AoMapIntensity = m.AoMapIntensity;
            EmissiveMap = m.EmissiveMap;
            BumpMap = m.BumpMap;
            BumpScale = m.BumpScale;
            NormalMap = m.NormalMap;
            NormalMapType = m.NormalMapType;
            _normalScale = m._normalScale;
            DisplacementMap = m.DisplacementMap;
            DisplacementScale = m.DisplacementScale;
            DisplacementBias = m.DisplacementBias;
            AlphaMap = m.AlphaMap;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshToonMaterial Clone() => (MeshToonMaterial)new MeshToonMaterial().Copy(this);
}
