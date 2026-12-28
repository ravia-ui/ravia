// Ported from three.js r186 (src/animation/tracks), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Single numbers, such as <c>".material.opacity"</c>.</summary>
public sealed class NumberKeyframeTrack : KeyframeTrack
{
    /// <summary>Creates the track.</summary>
    public NumberKeyframeTrack(string name, float[] times, float[] values, Interpolation interpolation = Interpolation.Linear)
        : base(name, times, values, interpolation) { }

    /// <inheritdoc/>
    public override string ValueTypeName => "number";

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new NumberKeyframeTrack(Name, times, values, interpolation);
}

/// <summary>Vectors, such as <c>"Box.position"</c>.</summary>
public sealed class VectorKeyframeTrack : KeyframeTrack
{
    /// <summary>Creates the track.</summary>
    public VectorKeyframeTrack(string name, float[] times, float[] values, Interpolation interpolation = Interpolation.Linear)
        : base(name, times, values, interpolation) { }

    /// <inheritdoc/>
    public override string ValueTypeName => "vector";

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new VectorKeyframeTrack(Name, times, values, interpolation);
}

/// <summary>Colours in the linear working space, such as <c>".material.color"</c>.</summary>
public sealed class ColorKeyframeTrack : KeyframeTrack
{
    /// <summary>Creates the track.</summary>
    public ColorKeyframeTrack(string name, float[] times, float[] values, Interpolation interpolation = Interpolation.Linear)
        : base(name, times, values, interpolation) { }

    /// <inheritdoc/>
    public override string ValueTypeName => "color";

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new ColorKeyframeTrack(Name, times, values, interpolation);
}

/// <summary>Turns, such as <c>"Arm.quaternion"</c>. Between two keys they take the shortest way.</summary>
public sealed class QuaternionKeyframeTrack : KeyframeTrack
{
    /// <summary>Creates the track.</summary>
    public QuaternionKeyframeTrack(string name, float[] times, float[] values, Interpolation interpolation = Interpolation.Linear)
        : base(name, times, values, interpolation)
    {
        if (PropertySize != 4) throw new ArgumentException($"A quaternion has four numbers; track {name} has {PropertySize}.");
    }

    /// <inheritdoc/>
    public override string ValueTypeName => "quaternion";

    internal override uint Mix => ThreeAnimation.MixQuaternion;

    private protected override bool Supports(Interpolation interpolation) =>
        interpolation is Interpolation.Discrete or Interpolation.Linear or Interpolation.CubicSpline;

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new QuaternionKeyframeTrack(Name, times, values, interpolation);
}

/// <summary>On and off, such as <c>"Lamp.visible"</c>.</summary>
public sealed class BooleanKeyframeTrack : KeyframeTrack
{
    /// <summary>Creates the track.</summary>
    public BooleanKeyframeTrack(string name, float[] times, bool[] values)
        : this(name, times, Array.ConvertAll(values, static v => v ? 1f : 0f)) { }

    private BooleanKeyframeTrack(string name, float[] times, float[] values)
        : base(name, times, values, Interpolation.Discrete) { }

    /// <inheritdoc/>
    public override string ValueTypeName => "bool";

    internal override uint Mix => ThreeAnimation.MixSelect;

    private protected override bool Supports(Interpolation interpolation) => interpolation == Interpolation.Discrete;

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new BooleanKeyframeTrack(Name, times, values);
}

/// <summary>Texts, such as <c>"Sign.name"</c>.</summary>
public sealed class StringKeyframeTrack : KeyframeTrack
{
    private readonly string[] _texts;

    /// <summary>Creates the track.</summary>
    public StringKeyframeTrack(string name, float[] times, string[] values)
        : this(name, times, Indices(values), [.. values]) { }

    private StringKeyframeTrack(string name, float[] times, float[] values, string[] texts)
        : base(name, times, values, Interpolation.Discrete) => _texts = texts;

    /// <inheritdoc/>
    public override string ValueTypeName => "string";

    internal override string[] Texts => _texts;

    internal override uint Mix => ThreeAnimation.MixSelect;

    private protected override bool Supports(Interpolation interpolation) => interpolation == Interpolation.Discrete;

    private protected override KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation) =>
        new StringKeyframeTrack(Name, times, values, _texts);

    /// <summary>Equal texts get the same number, so that keys can be compared.</summary>
    private static float[] Indices(string[] texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var first = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new float[texts.Length];
        for (int i = 0; i < texts.Length; i++) result[i] = first.TryAdd(texts[i], i) ? i : first[texts[i]];
        return result;
    }
}
