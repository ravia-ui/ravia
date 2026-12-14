// Ported from three.js r186 (the map properties of src/materials/Mesh*Material.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D7): R3F-style map parameters on the material elements. A map parameter is written
// whenever its reference changes, including to null (which removes the map); the element never owns or disposes a
// passed texture. Scalars follow the other parameters: null keeps the material's value.
namespace Ravia.Three.Components;

/// <content>The map hook of every material element.</content>
public abstract partial class MaterialElement<TMaterial>
{
    /// <summary>Copies the changed map parameters; returns whether anything changed (none by default).</summary>
    private protected virtual bool ApplyMaps(bool fresh) => false;

    /// <summary>Records a changed texture parameter; true when it should be written (any new reference, including null).</summary>
    private protected static bool ChangedMap(ref Texture? last, Texture? next)
    {
        if (ReferenceEquals(last, next))
        {
            return false;
        }

        last = next;
        return true;
    }
}


/// <content>Map parameters of <c>&lt;MeshBasicMaterial&gt;</c>.</content>
public sealed partial class MeshBasicMaterial
{
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _aoMap;
    private float? _aoMapIntensity;
    private Texture? _lightMap;
    private float? _lightMapIntensity;
    private Texture? _specularMap;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The ambient occlusion map (<c>material.aoMap</c>, red channel; reads the first UV set <c>uv</c> unless <see cref="Texture.Channel"/> is set to 1 for <c>uv1</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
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

    /// <summary>The specular map (<c>material.specularMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SpecularMap { get; set; }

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

        if (ChangedMap(ref _specularMap, SpecularMap))
        {
            Object.SpecularMap = _specularMap;
            changed = true;
        }

        return changed;
    }
}

/// <content>Map parameters of <c>&lt;MeshNormalMaterial&gt;</c>.</content>
public sealed partial class MeshNormalMaterial
{
    private Texture? _bumpMap;
    private float? _bumpScale;
    private Texture? _normalMap;
    private NormalMapType? _normalMapType;
    private Vector2? _normalScale;
    private Texture? _displacementMap;
    private float? _displacementScale;
    private float? _displacementBias;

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

/// <content>Map parameters of <c>&lt;MeshDepthMaterial&gt;</c>.</content>
public sealed partial class MeshDepthMaterial
{
    private Texture? _map;
    private Texture? _alphaMap;
    private Texture? _displacementMap;
    private float? _displacementScale;
    private float? _displacementBias;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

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

/// <content>Map parameters of <c>&lt;MeshLambertMaterial&gt;</c>.</content>
public sealed partial class MeshLambertMaterial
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
    private Texture? _specularMap;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The ambient occlusion map (<c>material.aoMap</c>, red channel; reads the first UV set <c>uv</c> unless <see cref="Texture.Channel"/> is set to 1 for <c>uv1</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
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

    /// <summary>The specular map (<c>material.specularMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SpecularMap { get; set; }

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

        if (ChangedMap(ref _specularMap, SpecularMap))
        {
            Object.SpecularMap = _specularMap;
            changed = true;
        }

        return changed;
    }
}

/// <content>Map parameters of <c>&lt;MeshPhongMaterial&gt;</c>.</content>
public sealed partial class MeshPhongMaterial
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
    private Texture? _specularMap;

    /// <summary>The colour map (<c>material.map</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    /// <summary>The alpha map (<c>material.alphaMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? AlphaMap { get; set; }

    /// <summary>The ambient occlusion map (<c>material.aoMap</c>, red channel; reads the first UV set <c>uv</c> unless <see cref="Texture.Channel"/> is set to 1 for <c>uv1</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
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

    /// <summary>The specular map (<c>material.specularMap</c>); the element never disposes it. <see langword="null"/> removes the map.</summary>
    [Parameter]
    public Texture? SpecularMap { get; set; }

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

        if (ChangedMap(ref _specularMap, SpecularMap))
        {
            Object.SpecularMap = _specularMap;
            changed = true;
        }

        return changed;
    }
}
