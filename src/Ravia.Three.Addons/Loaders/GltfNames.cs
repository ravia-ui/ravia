// Ported from three.js r186 (examples/jsm/loaders/GLTFLoader.js: createUniqueName, _getNodeRef and the order in which nodes,
// skins, animations and cameras load), MIT License, Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: objects keep the names of the file, and clips use these. Differences: a number that another name of the file
// already ends with is skipped, and a node without a name gets one that no other file can have. r186 names meshes when their
// data has arrived, which can take any order; here it is the order in which the nodes ask for them.

namespace Ravia.Three.Addons.Loaders;

/// <summary>
/// Names that are unique within a file, given in the order of r186: scenes with their nodes from the top down, then nodes that
/// only an animation knows, then cameras, then meshes. So a node wins over a mesh of the same name. A mesh, camera or light that
/// several nodes use has a name of its own on each of them. Null or empty where the file has no name.
/// </summary>
internal sealed class GltfNames
{
    private readonly GltfResourceSet _set;
    private readonly CancellationToken _token;
    private readonly GltfMetadata _nodes;
    private readonly GltfMetadata _skins;
    private readonly GltfMetadata _meshes;
    private readonly GltfMetadata _cameras;
    private readonly GltfMetadata _lights;
    private readonly Dictionary<string, int> _used = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Node, string Property), string> _paths = [];
    private readonly List<int> _order = [];
    private readonly bool[] _complete;
    private readonly bool[] _joints;
    private readonly string?[] _cameraNames;
    private readonly string?[] _lightNames;
    private readonly (int Refs, int Uses)[] _meshUses;
    private readonly (int Refs, int Uses)[] _cameraUses;
    private readonly (int Refs, int Uses)[] _lightUses;

    internal GltfNames(GltfResourceSet set, CancellationToken token)
    {
        _set = set;
        _token = token;
        GltfMetadata root = set.Document.Layout.Root, scenes = root["scenes"], animations = root["animations"];
        _nodes = root["nodes"];
        _skins = root["skins"];
        _meshes = root["meshes"];
        _cameras = root["cameras"];
        _lights = root["extensions"]["KHR_lights_punctual"]["lights"];
        set.Charge(256L * (1 + scenes.Count + _nodes.Count + _cameras.Count + _lights.Count + _meshes.Count));
        Scenes = new string?[scenes.Count];
        Nodes = new string[_nodes.Count];
        Meshes = new string?[_nodes.Count][];
        Cameras = new string?[_nodes.Count];
        Lights = new string?[_nodes.Count];
        MeshGroups = new string?[_nodes.Count];
        _complete = new bool[_nodes.Count];
        _joints = new bool[_nodes.Count];
        _cameraNames = new string?[_cameras.Count];
        _lightNames = new string?[_lights.Count];
        _meshUses = new (int, int)[_meshes.Count];
        _cameraUses = new (int, int)[_cameras.Count];
        _lightUses = new (int, int)[_lights.Count];
        for (int i = 0; i < _nodes.Count; i++)
        {
            (int mesh, int camera, int light) = Parts(i);
            if (mesh >= 0) _meshUses[mesh].Refs++;
            if (camera >= 0) _cameraUses[camera].Refs++;
            if (light >= 0) _lightUses[light].Refs++;
        }

        for (int i = 0; i < _skins.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            GltfMetadata joints = _skins[i]["joints"];
            for (int j = 0; j < joints.Count; j++) _joints[joints[j].Int()] = true;
        }

        for (int i = 0; i < scenes.Count; i++)
        {
            Scenes[i] = Unique(scenes[i]["name"].Text());
            GltfMetadata children = scenes[i]["nodes"];
            for (int j = 0; j < children.Count; j++) AddTree(children[j].Int());
        }

        for (int i = 0; i < animations.Count; i++)
        {
            GltfMetadata channels = animations[i]["channels"];
            for (int j = 0; j < channels.Count; j++)
                if (channels[j]["target"]["node"].Int() is >= 0 and var node) AddTree(node);
        }

        for (int i = 0; i < _cameras.Count; i++) _cameraNames[i] ??= Unique(_cameras[i]["name"].Text()) ?? string.Empty;
        NameMeshes();
    }

    internal string?[] Scenes { get; }

    /// <summary>One name per node that a scene or an animation uses.</summary>
    internal string[] Nodes { get; }

    /// <summary>For each node with a mesh, one name per primitive.</summary>
    internal string?[]?[] Meshes { get; }

    /// <summary>For each node that shares a mesh of several primitives and has something else too, the name of the group around them.</summary>
    internal string?[] MeshGroups { get; }

    /// <summary>The name of the camera on each node.</summary>
    internal string?[] Cameras { get; }

    /// <summary>The name of the light on each node.</summary>
    internal string?[] Lights { get; }

    /// <summary>
    /// Whether r186 makes no object for the node, because it has nothing but one mesh, camera or light: that is the node then. A
    /// joint is always an object of its own.
    /// </summary>
    internal bool IsItsPart(int node)
    {
        (int mesh, int camera, int light) = Parts(node);
        return !_joints[node] && (mesh >= 0 ? 1 : 0) + (camera >= 0 ? 1 : 0) + (light >= 0 ? 1 : 0) == 1;
    }

    /// <summary>The path of a node's property. All clips of the file share it.</summary>
    internal string Path(int node, string property)
    {
        if (_paths.TryGetValue((node, property), out string? path)) return path;
        ChargeText(Nodes[node].Length + 1 + property.Length);
        path = $"{Nodes[node]}.{property}";
        _paths.Add((node, property), path);
        return path;
    }

    /// <summary>r186 <c>loadNode</c>: the node, everything below it, then the joints of its skin, but not what is below those.</summary>
    private void AddTree(int index)
    {
        if (_complete[index]) return;
        _complete[index] = true;
        AddNode(index);
        GltfMetadata children = _nodes[index]["children"];
        for (int i = 0; i < children.Count; i++) AddTree(children[i].Int());
        int skin = _nodes[index]["skin"].Int();
        if (skin < 0) return;
        GltfMetadata joints = _skins[skin]["joints"];
        for (int i = 0; i < joints.Count; i++) AddNode(joints[i].Int());
    }

    private void AddNode(int index)
    {
        if (Nodes[index] != null) return;
        _token.ThrowIfCancellationRequested();
        if (Unique(_nodes[index]["name"].Text()) is not { } name)
        {
            ChargeText(64);
            name = $"node_{index}_{MathUtils.GenerateUUID()}";
        }

        Nodes[index] = name;
        _order.Add(index);
        (_, int camera, int light) = Parts(index);
        if (camera >= 0) Cameras[index] = Instance(_cameraNames[camera] ??= Unique(_cameras[camera]["name"].Text()) ?? string.Empty, ref _cameraUses[camera]);
        if (light >= 0) Lights[index] = Instance(_lightNames[light] ??= Unique(_lights[light]["name"].Text(), $"light_{light}") ?? string.Empty, ref _lightUses[light]);
    }

    private void NameMeshes()
    {
        var known = new string?[_meshes.Count][];
        foreach (int node in _order)
        {
            int mesh = Parts(node).Mesh;
            if (mesh < 0) continue;
            string?[] names = known[mesh] ??= NamePrimitives(mesh);
            Meshes[node] = names;
            if (_meshUses[mesh].Refs < 2) continue;
            // Several primitives are a group without a name, with the same children on every node.
            string? name = Instance(names.Length == 1 ? names[0] : null, ref _meshUses[mesh]);
            if (names.Length == 1) Meshes[node] = [name];
            else if (!IsItsPart(node)) MeshGroups[node] = name;
        }
    }

    private string?[] NamePrimitives(int mesh)
    {
        var names = new string?[_meshes[mesh]["primitives"].Count];
        _set.Charge(64L + (8L * names.Length));
        string? name = Sanitize(_meshes[mesh]["name"].Text(), $"mesh_{mesh}");
        for (int i = 0; i < names.Length && name != null; i++)
        {
            if ((i & 255) == 0) _token.ThrowIfCancellationRequested();
            names[i] = Reserve(name);
        }

        return names;
    }

    /// <summary>r186 <c>_getNodeRef</c>: what several nodes use is copied for each of them.</summary>
    private string? Instance(string? name, ref (int Refs, int Uses) count)
    {
        if (count.Refs < 2) return name;
        ChargeText((name?.Length ?? 0) + 24);
        return $"{name}_instance_{count.Uses++}";
    }

    private string? Unique(string text, string fallback = "") => Sanitize(text, fallback) is { } name ? Reserve(name) : null;

    private string? Sanitize(string text, string fallback)
    {
        if (text.Length == 0) text = fallback;
        if (text.Length == 0) return null;
        ChargeText(text.Length);
        string name = PropertyBinding.SanitizeNodeName(text);
        return name.Length == 0 ? null : name;
    }

    private string Reserve(string name)
    {
        if (_used.TryAdd(name, 0)) return name;
        ChargeText(name.Length + 12);
        string unique;
        do unique = $"{name}_{++_used[name]}";
        while (!_used.TryAdd(unique, 0));
        return unique;
    }

    /// <summary>Text counts before it is made: names can be long, and many objects can have the same one.</summary>
    private void ChargeText(int length) => _set.Charge(96 + (2L * length));

    private (int Mesh, int Camera, int Light) Parts(int node)
    {
        GltfMetadata item = _nodes[node];
        return (item["mesh"].Int(), item["camera"].Int(), item["extensions"]["KHR_lights_punctual"]["light"].Int());
    }
}
