using Ravia.Three.Addons.Controls;
using Ravia.Three.Components;
using Xunit;

namespace Ravia.Three.Tests.Interaction;

/// <summary>
/// F3b-3 matrix 3. The oracle is geometric: the pointer goes to the picture of a world point that lies on the dragged axis or
/// plane, so the object must end up there, whatever drag plane the control chose.
/// </summary>
public sealed class TransformControlsTests
{
    private const float Close = 1e-4f;

    private sealed class Rig : IDisposable
    {
        internal readonly ThreeState State;
        internal readonly Group Parent = new();
        internal readonly Mesh Cube = new(new BoxGeometry());
        internal readonly TransformControls Controls;
        internal int Changes;

        internal Rig(bool ortho, TransformMode mode, TransformSpace space, Vector3 snaps = default)
        {
            Camera camera = ortho
                ? new OrthographicCamera(-4, 4, 4, -4, .1f, 100) { Zoom = 1.3f }
                : new PerspectiveCamera(50, 1, .1f, 100);
            camera.Position.Set(4, 3, 7);
            (camera as OrthographicCamera)?.UpdateProjectionMatrix();
            var scene = new Scene();
            scene.Add(Parent);
            Parent.Add(Cube);
            State = new ThreeState(new WebGPURenderer(), scene, camera, true, FrameLoop.Never);
            Controls = new TransformControls(State)
            {
                Object = Cube,
                OnChange = new(this, static (o, _) => ((Rig)o).Changes++)
            };
            Controls.Configure(mode, space, 1, snaps);
            State.AddEditor(Controls);
        }

        /// <summary>Looks straight at the object and draws a frame, which places the handles.</summary>
        internal void Ready()
        {
            State.Scene.UpdateMatrixWorld();
            State.Camera.LookAt(World);
            State.Advance(State.FrameCount * 16);
        }

        internal Vector3 World
        {
            get
            {
                Vector3 position = default;
                return Cube.GetWorldPosition(ref position);
            }
        }

        internal Vector3 Eye
        {
            get
            {
                Vector3 eye = default;
                return State.Camera.GetWorldDirection(ref eye).Negate();
            }
        }

        internal EditPointer At(Vector3 world)
        {
            world.Project(State.Camera);
            return new(new Vector2(world.X, world.Y));
        }

        /// <summary>Presses at one point and moves to another, both given relative to the object.</summary>
        internal bool Drag(TransformAxis axis, Vector3 from, Vector3 to)
        {
            Vector3 origin = World;
            EditPointer a = At(from.Add(origin)), b = At(to.Add(origin));
            Assert.True(Controls.Press(axis, a));
            if (!Controls.Begin())
            {
                Controls.End(false);
                return false;
            }

            Controls.Move(b);
            Controls.End(false);
            return true;
        }

        public void Dispose()
        {
            State.MarkDisposed();
            State.Renderer.Dispose();
            Controls.Dispose();
        }
    }

    public static TheoryData<bool, TransformSpace, string, bool> Moves()
    {
        var data = new TheoryData<bool, TransformSpace, string, bool>();
        foreach (bool ortho in new[] { false, true })
            foreach (TransformSpace space in Enum.GetValues<TransformSpace>())
                foreach (string axis in new[] { "X", "Y", "Z", "XY", "YZ", "XZ", "XYZ" })
                    foreach (bool snap in new[] { false, true })
                        data.Add(ortho, space, axis, snap);
        return data;
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public void MovesAlongItsAxesUnderAShearedParent(bool ortho, TransformSpace space, string name, bool snap)
    {
        const float Grid = .25f;
        TransformAxis axis = Enum.Parse<TransformAxis>(name);
        using var rig = new Rig(ortho, TransformMode.Translate, space, snap ? new(Grid, 0, 0) : default);
        rig.Parent.Position.Set(.4f, -.3f, .2f);
        rig.Parent.Rotation = new(.3f, .5f, -.2f);
        rig.Parent.Scale.Set(1.5f, .8f, 2);
        rig.Cube.Position.Set(.31f, .17f, -.23f);
        rig.Cube.Rotation = new(.2f, -.4f, .6f);
        rig.Ready();

        // The directions the arrows point in.
        Quaternion axes = new();
        if (space == TransformSpace.Local && axis != TransformAxis.XYZ) axes = Rotation(rig.Cube.MatrixWorld);
        Vector3 travel = new(.7f, .6f, -.8f);
        travel.Multiply(TransformGizmo.UnitOf(axis)).ApplyQuaternion(axes);
        if (axis == TransformAxis.XYZ) travel.ProjectOnPlane(rig.Eye);
        Vector3 before = rig.World, start = rig.Cube.Position;
        Vector3 grip = travel.Clone().MultiplyScalar(.5f);
        Assert.True(rig.Drag(axis, grip, grip.Clone().Add(travel)));

        Vector3 expected = before.Clone().Add(travel);
        if (!snap)
        {
            Near(expected, rig.World, Close);
            return;
        }

        if (axes.Equals(new Quaternion()))
        {
            for (int i = 0; i < 3; i++)
            {
                bool selected = ((int)axis & (1 << i)) != 0;
                float want = expected.GetComponent(i);
                if (selected) want = MathF.Round(want / Grid) * Grid;
                Assert.Equal(want, rig.World.GetComponent(i), Close);
            }

            return;
        }

        // Local steps: the grid is the parent's, turned like the object.
        Quaternion back = rig.Cube.Quaternion;
        back.Invert();
        Vector3 now = rig.Cube.Position, was = start, wish = expected;
        wish.ApplyMatrix4(rig.Parent.MatrixWorld.Clone().Invert());
        now.ApplyQuaternion(back);
        was.ApplyQuaternion(back);
        wish.ApplyQuaternion(back);
        for (int i = 0; i < 3; i++)
        {
            bool selected = ((int)axis & (1 << i)) != 0;
            Assert.Equal(selected ? MathF.Round(wish.GetComponent(i) / Grid) * Grid : wish.GetComponent(i), now.GetComponent(i), 2 * Close);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScalesAlongTheObjectsOwnAxesInBothSpaces(bool ortho)
    {
        foreach (TransformSpace space in Enum.GetValues<TransformSpace>())
        {
            foreach (TransformAxis axis in new[] { TransformAxis.X, TransformAxis.Y, TransformAxis.Z, TransformAxis.XY, TransformAxis.YZ, TransformAxis.XZ })
            {
                using var rig = Turned(ortho, TransformMode.Scale, space);
                Vector3 unit = TransformGizmo.UnitOf(axis), from = unit;
                from.ApplyQuaternion(Rotation(rig.Cube.MatrixWorld));
                Assert.True(rig.Drag(axis, from, from.Clone().MultiplyScalar(1.6f)));
                Near(new(1.2f * (unit.X > 0 ? 1.6f : 1), .7f * (unit.Y > 0 ? 1.6f : 1), .9f * (unit.Z > 0 ? 1.6f : 1)), rig.Cube.Scale, 5 * Close);
            }

            using var centre = Turned(ortho, TransformMode.Scale, space);
            Vector3 grip = Across(centre);
            Assert.True(centre.Drag(TransformAxis.XYZ, grip, grip.Clone().MultiplyScalar(-2)));
            Near(new(-2.4f, -1.4f, -1.8f), centre.Cube.Scale, 5 * Close);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScalesInSteps(bool ortho)
    {
        const float Grid = .25f;
        foreach (TransformSpace space in Enum.GetValues<TransformSpace>())
        {
            foreach (TransformAxis axis in new[] { TransformAxis.X, TransformAxis.Y, TransformAxis.Z, TransformAxis.XY, TransformAxis.YZ, TransformAxis.XZ })
            {
                using var rig = Turned(ortho, TransformMode.Scale, space, new(0, 0, Grid));
                Vector3 unit = TransformGizmo.UnitOf(axis), from = unit, was = rig.Cube.Scale;
                from.ApplyQuaternion(Rotation(rig.Cube.MatrixWorld));
                Assert.True(rig.Drag(axis, from, from.Clone().MultiplyScalar(1.6f)));
                for (int i = 0; i < 3; i++)
                {
                    float want = was.GetComponent(i);
                    if (unit.GetComponent(i) > 0) want = MathF.Round(want * 1.6f / Grid) * Grid;
                    Assert.Equal(want, rig.Cube.Scale.GetComponent(i), Close);
                }
            }
        }
    }

    /// <summary>A parent with uneven scale does not skew a child that is not turned, so all modes work there.</summary>
    [Theory]
    [InlineData(false, TransformSpace.World)]
    [InlineData(false, TransformSpace.Local)]
    [InlineData(true, TransformSpace.World)]
    [InlineData(true, TransformSpace.Local)]
    public void TurnsAndScalesUnderAStretchedParent(bool ortho, TransformSpace space)
    {
        foreach (float snap in new[] { 0, .25f })
        {
            foreach (TransformAxis axis in new[] { TransformAxis.X, TransformAxis.Y, TransformAxis.Z })
            {
                using var scale = Stretched(ortho, TransformMode.Scale, space, new(0, 0, snap));
                Quaternion parent = Rotation(scale.Parent.MatrixWorld);
                Vector3 unit = TransformGizmo.UnitOf(axis), from = unit;
                from.ApplyQuaternion(parent);
                Assert.True(scale.Drag(axis, from, from.Clone().MultiplyScalar(1.6f)));
                float grown = snap > 0 ? MathF.Round(1.6f / snap) * snap : 1.6f;
                Near(new(unit.X > 0 ? grown : 1, unit.Y > 0 ? grown : 1, unit.Z > 0 ? grown : 1), scale.Cube.Scale, 5 * Close);

                using var turn = Stretched(ortho, TransformMode.Rotate, space, new(0, snap, 0));
                Vector3 around = unit, eye = turn.Eye, grip = Across(turn);
                if (space == TransformSpace.Local) around.ApplyQuaternion(parent);
                Vector3 pull = around.Clone().Cross(eye).Normalize().MultiplyScalar(.3f);
                float angle = .3f * 20 / turn.World.DistanceTo(turn.State.Camera.Position);
                if (snap > 0) angle = MathF.Round(angle / snap) * snap;
                Assert.True(turn.Drag(axis, grip, grip.Clone().Add(pull)));

                // Seen without the parent's stretch, the turn is the one the ring showed.
                Quaternion expected = default, back = parent.Clone().Invert();
                expected.SetFromAxisAngle(around, angle).Multiply(parent);
                SameTurn(back.Multiply(expected), turn.Cube.Quaternion);
            }
        }
    }

    /// <summary>r186 turns some of these against the pointer: a mirror flips the axis the ring shows.</summary>
    [Theory]
    [InlineData(true, false, 0, 0)]
    [InlineData(true, false, 1, 0)]
    [InlineData(true, false, 2, 0)]
    [InlineData(false, true, 0, 0)]
    [InlineData(false, true, 1, 0)]
    [InlineData(false, true, 2, 0)]
    [InlineData(true, true, 0, 0)]
    [InlineData(true, true, 1, 0)]
    [InlineData(true, true, 2, 0)]
    [InlineData(true, false, 0, .25f)]
    [InlineData(true, false, 1, .25f)]
    [InlineData(true, false, 2, .25f)]
    [InlineData(false, true, 0, .25f)]
    [InlineData(false, true, 1, .25f)]
    [InlineData(false, true, 2, .25f)]
    [InlineData(true, true, 0, .25f)]
    [InlineData(true, true, 1, .25f)]
    [InlineData(true, true, 2, .25f)]
    public void MirroredObjectsTurnWithThePointer(bool cube, bool parent, int mirrored, float step)
    {
        foreach (TransformSpace space in Enum.GetValues<TransformSpace>())
        {
            foreach (TransformAxis axis in new[] { TransformAxis.X, TransformAxis.Y, TransformAxis.Z, TransformAxis.E, TransformAxis.XYZE })
            {
                using var rig = Turned(false, TransformMode.Rotate, space, new(0, step, 0));
                if (parent) rig.Cube.Scale = new(1, 1, 1);
                if (cube) rig.Cube.Scale = Mirror(rig.Cube.Scale);
                if (parent) rig.Parent.Scale = Mirror(rig.Parent.Scale);
                rig.Ready();
                Matrix4 before = rig.Cube.MatrixWorld;
                Vector3 eye = rig.Eye, around = eye, grip = Across(rig), to = grip;
                float angle = .4f;
                if (axis == TransformAxis.E) to.ApplyAxisAngle(eye, angle);
                else
                {
                    around = axis == TransformAxis.XYZE ? grip : TransformGizmo.UnitOf(axis);
                    if (space == TransformSpace.Local && axis != TransformAxis.XYZE) around.ApplyQuaternion(Rotation(before));
                    to.Add(around.Clone().Cross(eye).Normalize().MultiplyScalar(.3f));
                    angle = .3f * 20 / rig.World.DistanceTo(rig.State.Camera.Position);
                }

                if (step > 0) angle = MathF.Round(angle / step) * step;
                Assert.True(rig.Drag(axis, grip, to));
                rig.Cube.UpdateWorldMatrix(true, false);
                for (int i = 0; i < 3; i++)
                {
                    Vector3 expected = default, actual = default;
                    expected.SetFromMatrixColumn(before, i).ApplyAxisAngle(around, angle);
                    Near(expected, actual.SetFromMatrixColumn(rig.Cube.MatrixWorld, i), 5 * Close);
                }
            }
        }

        Vector3 Mirror(Vector3 scale)
        {
            scale.SetComponent(mirrored, -scale.GetComponent(mirrored));
            return scale;
        }
    }

    [Fact]
    public void AnUnknownModeIsRefusedWhereItIsSet()
    {
        using var rig = new Rig(false, TransformMode.Translate, TransformSpace.World);
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Controls.Configure((TransformMode)3, TransformSpace.World, 1, default));
    }

    [Fact]
    public void ScaleStepsNeverReachZero()
    {
        using var rig = Turned(false, TransformMode.Scale, TransformSpace.World, new(0, 0, .5f));
        Vector3 from = new Vector3(1, 0, 0).ApplyQuaternion(Rotation(rig.Cube.MatrixWorld));
        Assert.True(rig.Drag(TransformAxis.X, from, from.Clone().MultiplyScalar(1.6f)));
        Near(new(2, .7f, .9f), rig.Cube.Scale, Close);
        Assert.True(rig.Drag(TransformAxis.X, from, from.Clone().MultiplyScalar(.02f)));
        Near(new(.5f, .7f, .9f), rig.Cube.Scale, Close);
    }

    [Theory]
    [InlineData(false, TransformSpace.World, 0f)]
    [InlineData(false, TransformSpace.World, .25f)]
    [InlineData(false, TransformSpace.Local, 0f)]
    [InlineData(false, TransformSpace.Local, .25f)]
    [InlineData(true, TransformSpace.World, 0f)]
    [InlineData(true, TransformSpace.World, .25f)]
    [InlineData(true, TransformSpace.Local, 0f)]
    [InlineData(true, TransformSpace.Local, .25f)]
    public void TurnsAroundItsAxis(bool ortho, TransformSpace space, float snap)
    {
        foreach (TransformAxis axis in new[] { TransformAxis.X, TransformAxis.Y, TransformAxis.Z, TransformAxis.E, TransformAxis.XYZE })
        {
            using var rig = Turned(ortho, TransformMode.Rotate, space, new(0, snap, 0));
            Quaternion before = Rotation(rig.Cube.MatrixWorld);
            Vector3 eye = rig.Eye, grip = Across(rig), to = grip, around = eye;
            float distance = rig.World.DistanceTo(rig.State.Camera.Position), angle;
            if (axis == TransformAxis.E)
            {
                // The object follows the pointer around the line of sight.
                angle = .6f;
                to.ApplyAxisAngle(eye, angle);
            }
            else
            {
                Vector3 pull;
                if (axis == TransformAxis.XYZE)
                {
                    pull = grip.Clone().ApplyAxisAngle(eye, 1);
                    around.CrossVectors(pull, eye).Normalize();
                    // Pulling to the right brings the left side to the front.
                }
                else
                {
                    around = TransformGizmo.UnitOf(axis);
                    if (space == TransformSpace.Local) around.ApplyQuaternion(before);
                    pull = around.Clone().Cross(eye);
                }

                pull.Normalize().MultiplyScalar(.3f);
                to.Add(pull);
                angle = .3f * 20 / distance;
                if (axis == TransformAxis.XYZE) angle *= MathF.Sign(pull.Dot(around.Clone().Cross(eye)));
            }

            Assert.True(rig.Drag(axis, grip, to));
            if (snap > 0) angle = MathF.Round(angle / snap) * snap;
            Quaternion expected = default;
            expected.SetFromAxisAngle(around, angle).Multiply(before);
            SameTurn(expected, Rotation(rig.Cube.MatrixWorld, rig.Cube));
            Assert.Equal(1, rig.Changes);
        }
    }

    [Fact]
    public void ARingSeenFaceOnFollowsThePointerAround()
    {
        foreach (float side in new[] { 1f, -1f })
        {
            using var rig = new Rig(false, TransformMode.Rotate, TransformSpace.World);
            rig.State.Camera.Position.Set(0, 0, 6 * side);
            rig.Ready();
            Vector3 to = new Vector3(1, 0, 0).ApplyAxisAngle(new(0, 0, 1), .4f);
            Assert.True(rig.Drag(TransformAxis.Z, new(1, 0, 0), to));
            Assert.Equal(.4f, rig.Cube.Rotation.Z, Close);
        }
    }

    [Theory]
    [InlineData(TransformMode.Translate, "flat", false)]
    [InlineData(TransformMode.Rotate, "flat", false)]
    [InlineData(TransformMode.Scale, "flat", false)]
    [InlineData(TransformMode.Translate, "sheared", true)]
    [InlineData(TransformMode.Rotate, "sheared", false)]
    [InlineData(TransformMode.Scale, "sheared", false)]
    [InlineData(TransformMode.Translate, "manual matrix", false)]
    [InlineData(TransformMode.Translate, "foreign scene", false)]
    [InlineData(TransformMode.Translate, "hidden", false)]
    public void RefusesWhatItCannotEdit(TransformMode mode, string how, bool works)
    {
        using var rig = new Rig(false, mode, TransformSpace.World);
        rig.Ready();
        rig.Parent.Rotation = new(0, 0, .5f);
        rig.Cube.Rotation = new(0, 0, .3f);
        switch (how)
        {
            case "flat": rig.Parent.Scale.Set(1, 0, 1); break;
            case "sheared": rig.Parent.Scale.Set(1, 2, 1); break;
            case "manual matrix": rig.Cube.MatrixAutoUpdate = false; break;
            case "foreign scene": new Scene().Add(rig.Cube); break;
            default: rig.Parent.Visible = false; break;
        }

        var before = (rig.Cube.Position, rig.Cube.Quaternion, rig.Cube.Scale);
        TransformAxis axis = mode == TransformMode.Rotate ? TransformAxis.E : TransformAxis.XY;
        Assert.Equal(works, rig.Drag(axis, new(.5f, .5f, 0), new(.9f, .8f, 0)));
        Assert.Equal(!works, before.Equals((rig.Cube.Position, rig.Cube.Quaternion, rig.Cube.Scale)));
        Assert.Equal(works ? 1 : 0, rig.Changes);
    }

    [Fact]
    public void IgnoresMovesThatMissThePlaneOrMakeNoSense()
    {
        using var rig = new Rig(false, TransformMode.Translate, TransformSpace.World);
        rig.State.Camera.Position.Set(0, 1, 5);
        rig.State.Scene.UpdateMatrixWorld();
        rig.State.Camera.Rotation = new();
        rig.State.Advance(0);
        Assert.True(rig.Controls.Press(TransformAxis.XZ, rig.At(new(.3f, 0, .3f))));
        Assert.True(rig.Controls.Begin());
        rig.Controls.Move(rig.At(new(.8f, 0, .3f)));
        Vector3 good = rig.Cube.Position;
        Assert.Equal(.5f, good.X, Close);
        foreach (Vector2 ndc in new Vector2[] { new(0, 0), new(0, .5f) })
        {
            // The horizon and the sky.
            rig.Controls.Move(new EditPointer(ndc));
            Assert.Equal(good, rig.Cube.Position);
        }

        Assert.Equal(1, rig.Changes);
        rig.Controls.End(true);
        Assert.Equal(default, rig.Cube.Position);
    }

    [Fact]
    public void AScaleThroughThePivotStaysAwayFromZeroAndInfinity()
    {
        using var rig = new Rig(false, TransformMode.Scale, TransformSpace.World);
        rig.Ready();
        Assert.True(rig.Drag(TransformAxis.XYZ, default, new(1, 1, 0)));
        Assert.Equal(new Vector3(1, 1, 1), rig.Cube.Scale);
        Assert.Equal(0, rig.Changes);
        Vector3 grip = Across(rig);
        rig.Drag(TransformAxis.XYZ, grip, default);
        Assert.True(rig.Cube.Scale.LengthSq() > 0 && float.IsFinite(rig.Cube.Scale.LengthSq()));
    }

    [Fact]
    public void ModeSpaceAndSnapChangesWaitForTheNextEdit()
    {
        using var rig = new Rig(false, TransformMode.Translate, TransformSpace.World);
        rig.Ready();
        Assert.True(rig.Controls.Press(TransformAxis.X, rig.At(new(.5f, 0, 0))));
        Assert.True(rig.Controls.Begin());
        rig.Controls.Configure(TransformMode.Rotate, TransformSpace.Local, 1, new(1, 1, 1));
        rig.State.Advance(16);
        Assert.Equal(TransformMode.Translate, rig.Controls.Gizmo.Mode);
        rig.Controls.Move(rig.At(new(.8f, 0, 0)));
        rig.Controls.End(false);
        Near(new(.3f, 0, 0), rig.Cube.Position, Close);
        Assert.Equal(new Quaternion(), rig.Cube.Quaternion);
        rig.State.Advance(32);
        Assert.Equal(TransformMode.Rotate, rig.Controls.Gizmo.Mode);
    }

    [Fact]
    public void APivotedObjectFollowsThePointer()
    {
        using var rig = new Rig(false, TransformMode.Translate, TransformSpace.World);
        rig.Cube.Pivot = new Vector3(.5f, .5f, 0);
        rig.Cube.Rotation = new(0, 0, 1);
        rig.Ready();
        Vector3 before = rig.World;
        Assert.True(rig.Drag(TransformAxis.X, new(.5f, 0, 0), new(1.1f, 0, 0)));
        Near(before.Add(new(.6f, 0, 0)), rig.World, Close);
    }

    /// <summary>An object with its own turn under a turned, evenly scaled parent.</summary>
    private static Rig Turned(bool ortho, TransformMode mode, TransformSpace space, Vector3 snaps = default)
    {
        var rig = new Rig(ortho, mode, space, snaps);
        rig.Parent.Position.Set(.4f, -.3f, .2f);
        rig.Parent.Rotation = new(.3f, .5f, -.2f);
        rig.Parent.Scale.Set(1.5f, 1.5f, 1.5f);
        rig.Cube.Position.Set(.31f, .17f, -.23f);
        rig.Cube.Rotation = new(.2f, -.4f, .6f);
        rig.Cube.Scale.Set(1.2f, .7f, .9f);
        rig.Ready();
        return rig;
    }

    private static Rig Stretched(bool ortho, TransformMode mode, TransformSpace space, Vector3 snaps)
    {
        var rig = new Rig(ortho, mode, space, snaps);
        rig.Parent.Position.Set(.4f, -.3f, .2f);
        rig.Parent.Rotation = new(.3f, .5f, -.2f);
        rig.Parent.Scale.Set(1.5f, .8f, 2);
        rig.Cube.Position.Set(.31f, .17f, -.23f);
        rig.Ready();
        return rig;
    }

    /// <summary>At most 1e-4 rad apart. Taken from the difference: a dot product near 1 cannot resolve that in single precision.</summary>
    private static void SameTurn(Quaternion expected, Quaternion actual)
    {
        Quaternion difference = expected.Clone().Invert().Multiply(actual);
        float angle = 2 * new Vector3(difference.X, difference.Y, difference.Z).Length();
        Assert.True(angle <= 1e-4f, $"{angle} rad apart");
    }

    /// <summary>A unit vector across the line of sight.</summary>
    private static Vector3 Across(Rig rig) => new Vector3(.3f, 1, .2f).Cross(rig.Eye).Normalize();

    private static Quaternion Rotation(Matrix4 world, Object3D? refresh = null)
    {
        if (refresh != null)
        {
            refresh.UpdateWorldMatrix(true, false);
            world = refresh.MatrixWorld;
        }

        Vector3 position = default, scale = default;
        Quaternion rotation = new();
        world.Decompose(ref position, ref rotation, ref scale);
        return rotation.Normalize();
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance) =>
        Assert.True(expected.DistanceTo(actual) <= tolerance, $"expected {expected}, got {actual}");
}
