using System.Runtime.CompilerServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    private readonly ConditionalWeakTable<Texture, EnvironmentSource> _filtered = new();
    private readonly List<EnvironmentSource> _preload = [];
    private readonly List<EnvironmentSource> _scheduled = [];
    private readonly HashSet<uint> _environmentMaterials = [];
    private Scene? _scopeScene;
    private uint _scope;

    /// <summary>Drawn last, over <see cref="HelperScene"/> only, and invisible to everything that reads that scene.</summary>
    internal Object3D? HelperRoot { get; set; }

    internal Object3D? HelperScene { get; set; }

    internal void QueueEnvironment(EnvironmentSource source)
    {
        if (_preload.Contains(source)) return;
        _preload.Add(source);
        if (View?.FrameLoop != FrameLoop.Never) RequestRedraw();
    }

    internal void CancelEnvironment(EnvironmentSource source) => _preload.Remove(source);

    private void ProjectScene(Object3D scene, in Layers layers)
    {
        try
        {
            _scope = 0;
            _scopeScene = scene as Scene;
            _environmentMaterials.Clear();
            // Canvas callbacks may prepare or cancel another target. New work starts next frame.
            _scheduled.AddRange(_preload);
            foreach (EnvironmentSource target in _scheduled)
                if (!target.IsDisposed) _tracker.PrepareTexture(target, _writer);
            WriteSky();
            ProjectObject(scene, layers, 0);

            // Before the bakes, whose captures count the items they add themselves.
            if (HelperRoot != null && ReferenceEquals(scene, HelperScene)) ProjectObject(HelperRoot, layers, int.MaxValue);
            _tracker.WriteBakes(this, _writer);
        }
        finally
        {
            _scheduled.Clear();
            _scopeScene = null;
            _scope = 0;
        }
    }

    internal unsafe void WriteCapture(EnvironmentSource source, uint ordinal)
    {
        Scene scene = source.Scene!;
        _scopeScene = scene;
        _scope = ordinal;
        _environmentMaterials.Clear();
        if (scene.MatrixWorldAutoUpdate) scene.UpdateMatrixWorld();
        RaviaThreeEnvironmentRecord row = new() { Kind = 5, Slot = ordinal, A = (uint)_writer.ItemCount, C = (uint)_writer.LightCount };
        row.P[0] = source.Position.X;
        row.P[1] = source.Position.Y;
        row.P[2] = source.Position.Z;
        row.P[3] = source.Near;
        row.P[4] = source.Far;
        row.P[5] = source.Sigma;
        WriteClear(scene, row.P + 6, out _);
        RaviaThreeFrameDesc fog = default;
        WriteFog(scene, ref fog);
        row.Flags = fog.FogKind;
        for (int i = 0; i < 3; i++)
        {
            row.P[10 + i] = fog.FogColor[i];
            row.P[13 + i] = fog.FogParams[i];
        }
        WriteSky();
        ProjectObject(scene, new Layers(), 0);
        row.B = (uint)_writer.ItemCount - row.A;
        row.D = (uint)_writer.LightCount - row.C;
        _writer.AddEnvironment(row);
    }

    private uint ResolveEnvironment(Texture texture, bool filter, out uint mapping)
    {
        if (filter && texture.Mapping != ThreeConstants.CubeUVReflectionMapping)
        {
            if (!_filtered.TryGetValue(texture, out EnvironmentSource? result))
            {
                result = new(this, texture);
                _filtered.Add(texture, result);
            }
            texture = result;
        }
        mapping = (uint)texture.Mapping;
        return texture is CubeTexture cube ? _tracker.PrepareCube(cube, _writer) : _tracker.PrepareTexture(texture, _writer);
    }

    private unsafe bool Rotate(ref RaviaThreeEnvironmentRecord row, Euler angles)
    {
        Quaternion q = new();
        q.SetFromEuler(angles).Invert();
        if (!float.IsFinite(q.X + q.Y + q.Z + q.W + row.P[4] + row.P[5]))
        {
            _tracker.FrameErrors++;
            return false;
        }
        row.P[0] = q.X;
        row.P[1] = q.Y;
        row.P[2] = q.Z;
        row.P[3] = q.W;
        return true;
    }

    private bool ValidBinding(Texture texture, bool background)
    {
        bool valid = texture.Mapping switch
        {
            300 => background && texture is not (CubeTexture or EnvironmentSource),
            301 or 302 => texture is CubeTexture,
            303 or 304 => texture is not (CubeTexture or EnvironmentSource),
            306 => texture is EnvironmentSource || (texture is not CubeTexture &&
                (texture.Width == 0 || (texture.Height >= 64 && System.Numerics.BitOperations.IsPow2(texture.Height)
                && texture.Width == 3 * Math.Max(112, texture.Height / 4)))),
            _ => false
        };
        if (!valid) _tracker.FrameErrors++;
        return valid;
    }

    private unsafe void WriteSky()
    {
        if (_scopeScene is not { Background: { Texture: { } texture } } scene) return;
        if (!ValidBinding(texture, true)) return;
        RaviaThreeEnvironmentRecord row = new() { Kind = 1, A = _scope };
        row.P[4] = scene.BackgroundIntensity;
        row.P[5] = texture.Mapping == 300 ? 0 : Math.Clamp(scene.BackgroundBlurriness, 0, 1);
        if (!Rotate(ref row, scene.BackgroundRotation)) return;
        row.Slot = ResolveEnvironment(texture, row.P[5] > 0, out row.Source);
        if (row.Source == 300)
        {
            if (texture.MatrixAutoUpdate) texture.UpdateMatrix();
            for (int i = 0; i < 6; i++)
            {
                float value = texture.Matrix.Elements[i / 2 * 3 + i % 2];
                if (!float.IsFinite(value))
                {
                    _tracker.FrameErrors++;
                    return;
                }
                row.P[6 + i] = value;
            }
        }
        _writer.AddEnvironment(row);
    }

    private unsafe void WriteEnvironment(Material material, uint slot)
    {
        Texture? texture;
        Euler rotation;
        float gain, ratio = 0;
        int combine = 0;
        bool filter = false;
        switch (material)
        {
            case MeshStandardMaterial m:
                texture = m.EnvMap ?? _scopeScene?.Environment;
                if (texture is null) return;
                rotation = m.EnvMap is null ? _scopeScene!.EnvironmentRotation : m.EnvMapRotation;
                gain = m.EnvMap is null ? _scopeScene!.EnvironmentIntensity : m.EnvMapIntensity;
                filter = true;
                break;
            case MeshBasicMaterial m:
                (texture, rotation, gain, ratio, combine) = (m.EnvMap, m.EnvMapRotation, m.Reflectivity, m.RefractionRatio, m.Combine);
                break;
            case MeshLambertMaterial m:
                (texture, rotation, gain, ratio, combine) = (m.EnvMap, m.EnvMapRotation, m.Reflectivity, m.RefractionRatio, m.Combine);
                break;
            case MeshPhongMaterial m:
                (texture, rotation, gain, ratio, combine) = (m.EnvMap, m.EnvMapRotation, m.Reflectivity, m.RefractionRatio, m.Combine);
                break;
            default: return;
        }
        if (texture is null || !_environmentMaterials.Add(slot)) return;
        if (!ValidBinding(texture, false)) return;
        if ((uint)combine > 2)
        {
            _tracker.FrameErrors++;
            return;
        }
        RaviaThreeEnvironmentRecord row = new() { Kind = 2, Slot = slot, A = (uint)combine, B = _scope };
        row.P[4] = gain;
        row.P[5] = ratio;
        if (!Rotate(ref row, rotation)) return;
        row.Source = ResolveEnvironment(texture, filter, out row.Flags);
        _writer.AddEnvironment(row);
    }
}
