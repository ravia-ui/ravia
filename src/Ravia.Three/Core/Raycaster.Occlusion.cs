namespace Ravia.Three;

/// <summary>Whether something opaque lies on a line of sight.</summary>
internal enum OcclusionResult
{
    Clear,
    Blocked,

    /// <summary>A large mesh is near the line, but its acceleration tree is still being built.</summary>
    Pending,
}

public sealed partial class Raycaster
{
    private const int AcceleratedIndices = 768;

    // A mesh whose vertices keep changing gets no tree until they rest this many frames: a build copies all of them.
    private const int RestFrames = 4;

    // How many changed frames in a row a label waits for before the mesh is ignored.
    private const int PatientFrames = 8;

    // Large geometries that lay near a line of sight, each with at most one tree. One build per vertex data: a failed one
    // is not repeated, because each finished build wakes the renderer and would start the next one forever.
    private struct TreeRequest
    {
        private AttributeStamp _positions;
        private AttributeStamp _indices;
        private WeakReference<BufferGeometry>? _geometry;
        private bool _asked;
        private int _changed;
        private int _rested;

        // Null when unused or collected: the slot is free again.
        internal readonly BufferGeometry? Geometry => _geometry is not null && _geometry.TryGetTarget(out BufferGeometry? own) ? own : null;

        /// <summary>The last frame in which the geometry was near a line of sight.</summary>
        internal long Seen { get; set; }

        /// <summary>The vertices changed since the last build and may still be changing.</summary>
        internal readonly bool Changing => !_asked;

        /// <summary>Whether a label should wait for this mesh: not when it changed often without ever getting a tree.</summary>
        internal readonly bool Patient => _changed <= PatientFrames;

        /// <summary>Takes an unused slot; its weak references are reused.</summary>
        internal void Start(BufferGeometry geometry, long pass)
        {
            if (_geometry is null) _geometry = new(geometry);
            else _geometry.SetTarget(geometry);
            _positions = _positions.Recapture(geometry.GetAttribute("position"));
            _indices = _indices.Recapture(geometry.Index);
            _asked = true;
            _changed = _rested = 0;
            Seen = pass;
        }

        internal readonly void Clear() => _geometry?.SetTarget(null!);

        internal void Asked() => _asked = true;

        internal void Ready() => _changed = 0;

        /// <summary>Compares the vertices once per frame (0 B). True when they have rested long enough for a build.</summary>
        internal bool Watch(BufferGeometry geometry, long pass)
        {
            if (!_positions.Matches(geometry.GetAttribute("position")) || !_indices.Matches(geometry.Index))
            {
                _positions = _positions.Recapture(geometry.GetAttribute("position"));
                _indices = _indices.Recapture(geometry.Index);
                _changed++;
                _rested = 0;
                _asked = false;
            }
            else if (!_asked && Seen != pass)
            {
                _rested++;
            }

            Seen = pass;
            return !_asked && _rested >= RestFrames;
        }
    }

    private TreeRequest[]? _requests;
    private long _pass;
    private long _crowdedPass;
    private bool _roomComing;
    private bool _waiting;

    /// <summary>Starts the occlusion tests of one canvas frame.</summary>
    internal void BeginOcclusion()
    {
        _pass++;
        _waiting = _roomComing || _crowdedPass != _pass - 1;
        PublishReady();
    }

    /// <summary>
    /// Ends them. When a mesh found no room for its tree, asks for more frames while a tree nobody needs any longer is
    /// about to be dropped. When only running builds are left to drop, the end of the first one wakes the renderer. When all
    /// trees are needed, the mesh is ignored and the canvas can go idle.
    /// </summary>
    internal void EndOcclusion()
    {
        _roomComing = false;
        if (_crowdedPass != _pass) return;
        bool droppable = false;
        for (int i = 0; i < _requests!.Length && !droppable; i++)
        {
            if (_requests[i].Geometry is not { } unused || _requests[i].Seen == _pass) continue;
            _roomComing = true;
            droppable = !IsRunning(unused);
        }

        if (droppable || (_waiting && !_roomComing)) WakeRenderer?.WakeFromAnyThread();
    }

    private bool IsRunning(BufferGeometry geometry) => StateOf(geometry) is PickingState.Building or PickingState.Outdated;

    /// <summary>
    /// Tests whether an opaque mesh the camera draws lies within <paramref name="far"/> along a ray, ignoring one mesh and
    /// its children. Small meshes are tested exactly; large ones through their tree or up to a number of triangles per mesh.
    /// </summary>
    internal OcclusionResult TestOcclusion(Object3D root, Camera camera, Object3D? ignored, in Vector3 origin, in Vector3 direction, float far)
    {
        Set(origin, direction);
        Camera = camera;
        Near = 0;
        Far = far;
        bool pending = false;
        try
        {
            return VisitOccluders(root, ignored, ref pending) ? OcclusionResult.Blocked
                : pending ? OcclusionResult.Pending : OcclusionResult.Clear;
        }
        finally
        {
            _closest = default;
        }
    }

    private bool VisitOccluders(Object3D node, Object3D? ignored, ref bool pending)
    {
        if (!node.Visible || ReferenceEquals(node, ignored)) return false;
        if (node is Mesh mesh && Camera!.Layers.Test(mesh.Layers) && IsOpaque(mesh.Material) &&
            TryGetTriangles(mesh.Geometry, out _, out _, out _) && IsNear(mesh) && Blocks(mesh, ref pending))
        {
            return true;
        }

        List<Object3D> children = node.Children.Items;
        for (int i = 0; i < children.Count; i++)
        {
            if (VisitOccluders(children[i], ignored, ref pending)) return true;
        }

        return false;
    }

    private bool Blocks(Mesh mesh, ref bool pending)
    {
        BufferGeometry geometry = mesh.Geometry;
        int count = geometry.Index?.Count ?? geometry.GetAttribute("position")?.Count ?? 0;
        bool large = count >= AcceleratedIndices;
        if (large && !HasTree(geometry, ref pending)) return false;
        _closest = default;
        Pick(mesh, null, bounded: large);
        return _closest.Object != null;
    }

    /// <summary>True when the geometry's tree can be queried; otherwise requests it, and reports whether it is on its way.</summary>
    private bool HasTree(BufferGeometry geometry, ref bool pending)
    {
        _requests ??= new TreeRequest[PickingCache.Capacity];
        int own = -1, free = -1;
        for (int i = 0; i < _requests.Length && own < 0; i++)
        {
            BufferGeometry? other = _requests[i].Geometry;
            if (ReferenceEquals(other, geometry)) own = i;
            else if (other is null && free < 0) free = i;
        }

        if (own < 0)
        {
            if (free < 0) free = EvictOldest();
            PickingStart first = free < 0 ? PickingStart.Full : RequestRoom(geometry);
            if (first == PickingStart.Started) _requests[free].Start(geometry, _pass);
            pending |= IsComing(first);
            return false;
        }

        ref TreeRequest request = ref _requests[own];
        PickingState state = StateOf(geometry);
        if (state is PickingState.Building or PickingState.Ready)
        {
            request.Seen = _pass;
            if (state == PickingState.Ready) request.Ready();
            else pending |= request.Patient;
            return state == PickingState.Ready;
        }

        if (request.Watch(geometry, _pass))
        {
            PickingStart answer = RequestRoom(geometry);
            if (answer == PickingStart.Started) request.Asked();
            pending |= IsComing(answer) && request.Patient;
        }
        else if (request.Changing)
        {
            // Look again next frame, so that the last change is followed by a build.
            pending |= request.Patient;
            WakeRenderer?.WakeFromAnyThread();
        }

        return false;
    }

    /// <summary>Requests a tree, dropping unused ones while memory is short.</summary>
    private PickingStart RequestRoom(BufferGeometry geometry)
    {
        PickingStart answer;
        do
        {
            answer = Request(geometry, wakeWhenFree: true);
        }
        while (answer == PickingStart.Full && EvictOldest() >= 0);
        return answer;
    }

    /// <summary>Whether a label should wait. Busy: the next finished build wakes the renderer, and the mesh asks again.</summary>
    private bool IsComing(PickingStart answer)
    {
        if (answer != PickingStart.Full) return answer != PickingStart.Refused;
        _crowdedPass = _pass;
        return _waiting;
    }

    /// <summary>
    /// Frees the slot and tree of the geometry that has been away from every line of sight the longest, if for more than a
    /// few frames and no build is running for it. Returns the slot, or -1.
    /// </summary>
    private int EvictOldest()
    {
        int oldest = -1;
        for (int i = 0; i < _requests!.Length; i++)
        {
            if (_requests[i].Geometry is { } own && _requests[i].Seen + RestFrames < _pass &&
                (oldest < 0 || _requests[i].Seen < _requests[oldest].Seen) && !IsRunning(own)) oldest = i;
        }

        if (oldest < 0) return -1;
        if (_requests[oldest].Geometry is { } old) _cache?.Remove(old);
        _requests[oldest].Clear();
        return oldest;
    }

    /// <summary>Whether the ray passes the mesh's bounding sphere before <see cref="Far"/>.</summary>
    private bool IsNear(Mesh mesh)
    {
        BufferGeometry geometry = mesh.Geometry;
        if (geometry.BoundingSphere is null) geometry.ComputeBoundingSphere();
        if (geometry.BoundingSphere is not { } sphere) return false;
        sphere.ApplyMatrix4(mesh.MatrixWorld);
        Vector3 offset = sphere.Center;
        offset.Sub(Ray.Origin);
        float along = offset.Dot(Ray.Direction), radius = sphere.Radius;
        return along + radius >= 0 && along - radius <= Far && offset.LengthSq() - (along * along) <= radius * radius * 1.0001f;
    }

    private static bool IsOpaque(Material material) => material is { Visible: true, Transparent: false, DepthWrite: true } && !(material switch
    {
        MeshBasicMaterial m => m.Wireframe,
        MeshStandardMaterial m => m.Wireframe,
        MeshLambertMaterial m => m.Wireframe,
        MeshPhongMaterial m => m.Wireframe,
        MeshToonMaterial m => m.Wireframe,
        MeshMatcapMaterial m => m.Wireframe,
        MeshNormalMaterial m => m.Wireframe,
        MeshDepthMaterial m => m.Wireframe,
        _ => false,
    });
}
