namespace Ravia.Three.Addons.Loaders;

/// <summary>glTF material defaults differ from the Three constructors, notably metallic and wrapping.</summary>
internal sealed class GltfMaterials
{
    private readonly GltfResourceSet _set;
    private readonly Material _fallback;
    private readonly Dictionary<(int Id, bool Color, int Skipped), Material> _variants = [];

    internal GltfMaterials(GltfResourceSet set)
    {
        _set = set;
        var items = set.Document.Layout.Root["materials"];
        set.Charge(1024 + items.Count * 2048L);
        _fallback = new MeshStandardMaterial { Metalness = 1 };
        set.OwnedMaterials.Add(_fallback);
        set.Materials = new Material[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            var material = Read(items[i]);
            set.Materials[i] = material;
            set.OwnedMaterials.Add(material);
        }
    }

    internal static Color ColorValue(GltfMetadata array, Color fallback) => array.Exists
        ? new Color(array[0].Float(), array[1].Float(), array[2].Float()) : fallback;

    private Material Read(GltfMetadata item)
    {
        var ext = item["extensions"];
        var pbr = item["pbrMetallicRoughness"];
        var factor = pbr["baseColorFactor"];
        var white = new Color(1f, 1f, 1f);
        Color color = ColorValue(factor, white);
        var textures = _set.Images!;
        Texture? map = textures.View(pbr["baseColorTexture"], true);
        Material result;
        if (ext["KHR_materials_unlit"].Exists)
        {
            var basic = new MeshBasicMaterial { Map = map };
            basic.Color = color;
            result = basic;
        }
        else
        {
            bool physical = ext["KHR_materials_clearcoat"].Exists || ext["KHR_materials_sheen"].Exists ||
                ext["KHR_materials_ior"].Exists || ext["KHR_materials_specular"].Exists ||
                ext["KHR_materials_transmission"].Exists || ext["KHR_materials_volume"].Exists;
            MeshStandardMaterial m = physical ? new MeshPhysicalMaterial() : new MeshStandardMaterial();
            result = m;
            m.Color = color;
            m.Map = map;
            m.Metalness = pbr["metallicFactor"].Float(1);
            m.Roughness = pbr["roughnessFactor"].Float(1);
            m.MetalnessMap = m.RoughnessMap = textures.View(pbr["metallicRoughnessTexture"], false);
            m.NormalMap = textures.View(item["normalTexture"], false);
            float scale = item["normalTexture"]["scale"].Float(1);
            // The renderer derives the tangents from the texture coordinates. In glTF v points down, so the derived bitangent
            // does too, and y changes its sign (r186 GLTFLoader.assignFinalMaterial, "derivative-tangents").
            m.NormalScale.Set(scale, -scale);
            m.AoMap = textures.View(item["occlusionTexture"], false);
            m.AoMapIntensity = item["occlusionTexture"]["strength"].Float(1);
            m.Emissive = ColorValue(item["emissiveFactor"], new Color(0, 0, 0));
            m.EmissiveMap = textures.View(item["emissiveTexture"], true);
            m.EmissiveIntensity = ext["KHR_materials_emissive_strength"]["emissiveStrength"].Float(1);
            if (m is MeshPhysicalMaterial p)
            {
                var coat = ext["KHR_materials_clearcoat"];
                p.Clearcoat = coat["clearcoatFactor"].Float();
                p.ClearcoatRoughness = coat["clearcoatRoughnessFactor"].Float();
                p.ClearcoatMap = textures.View(coat["clearcoatTexture"], false);
                p.ClearcoatRoughnessMap = textures.View(coat["clearcoatRoughnessTexture"], false);
                p.ClearcoatNormalMap = textures.View(coat["clearcoatNormalTexture"], false);
                float normal = coat["clearcoatNormalTexture"]["scale"].Float(1);
                p.ClearcoatNormalScale.Set(normal, -normal); // as above
                var sheen = ext["KHR_materials_sheen"];
                p.Sheen = sheen.Exists ? 1 : 0;
                p.SheenColor = ColorValue(sheen["sheenColorFactor"], new Color(0, 0, 0));
                p.SheenRoughness = sheen["sheenRoughnessFactor"].Float();
                p.SheenColorMap = textures.View(sheen["sheenColorTexture"], true);
                p.SheenRoughnessMap = textures.View(sheen["sheenRoughnessTexture"], false);
                p.Ior = ext["KHR_materials_ior"]["ior"].Float(1.5f);
                var spec = ext["KHR_materials_specular"];
                p.SpecularIntensity = spec["specularFactor"].Float(1);
                p.SpecularColor = ColorValue(spec["specularColorFactor"], white);
                p.SpecularIntensityMap = textures.View(spec["specularTexture"], false);
                p.SpecularColorMap = textures.View(spec["specularColorTexture"], true);
                var transmission = ext["KHR_materials_transmission"];
                var volume = ext["KHR_materials_volume"];
                p.Transmission = transmission["transmissionFactor"].Float();
                p.TransmissionMap = textures.View(transmission["transmissionTexture"], false);
                p.Thickness = volume["thicknessFactor"].Float();
                p.ThicknessMap = textures.View(volume["thicknessTexture"], false);
                p.AttenuationDistance = volume["attenuationDistance"].Float(float.PositiveInfinity);
                p.AttenuationColor = ColorValue(volume["attenuationColor"], white);
            }
        }

        result.Name = item["name"].Text();
        result.Side = item["doubleSided"].Flag() ? Side.Double : Side.Front;
        string mode = item["alphaMode"].Text("OPAQUE");
        if (mode is not ("BLEND" or "MASK" or "OPAQUE")) throw GltfMetadata.Invalid();
        result.Transparent = mode == "BLEND";
        result.DepthWrite = !result.Transparent;
        result.AlphaTest = mode == "MASK" ? item["alphaCutoff"].Float(0.5f) : 0;
        result.Opacity = mode == "OPAQUE" || !factor.Exists ? 1 : factor[3].Float();
        return result;
    }

    internal Material Resolve(GltfMetadata p, int mesh, int primitive)
    {
        int id = p["material"].Int();
        var m = id < 0 ? _fallback : _set.Materials[id];
        var attrs = p["attributes"];
        bool colored = attrs["COLOR_0"].Exists;
        bool uv0 = attrs["TEXCOORD_0"].Exists;
        bool uv1 = attrs["TEXCOORD_1"].Exists;
        int skipped = 0, used = 0;

        // Visit the sampled slots in reverse native material_maps::DROP_ORDER.
        // Leave the source material intact for inspection and other primitives.
        void Check(Texture? texture, int slot, string semantic, bool derivative = false)
        {
            if (texture is null) return;
            int channel = texture.Channel;
            if (!(channel == 0 ? uv0 : channel == 1 && uv1))
            {
                skipped |= 1 << slot;
                Warn(mesh, primitive, $"{semantic} skipped because TEXCOORD_{channel} is absent or unsupported");
            }
            else if (++used > 11)
            {
                skipped |= 1 << slot;
                Warn(mesh, primitive, $"{semantic} skipped at the 11-map fragment limit");
            }
            else if (derivative) Warn(mesh, primitive, $"{semantic} uses derivative tangents");
        }

        if (m is MeshBasicMaterial basic) Check(basic.Map, 0, "baseColorTexture");
        if (m is MeshStandardMaterial standard)
        {
            Check(standard.Map, 0, "baseColorTexture");
            Check(standard.NormalMap, 1, "normalTexture", true);
            Check(standard.RoughnessMap, 2, "metallicRoughnessTexture roughness");
            Check(standard.MetalnessMap, 3, "metallicRoughnessTexture metalness");
            Check(standard.AoMap, 4, "occlusionTexture");
            Check(standard.EmissiveMap, 5, "emissiveTexture");
        }

        if (m is MeshPhysicalMaterial physical)
        {
            Check(physical.ClearcoatMap, 6, "clearcoatTexture");
            Check(physical.ClearcoatRoughnessMap, 7, "clearcoatRoughnessTexture");
            Check(physical.ClearcoatNormalMap, 8, "clearcoatNormalTexture", true);
            Check(physical.SpecularIntensityMap, 9, "specularTexture");
            Check(physical.SpecularColorMap, 10, "specularColorTexture");
            Check(physical.SheenColorMap, 11, "sheenColorTexture");
            Check(physical.SheenRoughnessMap, 12, "sheenRoughnessTexture");
            if (physical.Transmission > 0 || physical.TransmissionMap is not null)
                Warn(mesh, primitive, "transmission and transmissionTexture are preserved as material data");
            if (physical.Thickness > 0 || physical.ThicknessMap is not null)
                Warn(mesh, primitive, "volume and thicknessTexture are preserved as material data");
        }

        if (!colored && skipped == 0) return m;
        var key = (id, colored, skipped);
        if (_variants.TryGetValue(key, out var cached)) return cached;
        _set.Charge(2048);
        var clone = m.Clone();
        clone.VertexColors = colored;
        _set.OwnedMaterials.Add(clone);
        if (clone is MeshBasicMaterial unlit && Skip(0)) unlit.Map = null;
        if (clone is MeshStandardMaterial lit)
        {
            if (Skip(0)) lit.Map = null;
            if (Skip(1)) lit.NormalMap = null;
            if (Skip(2)) lit.RoughnessMap = null;
            if (Skip(3)) lit.MetalnessMap = null;
            if (Skip(4)) lit.AoMap = null;
            if (Skip(5)) lit.EmissiveMap = null;
        }

        if (clone is MeshPhysicalMaterial layered)
        {
            if (Skip(6)) layered.ClearcoatMap = null;
            if (Skip(7)) layered.ClearcoatRoughnessMap = null;
            if (Skip(8)) layered.ClearcoatNormalMap = null;
            if (Skip(9)) layered.SpecularIntensityMap = null;
            if (Skip(10)) layered.SpecularColorMap = null;
            if (Skip(11)) layered.SheenColorMap = null;
            if (Skip(12)) layered.SheenRoughnessMap = null;
        }

        _variants.Add(key, clone);
        return clone;

        bool Skip(int slot) => (skipped & (1 << slot)) != 0;
    }

    private void Warn(int mesh, int primitive, string message)
    {
        _set.Charge(256 + 2L * message.Length);
        _set.Warnings.Add($"Mesh {mesh} primitive {primitive}: {message}.");
    }
}
