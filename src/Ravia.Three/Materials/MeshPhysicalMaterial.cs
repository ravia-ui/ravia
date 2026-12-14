// Ported from three.js r186 (src/materials/MeshPhysicalMaterial.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Tier-1 subset renders (clearcoat, sheen, specular intensity/colour, ior). Transmission, thickness, attenuation,
// iridescence, anisotropy and dispersion are stored (Tier 2) but do not render. Maps (M10b F2b): clearcoat,
// clearcoat roughness/normal, sheen colour/roughness, specular intensity/colour render; the Tier-2 maps
// (anisotropy, iridescence, iridescence thickness, transmission, thickness) are stored only.
// Not ported: isMeshPhysicalMaterial, setValues, defines.

namespace Ravia.Three;

/// <summary>An extension of <see cref="MeshStandardMaterial"/> with advanced physically based properties (three.js <c>MeshPhysicalMaterial</c>).</summary>
public class MeshPhysicalMaterial : MeshStandardMaterial
{
    private Color _sheenColor = new(0x000000);
    private Color _specularColor = new(1, 1, 1);
    private Color _attenuationColor = new(1, 1, 1);
    private float _clearcoat;
    private float _sheen;
    private float _transmission;
    private float _iridescence;
    private float _anisotropy;
    private float _dispersion;
    private Texture? _anisotropyMap;
    private Texture? _clearcoatMap;
    private Texture? _clearcoatRoughnessMap;
    private Vector2 _clearcoatNormalScale = new(1, 1);
    private Texture? _clearcoatNormalMap;
    private Texture? _iridescenceMap;
    private Texture? _iridescenceThicknessMap;
    private Texture? _sheenColorMap;
    private Texture? _sheenRoughnessMap;
    private Texture? _transmissionMap;
    private Texture? _thicknessMap;
    private Texture? _specularIntensityMap;
    private Texture? _specularColorMap;

    /// <inheritdoc />
    public override string Type => "MeshPhysicalMaterial";

    /// <summary>Intensity of the clear coat layer, from 0 to 1 (default 0). Crossing zero bumps <see cref="Material.Version"/>, like three.js.</summary>
    public float Clearcoat
    {
        get => _clearcoat;
        set => SetFeature(ref _clearcoat, value);
    }

    /// <summary>Roughness of the clear coat layer, from 0 to 1 (default 0).</summary>
    public float ClearcoatRoughness { get; set; }

    /// <summary>Index of refraction, from 1 to 2.333 (default 1.5).</summary>
    public float Ior { get; set; } = 1.5f;

    /// <summary>Degree of reflectivity, from 0 to 1 (default 0.5); an alternative way to set <see cref="Ior"/>.</summary>
    public float Reflectivity
    {
        get => Math.Clamp(2.5f * (Ior - 1) / (Ior + 1), 0, 1);
        set => Ior = (1 + 0.4f * value) / (1 - 0.4f * value);
    }

    /// <summary>Intensity of the sheen layer, from 0 to 1 (default 0). Crossing zero bumps <see cref="Material.Version"/>.</summary>
    public float Sheen
    {
        get => _sheen;
        set => SetFeature(ref _sheen, value);
    }

    /// <summary>Roughness of the sheen layer, from 0 to 1 (default 1).</summary>
    public float SheenRoughness { get; set; } = 1;

    /// <summary>The sheen tint (default black). Returned by reference.</summary>
    public ref Color SheenColor => ref _sheenColor;

    /// <summary>Strength of the specular reflection for non-metals, from 0 to 1 (default 1).</summary>
    public float SpecularIntensity { get; set; } = 1;

    /// <summary>Tints the specular reflection at normal incidence for non-metals (default white). Returned by reference.</summary>
    public ref Color SpecularColor => ref _specularColor;

    /// <summary>Degree of transmission (Tier 2: stored, not rendered) (default 0).</summary>
    public float Transmission
    {
        get => _transmission;
        set => SetFeature(ref _transmission, value);
    }

    /// <summary>Thickness of the volume beneath the surface (Tier 2) (default 0).</summary>
    public float Thickness { get; set; }

    /// <summary>Average distance light travels in the medium (Tier 2) (default +∞).</summary>
    public float AttenuationDistance { get; set; } = float.PositiveInfinity;

    /// <summary>The colour white light turns into through absorption (Tier 2) (default white). Returned by reference.</summary>
    public ref Color AttenuationColor => ref _attenuationColor;

    /// <summary>Intensity of the iridescence layer (Tier 2) (default 0).</summary>
    public float Iridescence
    {
        get => _iridescence;
        set => SetFeature(ref _iridescence, value);
    }

    /// <summary>Index of refraction of the iridescence layer (Tier 2) (default 1.3).</summary>
    public float IridescenceIOR { get; set; } = 1.3f;

    /// <summary>Strength of the anisotropy (Tier 2) (default 0).</summary>
    public float Anisotropy
    {
        get => _anisotropy;
        set => SetFeature(ref _anisotropy, value);
    }

    /// <summary>Rotation of the anisotropy in tangent space, in radians (Tier 2) (default 0).</summary>
    public float AnisotropyRotation { get; set; }

    /// <summary>Strength of the dispersion (Tier 2) (default 0).</summary>
    public float Dispersion
    {
        get => _dispersion;
        set => SetFeature(ref _dispersion, value);
    }

    /// <summary>
    /// Anisotropy map (Tier 2: stored, not sampled) (three.js <c>anisotropyMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? AnisotropyMap
    {
        get => _anisotropyMap;
        set => SetMap(ref _anisotropyMap, value);
    }

    /// <summary>
    /// Red channel multiplies the clear coat intensity (non-colour data) (three.js <c>clearcoatMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? ClearcoatMap
    {
        get => _clearcoatMap;
        set => SetMap(ref _clearcoatMap, value);
    }

    /// <summary>
    /// Red channel multiplies the clear coat roughness (non-colour data) (three.js <c>clearcoatRoughnessMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? ClearcoatRoughnessMap
    {
        get => _clearcoatRoughnessMap;
        set => SetMap(ref _clearcoatRoughnessMap, value);
    }

    /// <summary>How much the clear coat normal map affects the clear coat layer, per axis (default (1, 1)). Returned by reference.</summary>
    public ref Vector2 ClearcoatNormalScale => ref _clearcoatNormalScale;

    /// <summary>
    /// Tangent-space normal map of the clear coat layer (non-colour data) (three.js <c>clearcoatNormalMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? ClearcoatNormalMap
    {
        get => _clearcoatNormalMap;
        set => SetMap(ref _clearcoatNormalMap, value);
    }

    /// <summary>
    /// Iridescence intensity map (Tier 2: stored, not sampled) (three.js <c>iridescenceMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? IridescenceMap
    {
        get => _iridescenceMap;
        set => SetMap(ref _iridescenceMap, value);
    }

    /// <summary>
    /// Iridescence thickness map (Tier 2: stored, not sampled) (three.js <c>iridescenceThicknessMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? IridescenceThicknessMap
    {
        get => _iridescenceThicknessMap;
        set => SetMap(ref _iridescenceThicknessMap, value);
    }

    /// <summary>
    /// RGB channels multiply the sheen colour (colour data: assign <see cref="ColorSpace.SRGB"/>) (three.js <c>sheenColorMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? SheenColorMap
    {
        get => _sheenColorMap;
        set => SetMap(ref _sheenColorMap, value);
    }

    /// <summary>
    /// Alpha channel multiplies the sheen roughness (non-colour data) (three.js <c>sheenRoughnessMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? SheenRoughnessMap
    {
        get => _sheenRoughnessMap;
        set => SetMap(ref _sheenRoughnessMap, value);
    }

    /// <summary>
    /// Transmission map (Tier 2: stored, not sampled) (three.js <c>transmissionMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? TransmissionMap
    {
        get => _transmissionMap;
        set => SetMap(ref _transmissionMap, value);
    }

    /// <summary>
    /// Thickness map (Tier 2: stored, not sampled) (three.js <c>thicknessMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? ThicknessMap
    {
        get => _thicknessMap;
        set => SetMap(ref _thicknessMap, value);
    }

    /// <summary>
    /// Alpha channel multiplies the specular intensity (non-colour data) (three.js <c>specularIntensityMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? SpecularIntensityMap
    {
        get => _specularIntensityMap;
        set => SetMap(ref _specularIntensityMap, value);
    }

    /// <summary>
    /// RGB channels multiply the specular colour (colour data: assign <see cref="ColorSpace.SRGB"/>) (three.js <c>specularColorMap</c>; default <see langword="null"/>). Copied by reference; the material never
    /// disposes it. Setting or clearing it bumps <see cref="Material.Version"/>.
    /// </summary>
    public Texture? SpecularColorMap
    {
        get => _specularColorMap;
        set => SetMap(ref _specularColorMap, value);
    }

    /// <inheritdoc />
    public override Material Copy(Material source)
    {
        base.Copy(source);
        if (source is MeshPhysicalMaterial m)
        {
            Clearcoat = m.Clearcoat;
            ClearcoatRoughness = m.ClearcoatRoughness;
            Ior = m.Ior;
            Sheen = m.Sheen;
            SheenRoughness = m.SheenRoughness;
            _sheenColor = m._sheenColor;
            SpecularIntensity = m.SpecularIntensity;
            _specularColor = m._specularColor;
            Transmission = m.Transmission;
            Thickness = m.Thickness;
            AttenuationDistance = m.AttenuationDistance;
            _attenuationColor = m._attenuationColor;
            Iridescence = m.Iridescence;
            IridescenceIOR = m.IridescenceIOR;
            Anisotropy = m.Anisotropy;
            AnisotropyRotation = m.AnisotropyRotation;
            Dispersion = m.Dispersion;
            AnisotropyMap = m.AnisotropyMap;
            ClearcoatMap = m.ClearcoatMap;
            ClearcoatRoughnessMap = m.ClearcoatRoughnessMap;
            _clearcoatNormalScale = m._clearcoatNormalScale;
            ClearcoatNormalMap = m.ClearcoatNormalMap;
            IridescenceMap = m.IridescenceMap;
            IridescenceThicknessMap = m.IridescenceThicknessMap;
            SheenColorMap = m.SheenColorMap;
            SheenRoughnessMap = m.SheenRoughnessMap;
            TransmissionMap = m.TransmissionMap;
            ThicknessMap = m.ThicknessMap;
            SpecularIntensityMap = m.SpecularIntensityMap;
            SpecularColorMap = m.SpecularColorMap;
        }

        return this;
    }

    /// <inheritdoc />
    public override MeshPhysicalMaterial Clone() => (MeshPhysicalMaterial)new MeshPhysicalMaterial().Copy(this);

    private void SetFeature(ref float field, float value)
    {
        if (field > 0 != value > 0)
        {
            NeedsUpdate = true;
        }

        field = value;
    }
}
