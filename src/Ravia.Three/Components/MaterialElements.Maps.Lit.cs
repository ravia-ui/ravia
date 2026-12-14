// Ported from three.js r186 (the map properties of src/materials/Mesh*Material.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D7): R3F-style map parameters on the material elements. A map parameter is written
// whenever its reference changes, including to null (which removes the map); the element never owns or disposes a
// passed texture. Scalars follow the other parameters: null keeps the material's value.
namespace Ravia.Three.Components;

/// <content>Map parameters of <c>&lt;MeshToonMaterial&gt;</c>.</content>
public sealed partial class MeshToonMaterial
{
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _aoMap;
    private float? _aoMapIntensity;
    private Texture? _lightMap;
    private float? _lightMapIntensity;
    private Texture? _emissiveMap;
    private Texture? _bumpMap;
    private float? _bumpScale;
    private Texture? _normalMap;
    private NormalMapType? _normalMapType;
    private Vector2? _normalScale;
    private Texture? _displacementMap;
    private float? _displacementScale;
    private float? _displacementBias;
    private Texture? _gradientMap;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The ambient occlusion map (<c>material.aoMap</c>, red channel, second UV set by default in r186 docs but <see cref="Texture.Channel"/> decides); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AoMap { get; set; }

    /// <summary><c>material.aoMapIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? AoMapIntensity { get; set; }

    /// <summary>The light map (<c>material.lightMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? LightMap { get; set; }

    /// <summary><c>material.lightMapIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? LightMapIntensity { get; set; }

    /// <summary>The emissive map (<c>material.emissiveMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? EmissiveMap { get; set; }

    /// <summary>The bump map (<c>material.bumpMap</c>; ignored while a normal map is set); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? BumpMap { get; set; }

    /// <summary><c>material.bumpScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? BumpScale { get; set; }

    /// <summary>The tangent-space normal map (<c>material.normalMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? NormalMap { get; set; }

    /// <summary><c>material.normalMapType</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public NormalMapType? NormalMapType { get; set; }

    /// <summary><c>material.normalScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Vector2? NormalScale { get; set; }

    /// <summary>The displacement map (<c>material.displacementMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? DisplacementMap { get; set; }

    /// <summary><c>material.displacementScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementScale { get; set; }

    /// <summary><c>material.displacementBias</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementBias { get; set; }

    /// <summary>The toon gradient map (<c>material.gradientMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? GradientMap { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyMaps(bool fresh)
    {
        bool changed = false;
        if (ChangedMap(ref _map, Map))
        {
            Object.Map = _map;
            changed = true;
        }

        if (ChangedMap(ref _alphaMap, AlphaMap))
        {
            Object.AlphaMap = _alphaMap;
            changed = true;
        }

        if (ChangedMap(ref _aoMap, AoMap))
        {
            Object.AoMap = _aoMap;
            changed = true;
        }

        if (Changed(ref _aoMapIntensity, AoMapIntensity, fresh))
        {
            Object.AoMapIntensity = _aoMapIntensity!.Value;
            changed = true;
        }

        if (ChangedMap(ref _lightMap, LightMap))
        {
            Object.LightMap = _lightMap;
            changed = true;
        }

        if (Changed(ref _lightMapIntensity, LightMapIntensity, fresh))
        {
            Object.LightMapIntensity = _lightMapIntensity!.Value;
            changed = true;
        }

        if (ChangedMap(ref _emissiveMap, EmissiveMap))
        {
            Object.EmissiveMap = _emissiveMap;
            changed = true;
        }

        if (ChangedMap(ref _bumpMap, BumpMap))
        {
            Object.BumpMap = _bumpMap;
            changed = true;
        }

        if (Changed(ref _bumpScale, BumpScale, fresh))
        {
            Object.BumpScale = _bumpScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _normalMap, NormalMap))
        {
            Object.NormalMap = _normalMap;
            changed = true;
        }

        if ((fresh || _normalMapType != NormalMapType) && (_normalMapType = NormalMapType) is not null)
        {
            Object.NormalMapType = _normalMapType.Value;
            changed = true;
        }

        if (Changed(ref _normalScale, NormalScale, fresh))
        {
            Object.NormalScale = _normalScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _displacementMap, DisplacementMap))
        {
            Object.DisplacementMap = _displacementMap;
            changed = true;
        }

        if (Changed(ref _displacementScale, DisplacementScale, fresh))
        {
            Object.DisplacementScale = _displacementScale!.Value;
            changed = true;
        }

        if (Changed(ref _displacementBias, DisplacementBias, fresh))
        {
            Object.DisplacementBias = _displacementBias!.Value;
            changed = true;
        }

        if (ChangedMap(ref _gradientMap, GradientMap))
        {
            Object.GradientMap = _gradientMap;
            changed = true;
        }

        return changed;
    }
}

/// <content>Map parameters of <c>&lt;MeshMatcapMaterial&gt;</c>.</content>
public sealed partial class MeshMatcapMaterial
{
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _matcapMap;
    private Texture? _bumpMap;
    private float? _bumpScale;
    private Texture? _normalMap;
    private NormalMapType? _normalMapType;
    private Vector2? _normalScale;
    private Texture? _displacementMap;
    private float? _displacementScale;
    private float? _displacementBias;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The matcap texture (<c>material.matcap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Matcap { get; set; }

    /// <summary>The bump map (<c>material.bumpMap</c>; ignored while a normal map is set); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? BumpMap { get; set; }

    /// <summary><c>material.bumpScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? BumpScale { get; set; }

    /// <summary>The tangent-space normal map (<c>material.normalMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? NormalMap { get; set; }

    /// <summary><c>material.normalMapType</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public NormalMapType? NormalMapType { get; set; }

    /// <summary><c>material.normalScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Vector2? NormalScale { get; set; }

    /// <summary>The displacement map (<c>material.displacementMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? DisplacementMap { get; set; }

    /// <summary><c>material.displacementScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementScale { get; set; }

    /// <summary><c>material.displacementBias</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementBias { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyMaps(bool fresh)
    {
        bool changed = false;
        if (ChangedMap(ref _map, Map))
        {
            Object.Map = _map;
            changed = true;
        }

        if (ChangedMap(ref _alphaMap, AlphaMap))
        {
            Object.AlphaMap = _alphaMap;
            changed = true;
        }

        if (ChangedMap(ref _matcapMap, Matcap))
        {
            Object.Matcap = _matcapMap;
            changed = true;
        }

        if (ChangedMap(ref _bumpMap, BumpMap))
        {
            Object.BumpMap = _bumpMap;
            changed = true;
        }

        if (Changed(ref _bumpScale, BumpScale, fresh))
        {
            Object.BumpScale = _bumpScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _normalMap, NormalMap))
        {
            Object.NormalMap = _normalMap;
            changed = true;
        }

        if ((fresh || _normalMapType != NormalMapType) && (_normalMapType = NormalMapType) is not null)
        {
            Object.NormalMapType = _normalMapType.Value;
            changed = true;
        }

        if (Changed(ref _normalScale, NormalScale, fresh))
        {
            Object.NormalScale = _normalScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _displacementMap, DisplacementMap))
        {
            Object.DisplacementMap = _displacementMap;
            changed = true;
        }

        if (Changed(ref _displacementScale, DisplacementScale, fresh))
        {
            Object.DisplacementScale = _displacementScale!.Value;
            changed = true;
        }

        if (Changed(ref _displacementBias, DisplacementBias, fresh))
        {
            Object.DisplacementBias = _displacementBias!.Value;
            changed = true;
        }

        return changed;
    }
}

/// <content>Map parameters shared by <c>&lt;MeshStandardMaterial&gt;</c> and <c>&lt;MeshPhysicalMaterial&gt;</c>.</content>
public abstract partial class StandardMaterialElement<TMaterial>
{
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _aoMap;
    private float? _aoMapIntensity;
    private Texture? _lightMap;
    private float? _lightMapIntensity;
    private Texture? _emissiveMap;
    private Texture? _bumpMap;
    private float? _bumpScale;
    private Texture? _normalMap;
    private NormalMapType? _normalMapType;
    private Vector2? _normalScale;
    private Texture? _displacementMap;
    private float? _displacementScale;
    private float? _displacementBias;
    private Texture? _roughnessMap;
    private Texture? _metalnessMap;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The ambient occlusion map (<c>material.aoMap</c>, red channel, second UV set by default in r186 docs but <see cref="Texture.Channel"/> decides); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AoMap { get; set; }

    /// <summary><c>material.aoMapIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? AoMapIntensity { get; set; }

    /// <summary>The light map (<c>material.lightMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? LightMap { get; set; }

    /// <summary><c>material.lightMapIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? LightMapIntensity { get; set; }

    /// <summary>The emissive map (<c>material.emissiveMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? EmissiveMap { get; set; }

    /// <summary>The bump map (<c>material.bumpMap</c>; ignored while a normal map is set); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? BumpMap { get; set; }

    /// <summary><c>material.bumpScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? BumpScale { get; set; }

    /// <summary>The tangent-space normal map (<c>material.normalMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? NormalMap { get; set; }

    /// <summary><c>material.normalMapType</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public NormalMapType? NormalMapType { get; set; }

    /// <summary><c>material.normalScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Vector2? NormalScale { get; set; }

    /// <summary>The displacement map (<c>material.displacementMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? DisplacementMap { get; set; }

    /// <summary><c>material.displacementScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementScale { get; set; }

    /// <summary><c>material.displacementBias</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? DisplacementBias { get; set; }

    /// <summary>The roughness map (<c>material.roughnessMap</c>, green channel); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? RoughnessMap { get; set; }

    /// <summary>The metalness map (<c>material.metalnessMap</c>, blue channel); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? MetalnessMap { get; set; }

    /// <inheritdoc />
    private protected sealed override bool ApplyMaps(bool fresh) => ApplyStandardMaps(fresh) | ApplyPhysicalMaps(fresh);

    /// <summary>Copies the physical-only map parameters (<c>&lt;MeshPhysicalMaterial&gt;</c>).</summary>
    private protected virtual bool ApplyPhysicalMaps(bool fresh) => false;

    private bool ApplyStandardMaps(bool fresh)
    {
        bool changed = false;
        if (ChangedMap(ref _map, Map))
        {
            Object.Map = _map;
            changed = true;
        }

        if (ChangedMap(ref _alphaMap, AlphaMap))
        {
            Object.AlphaMap = _alphaMap;
            changed = true;
        }

        if (ChangedMap(ref _aoMap, AoMap))
        {
            Object.AoMap = _aoMap;
            changed = true;
        }

        if (Changed(ref _aoMapIntensity, AoMapIntensity, fresh))
        {
            Object.AoMapIntensity = _aoMapIntensity!.Value;
            changed = true;
        }

        if (ChangedMap(ref _lightMap, LightMap))
        {
            Object.LightMap = _lightMap;
            changed = true;
        }

        if (Changed(ref _lightMapIntensity, LightMapIntensity, fresh))
        {
            Object.LightMapIntensity = _lightMapIntensity!.Value;
            changed = true;
        }

        if (ChangedMap(ref _emissiveMap, EmissiveMap))
        {
            Object.EmissiveMap = _emissiveMap;
            changed = true;
        }

        if (ChangedMap(ref _bumpMap, BumpMap))
        {
            Object.BumpMap = _bumpMap;
            changed = true;
        }

        if (Changed(ref _bumpScale, BumpScale, fresh))
        {
            Object.BumpScale = _bumpScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _normalMap, NormalMap))
        {
            Object.NormalMap = _normalMap;
            changed = true;
        }

        if ((fresh || _normalMapType != NormalMapType) && (_normalMapType = NormalMapType) is not null)
        {
            Object.NormalMapType = _normalMapType.Value;
            changed = true;
        }

        if (Changed(ref _normalScale, NormalScale, fresh))
        {
            Object.NormalScale = _normalScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _displacementMap, DisplacementMap))
        {
            Object.DisplacementMap = _displacementMap;
            changed = true;
        }

        if (Changed(ref _displacementScale, DisplacementScale, fresh))
        {
            Object.DisplacementScale = _displacementScale!.Value;
            changed = true;
        }

        if (Changed(ref _displacementBias, DisplacementBias, fresh))
        {
            Object.DisplacementBias = _displacementBias!.Value;
            changed = true;
        }

        if (ChangedMap(ref _roughnessMap, RoughnessMap))
        {
            Object.RoughnessMap = _roughnessMap;
            changed = true;
        }

        if (ChangedMap(ref _metalnessMap, MetalnessMap))
        {
            Object.MetalnessMap = _metalnessMap;
            changed = true;
        }

        return changed;
    }
}

/// <content>Map parameters of <c>&lt;MeshPhysicalMaterial&gt;</c>.</content>
public sealed partial class MeshPhysicalMaterial
{
    private Texture? _clearcoatMap;
    private Texture? _clearcoatRoughnessMap;
    private Texture? _clearcoatNormalMap;
    private Vector2? _clearcoatNormalScale;
    private Texture? _sheenColorMap;
    private Texture? _sheenRoughnessMap;
    private Texture? _specularIntensityMap;
    private Texture? _specularColorMap;

    /// <summary>The clearcoat map (<c>material.clearcoatMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? ClearcoatMap { get; set; }

    /// <summary>The clearcoat roughness map (<c>material.clearcoatRoughnessMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? ClearcoatRoughnessMap { get; set; }

    /// <summary>The clearcoat normal map (<c>material.clearcoatNormalMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? ClearcoatNormalMap { get; set; }

    /// <summary><c>material.clearcoatNormalScale</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Vector2? ClearcoatNormalScale { get; set; }

    /// <summary>The sheen colour map (<c>material.sheenColorMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SheenColorMap { get; set; }

    /// <summary>The sheen roughness map (<c>material.sheenRoughnessMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SheenRoughnessMap { get; set; }

    /// <summary>The specular intensity map (<c>material.specularIntensityMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SpecularIntensityMap { get; set; }

    /// <summary>The specular colour map (<c>material.specularColorMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SpecularColorMap { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyPhysicalMaps(bool fresh)
    {
        bool changed = false;
        if (ChangedMap(ref _clearcoatMap, ClearcoatMap))
        {
            Object.ClearcoatMap = _clearcoatMap;
            changed = true;
        }

        if (ChangedMap(ref _clearcoatRoughnessMap, ClearcoatRoughnessMap))
        {
            Object.ClearcoatRoughnessMap = _clearcoatRoughnessMap;
            changed = true;
        }

        if (ChangedMap(ref _clearcoatNormalMap, ClearcoatNormalMap))
        {
            Object.ClearcoatNormalMap = _clearcoatNormalMap;
            changed = true;
        }

        if (Changed(ref _clearcoatNormalScale, ClearcoatNormalScale, fresh))
        {
            Object.ClearcoatNormalScale = _clearcoatNormalScale!.Value;
            changed = true;
        }

        if (ChangedMap(ref _sheenColorMap, SheenColorMap))
        {
            Object.SheenColorMap = _sheenColorMap;
            changed = true;
        }

        if (ChangedMap(ref _sheenRoughnessMap, SheenRoughnessMap))
        {
            Object.SheenRoughnessMap = _sheenRoughnessMap;
            changed = true;
        }

        if (ChangedMap(ref _specularIntensityMap, SpecularIntensityMap))
        {
            Object.SpecularIntensityMap = _specularIntensityMap;
            changed = true;
        }

        if (ChangedMap(ref _specularColorMap, SpecularColorMap))
        {
            Object.SpecularColorMap = _specularColorMap;
            changed = true;
        }

        return changed;
    }
}
