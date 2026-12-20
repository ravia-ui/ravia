namespace Ravia.Three.Addons.Loaders;

/// <summary>Source joint indices and column-major inverse bind transforms.</summary>
public sealed record GltfSkin(string Name, IReadOnlyList<int> Joints,
    IReadOnlyList<Matrix4> InverseBindMatrices, int Skeleton);

/// <summary>Runtime links for one instance of a primitive. Null joints are outside this root.</summary>
public sealed class GltfBindings
{
    internal GltfBindings(int skin, Object3D?[] joints, float[] weights)
    {
        Skin = skin;
        Joints = Array.AsReadOnly(joints);
        Weights = weights;
    }

    /// <summary>Source skin index, or −1.</summary>
    public int Skin { get; }
    /// <summary>Joint objects in skin order.</summary>
    public IReadOnlyList<Object3D?> Joints { get; }
    /// <summary>Initial morph weights with per-node overrides, independently mutable on clones.</summary>
    public float[] Weights { get; }

    internal GltfBindings Copy(Dictionary<Object3D, Object3D>? map = null)
    {
        var joints = new Object3D?[Joints.Count];
        for (int i = 0; i < joints.Length; i++)
        {
            if (Joints[i] is { } joint) joints[i] = map is null ? joint : map.GetValueOrDefault(joint);
        }

        return new GltfBindings(Skin, joints, (float[])Weights.Clone());
    }
}
