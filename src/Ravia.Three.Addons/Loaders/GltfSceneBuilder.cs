using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Builds detached trees on the serialized asset worker. Only complete assets reach the owner.</summary>
internal sealed class GltfSceneBuilder
{
    private readonly GltfResourceSet _set;
    private readonly GltfAccessors _accessors;
    private readonly GltfMetadata _root;
    private readonly CancellationToken _token;
    private readonly Dictionary<(int, int), GltfPrimitive> _primitives = [];
    private readonly GltfMaterials _materials;
    private readonly List<GltfMesh> _skinned = [];
    // All subscribers build the same scene layout against one shared warning list.
    private bool _reportedSceneWarnings;

    internal GltfSceneBuilder(GltfResourceSet resources, LoadingManager manager, CancellationToken token)
    {
        _token = token;
        _set = resources;
        _root = resources.Document.Layout.Root;
        _accessors = new GltfAccessors(resources, token);
        resources.Charge(2048);
        resources.Warnings.AddRange(resources.Document.Warnings);
        resources.Names = new GltfNames(resources, token);
        GltfAnimations.Read(resources, _accessors);
        resources.Images = new GltfTextures(resources, manager, token);
        _materials = new GltfMaterials(resources);
    }

    internal GltfAsset Build()
    {
        _token.ThrowIfCancellationRequested();
        var scenes = _root["scenes"];
        var cameras = _root["cameras"];
        int selected = _root["scene"].Int(0);
        long storage = 512 + 8L * scenes.Count + 2048L * cameras.Count;
        GltfResourceSet.Acquire(storage);
        GltfScene[]? roots = null;
        try
        {
            roots = new GltfScene[Math.Max(1, scenes.Count)];
            var instances = new Camera[cameras.Count];
            for (int i = 0; i < roots.Length; i++)
            {
                _token.ThrowIfCancellationRequested();
                var scene = GltfScene.Create(_set);
                roots[i] = scene;
                if (scenes.Count == 0) continue;
                scene.Name = scenes[i]["name"].Text();
                scene.ClipName = _set.Names.Scenes[i];
                var nodes = scenes[i]["nodes"];
                scene.Charge(256 + 8L * _root["nodes"].Count);
                var mapped = new Object3D?[_root["nodes"].Count];
                _skinned.Clear();
                for (int j = 0; j < nodes.Count; j++) AddNode(scene, scene, mapped, instances, nodes[j].Int());
                foreach (var mesh in _skinned) Bind(scene, mapped, mesh);
            }

            for (int i = 0; i < instances.Length; i++) instances[i] ??= GltfNodes.Camera(cameras[i]);
            _token.ThrowIfCancellationRequested();
            _reportedSceneWarnings = true;
            return new GltfAsset(_set, roots, selected, instances, storage);
        }
        catch
        {
            if (roots is not null) foreach (var root in roots) root?.Dispose();
            GltfResourceSet.Return(storage);
            throw;
        }
    }

    private void AddNode(GltfScene scene, Object3D parent, Object3D?[] map, Camera[] cameras, int index)
    {
        _token.ThrowIfCancellationRequested();
        scene.Charge(1024);
        var item = _root["nodes"][index];
        var node = new Group();
        map[index] = node;
        GltfNodes.Transform(node, item);
        node.ClipName = _set.Names.Nodes[index];
        parent.Add(node);
        bool isItsPart = _set.Names.IsItsPart(index), hasName = item["name"].Text().Length > 0;
        int meshId = item["mesh"].Int();
        if (meshId >= 0)
        {
            var mesh = _root["meshes"][meshId];
            var primitives = mesh["primitives"];
            var holder = node;
            if (_set.Names.MeshGroups[index] is { } group)
            {
                scene.Charge(1024);
                holder = new Group { ClipName = group };
                node.Add(holder);
            }

            for (int i = 0; i < primitives.Count; i++)
            {
                var p = primitives[i];
                int mode = p["mode"].Int(4);
                if (mode < 4)
                {
                    if (!_reportedSceneWarnings)
                    {
                        _set.Charge(256);
                        _set.Warnings.Add($"Mesh {meshId} primitive {i} preserves mode {mode} without display.");
                    }
                    continue;
                }

                if (!_primitives.TryGetValue((meshId, i), out var primitive))
                {
                    primitive = Geometry(mesh, p, mode, meshId, i);
                    _primitives.Add((meshId, i), primitive);
                }

                var weights = item["weights"].Exists ? item["weights"] : mesh["weights"];
                if (weights.Exists && weights.Count != primitive.Targets.Count) throw GltfMetadata.Invalid();
                scene.Charge(1280 + 4L * primitive.Targets.Count);
                var values = new float[primitive.Targets.Count];
                for (int k = 0; k < weights.Count; k++) values[k] = weights[k].Float();
                var bindings = new GltfBindings(item["skin"].Int(), [], values);
                var instance = new GltfMesh(primitive, new GltfSourceIds(index, meshId, i), bindings)
                {
                    Name = mesh["name"].Text()
                };
                holder.Add(instance);
                instance.StandsForParent = isItsPart && primitives.Count == 1;
                instance.Import(_set.Names.Meshes[index]![i], instance.StandsForParent && hasName);
                if (bindings.Skin >= 0) _skinned.Add(instance);
            }
        }

        int cameraId = item["camera"].Int();
        if (cameraId >= 0)
        {
            scene.Charge(2048);
            var camera = GltfNodes.Camera(_root["cameras"][cameraId]);
            cameras[cameraId] ??= camera;
            camera.Import(_set.Names.Cameras[index], isItsPart && hasName);
            node.Add(camera);
            camera.StandsForParent = isItsPart;
        }

        int light = item["extensions"]["KHR_lights_punctual"]["light"].Int();
        if (light >= 0)
        {
            scene.Charge(8192);
            var lamp = GltfNodes.Light(_root["extensions"]["KHR_lights_punctual"]["lights"][light]);
            lamp.Import(_set.Names.Lights[index], isItsPart && hasName);
            node.Add(lamp);
            lamp.StandsForParent = isItsPart;
        }

        var children = item["children"];
        for (int i = 0; i < children.Count; i++) AddNode(scene, node, map, cameras, children[i].Int());
    }

    private void Bind(GltfScene scene, Object3D?[] map, GltfMesh mesh)
    {
        int id = mesh.Bindings.Skin;
        var skin = _set.Skins[id];
        scene.Charge(128 + 8L * skin.Joints.Count);
        var joints = new Object3D?[skin.Joints.Count];
        for (int i = 0; i < joints.Length; i++)
        {
            joints[i] = map[skin.Joints[i]];
            if (!_reportedSceneWarnings && joints[i] is null)
            {
                _set.Charge(256);
                _set.Warnings.Add($"Skin {id} joint {i} is outside the scene.");
            }
        }

        mesh.Bindings = new GltfBindings(id, joints, mesh.Bindings.Weights);
    }

    private GltfPrimitive Geometry(GltfMetadata mesh, GltfMetadata primitive, int mode, int meshId, int primitiveId)
    {
        _token.ThrowIfCancellationRequested();
        var attributes = primitive["attributes"];
        int positions = attributes["POSITION"].Int();
        int vertices = _root["accessors"][positions]["count"].Int();
        int indices = primitive["indices"].Int();
        float[]? source = indices < 0 ? null : _accessors.Values(indices);
        int n = source?.Length ?? vertices;
        int length = mode == 4 ? n : checked(3 * (n - 2));
        _set.Charge(2048 + length * 8L);
        var corners = new int[length];
        for (int k = 0; k < length; k += 3)
        {
            if ((k & 4095) == 0) _token.ThrowIfCancellationRequested();
            int f = k / 3;
            int a = mode == 4 ? k : mode == 6 ? 0 : f;
            int b = mode == 4 ? k + 1 : f + 1;
            int c = mode == 4 ? k + 2 : f + 2;
            if (mode == 5 && (f & 1) != 0) (a, b) = (b, a);
            corners[k] = source is null ? a : checked((int)source[a]);
            corners[k + 1] = source is null ? b : checked((int)source[b]);
            corners[k + 2] = source is null ? c : checked((int)source[c]);
        }

        var geometry = new BufferGeometry { Name = mesh["name"].Text() };
        _set.Geometries.Add(geometry);
        bool flat = !attributes["NORMAL"].Exists;
        int[]? expand = flat ? corners : null;
        var layouts = ReadAttributes(attributes, expand, geometry, meshId, primitiveId);
        if (flat)
        {
            _set.Charge(512 + length * 12L);
            geometry.ComputeVertexNormals();
        }
        else if (source is not null || mode != 4) geometry.SetIndex(corners);
        geometry.ComputeBoundingBox();
        geometry.ComputeBoundingSphere();
        var targets = primitive["targets"];
        var names = mesh["extras"]["targetNames"];
        _set.Charge(128 + 128L * targets.Count);
        var morphs = new GltfMorphTarget[targets.Count];
        for (int i = 0; i < morphs.Length; i++)
            morphs[i] = new GltfMorphTarget(i < names.Count ? names[i].Text() : string.Empty,
                ReadAttributes(targets[i], expand, null, meshId, primitiveId));
        var material = _materials.Resolve(primitive, meshId, primitiveId);
        return new GltfPrimitive(geometry, material, mode, corners, layouts, Array.AsReadOnly(morphs));
    }

    private IReadOnlyList<GltfAttribute> ReadAttributes(GltfMetadata attributes, int[]? expand,
        BufferGeometry? geometry, int mesh, int primitive)
    {
        _set.Charge(96 + 8L * attributes.Count);
        var result = new GltfAttribute[attributes.Count];
        for (int i = 0; i < result.Length; i++)
        {
            string key = attributes.Key(i);
            result[i] = _accessors.Attribute(key, attributes[i].Int(), expand, geometry);
            if (key.StartsWith("TEXCOORD_", StringComparison.Ordinal) && key is not ("TEXCOORD_0" or "TEXCOORD_1"))
            {
                _set.Charge(256 + 2L * key.Length);
                _set.Warnings.Add($"Mesh {mesh} primitive {primitive} preserves {key} as data only.");
            }
        }

        return Array.AsReadOnly(result);
    }
}
