// Ported from three.js r186 (src/renderers/common/Renderer.js `_projectObject`), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan F1b B3/B4): the CPU walk only gathers visible meshes into packed draw items (world matrix, world
// bounding sphere, slots, orders, flags); the native renderer does the frustum test, clip-space z and the painter
// sorts. Lights are collected as packed light records (plan m10b A4). Sprite/Line/Points/LOD come later. A Mesh's single Material ignores geometry
// groups, as r186 does for non-array materials.
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{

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
            else if (obj is Light light)
            {
                PushLight(light);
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
        if (!material.Visible || !MaterialRecordBuilder.TryBuild(material, out RaviaThreeMaterialRecord record))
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
        MaterialMapsBuilder.Prepare(material, materialSlot, _tracker, _writer);
        WriteEnvironment(material, materialSlot.Id);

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

        item->Flags = flags | (mesh.CastShadow ? 4u : 0u) | (mesh.ReceiveShadow ? 8u : 0u);
        GeometryDrawRange range = geometry.DrawRange;
        item->DrawStart = (uint)Math.Max(range.Start, 0);
        item->DrawCount = range.Count == int.MaxValue ? ThreeAbi.DrawCountAll : (uint)Math.Max(range.Count, 0);
    }

    /// <summary>
    /// r186 <c>renderList.pushLight</c>: writes one <see cref="RaviaThreeLight"/> (plan m10b §6.3). Positions and directions
    /// come from <c>matrixWorld</c> (targets are read as-is, as in r186); native applies the 128-light cap and view space.
    /// </summary>
    private unsafe void PushLight(Light light)
    {
        if (light is not (AmbientLight or HemisphereLight or DirectionalLight or PointLight or SpotLight))
        {
            // Other Light subclasses (e.g. a future RectAreaLight) contribute nothing yet.
            return;
        }

        RaviaThreeLight* rec = _writer.AddLight();
        rec->Shadow = -1;
        float intensity = light.Intensity;
        rec->Color[0] = light.Color.R * intensity;
        rec->Color[1] = light.Color.G * intensity;
        rec->Color[2] = light.Color.B * intensity;
        Vector3 world = default;
        world.SetFromMatrixPosition(light.MatrixWorld);
        switch (light)
        {
            case AmbientLight:
                rec->Kind = ThreeAbi.LightAmbient;
                break;
            case HemisphereLight hemisphere:
                rec->Kind = ThreeAbi.LightHemisphere;
                WriteDirection(rec, world);
                rec->Ground[0] = hemisphere.GroundColor.R * intensity;
                rec->Ground[1] = hemisphere.GroundColor.G * intensity;
                rec->Ground[2] = hemisphere.GroundColor.B * intensity;
                break;
            case DirectionalLight directional:
                rec->Kind = ThreeAbi.LightDirectional;
                WriteDirection(rec, TowardsLight(world, directional.Target));
                break;
            case PointLight point:
                rec->Kind = ThreeAbi.LightPoint;
                WritePosition(rec, world, point.Distance);
                rec->Direction[3] = point.Decay;
                break;
            default:
                SpotLight spot = (SpotLight)light;
                rec->Kind = ThreeAbi.LightSpot;
                WritePosition(rec, world, spot.Distance);
                WriteDirection(rec, TowardsLight(world, spot.Target));
                rec->Direction[3] = spot.Decay;
                rec->Cone[0] = MathF.Cos(spot.Angle);
                rec->Cone[1] = MathF.Cos(spot.Angle * (1 - spot.Penumbra));
                break;
        }

        if (_scope == 0) CollectShadow(light, rec, world);
    }

    private static Vector3 TowardsLight(in Vector3 world, Object3D target)
    {
        Vector3 t = default;
        t.SetFromMatrixPosition(target.MatrixWorld);
        Vector3 d = world;
        d.Sub(t);
        return d;
    }

    private static unsafe void WriteDirection(RaviaThreeLight* rec, Vector3 direction)
    {
        // A zero vector stays zero (three.js Vector3.normalize); native skips it like r186's NaN.
        direction.Normalize();
        rec->Direction[0] = direction.X;
        rec->Direction[1] = direction.Y;
        rec->Direction[2] = direction.Z;
    }

    private static unsafe void WritePosition(RaviaThreeLight* rec, in Vector3 world, float distance)
    {
        rec->Position[0] = world.X;
        rec->Position[1] = world.Y;
        rec->Position[2] = world.Z;
        rec->Position[3] = distance;
    }
}
