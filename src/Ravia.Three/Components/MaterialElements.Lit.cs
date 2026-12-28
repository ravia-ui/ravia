using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// Shared parameters of <c>&lt;MeshStandardMaterial&gt;</c> and <c>&lt;MeshPhysicalMaterial&gt;</c> (the physically based
/// materials, r186 <c>PhysicalLightingModel</c>).
/// </summary>
/// <typeparam name="TMaterial">The material class.</typeparam>
public abstract partial class StandardMaterialElement<TMaterial> : MaterialElement<TMaterial>
    where TMaterial : THREE.MeshStandardMaterial, new()
{
    private Color? _color;
    private Color? _emissive;
    private float? _emissiveIntensity;
    private bool? _wireframe;
    private bool? _fog;
    private bool? _flatShading;
    private float? _roughness;
    private float? _metalness;
    private float? _envMapIntensity;

    /// <summary><c>material.color</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.emissive</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Emissive { get; set; }

    /// <summary><c>material.emissiveIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? EmissiveIntensity { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <summary><c>material.flatShading</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? FlatShading { get; set; }

    /// <summary><c>material.roughness</c> (0–1); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Roughness { get; set; }

    /// <summary><c>material.metalness</c> (0–1); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Metalness { get; set; }

    /// <summary><c>material.envMapIntensity</c> for the material override; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? EnvMapIntensity { get; set; }

    /// <inheritdoc />
    private protected sealed override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissive, Emissive, fresh))
        {
            Place(AnimatedKind.Emissive, _emissive!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissiveIntensity, EmissiveIntensity, fresh))
        {
            Place(AnimatedKind.EmissiveIntensity, _emissiveIntensity!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        if (Changed(ref _flatShading, FlatShading, fresh))
        {
            Object.FlatShading = _flatShading!.Value;
            changed = true;
        }

        if (Changed(ref _roughness, Roughness, fresh))
        {
            Place(AnimatedKind.Roughness, _roughness!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _metalness, Metalness, fresh))
        {
            Place(AnimatedKind.Metalness, _metalness!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _envMapIntensity, EnvMapIntensity, fresh))
        {
            Object.EnvMapIntensity = _envMapIntensity!.Value;
            changed = true;
        }
        return ApplyPhysical(fresh) | changed;
    }

    /// <summary>Copies the physical-only parameters; returns whether anything changed.</summary>
    private protected virtual bool ApplyPhysical(bool fresh) => false;
}

/// <summary><c>&lt;MeshLambertMaterial&gt;</c> (R3F <c>&lt;meshLambertMaterial&gt;</c>): diffuse-only lighting, per fragment.</summary>
public sealed partial class MeshLambertMaterial : MaterialElement<THREE.MeshLambertMaterial>
{
    private Color? _color;
    private Color? _emissive;
    private float? _emissiveIntensity;
    private bool? _wireframe;
    private bool? _fog;
    private bool? _flatShading;

    /// <summary><c>material.color</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.emissive</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Emissive { get; set; }

    /// <summary><c>material.emissiveIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? EmissiveIntensity { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <summary><c>material.flatShading</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? FlatShading { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissive, Emissive, fresh))
        {
            Place(AnimatedKind.Emissive, _emissive!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissiveIntensity, EmissiveIntensity, fresh))
        {
            Place(AnimatedKind.EmissiveIntensity, _emissiveIntensity!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        if (Changed(ref _flatShading, FlatShading, fresh))
        {
            Object.FlatShading = _flatShading!.Value;
            changed = true;
        }
        return changed;
    }
}

/// <summary><c>&lt;MeshPhongMaterial&gt;</c> (R3F <c>&lt;meshPhongMaterial&gt;</c>): Blinn-Phong specular highlights.</summary>
public sealed partial class MeshPhongMaterial : MaterialElement<THREE.MeshPhongMaterial>
{
    private Color? _color;
    private Color? _emissive;
    private float? _emissiveIntensity;
    private bool? _wireframe;
    private bool? _fog;
    private bool? _flatShading;
    private Color? _specular;
    private float? _shininess;

    /// <summary><c>material.color</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.emissive</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Emissive { get; set; }

    /// <summary><c>material.emissiveIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? EmissiveIntensity { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <summary><c>material.flatShading</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? FlatShading { get; set; }

    /// <summary><c>material.specular</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Specular { get; set; }

    /// <summary><c>material.shininess</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Shininess { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissive, Emissive, fresh))
        {
            Place(AnimatedKind.Emissive, _emissive!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissiveIntensity, EmissiveIntensity, fresh))
        {
            Place(AnimatedKind.EmissiveIntensity, _emissiveIntensity!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        if (Changed(ref _flatShading, FlatShading, fresh))
        {
            Object.FlatShading = _flatShading!.Value;
            changed = true;
        }

        if (Changed(ref _specular, Specular, fresh))
        {
            Object.Specular = _specular!.Value;
            changed = true;
        }

        if (Changed(ref _shininess, Shininess, fresh))
        {
            Object.Shininess = _shininess!.Value;
            changed = true;
        }
        return changed;
    }
}

/// <summary><c>&lt;MeshStandardMaterial&gt;</c> (R3F <c>&lt;meshStandardMaterial&gt;</c>): metalness/roughness physically based shading.</summary>
public sealed partial class MeshStandardMaterial : StandardMaterialElement<THREE.MeshStandardMaterial>
{
}

/// <summary>
/// <c>&lt;MeshPhysicalMaterial&gt;</c> (R3F <c>&lt;meshPhysicalMaterial&gt;</c>): standard plus clearcoat, sheen, specular and
/// ior; transmission, iridescence, anisotropy and dispersion are stored but not rendered yet.
/// </summary>
public sealed partial class MeshPhysicalMaterial : StandardMaterialElement<THREE.MeshPhysicalMaterial>
{
    private float? _clearcoat;
    private float? _clearcoatRoughness;
    private float? _ior;
    private float? _reflectivity;
    private float? _sheen;
    private float? _sheenRoughness;
    private Color? _sheenColor;
    private float? _specularIntensity;
    private Color? _specularColor;
    private float? _transmission;
    private float? _thickness;
    private float? _attenuationDistance;
    private Color? _attenuationColor;
    private float? _iridescence;
    private float? _iridescenceIOR;
    private float? _anisotropy;
    private float? _anisotropyRotation;
    private float? _dispersion;

    /// <summary><c>material.clearcoat</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Clearcoat { get; set; }

    /// <summary><c>material.clearcoatRoughness</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? ClearcoatRoughness { get; set; }

    /// <summary><c>material.ior</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Ior { get; set; }

    /// <summary><c>material.reflectivity</c> (derives <c>ior</c>, so it overrides <see cref="Ior"/> when both are set); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Reflectivity { get; set; }

    /// <summary><c>material.sheen</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Sheen { get; set; }

    /// <summary><c>material.sheenRoughness</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? SheenRoughness { get; set; }

    /// <summary><c>material.sheenColor</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? SheenColor { get; set; }

    /// <summary><c>material.specularIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? SpecularIntensity { get; set; }

    /// <summary><c>material.specularColor</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? SpecularColor { get; set; }

    /// <summary><c>material.transmission</c> (stored; not rendered yet); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Transmission { get; set; }

    /// <summary><c>material.thickness</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Thickness { get; set; }

    /// <summary><c>material.attenuationDistance</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? AttenuationDistance { get; set; }

    /// <summary><c>material.attenuationColor</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? AttenuationColor { get; set; }

    /// <summary><c>material.iridescence</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Iridescence { get; set; }

    /// <summary><c>material.iridescenceIOR</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? IridescenceIOR { get; set; }

    /// <summary><c>material.anisotropy</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Anisotropy { get; set; }

    /// <summary><c>material.anisotropyRotation</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? AnisotropyRotation { get; set; }

    /// <summary><c>material.dispersion</c> (stored); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Dispersion { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyPhysical(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _clearcoat, Clearcoat, fresh))
        {
            Object.Clearcoat = _clearcoat!.Value;
            changed = true;
        }

        if (Changed(ref _clearcoatRoughness, ClearcoatRoughness, fresh))
        {
            Object.ClearcoatRoughness = _clearcoatRoughness!.Value;
            changed = true;
        }

        if (Changed(ref _ior, Ior, fresh))
        {
            Object.Ior = _ior!.Value;
            changed = true;
        }

        if (Changed(ref _reflectivity, Reflectivity, fresh))
        {
            Object.Reflectivity = _reflectivity!.Value;
            changed = true;
        }

        if (Changed(ref _sheen, Sheen, fresh))
        {
            Object.Sheen = _sheen!.Value;
            changed = true;
        }

        if (Changed(ref _sheenRoughness, SheenRoughness, fresh))
        {
            Object.SheenRoughness = _sheenRoughness!.Value;
            changed = true;
        }

        if (Changed(ref _sheenColor, SheenColor, fresh))
        {
            Object.SheenColor = _sheenColor!.Value;
            changed = true;
        }

        if (Changed(ref _specularIntensity, SpecularIntensity, fresh))
        {
            Object.SpecularIntensity = _specularIntensity!.Value;
            changed = true;
        }

        if (Changed(ref _specularColor, SpecularColor, fresh))
        {
            Object.SpecularColor = _specularColor!.Value;
            changed = true;
        }

        if (Changed(ref _transmission, Transmission, fresh))
        {
            Object.Transmission = _transmission!.Value;
            changed = true;
        }

        if (Changed(ref _thickness, Thickness, fresh))
        {
            Object.Thickness = _thickness!.Value;
            changed = true;
        }

        if (Changed(ref _attenuationDistance, AttenuationDistance, fresh))
        {
            Object.AttenuationDistance = _attenuationDistance!.Value;
            changed = true;
        }

        if (Changed(ref _attenuationColor, AttenuationColor, fresh))
        {
            Object.AttenuationColor = _attenuationColor!.Value;
            changed = true;
        }

        if (Changed(ref _iridescence, Iridescence, fresh))
        {
            Object.Iridescence = _iridescence!.Value;
            changed = true;
        }

        if (Changed(ref _iridescenceIOR, IridescenceIOR, fresh))
        {
            Object.IridescenceIOR = _iridescenceIOR!.Value;
            changed = true;
        }

        if (Changed(ref _anisotropy, Anisotropy, fresh))
        {
            Object.Anisotropy = _anisotropy!.Value;
            changed = true;
        }

        if (Changed(ref _anisotropyRotation, AnisotropyRotation, fresh))
        {
            Object.AnisotropyRotation = _anisotropyRotation!.Value;
            changed = true;
        }

        if (Changed(ref _dispersion, Dispersion, fresh))
        {
            Object.Dispersion = _dispersion!.Value;
            changed = true;
        }
        return changed;
    }
}

/// <summary><c>&lt;MeshToonMaterial&gt;</c> (R3F <c>&lt;meshToonMaterial&gt;</c>): two-tone cel shading.</summary>
public sealed partial class MeshToonMaterial : MaterialElement<THREE.MeshToonMaterial>
{
    private Color? _color;
    private Color? _emissive;
    private float? _emissiveIntensity;
    private bool? _wireframe;
    private bool? _fog;

    /// <summary><c>material.color</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.emissive</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Emissive { get; set; }

    /// <summary><c>material.emissiveIntensity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? EmissiveIntensity { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissive, Emissive, fresh))
        {
            Place(AnimatedKind.Emissive, _emissive!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _emissiveIntensity, EmissiveIntensity, fresh))
        {
            Place(AnimatedKind.EmissiveIntensity, _emissiveIntensity!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }
        return changed;
    }
}

/// <summary><c>&lt;MeshMatcapMaterial&gt;</c> (R3F <c>&lt;meshMatcapMaterial&gt;</c>): unlit, shaded by the view-space normal (no matcap texture until <c>F2b</c>).</summary>
public sealed partial class MeshMatcapMaterial : MaterialElement<THREE.MeshMatcapMaterial>
{
    private Color? _color;
    private bool? _wireframe;
    private bool? _fog;
    private bool? _flatShading;

    /// <summary><c>material.color</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <summary><c>material.flatShading</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? FlatShading { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        if (Changed(ref _flatShading, FlatShading, fresh))
        {
            Object.FlatShading = _flatShading!.Value;
            changed = true;
        }
        return changed;
    }
}
