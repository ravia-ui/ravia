// Ported from three.js r186 (LightShadow, SpotLightShadow and PointShadowNode), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    private readonly uint[] _projectors = new uint[4];
    private int _projectorCount;
    private int _acceptedLights;
    private uint _shadowMode;

    /// <summary>Options for rendering shadow maps. Disabled by default.</summary>
    public ShadowMapSettings ShadowMap { get; } = new();

    private unsafe void RefreshRenderInfo()
    {
        RaviaThreeInfo info = default;
        if (_native?.QueryInfo(&info) == ThreeNativeStatus.Ok)
        {
            ApplyState(in info);
        }
    }

    private static uint Dimension(float size) =>
        size is >= 1 and <= 16384 && float.IsInteger(size) ? (uint)size : 0;

    private static unsafe bool ValidLight(RaviaThreeLight* light, Camera camera)
    {
        foreach (float component in new ReadOnlySpan<float>(light->Color, 20))
        {
            if (!float.IsFinite(component)) return false;
        }

        if (light->Kind == ThreeAbi.LightPoint) return true;
        Vector3 direction = new(light->Direction[0], light->Direction[1], light->Direction[2]);
        if (light->Kind != ThreeAbi.LightHemisphere) direction.TransformDirection(camera.MatrixWorldInverse);
        return direction.LengthSq() > 0 && float.IsFinite(direction.LengthSq());
    }

    private unsafe void CollectShadow(Light light, RaviaThreeLight* record, in Vector3 world)
    {
        if (light is AmbientLight) return;
        LightShadow? shadow = light switch
        {
            DirectionalLight d => d.Shadow,
            SpotLight s => s.Shadow,
            PointLight p => p.Shadow,
            _ => null,
        };
        Texture? map = (light as SpotLight)?.Map;
        bool depth = _shadowMode != 0 && light.CastShadow && shadow is not null;
        bool valid = _acceptedLights < 128 && ValidLight(record, _lastCamera!);
        if (shadow is not null && (depth || map is not null))
        {
            record->Flags = (depth ? 1u : 0u) | (map is null ? 0u : 2u);
            record->Shadow = _writer.ShadowCount;
            RaviaThreeShadow* item = _writer.AddShadow();
            *item = default;
            item->LightIndex = (uint)(_writer.LightCount - 1);
            item->MapSlot = map is null ? uint.MaxValue : _tracker.GetTextureSlot(map).Id;
            item->Width = Dimension(shadow.MapSize.X);
            item->Height = light is PointLight ? item->Width : Dimension(shadow.MapSize.Y);
            item->Bias = shadow.Bias;
            item->NormalBias = shadow.NormalBias;
            item->Radius = shadow.Radius;
            item->Intensity = shadow.Intensity;
            item->BlurSamples = shadow.BlurSamples is >= 1 and <= 64 ? (uint)shadow.BlurSamples : 0;
            uint mask = shadow.Camera.Layers.Mask;
            if ((mask & ~1u) != 0 && mask != _lastCamera!.Layers.Mask) Info.Render.Errors++;
            valid &= WriteProjection(shadow, light, world, item);
            valid &= item->BlurSamples > 0 && shadow.Radius is >= 0 and <= 64 &&
                shadow.Intensity is >= 0 and <= 1 && float.IsFinite(shadow.Bias) && float.IsFinite(shadow.NormalBias);
            if (map is not null)
            {
                uint slot = item->MapSlot;
                valid &= slot < (1u << 20);
                if (valid && _projectorCount < _projectors.Length && !_projectors.AsSpan(0, _projectorCount).Contains(slot))
                {
                    _projectors[_projectorCount++] = slot;
                    _tracker.PrepareTexture(map, _writer);
                }
            }
        }

        if (valid) _acceptedLights++;
    }

    private static unsafe bool WriteProjection(LightShadow shadow, Light light, in Vector3 world, RaviaThreeShadow* item)
    {
        Camera camera = shadow.Camera;
        float range = light switch { PointLight p => p.Distance, SpotLight s => s.Distance, _ => 0 };
        item->Near = shadow.Near;
        item->Far = range > 0 ? range : shadow.Far;
        if (item->Width == 0 || item->Height == 0 || !(item->Far > item->Near) ||
            !float.IsFinite(item->Far) || item->Near < 0 || (camera is PerspectiveCamera && item->Near == 0))
        {
            return false;
        }

        camera.CoordinateSystem = CoordinateSystem.WebGPU;
        shadow.Far = item->Far;
        Vector3 target = default;
        switch (light)
        {
            case SpotLight spot:
                PerspectiveCamera c = spot.Shadow.Camera;
                float fov = 2 * spot.Angle * spot.Shadow.Focus * MathUtils.RAD2DEG;
                float aspect = item->Width / (float)item->Height * spot.Shadow.Aspect;
                if (!(fov is > 0 and < 180 && aspect > 0 && float.IsFinite(aspect))) return false;
                c.Fov = fov;
                c.Aspect = aspect;
                c.UpdateProjectionMatrix();
                target.SetFromMatrixPosition(spot.Target.MatrixWorld);
                break;
            case PointLight point:
                PerspectiveCamera cube = point.Shadow.Camera;
                cube.Fov = 90;
                cube.Aspect = cube.Zoom = 1;
                cube.View = null;
                cube.FilmOffset = 0;
                cube.UpdateProjectionMatrix();
                break;
            case DirectionalLight sun:
                sun.Shadow.Camera.UpdateProjectionMatrix();
                target.SetFromMatrixPosition(sun.Target.MatrixWorld);
                break;
        }

        camera.Position.Copy(world);
        int faces = light is PointLight ? 6 : 1;
        for (int face = 0; face < faces; face++)
        {
            if (faces == 6)
            {
                Vector3 axis = face switch
                {
                    0 => new(1, 0, 0),
                    1 => new(-1, 0, 0),
                    2 => new(0, -1, 0),
                    3 => new(0, 1, 0),
                    4 => new(0, 0, 1),
                    _ => new(0, 0, -1),
                };
                camera.Up.Set(0, axis.Y == 0 ? -1 : 0, axis.Y);
                target.Copy(world).Add(axis);
            }

            camera.LookAt(target);
            camera.UpdateMatrixWorld();
            Matrix4 vp = default;
            vp.MultiplyMatrices(camera.ProjectionMatrix, camera.MatrixWorldInverse);
            float* output = item->Matrices + face * 16;
            CopyMatrix(in vp, output);
            if (!Invertible(output)) return false;
        }

        item->FaceCount = (uint)faces;
        return true;
    }

    // Mirror shadow_abi::inverse before charging one of the four projector slots.
    private static unsafe bool Invertible(float* matrix)
    {
        Span<double> a = stackalloc double[16];
        Span<double> b = stackalloc double[16];
        b.Clear();
        double scale = 0;
        for (int i = 0; i < 16; i++)
        {
            if (!float.IsFinite(matrix[i])) return false;
            a[i] = matrix[i];
            scale = Math.Max(scale, Math.Abs(a[i]));
            if (i % 5 == 0) b[i] = 1;
        }

        for (int i = 0; i < 4; i++)
        {
            int row = i * 4;
            int pivot = row;
            for (int j = row + 4; j < 16; j += 4)
                if (Math.Abs(a[j + i]) > Math.Abs(a[pivot + i])) pivot = j;
            double divisor = a[pivot + i];
            if (Math.Abs(divisor) <= scale * 16 * 2.2204460492503131e-16) return false;
            for (int k = 0; k < 4; k++)
            {
                (a[row + k], a[pivot + k]) = (a[pivot + k], a[row + k]);
                (b[row + k], b[pivot + k]) = (b[pivot + k], b[row + k]);
                a[row + k] /= divisor;
                b[row + k] /= divisor;
            }

            for (int j = 0; j < 16; j += 4)
            {
                if (j == row) continue;
                double factor = a[j + i];
                for (int k = 0; k < 4; k++)
                {
                    a[j + k] -= factor * a[row + k];
                    b[j + k] -= factor * b[row + k];
                }
            }
        }

        foreach (double value in b)
            if (!float.IsFinite((float)value)) return false;
        return true;
    }
}
