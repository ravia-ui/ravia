// Drag plane, offset and group rule from three.js r186 (examples/jsm/controls/DragControls.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
using System.Diagnostics;
using Ravia.Three.Components;

namespace Ravia.Three.Addons.Controls;

/// <summary>Drags objects in the plane that faces the camera, at the depth they were picked up.</summary>
internal sealed class DragControls(ThreeState state) : EditControl(state)
{
    private readonly Raycaster _picker = new();
    private readonly List<Intersection> _hits = new(64);
    private Object3D[] _objects = [];
    private bool _recursive = true, _warned;
    private Object3D? _found;
    private Ray _down;
    private Plane _plane;
    private Vector3 _from, _position;
    private Matrix4 _parentInverse;

    internal bool TransformGroup { get; set; }

    internal override bool Active => Enabled && _objects.Length > 0;

    /// <summary>
    /// Replaces the draggable objects. Pages often build the array while rendering, and a drag renders the page, so only an
    /// array without the held object ends the drag.
    /// </summary>
    internal void SetObjects(Object3D[]? objects, bool recursive)
    {
        _objects = objects ?? [];
        _recursive = recursive;
        if (_found != null && !Covers(_found)) CancelEdit();
    }

    internal override bool Press(in EditPointer pointer)
    {
        _picker.Layers = State.Picking.Layers;
        _down = RayAt(pointer.Ndc, State.Camera, _picker);
        _hits.Clear();
        foreach (Object3D? candidate in _objects)
        {
            // References are still null while a page renders for the first time.
            if (candidate != null) _picker.IntersectObject(candidate, _recursive, _hits);
        }

        for (int i = 0; i < _hits.Count; i++)
        {
            Object3D hit = _hits[i].Object;
            if (!OverlayRegistry.IsVisibleInScene(hit, State.Scene)) continue;
            _found = hit;
            break;
        }

        _hits.Clear();
        return _found != null;
    }

    protected override Object3D? Start()
    {
        Object3D target = _found!;
        if (TransformGroup)
        {
            for (Object3D? at = target; at != null; at = at.Parent)
                if (at is Group) target = at;
        }

        if (!target.MatrixAutoUpdate)
        {
            if (!_warned) Debug.WriteLine($"THREE.DragControls: the object '{target.Name}' needs MatrixAutoUpdate, because a drag writes its position.");
            _warned = true;
            return null;
        }

        if (!OverlayRegistry.IsVisibleInScene(target, State.Scene) || !TryInvertParent(target, out _parentInverse)) return null;
        _plane.SetFromNormalAndCoplanarPoint(DirectionOf(State.Camera.MatrixWorld), Column(WorldOf(target), 3));
        if (!_down.IntersectPlane(_plane, ref _from) || !IsFinite(_from)) return null;
        _position = target.Position;
        return target;
    }

    protected override bool Apply(Object3D target, in EditPointer pointer)
    {
        Vector3 to = default;
        if (!RayAt(pointer.Ndc, State.Camera, _picker).IntersectPlane(_plane, ref to)) return false;
        Vector3 position = ToParent(_parentInverse, to.Sub(_from)).Add(_position);
        if (!IsFinite(position) || position.Equals(target.Position)) return false;
        target.Position = position;
        return true;
    }

    protected override void Forget() => _found = null;

    private bool Covers(Object3D found)
    {
        if (!_recursive) return Array.IndexOf(_objects, found) >= 0;
        for (Object3D? at = found; at != null; at = at.Parent)
            if (Array.IndexOf(_objects, at) >= 0) return true;
        return false;
    }
}
