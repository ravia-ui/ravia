// Ported from three.js r186 (src/materials/nodes/*NodeMaterial.js map wiring, src/nodes/accessors/MaterialNode.js
// normal/bump selection, src/nodes/accessors/TextureNode.js updateMatrix), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Builds the 704-B material-maps record of a drawn material (plan m10b F2b §6.3), once per frame per material: the
/// kind table mask, one entry per sampled map (texture slot, UV channel, UV matrix), and the map scalars. Each map's
/// texture is brought up to date through <see cref="ResourceTracker.PrepareTexture"/>. Allocation-free.
/// </summary>
/// <remarks>
/// As r186 a bump map is ignored when a normal map is set (<c>MaterialNode.js</c>), so it is neither sent nor uploaded.
/// Object-space normals select the shared shader's view transform using the second reserved ABI v5 word.
/// </remarks>
internal static unsafe class MaterialMapsBuilder
{
    /// <summary>
    /// Builds and (when it changed) writes the maps record of <paramref name="material"/> in material slot
    /// <paramref name="slot"/>; also counts the C# map errors of this frame.
    /// </summary>
    public static void Prepare(Material material, MaterialSlot slot, ResourceTracker tracker, DrawListWriter writer)
    {
        if (slot.MapsFrameStamp == tracker.Frame && !tracker.Capturing)
        {
            return;
        }

        slot.MapsFrameStamp = tracker.Frame;
        RaviaThreeMaterialMaps maps = default;
        maps.Material = slot.Id;
        for (int i = 0; i < ThreeAbi.MapCount; i++)
        {
            maps.Maps[i].Texture = ThreeAbi.MapNoTexture;
        }

        maps.NormalScale[0] = 1;
        maps.NormalScale[1] = 1;
        maps.ClearcoatNormalScale[0] = 1;
        maps.ClearcoatNormalScale[1] = 1;
        maps.BumpScale = 1;
        maps.DisplacementScale = 1;
        maps.AoMapIntensity = 1;
        maps.LightMapIntensity = 1;
        var b = new Builder(tracker, writer);
        switch (material)
        {
            case MeshBasicMaterial basic:
                b.Add(ref maps, ThreeAbi.MapMap, basic.Map);
                b.Add(ref maps, ThreeAbi.MapAlpha, basic.AlphaMap);
                b.Add(ref maps, ThreeAbi.MapAo, basic.AoMap);
                b.Add(ref maps, ThreeAbi.MapLight, basic.LightMap);
                if (basic.EnvMap is not null)
                {
                    b.Add(ref maps, ThreeAbi.MapSpecular, basic.SpecularMap);
                }

                maps.AoMapIntensity = basic.AoMapIntensity;
                maps.LightMapIntensity = basic.LightMapIntensity;
                break;
            case MeshLambertMaterial m:
                if (m.EnvMap is not null)
                {
                    b.Add(ref maps, ThreeAbi.MapSpecular, m.SpecularMap);
                }

                b.Common(ref maps, m.Map, m.AlphaMap, m.AoMap, m.AoMapIntensity, m.LightMap, m.LightMapIntensity, m.EmissiveMap);
                b.Surface(ref maps, m.NormalMap, m.NormalMapType, m.NormalScale, m.BumpMap, m.BumpScale);
                b.Displacement(ref maps, m.DisplacementMap, m.DisplacementScale, m.DisplacementBias);
                break;
            case MeshPhongMaterial m:
                b.Common(ref maps, m.Map, m.AlphaMap, m.AoMap, m.AoMapIntensity, m.LightMap, m.LightMapIntensity, m.EmissiveMap);
                b.Surface(ref maps, m.NormalMap, m.NormalMapType, m.NormalScale, m.BumpMap, m.BumpScale);
                b.Displacement(ref maps, m.DisplacementMap, m.DisplacementScale, m.DisplacementBias);
                b.Add(ref maps, ThreeAbi.MapSpecular, m.SpecularMap);
                break;
            case MeshToonMaterial m:
                b.Common(ref maps, m.Map, m.AlphaMap, m.AoMap, m.AoMapIntensity, m.LightMap, m.LightMapIntensity, m.EmissiveMap);
                b.Surface(ref maps, m.NormalMap, m.NormalMapType, m.NormalScale, m.BumpMap, m.BumpScale);
                b.Displacement(ref maps, m.DisplacementMap, m.DisplacementScale, m.DisplacementBias);
                b.Add(ref maps, ThreeAbi.MapGradient, m.GradientMap);
                break;
            case MeshMatcapMaterial m:
                b.Add(ref maps, ThreeAbi.MapMap, m.Map);
                b.Add(ref maps, ThreeAbi.MapAlpha, m.AlphaMap);
                b.Add(ref maps, ThreeAbi.MapMatcap, m.Matcap);
                b.Surface(ref maps, m.NormalMap, m.NormalMapType, m.NormalScale, m.BumpMap, m.BumpScale);
                b.Displacement(ref maps, m.DisplacementMap, m.DisplacementScale, m.DisplacementBias);
                break;
            case MeshStandardMaterial m:
                b.Common(ref maps, m.Map, m.AlphaMap, m.AoMap, m.AoMapIntensity, m.LightMap, m.LightMapIntensity, m.EmissiveMap);
                b.Surface(ref maps, m.NormalMap, m.NormalMapType, m.NormalScale, m.BumpMap, m.BumpScale);
                b.Displacement(ref maps, m.DisplacementMap, m.DisplacementScale, m.DisplacementBias);
                b.Add(ref maps, ThreeAbi.MapRoughness, m.RoughnessMap);
                b.Add(ref maps, ThreeAbi.MapMetalness, m.MetalnessMap);
                if (m is MeshPhysicalMaterial p)
                {
                    b.Add(ref maps, ThreeAbi.MapClearcoat, p.ClearcoatMap);
                    b.Add(ref maps, ThreeAbi.MapClearcoatRoughness, p.ClearcoatRoughnessMap);
                    b.Add(ref maps, ThreeAbi.MapClearcoatNormal, p.ClearcoatNormalMap);
                    b.Add(ref maps, ThreeAbi.MapSheenColor, p.SheenColorMap);
                    b.Add(ref maps, ThreeAbi.MapSheenRoughness, p.SheenRoughnessMap);
                    b.Add(ref maps, ThreeAbi.MapSpecularIntensity, p.SpecularIntensityMap);
                    b.Add(ref maps, ThreeAbi.MapSpecularColor, p.SpecularColorMap);
                    maps.ClearcoatNormalScale[0] = p.ClearcoatNormalScale.X;
                    maps.ClearcoatNormalScale[1] = p.ClearcoatNormalScale.Y;
                }

                break;
            case MeshDepthMaterial d:
                b.Add(ref maps, ThreeAbi.MapMap, d.Map);
                b.Add(ref maps, ThreeAbi.MapAlpha, d.AlphaMap);
                b.Displacement(ref maps, d.DisplacementMap, d.DisplacementScale, d.DisplacementBias);
                break;
            case MeshNormalMaterial n:
                b.Surface(ref maps, n.NormalMap, n.NormalMapType, n.NormalScale, n.BumpMap, n.BumpScale);
                b.Displacement(ref maps, n.DisplacementMap, n.DisplacementScale, n.DisplacementBias);
                break;
        }

        tracker.PrepareMaps(slot, in maps, writer);
    }

    /// <summary>Writes one map entry per present texture.</summary>
    private readonly ref struct Builder(ResourceTracker tracker, DrawListWriter writer)
    {
        private readonly ResourceTracker _tracker = tracker;
        private readonly DrawListWriter _writer = writer;

        public void Common(
            ref RaviaThreeMaterialMaps maps,
            Texture? map,
            Texture? alpha,
            Texture? ao,
            float aoIntensity,
            Texture? light,
            float lightIntensity,
            Texture? emissive)
        {
            Add(ref maps, ThreeAbi.MapMap, map);
            Add(ref maps, ThreeAbi.MapAlpha, alpha);
            Add(ref maps, ThreeAbi.MapAo, ao);
            Add(ref maps, ThreeAbi.MapLight, light);
            Add(ref maps, ThreeAbi.MapEmissive, emissive);
            maps.AoMapIntensity = aoIntensity;
            maps.LightMapIntensity = lightIntensity;
        }

        public void Surface(ref RaviaThreeMaterialMaps maps, Texture? normal, NormalMapType type, Vector2 scale, Texture? bump, float bumpScale)
        {
            if (normal is not null)
            {
                Add(ref maps, ThreeAbi.MapNormal, normal);
                if (type == NormalMapType.ObjectSpace && (maps.Mask & (1u << ThreeAbi.MapNormal)) != 0)
                {
                    maps.Reserved[1] = 1;
                }
            }
            else
            {
                Add(ref maps, ThreeAbi.MapBump, bump);
            }

            maps.NormalScale[0] = scale.X;
            maps.NormalScale[1] = scale.Y;
            maps.BumpScale = bumpScale;
        }

        public void Displacement(ref RaviaThreeMaterialMaps maps, Texture? map, float scale, float bias)
        {
            Add(ref maps, ThreeAbi.MapDisplacement, map);
            maps.DisplacementScale = scale;
            maps.DisplacementBias = bias;
        }

        public void Add(ref RaviaThreeMaterialMaps maps, int index, Texture? texture)
        {
            if (texture is null)
            {
                return;
            }

            if (texture.MatrixAutoUpdate)
            {
                texture.UpdateMatrix();
            }

            ref RaviaThreeMapEntry entry = ref maps.Maps[index];
            entry.Texture = _tracker.PrepareTexture(texture, _writer);
            if (entry.Texture == ThreeAbi.MapNoTexture)
            {
                return;
            }

            entry.Channel = (uint)texture.Channel;
            ref Matrix3 m = ref texture.Matrix;
            entry.UvMatrix[0] = m.Elements[0];
            entry.UvMatrix[1] = m.Elements[1];
            entry.UvMatrix[2] = m.Elements[3];
            entry.UvMatrix[3] = m.Elements[4];
            entry.UvMatrix[4] = m.Elements[6];
            entry.UvMatrix[5] = m.Elements[7];
            maps.Mask |= 1u << index;
        }
    }
}
