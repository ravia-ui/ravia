// Ported from three.js r186 (src/renderers/common/Renderer.js `_projectObject`), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan F1b B3/B4): the CPU walk only gathers visible meshes into packed draw items (world matrix, world
// bounding sphere, slots, orders, flags); the native renderer does the frustum test, clip-space z and the painter
// sorts. Only Mesh renders in F1b (Sprite/Line/Points/LOD/lights later). A Mesh's single Material ignores geometry
// groups, as r186 does for non-array materials.
using System.Diagnostics;
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    private static bool s_warnedMaterial;
    private static bool s_warnedDepth;

    /// <summary>r186 <c>_projectObject</c>: visible prunes the subtree, layers gate the object only, groups set the order.</summary>
    private void ProjectObject(Object3D obj, in Layers cameraLayers, int groupOrder)
    {
        if (!obj.Visible)
        {
            return;
        }

        if (obj.Layers.Test(cameraLayers))
        {
            if (obj is Group)
            {
                groupOrder = obj.RenderOrder;
            }
            else if (obj is Mesh mesh)
            {
                PushMesh(mesh, groupOrder);
            }
        }

        List<Object3D> children = obj.Children.Items;
        for (int i = 0; i < children.Count; i++)
        {
            ProjectObject(children[i], cameraLayers, groupOrder);
        }
    }

    private unsafe void PushMesh(Mesh mesh, int groupOrder)
    {
        Material material = mesh.Material;
        BufferGeometry geometry = mesh.Geometry;
        if (!material.Visible || !TryBuildMaterialRecord(material, out RaviaThreeMaterialRecord record))
        {
            return;
        }

        GeometrySlot geometrySlot = _tracker.GetGeometrySlot(geometry);
        if (!_tracker.PrepareGeometry(geometry, geometrySlot, _writer))
        {
            return;
        }

        MaterialSlot materialSlot = _tracker.GetMaterialSlot(material);
        record.Slot = materialSlot.Id;
        _tracker.PrepareMaterial(materialSlot, in record, _writer);

        if (geometry.BoundingSphere is null)
        {
            geometry.ComputeBoundingSphere();
        }

        ref Matrix4 world = ref mesh.MatrixWorld;
        Sphere sphere = geometry.BoundingSphere.GetValueOrDefault();
        sphere.ApplyMatrix4(world);

        RaviaThreeDrawItem* item = _writer.AddItem();
        CopyMatrix(in world, item->World);
        item->Sphere[0] = sphere.Center.X;
        item->Sphere[1] = sphere.Center.Y;
        item->Sphere[2] = sphere.Center.Z;
        item->Sphere[3] = sphere.Radius;
        item->Geometry = geometrySlot.Id;
        item->Material = materialSlot.Id;
        item->ObjectId = (uint)mesh.Id;
        item->RenderOrder = mesh.RenderOrder;
        item->GroupOrder = groupOrder;
        uint flags = 0;
        if (mesh.FrustumCulled)
        {
            flags |= ThreeAbi.ItemFrustumCulled;
        }

        if (world.Determinant() < 0)
        {
            flags |= ThreeAbi.ItemNegativeDeterminant;
        }

        item->Flags = flags;
        GeometryDrawRange range = geometry.DrawRange;
        item->DrawStart = (uint)Math.Max(range.Start, 0);
        item->DrawCount = range.Count == int.MaxValue ? ThreeAbi.DrawCountAll : (uint)Math.Max(range.Count, 0);
    }

    /// <summary>Builds the render state of a supported material (slot filled by the caller).</summary>
    private static unsafe bool TryBuildMaterialRecord(Material material, out RaviaThreeMaterialRecord record)
    {
        record = default;
        uint flags = ThreeAbi.MatVisible;
        float r = 1;
        float g = 1;
        float b = 1;
        switch (material)
        {
            case MeshBasicMaterial basic:
                record.Kind = ThreeAbi.MaterialBasic;
                r = basic.Color.R;
                g = basic.Color.G;
                b = basic.Color.B;
                flags |= basic.Wireframe ? ThreeAbi.MatWireframe : 0;
                break;
            case MeshNormalMaterial normal:
                record.Kind = ThreeAbi.MaterialNormal;
                flags |= normal.Wireframe ? ThreeAbi.MatWireframe : 0;
                flags |= normal.FlatShading ? ThreeAbi.MatFlatShading : 0;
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
            default:
                if (!s_warnedMaterial)
                {
                    s_warnedMaterial = true;
                    Debug.WriteLine("THREE.WebGPURenderer: only MeshBasicMaterial, MeshNormalMaterial and MeshDepthMaterial render; other meshes are skipped.");
                }

                return false;
        }

        record.Side = (uint)material.Side;
        flags |= material.Transparent ? ThreeAbi.MatTransparent : 0;
        flags |= material.DepthTest ? ThreeAbi.MatDepthTest : 0;
        flags |= material.DepthWrite ? ThreeAbi.MatDepthWrite : 0;
        flags |= material.VertexColors ? ThreeAbi.MatVertexColors : 0;
        record.Flags = flags;
        record.Color[0] = r;
        record.Color[1] = g;
        record.Color[2] = b;
        record.Color[3] = material.Opacity;
        record.AlphaTest = material.AlphaTest;
        record.Version = (uint)material.Version;
        return true;
    }
}
