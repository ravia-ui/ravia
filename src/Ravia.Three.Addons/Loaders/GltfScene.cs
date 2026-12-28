using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>A separately owned glTF root. Dispose each clone after removing it from its host.</summary>
public sealed class GltfScene : Group, IDisposable, ICloneLeaseRoot
{
    private readonly GltfResourceSet _resources;
    private long _charge;

    private GltfScene(GltfResourceSet resources, long bytes)
    {
        _resources = resources;
        _charge = bytes;
    }

    internal static GltfScene Create(GltfResourceSet set)
    {
        GltfResourceSet.Acquire(1024);
        try
        {
            var root = new GltfScene(set, 1024);
            set.Retain();
            return root;
        }
        catch
        {
            GltfResourceSet.Return(1024);
            throw;
        }
    }

    /// <summary>Diagnostics for links outside the hierarchy at clone time.</summary>
    public IReadOnlyList<string> CloneWarnings { get; private set; } = Array.Empty<string>();

    internal void Charge(long bytes)
    {
        GltfResourceSet.Acquire(bytes);
        _charge += bytes;
    }

    /// <summary>Copies the hierarchy and remaps targets and joints. A shallow clone owns just the root.</summary>
    public override GltfScene Clone(bool recursive = true)
    {
        ObjectDisposedException.ThrowIf(_charge == 0, this);
        GltfScene copy = Create(_resources);
        try
        {
            copy.Copy(this, false);
            if (!recursive) return copy;
            copy.Charge(512);
            var map = new Dictionary<Object3D, Object3D>(ReferenceEqualityComparer.Instance) { [this] = copy };
            bool externalTarget = false, externalJoint = false;
            CopyChildren(this, copy, copy, map, ref externalTarget);
            foreach (var (original, clone) in map)
            {
                if (original is GltfMesh mesh && clone is GltfMesh result)
                {
                    foreach (var joint in mesh.Bindings.Joints)
                        if (joint is not null && !map.ContainsKey(joint)) externalJoint = true;
                    result.Bindings = mesh.Bindings.Copy(map);
                }
                else if (original is DirectionalLight sun && clone is DirectionalLight newSun &&
                    map.TryGetValue(sun.Target, out var sunTarget)) newSun.Target = sunTarget;
                else if (original is SpotLight spot && clone is SpotLight newSpot &&
                    map.TryGetValue(spot.Target, out var spotTarget)) newSpot.Target = spotTarget;
            }

            if (externalTarget || externalJoint)
            {
                copy.Charge(256);
                var warnings = new List<string>(2);
                if (externalJoint) warnings.Add("A joint outside the cloned hierarchy was left unbound.");
                if (externalTarget) warnings.Add("A light target outside the cloned hierarchy was copied separately.");
                copy.CloneWarnings = warnings.AsReadOnly();
            }

            return copy;
        }
        catch
        {
            RollbackTree(copy);
            throw;
        }
    }

    private static long NodeCharge(Object3D node) => node is GltfMesh m
        ? 1536 + 16L * m.Bindings.Joints.Count + 8L * m.Bindings.Weights.Length
        : node is Light ? 8192 : 1536;

    // Ordinary light copies clone their entire detached target, including any
    // further targets. Imported roots perform their own admission in Clone.
    private void ReserveTarget(Object3D node, int depth)
    {
        if (node is GltfScene) return;
        if (depth > 128) throw new AssetFailure(5, string.Empty);
        Charge(NodeCharge(node));
        if (node is DirectionalLight sun) ReserveTarget(sun.Target, depth + 1);
        if (node is SpotLight spot) ReserveTarget(spot.Target, depth + 1);
        foreach (var child in node.Children) ReserveTarget(child, depth + 1);
    }

    private static void CopyChildren(Object3D source, Object3D destination, GltfScene owner,
        Dictionary<Object3D, Object3D> map, ref bool externalTarget)
    {
        foreach (var child in source.Children)
        {
            owner.Charge(NodeCharge(child));
            Object3D? pending = null;
            try
            {
                if (child is GltfScene scene)
                {
                    ObjectDisposedException.ThrowIf(scene._charge == 0, scene);
                    pending = Create(scene._resources);
                    pending.Copy(scene, false);
                }
                else if (child is DirectionalLight sun && InTree(sun.Target, map))
                {
                    var light = new DirectionalLight();
                    light.CopyWithoutTarget(sun);
                    pending = light;
                }
                else if (child is SpotLight spot && InTree(spot.Target, map))
                {
                    var light = new SpotLight();
                    light.CopyWithoutTarget(spot);
                    pending = light;
                }
                else
                {
                    Object3D? target = child switch
                    {
                        DirectionalLight directional => directional.Target,
                        SpotLight spotlight => spotlight.Target,
                        _ => null
                    };
                    if (target is not null)
                    {
                        externalTarget = true;
                        owner.ReserveTarget(target, 1);
                    }

                    pending = child.Clone(false);
                }
                var added = pending;
                destination.Add(added);
                added.StandsForParent = child.StandsForParent;
                pending = null;
                map.Add(child, added);
                CopyChildren(child, added, added as GltfScene ?? owner, map, ref externalTarget);
            }
            finally
            {
                if (pending is not null) RollbackTree(pending);
            }
        }
    }

    private static bool InTree(Object3D target, Dictionary<Object3D, Object3D> map)
    {
        for (Object3D? node = target; node is not null; node = node.Parent)
            if (map.ContainsKey(node)) return true;
        return false;
    }

    /// <summary>Releases all leased roots in a cloned hierarchy, including detached owned light targets.</summary>
    public static void DisposeRoots(Object3D subtree)
    {
        ArgumentNullException.ThrowIfNull(subtree);
        RollbackTree(subtree);
    }

    void ICloneLeaseRoot.RollbackClone() => Dispose();

    /// <summary>Detaches this root and releases its resource lease exactly once.</summary>
    /// <remarks>Use <see cref="DisposeRoots"/> to also release independently leased nested roots and detached targets.</remarks>
    public void Dispose()
    {
        long bytes = Interlocked.Exchange(ref _charge, 0);
        if (bytes == 0) return;
        RemoveFromParent();
        _resources.Release();
        GltfResourceSet.Return(bytes);
    }
}
