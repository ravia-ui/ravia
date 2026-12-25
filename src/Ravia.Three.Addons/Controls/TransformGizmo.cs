// Handle shapes, colours, orientation and hiding rules from three.js r186 (examples/jsm/controls/TransformControls.js,
// class TransformControlsGizmo), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three.Addons.Controls;

/// <summary>What a handle changes. The letters X, Y and Z are bits; the screen handles have bits of their own.</summary>
[Flags]
internal enum TransformAxis : byte
{
    None = 0,
    X = 1,
    Y = 2,
    Z = 4,
    XY = X | Y,
    YZ = Y | Z,
    XZ = X | Z,
    XYZ = X | Y | Z,

    /// <summary>The outer ring: turns around the line of sight.</summary>
    E = 8,

    /// <summary>The middle of the rings: turns freely.</summary>
    XYZE = XYZ | E
}

/// <summary>Where an object is and how the handles stand on it.</summary>
/// <param name="Position">The object's origin in the world.</param>
/// <param name="Axes">The rotation of the axes the handles follow.</param>
/// <param name="Eye">Unit vector from the object to the viewer.</param>
/// <param name="Size">World length of one handle unit.</param>
internal readonly record struct GizmoPose(Vector3 Position, Quaternion Axes, Vector3 Eye, float Size);

/// <summary>
/// The handles of a <see cref="TransformControls"/>: thin visible meshes and wider ones that are never drawn, only picked.
/// They share a few geometries and one material per colour.
/// </summary>
internal sealed class TransformGizmo : IDisposable
{
    private const float Quarter = MathF.PI / 2;
    private const float AxisHideThreshold = .99f, PlaneHideThreshold = .2f;

    private readonly List<BufferGeometry> _geometries = [];
    private readonly List<Material> _materials = [];
    private readonly Handle[][] _handles;
    private readonly Object3D[] _modes = [new(), new(), new()];
    private readonly Material _active;
    private readonly List<Intersection> _hits = new(64);
    private TransformAxis _highlight;

    /// <summary>Goes under the helper root of the canvas. Hidden while there is nothing to edit.</summary>
    internal readonly Object3D Root = new() { Visible = false };

    internal TransformGizmo()
    {
        Material red = Paint(0xff0000), green = Paint(0x00ff00), blue = Paint(0x0000ff);
        Material redPlane = Paint(0xff0000, .5f), greenPlane = Paint(0x00ff00, .5f), bluePlane = Paint(0x0000ff, .5f);
        Material centre = Paint(0xffffff, .25f), outer = Paint(0xffff00, .25f), free = Paint(0x787878);
        _active = Paint(0xffff00);

        BufferGeometry line = Shape(new CylinderGeometry(.0075f, .0075f, .5f, 3).Translate(0, .25f, 0));
        BufferGeometry square = Shape(new BoxGeometry(.15f, .15f, .01f));
        BufferGeometry wideAxis = Shape(new CylinderGeometry(.2f, 0, .6f, 4));
        BufferGeometry wideSquare = Shape(new BoxGeometry(.2f, .2f, .01f));
        BufferGeometry half = Ring(.5f, MathF.PI), wideRing = Shape(new TorusGeometry(.5f, .1f, 4, 24));

        _handles =
        [
            Linear(
                Shape(new CylinderGeometry(0, .04f, .1f, 12).Translate(0, .05f, 0)),
                Shape(new OctahedronGeometry(.1f)),
                Shape(new OctahedronGeometry(.2f))),
            [
                new(TransformAxis.XYZE, [At(Ring(.5f, MathF.Tau), free, default, new(0, Quarter, 0))], [At(Shape(new SphereGeometry(.25f, 10, 8)))]),
                new(TransformAxis.X, [At(half, red)], [At(wideRing, null, default, new(0, -Quarter, -Quarter))]),
                new(TransformAxis.Y, [At(half, green, default, new(0, 0, -Quarter))], [At(wideRing, null, default, new(Quarter, 0, 0))]),
                new(TransformAxis.Z, [At(half, blue, default, new(0, Quarter, 0))], [At(wideRing, null, default, new(0, 0, -Quarter))]),
                new(TransformAxis.E, [At(Ring(.75f, MathF.Tau), outer, default, new(0, Quarter, 0))], [At(Shape(new TorusGeometry(.75f, .1f, 2, 24)))])
            ],
            Linear(
                Shape(new BoxGeometry(.08f, .08f, .08f).Translate(0, .04f, 0)),
                Shape(new BoxGeometry(.1f, .1f, .1f)),
                Shape(new BoxGeometry(.2f, .2f, .2f)))
        ];

        for (int i = 0; i < _modes.Length; i++)
        {
            Root.Add(_modes[i]);
            foreach (Handle handle in _handles[i]) _modes[i].Add(handle.Node);
        }

        Handle[] Linear(BufferGeometry tip, BufferGeometry middle, BufferGeometry wideMiddle) =>
        [
            Arrow(TransformAxis.X, red, tip, new(1, 0, 0), new(0, 0, -Quarter), new(0, 0, Quarter)),
            Arrow(TransformAxis.Y, green, tip, new(0, 1, 0), new(), new(MathF.PI, 0, 0)),
            Arrow(TransformAxis.Z, blue, tip, new(0, 0, 1), new(Quarter, 0, 0), new(-Quarter, 0, 0)),
            new(TransformAxis.XYZ, [At(middle, centre)], [At(wideMiddle)]),
            Square(TransformAxis.XY, bluePlane, new(.15f, .15f, 0), new()),
            Square(TransformAxis.YZ, redPlane, new(0, .15f, .15f), new(0, Quarter, 0)),
            Square(TransformAxis.XZ, greenPlane, new(.15f, 0, .15f), new(-Quarter, 0, 0))
        ];

        Handle Arrow(TransformAxis axis, Material paint, BufferGeometry tip, Vector3 along, Euler forward, Euler back)
        {
            Vector3 end = along, start = along, near = along, far = along;
            end.MultiplyScalar(.5f);
            start.MultiplyScalar(-.5f);
            near.MultiplyScalar(.3f);
            far.MultiplyScalar(-.3f);
            return new(axis, [At(tip, paint, end, forward), At(tip, paint, start, back), At(line, paint, default, forward)],
                [At(wideAxis, null, near, forward), At(wideAxis, null, far, back)]);
        }

        Handle Square(TransformAxis axis, Material paint, Vector3 position, Euler rotation) =>
            new(axis, [At(square, paint, position, rotation)], [At(wideSquare, null, position, rotation)]);

        BufferGeometry Ring(float radius, float arc) =>
            Shape(new TorusGeometry(radius, .0075f, 3, 64, arc).RotateY(Quarter).RotateX(Quarter));
    }

    /// <summary>What the handles do, as last placed.</summary>
    internal TransformMode Mode { get; private set; }

    /// <summary>Colours one handle, and the axes it stands for, as active.</summary>
    internal TransformAxis Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value) return;
            _highlight = value;
            foreach (Handle[] handles in _handles)
            {
                foreach (Handle handle in handles)
                {
                    bool on = handle.Axis == value || (byte.IsPow2((byte)handle.Axis) && (handle.Axis & value) != 0);
                    foreach (Part part in handle.Parts) part.Mesh.Material = on ? _active : part.Paint!;
                }
            }
        }
    }

    /// <summary>Stands the handles of one mode on an object. Axes seen end-on and planes seen edge-on are hidden.</summary>
    internal void Place(TransformMode mode, in GizmoPose pose)
    {
        Mode = mode;
        Root.Visible = true;
        Root.Position = pose.Position;
        Root.Scale.SetScalar(pose.Size);
        for (int i = 0; i < _modes.Length; i++) _modes[i].Visible = i == (int)mode;

        Quaternion toAxes = pose.Axes, facing = default, turn = default;
        Vector3 eye = pose.Eye;
        eye.ApplyQuaternion(toAxes.Invert());
        Matrix4 look = new();
        facing.SetFromRotationMatrix(look.LookAt(pose.Eye, default, new Vector3(0, 1, 0)));
        foreach (Handle handle in _handles[(int)mode])
        {
            Quaternion orientation = pose.Axes;
            if (mode != TransformMode.Rotate) handle.Node.Visible = IsClear(handle.Axis, eye);
            else if ((handle.Axis & TransformAxis.E) != 0) orientation = facing;
            else orientation.Multiply(turn.SetFromAxisAngle(UnitOf(handle.Axis), handle.Axis switch
            {
                TransformAxis.X => MathF.Atan2(-eye.Y, eye.Z),
                TransformAxis.Y => MathF.Atan2(eye.X, eye.Z),
                _ => MathF.Atan2(eye.Y, eye.X)
            }));
            handle.Node.Quaternion = orientation;
        }

        Root.UpdateMatrixWorld();
    }

    /// <summary>The nearest visible handle on a ray, or none.</summary>
    internal TransformAxis Pick(Raycaster ray)
    {
        TransformAxis best = TransformAxis.None;
        if (!Root.Visible) return best;
        float distance = float.PositiveInfinity;
        foreach (Handle handle in _handles[(int)Mode])
        {
            if (!handle.Node.Visible) continue;
            _hits.Clear();
            ray.IntersectObject(handle.Picker, true, _hits);
            if (_hits.Count == 0 || !(_hits[0].Distance < distance)) continue;
            distance = _hits[0].Distance;
            best = handle.Axis;
        }

        _hits.Clear();
        return best;
    }

    public void Dispose()
    {
        Root.Parent?.Remove(Root);
        foreach (BufferGeometry geometry in _geometries) geometry.Dispose();
        foreach (Material material in _materials) material.Dispose();
    }

    internal static Vector3 UnitOf(TransformAxis axis) =>
        new((axis & TransformAxis.X) != 0 ? 1 : 0, (axis & TransformAxis.Y) != 0 ? 1 : 0, (axis & TransformAxis.Z) != 0 ? 1 : 0);

    private static bool IsClear(TransformAxis axis, in Vector3 eye) => axis switch
    {
        TransformAxis.X => MathF.Abs(eye.X) <= AxisHideThreshold,
        TransformAxis.Y => MathF.Abs(eye.Y) <= AxisHideThreshold,
        TransformAxis.Z => MathF.Abs(eye.Z) <= AxisHideThreshold,
        TransformAxis.XY => MathF.Abs(eye.Z) >= PlaneHideThreshold,
        TransformAxis.YZ => MathF.Abs(eye.X) >= PlaneHideThreshold,
        TransformAxis.XZ => MathF.Abs(eye.Y) >= PlaneHideThreshold,
        _ => true
    };

    private BufferGeometry Shape(BufferGeometry geometry)
    {
        _geometries.Add(geometry);
        return geometry;
    }

    private MeshBasicMaterial Paint(int color, float opacity = 1)
    {
        var material = new MeshBasicMaterial { DepthTest = false, DepthWrite = false, Transparent = true, Fog = false, ToneMapped = false, Opacity = opacity };
        material.Color.SetHex(color);
        _materials.Add(material);
        return material;
    }

    private Part At(BufferGeometry geometry, Material? paint = null, Vector3 position = default, Euler rotation = default)
    {
        var mesh = new Mesh(geometry, paint ?? _active) { Position = position, Rotation = rotation };
        mesh.Layers.EnableAll();
        return new(mesh, paint);
    }

    private readonly record struct Part(Mesh Mesh, Material? Paint);

    private sealed class Handle
    {
        internal readonly TransformAxis Axis;
        internal readonly Part[] Parts;
        internal readonly Object3D Node = new();

        /// <summary>Hidden, so it is never drawn. The ray looks at it all the same.</summary>
        internal readonly Object3D Picker = new() { Visible = false };

        internal Handle(TransformAxis axis, Part[] parts, Part[] wide)
        {
            Axis = axis;
            Parts = parts;
            foreach (Part part in parts) Node.Add(part.Mesh);
            foreach (Part part in wide) Picker.Add(part.Mesh);
            Node.Add(Picker);
        }
    }
}
