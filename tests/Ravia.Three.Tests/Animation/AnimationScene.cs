using System.Text.Json;

namespace Ravia.Three.Tests.Animation;

/// <summary>The scene and the clips of tools/three-reference/animation-traces.mjs, and what three.js r186 did with them.</summary>
internal sealed class AnimationScene
{
    internal static readonly double[] Deltas = [1 / 60d, 1 / 60d, .031, .008, .05];
    private static readonly Lazy<JsonDocument> Recorded = new(static () => JsonDocument.Parse(File.ReadAllBytes(Fixture("mixer.json"))));

    internal AnimationScene()
    {
        Material = new MeshStandardMaterial { Opacity = .5f };
        Arm = new Mesh(new BufferGeometry(), Material) { Name = "Arm", Position = (.5f, -1, 2) };
        Arm.Quaternion = Turn(.25f, .5f, -.125f);
        Root.Add(Arm);
        Mixer = new AnimationMixer(Root);
    }

    internal Group Root { get; } = new();
    internal Mesh Arm { get; }
    internal MeshStandardMaterial Material { get; }
    internal AnimationMixer Mixer { get; }

    internal static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Animation", name);

    internal static JsonElement Trace(string name) => Recorded.Value.RootElement.GetProperty(name);

    internal static Quaternion Turn(float x, float y, float z) => new Quaternion().SetFromEuler(new Euler(x, y, z));

    internal static AnimationClip Walk() => new("Walk",
    [
        new VectorKeyframeTrack("Arm.position", [0, .4f, 1.2f], [0, 0, 0, 1, 2, 3, 0, 0, 0]),
        new QuaternionKeyframeTrack("Arm.quaternion", [0, .6f, 1.2f], Turns(Turn(0, 0, 0), Turn(0, 1.5f, 0), Turn(0, 0, 0)))
    ]);

    internal static AnimationClip Run() => new("Run",
    [
        new VectorKeyframeTrack("Arm.position", [0, .3f, .8f], [5, 0, 0, 6, -2, 1, 5, 0, 0]),
        new QuaternionKeyframeTrack("Arm.quaternion", [0, .5f, .8f], Turns(Turn(.5f, 0, 0), Turn(0, 0, 2), Turn(.5f, 0, 0)))
    ]);

    internal static AnimationClip Nod() => new("Nod",
    [
        new VectorKeyframeTrack("Arm.position", [0, .5f, 1], [0, 1, 0, 0, 3, 0, 0, 1, 0]),
        new QuaternionKeyframeTrack("Arm.quaternion", [0, .5f, 1], Turns(Turn(0, 0, .25f), Turn(0, 0, .75f), Turn(0, 0, .25f)))
    ]);

    internal static AnimationClip Curve() => new("Curve",
        [new VectorKeyframeTrack("Arm.position", [0, .25f, .5f, 1], [0, 0, 0, 1, 2, 0, 0, 3, 1, 4, 0, 0], Interpolation.Smooth)]);

    internal static AnimationClip States() => new("States",
    [
        new BooleanKeyframeTrack(".visible", [0, .3f, .6f], [true, false, true]),
        new StringKeyframeTrack("Arm.name", [0, .4f, .8f], ["Arm", "one", "two"]),
        new ColorKeyframeTrack("Arm.material.color", [0, .5f, 1], [1, 0, 0, 0, 1, 0, 0, 0, 1]),
        new NumberKeyframeTrack("Arm.material.opacity", [0, 1], [0, 1], Interpolation.Discrete),
        new NumberKeyframeTrack("Arm.scale[y]", [0, 1], [1, 3])
    ]);

    internal static float[] Turns(params ReadOnlySpan<Quaternion> turns)
    {
        var values = new float[turns.Length * 4];
        for (int i = 0; i < turns.Length; i++) turns[i].ToArray(values, i * 4);
        return values;
    }

    /// <summary>One line of a trace.</summary>
    internal double[] Values() =>
    [
        Arm.Position.X, Arm.Position.Y, Arm.Position.Z, Arm.Quaternion.X, Arm.Quaternion.Y, Arm.Quaternion.Z, Arm.Quaternion.W,
        Arm.Scale.Y, Material.Color.R, Material.Color.G, Material.Color.B, Material.Opacity, Root.Visible ? 1 : 0,
        Array.IndexOf(["Arm", "one", "two"], Arm.Name)
    ];
}
