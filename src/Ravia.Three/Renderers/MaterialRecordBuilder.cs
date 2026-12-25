// Ported from three.js r186 (src/materials/nodes/*NodeMaterial.js parameter wiring, src/nodes/accessors/MaterialNode.js),
// MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Packs a supported material into its 192-B <see cref="RaviaThreeMaterialRecord"/> (plan m10b §6.2): the v1 header
/// plus the per-kind <c>params</c> block. Emissive is always <c>emissive × emissiveIntensity</c> (r186 MaterialNode).
/// </summary>
internal static class MaterialRecordBuilder
{
    // params indices (plan m10b §6.2)
    private const int Emissive = 0;
    private const int Specular = 4;
    private const int Shininess = 7;
    private const int Roughness = 8;
    private const int Metalness = 9;
    private const int Clearcoat = 12;
    private const int ClearcoatRoughness = 13;
    private const int Sheen = 14;
    private const int SheenRoughness = 15;
    private const int SheenColor = 16;
    private const int SpecularIntensity = 20;
    private const int SpecularColor = 21;
    private const int Ior = 24;

    private static bool s_warnedMaterial;
    private static bool s_warnedDepth;

    /// <summary>Builds the render state of a supported material (slot filled by the caller); false skips the mesh.</summary>
    public static unsafe bool TryBuild(Material material, out RaviaThreeMaterialRecord record)
    {
        record = default;
        uint flags = ThreeAbi.MatVisible;
        Color color = new(1, 1, 1);
        bool fog = false;
        switch (material)
        {
            case MeshBasicMaterial basic:
                record.Kind = ThreeAbi.MaterialBasic;
                color = basic.Color;
                flags |= basic.Wireframe ? ThreeAbi.MatWireframe : 0;
                if (basic is SdfText.SdfTextMaterial text)
                {
                    flags |= text.ColorGlyphs ? ThreeAbi.MatTextColor : ThreeAbi.MatSdf;
                }

                fog = basic.Fog;
                break;
            case MeshNormalMaterial normal:
                record.Kind = ThreeAbi.MaterialNormal;
                flags |= normal.Wireframe ? ThreeAbi.MatWireframe : 0;
                flags |= normal.FlatShading ? ThreeAbi.MatFlatShading : 0;
                fog = normal.Fog;
                break;
            case MeshDepthMaterial depth:
                if (depth.DepthPacking != DepthPacking.Basic)
                {
                    // Plan delta Q3: only BasicDepthPacking renders (r186 WebGLRenderer output).
                    if (!s_warnedDepth)
                    {
                        s_warnedDepth = true;
                        Debug.WriteLine("THREE.WebGPURenderer: MeshDepthMaterial renders only DepthPacking.Basic; meshes with other packings are skipped.");
                    }

                    return false;
                }

                record.Kind = ThreeAbi.MaterialDepth;
                record.DepthPacking = (uint)depth.DepthPacking;
                flags |= depth.Wireframe ? ThreeAbi.MatWireframe : 0;
                break;
            case MeshLambertMaterial lambert:
                record.Kind = ThreeAbi.MaterialLambert;
                color = lambert.Color;
                WriteEmissive(ref record, lambert.Emissive, lambert.EmissiveIntensity);
                flags |= Shading(lambert.Wireframe, lambert.FlatShading);
                fog = lambert.Fog;
                break;
            case MeshPhongMaterial phong:
                record.Kind = ThreeAbi.MaterialPhong;
                color = phong.Color;
                WriteEmissive(ref record, phong.Emissive, phong.EmissiveIntensity);
                WriteColor(ref record, Specular, phong.Specular);
                record.Params[Shininess] = phong.Shininess;
                flags |= Shading(phong.Wireframe, phong.FlatShading);
                fog = phong.Fog;
                break;
            case MeshPhysicalMaterial physical:
                record.Kind = ThreeAbi.MaterialPhysical;
                color = physical.Color;
                WriteStandard(ref record, physical);
                record.Params[Clearcoat] = physical.Clearcoat;
                record.Params[ClearcoatRoughness] = physical.ClearcoatRoughness;
                record.Params[Sheen] = physical.Sheen;
                record.Params[SheenRoughness] = physical.SheenRoughness;
                WriteColor(ref record, SheenColor, physical.SheenColor);
                record.Params[SpecularIntensity] = physical.SpecularIntensity;
                WriteColor(ref record, SpecularColor, physical.SpecularColor);
                record.Params[Ior] = physical.Ior;
                flags |= Shading(physical.Wireframe, physical.FlatShading);
                fog = physical.Fog;
                break;
            case MeshStandardMaterial standard:
                record.Kind = ThreeAbi.MaterialStandard;
                color = standard.Color;
                WriteStandard(ref record, standard);
                flags |= Shading(standard.Wireframe, standard.FlatShading);
                fog = standard.Fog;
                break;
            case MeshToonMaterial toon:
                record.Kind = ThreeAbi.MaterialToon;
                color = toon.Color;
                WriteEmissive(ref record, toon.Emissive, toon.EmissiveIntensity);
                flags |= toon.Wireframe ? ThreeAbi.MatWireframe : 0;
                fog = toon.Fog;
                break;
            case MeshMatcapMaterial matcap:
                record.Kind = ThreeAbi.MaterialMatcap;
                color = matcap.Color;
                flags |= Shading(matcap.Wireframe, matcap.FlatShading);
                fog = matcap.Fog;
                break;
            default:
                if (!s_warnedMaterial)
                {
                    s_warnedMaterial = true;
                    Debug.WriteLine($"THREE.WebGPURenderer: {material.Type} does not render yet; meshes using it are skipped.");
                }

                return false;
        }

        record.Side = (uint)material.Side;
        flags |= material.Transparent ? ThreeAbi.MatTransparent : 0;
        flags |= material.DepthTest ? ThreeAbi.MatDepthTest : 0;
        flags |= material.DepthWrite ? ThreeAbi.MatDepthWrite : 0;
        flags |= material.VertexColors ? ThreeAbi.MatVertexColors : 0;
        flags |= fog ? ThreeAbi.MatFog : 0;
        record.Flags = flags;
        record.Color[0] = color.R;
        record.Color[1] = color.G;
        record.Color[2] = color.B;
        record.Color[3] = material.Opacity;
        record.AlphaTest = material.AlphaTest;
        record.Version = (uint)material.Version;
        return true;
    }

    private static uint Shading(bool wireframe, bool flatShading) =>
        (wireframe ? ThreeAbi.MatWireframe : 0) | (flatShading ? ThreeAbi.MatFlatShading : 0);

    private static void WriteStandard(ref RaviaThreeMaterialRecord record, MeshStandardMaterial m)
    {
        WriteEmissive(ref record, m.Emissive, m.EmissiveIntensity);
        unsafe
        {
            record.Params[Roughness] = m.Roughness;
            record.Params[Metalness] = m.Metalness;
        }
    }

    private static void WriteEmissive(ref RaviaThreeMaterialRecord record, in Color emissive, float intensity)
    {
        unsafe
        {
            record.Params[Emissive] = emissive.R * intensity;
            record.Params[Emissive + 1] = emissive.G * intensity;
            record.Params[Emissive + 2] = emissive.B * intensity;
        }
    }

    private static void WriteColor(ref RaviaThreeMaterialRecord record, int index, in Color color)
    {
        unsafe
        {
            record.Params[index] = color.R;
            record.Params[index + 1] = color.G;
            record.Params[index + 2] = color.B;
        }
    }
}
