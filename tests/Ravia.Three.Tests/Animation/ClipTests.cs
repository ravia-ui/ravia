using Xunit;

namespace Ravia.Three.Tests.Animation;

/// <summary>Tracks, clips, paths and tools.</summary>
public sealed class ClipTests
{
    private static NumberKeyframeTrack Track(params float[] values) =>
        new(".material.opacity", [.. Enumerable.Range(0, values.Length).Select(static i => (float)i)], values);

    [Fact]
    public void KeysThatCannotPlayAreRefused()
    {
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("", [0], [0]));
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("a.b", [], []));
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("a.b", [0, 1], [0, 1, 2]));
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("a.b", [1, 0], [0, 1]));
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("a.b", [float.NaN], [0]));
        Assert.Throws<ArgumentException>(static () => new NumberKeyframeTrack("a.b", [0], [0, 0], Interpolation.CubicSpline));
        Assert.Throws<ArgumentException>(static () => new QuaternionKeyframeTrack("a.b", [0], [0, 0, 0]));
        Assert.Throws<ArgumentOutOfRangeException>(static () => Track(0).Shift(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(static () => Track(0).Scale(0));
        Assert.Throws<ArgumentOutOfRangeException>(static () => new AnimationClip("a", [], double.NaN));
    }

    [Fact]
    public void ATrackKeepsAnInterpolationItCannotDo()
    {
        var turn = new QuaternionKeyframeTrack("a.quaternion", [0], [0, 0, 0, 1], Interpolation.Smooth);
        Assert.Equal(Interpolation.Linear, turn.Interpolation);
        Assert.Equal(Interpolation.Discrete, turn.SetInterpolation(Interpolation.Discrete).SetInterpolation(Interpolation.Smooth).Interpolation);
        Assert.Equal(Interpolation.Discrete, new BooleanKeyframeTrack("a.visible", [0], [true]).SetInterpolation(Interpolation.Linear).Interpolation);
        Assert.Equal(Interpolation.Discrete, new StringKeyframeTrack("a.name", [0], ["x"]).SetInterpolation(Interpolation.Linear).Interpolation);
        Assert.Equal(Interpolation.Linear, Track(1, 2).SetInterpolation(Interpolation.CubicSpline).Interpolation);

        // The numbers of a cubic spline are tangents and values; three values per key are not one.
        Assert.Equal(Interpolation.Linear, new VectorKeyframeTrack("a.position", [0], [1, 2, 3]).SetInterpolation(Interpolation.CubicSpline).Interpolation);
        var spline = new NumberKeyframeTrack("a.b", [0], [0, 1, 0], Interpolation.CubicSpline);
        Assert.Equal(Interpolation.CubicSpline, spline.SetInterpolation(Interpolation.Linear).Interpolation);
    }

    [Fact]
    public void ShiftScaleTrimAndOptimize()
    {
        KeyframeTrack track = Track(1, 1, 1, 2, 3).Shift(1).Scale(2);
        Assert.Equal([2f, 4, 6, 8, 10], track.Times.ToArray());
        Assert.Equal([2f, 6, 8, 10], track.Optimize().Times.ToArray());
        Assert.Equal([1f, 1, 2, 3], track.Values.ToArray());
        Assert.Equal([1f, 2], track.Trim(5, 8).Values.ToArray());
        Assert.Equal([6f], track.Trim(0, 1).Times.ToArray());
        Assert.Same(track, track.Shift(0).Scale(1).Trim(0, 100).Optimize());
        Assert.True(track.Validate());
        Assert.False(Track(1, float.NaN).Validate());

        // Keys at one time, and smooth keys that repeat but shape the curve.
        Assert.Equal([0f, 1, 2], new NumberKeyframeTrack("a.b", [0, 1, 1, 2], [1, 2, 3, 4]).Optimize().Times.ToArray());
        Assert.Equal(3, new NumberKeyframeTrack("a.b", [0, 1, 2], [1, 1, 1], Interpolation.Smooth).Optimize().Times.Length);
    }

    [Fact]
    public void ClipsCopyTrimAndAreFoundByName()
    {
        var clip = new AnimationClip("Fade", [Track(1, 2, 3, 4)], blendMode: AnimationBlendMode.Additive);
        Assert.Equal(3, clip.Duration);
        AnimationClip copy = clip.Clone();
        copy.Duration = 1;
        copy.Trim();
        Assert.Equal(2, copy.Tracks[0].Times.Length);
        Assert.Equal(4, clip.Tracks[0].Times.Length);
        Assert.Equal((AnimationBlendMode.Additive, "Fade"), (copy.BlendMode, copy.Name));
        Assert.Equal(1, copy.Optimize().ResetDuration().Duration);
        Assert.True(copy.Validate());
        Assert.False(new AnimationClip("Bad", [Track(float.NaN)]).Validate());
        copy.Name = "Other";
        Assert.Same(copy, AnimationClip.FindByName([clip, copy], "Other"));
        Assert.Null(AnimationClip.FindByName([clip, copy], "Third"));
        Assert.Equal(0, new AnimationClip("Empty", []).Duration);
    }

    [Fact]
    public void CopiesKeepTypeTextsAndInterpolation()
    {
        KeyframeTrack[] tracks =
        [
            new ColorKeyframeTrack("a.color", [0], [1, 2, 3], Interpolation.Smooth), new BooleanKeyframeTrack("a.visible", [0], [true]),
            new StringKeyframeTrack("a.name", [0, 1], ["x", "y"]), new QuaternionKeyframeTrack("a.quaternion", [0], [0, 0, 0, 1]),
            new VectorKeyframeTrack("a.scale", [0], [1, 2, 3]), Track(1)
        ];
        string[] names = ["color", "bool", "string", "quaternion", "vector", "number"];
        for (int i = 0; i < tracks.Length; i++)
        {
            KeyframeTrack copy = tracks[i].Clone();
            Assert.Equal(names[i], copy.ValueTypeName);
            Assert.Same(tracks[i].GetType(), copy.GetType());
            Assert.Equal((tracks[i].Name, tracks[i].Interpolation), (copy.Name, copy.Interpolation));
            Assert.Equal(tracks[i].Values.ToArray(), copy.Values.ToArray());
            Assert.Same(tracks[i].Texts, copy.Texts);
        }
    }

    [Fact]
    public void TheArraysOfTheCallerNeverChange()
    {
        float[] times = [0, 1], values = [1, 2, 3, 4, 5, 6];
        var track = new VectorKeyframeTrack("a.position", times, values);
        track.Shift(5).Scale(2);
        AnimationUtils.MakeClipAdditive(new AnimationClip("a", [track]));
        Assert.Equal([0f, 1], times);
        Assert.Equal([1f, 2, 3, 4, 5, 6], values);
        Assert.Equal([10f, 12], track.Times.ToArray());
        Assert.Equal([0f, 0, 0, 3, 3, 3], track.Values.ToArray());
    }

    [Fact]
    public void AdditiveClipsMayTakeTheirPoseFromAnotherClip()
    {
        var target = new AnimationClip("Lean",
        [
            new NumberKeyframeTrack("a.scale[x]", [0, 1], [5, 6]), new BooleanKeyframeTrack("a.visible", [0], [true]),
            new VectorKeyframeTrack("a.position", [0], [0, 0, 0, 5, 5, 5, 0, 0, 0], Interpolation.CubicSpline),
            new NumberKeyframeTrack("a.many", [0], [1, 2, 3, 4, 5, 6])
        ]);
        var pose = new AnimationClip("Pose",
        [
            new NumberKeyframeTrack("a.scale[x]", [0, 1], [1, 3]), new NumberKeyframeTrack("a.other", [0], [1]),
            new VectorKeyframeTrack("a.position", [0], [1, 2, 3]), new NumberKeyframeTrack("a.many", [0], [1, 1, 1, 1, 1, 1])
        ]);
        Assert.Same(target, AnimationUtils.MakeClipAdditive(target, 15, pose, 30));
        Assert.Equal(AnimationBlendMode.Additive, target.BlendMode);
        Assert.Equal([3f, 4], target.Tracks[0].Values.ToArray());
        Assert.Equal([0f, 0, 0, 4, 3, 2, 0, 0, 0], target.Tracks[2].Values.ToArray());
        Assert.Equal([0f, 1, 2, 3, 4, 5], target.Tracks[3].Values.ToArray());
    }

    [Fact]
    public void ASubclipWithoutKeysHasNoTracks() =>
        Assert.Empty(AnimationUtils.Subclip(new AnimationClip("a", [Track(1, 2)]), "b", 100, 200).Tracks);

    [Theory]
    [InlineData("Arm.position", "Arm", null, null, "position", null)]
    [InlineData(".visible", "", null, null, "visible", null)]
    [InlineData("a/b:Arm.quaternion", "Arm", null, null, "quaternion", null)]
    [InlineData("Arm.L.position[x]", "Arm.L", null, null, "position", "x")]
    [InlineData("Arm.material.opacity", "Arm", "material", null, "opacity", null)]
    [InlineData("Arm.bones[Hip].scale", "Arm", "bones", "Hip", "scale", null)]
    [InlineData("Arm.materials[2].color[r]", "Arm", "materials", "2", "color", "r")]
    public void PathsHaveTheirParts(string path, string node, string? target, string? targetIndex, string property, string? index)
    {
        Assert.True(PropertyBinding.TryParse(path, out TrackPath result));
        Assert.Equal(new TrackPath(node, target, targetIndex, property, index), result);
    }

    [Theory]
    [InlineData("position")]
    [InlineData("Arm.")]
    [InlineData("Arm.position[]")]
    [InlineData("Arm.position]")]
    [InlineData("Arm[1].position")]
    [InlineData("Arm.[1].position")]
    [InlineData("A[r]m.position")]
    [InlineData("Arm.bones[].position")]
    public void BrokenPathsAreRefused(string path) => Assert.False(PropertyBinding.TryParse(path, out _));

    [Fact]
    public void NodesAreFoundByNameOrId()
    {
        Group root = new() { Name = "Root" }, child = new(), leaf = new() { Name = "Leaf" };
        root.Add(child);
        child.Add(leaf);
        Assert.Same(root, PropertyBinding.FindNode(root, null));
        Assert.Same(root, PropertyBinding.FindNode(root, "."));
        Assert.Same(root, PropertyBinding.FindNode(root, "Root"));
        Assert.Same(leaf, PropertyBinding.FindNode(root, "Leaf"));
        Assert.Same(leaf, PropertyBinding.FindNode(root, leaf.Uuid));
        Assert.Null(PropertyBinding.FindNode(root, "Nobody"));
        Assert.Equal("mixamorigLeft_Arm", PropertyBinding.SanitizeNodeName("mixamo[rig]:Left Arm."));

        // A name with characters that a path cannot have is found by what is left of it.
        leaf.Name = "mixamo[rig]:Left Arm.";
        Assert.Same(leaf, PropertyBinding.FindNode(root, "mixamorigLeft_Arm"));
        Assert.Null(PropertyBinding.FindNode(root, "mixamorigLeft_Ar"));
        Assert.Null(PropertyBinding.FindNode(root, "mixamorigLeft_Arms"));
        Assert.Null(PropertyBinding.FindNode(root, "mixamorigLeft_Leg"));

        // The unique name from a file comes first, until the object gets another name.
        (child.Name, child.ClipName) = ("Left Leg", "Left_Leg_1");
        Assert.Null(PropertyBinding.FindNode(root, "Left_Leg"));
        Assert.Same(child, PropertyBinding.FindNode(root, "Left_Leg_1"));
        Assert.Same(child, PropertyBinding.FindNode(child.Clone(false).Add(child), "Left Leg_1")?.Children[0]);
        child.Name = "Leg";
        Assert.Same(child, PropertyBinding.FindNode(child, "Leg"));
        Assert.Null(PropertyBinding.FindNode(child, "Left_Leg_1"));
    }

    [Fact]
    public void KeysThatWouldLeaveTheNumbersAreRefused()
    {
        var long_ = new NumberKeyframeTrack("a.b", [0, float.MaxValue], [1, 2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => long_.Scale(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => long_.Shift(float.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(static () => new NumberKeyframeTrack("a.b", [-float.MaxValue, 0], [1, 2]).Shift(-float.MaxValue));
        Assert.Equal([0, float.MaxValue], long_.Times.ToArray());
        Assert.Equal(float.MaxValue, new AnimationClip("a", [long_]).Duration);
    }

    [Fact]
    public void AnUnknownInterpolationIsRefused()
    {
        // 2303 is the Bezier interpolation of r186.
        Assert.Throws<ArgumentOutOfRangeException>(static () => new NumberKeyframeTrack("a.b", [0], [1], (Interpolation)2303));
        Assert.Equal(Interpolation.Linear, Track(1).SetInterpolation((Interpolation)2303).Interpolation);
    }

    [Fact]
    public void RepeatedTextsAreOptimizedAway()
    {
        var track = new StringKeyframeTrack("a.name", [0, 1, 2, 3, 4], ["A", "A", "A", "B", "A"]);
        Assert.Equal([0f, 2, 3, 4], track.Optimize().Times.ToArray());
        Assert.Equal(["A", "A", "B", "A"], track.Values.ToArray().Select(i => track.Texts[(int)i]));
        Assert.Throws<ArgumentNullException>(static () => new StringKeyframeTrack("a.name", [0], null!));
    }

    [Fact]
    public void TheReferencePoseAtAnEndIsThatKey()
    {
        // Two keys at one time: r186 takes the first key at the start and the last one at the end.
        Assert.Equal([0f, 2, 4], Additive(0, new NumberKeyframeTrack("a.b", [0, 0, 1], [1, 3, 5])));
        Assert.Equal([-4f, -2, 0], Additive(300, new NumberKeyframeTrack("a.b", [0, 1, 1], [1, 3, 5])));
        Assert.Equal([0f, 0, 0, 0, 4, 0], Additive(-5, new NumberKeyframeTrack("a.b", [0, 1], [0, 1, 0, 0, 5, 0], Interpolation.CubicSpline)));

        static float[] Additive(int frame, KeyframeTrack track) =>
            AnimationUtils.MakeClipAdditive(new AnimationClip("a", [track]), frame).Tracks[0].Values.ToArray();
    }
}
