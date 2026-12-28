// Ported from three.js r186 (src/animation/KeyframeTrack.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: Times and Values are read-only spans, because tracks share arrays, for example those of a glTF file; the methods
// below copy them before the first change. Not ported: Bezier interpolation (COLLADA files) and toJSON.

using System.Diagnostics;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Timed values of one property, for example <c>"Arm.quaternion"</c> (three.js <c>KeyframeTrack</c>).</summary>
/// <remarks>A track reads the arrays it is made with. Do not change them later; methods such as <see cref="Shift"/> work on a copy.</remarks>
public abstract class KeyframeTrack
{
    private float[] _times;
    private float[] _values;
    private bool _own;
    private Interpolation _interpolation;

    private protected KeyframeTrack(string name, float[] times, float[] values, Interpolation interpolation)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(values);
        if (!Enum.IsDefined(interpolation)) throw new ArgumentOutOfRangeException(nameof(interpolation), $"Track {name} has an unknown interpolation, {(int)interpolation}.");
        if (Problem(name, times, values, interpolation) is { } problem) throw new ArgumentException(problem);
        Name = name;
        _times = times;
        _values = values;
        _interpolation = Supports(interpolation) ? interpolation : Interpolation.Linear;
        if (_interpolation != interpolation) Report(interpolation);
    }

    /// <summary>Path of the animated property: node, optional object and property.</summary>
    public string Name { get; }

    /// <summary>Key times in seconds, ascending.</summary>
    public ReadOnlySpan<float> Times => _times;

    /// <summary>The values of all keys, one after the other.</summary>
    public ReadOnlySpan<float> Values => _values;

    /// <summary>How values between two keys are found. Change it with <see cref="SetInterpolation"/>.</summary>
    public Interpolation Interpolation => _interpolation;

    /// <summary>Type of the values: <c>"number"</c>, <c>"vector"</c>, <c>"quaternion"</c>, <c>"color"</c>, <c>"bool"</c> or <c>"string"</c>.</summary>
    public abstract string ValueTypeName { get; }

    /// <summary>Goes up when keys or interpolation change.</summary>
    internal int Version { get; private set; }

    /// <summary>The arrays behind <see cref="Times"/> and <see cref="Values"/>, to tell which tracks share them.</summary>
    internal float[] TimeArray => _times;

    /// <inheritdoc cref="TimeArray"/>
    internal float[] ValueArray => _values;

    /// <summary>What a mixer has to know of the track to find its property.</summary>
    internal TrackTarget Target => new(Name, PropertySize, Mix, Texts != null);

    /// <summary>The texts of a string track; its values are indices.</summary>
    internal virtual string[]? Texts => null;

    internal virtual uint Mix => ThreeAnimation.MixNumber;

    /// <summary>Number of floats of the animated property.</summary>
    internal int PropertySize => _interpolation == Interpolation.CubicSpline ? GetValueSize() / 3 : GetValueSize();

    /// <summary>Number of floats of one key.</summary>
    public int GetValueSize() => _values.Length / _times.Length;

    /// <summary>
    /// Changes the interpolation. One that this type of track cannot do is ignored and reported, as in three.js. So is a change
    /// from or to <see cref="Interpolation.CubicSpline"/>, whose keys also hold tangents.
    /// </summary>
    public KeyframeTrack SetInterpolation(Interpolation interpolation)
    {
        if (!Supports(interpolation) || (interpolation == Interpolation.CubicSpline) != (_interpolation == Interpolation.CubicSpline))
        {
            Report(interpolation);
            return this;
        }

        if (_interpolation != interpolation) Version++;
        _interpolation = interpolation;
        return this;
    }

    /// <summary>Moves all keys in time.</summary>
    public KeyframeTrack Shift(float timeOffset)
    {
        if (!float.IsFinite(timeOffset)) throw new ArgumentOutOfRangeException(nameof(timeOffset));
        if (timeOffset == 0) return this;
        if (!float.IsFinite(_times[0] + timeOffset) || !float.IsFinite(_times[^1] + timeOffset)) throw new ArgumentOutOfRangeException(nameof(timeOffset));
        foreach (ref float time in OwnTimes().AsSpan()) time += timeOffset;
        return this;
    }

    /// <summary>Multiplies all key times.</summary>
    public KeyframeTrack Scale(float timeScale)
    {
        if (!float.IsFinite(timeScale) || timeScale <= 0) throw new ArgumentOutOfRangeException(nameof(timeScale));
        if (timeScale == 1) return this;
        if (!float.IsFinite(_times[0] * timeScale) || !float.IsFinite(_times[^1] * timeScale)) throw new ArgumentOutOfRangeException(nameof(timeScale));
        foreach (ref float time in OwnTimes().AsSpan()) time *= timeScale;
        return this;
    }

    /// <summary>Removes the keys outside a range, but never the last one left.</summary>
    public KeyframeTrack Trim(double startTime, double endTime)
    {
        int count = _times.Length, from = 0, to = count - 1;
        while (from != count && _times[from] < startTime) from++;
        while (to != -1 && _times[to] > endTime) to--;
        to++;
        if (from == 0 && to == count) return this;
        if (from >= to)
        {
            to = Math.Max(to, 1);
            from = to - 1;
        }

        int size = GetValueSize();
        Replace(_times[from..to], _values[(from * size)..(to * size)]);
        return this;
    }

    /// <summary>Whether all values are numbers. The times are checked when a track is made.</summary>
    public bool Validate() => !_values.AsSpan().ContainsAnyExceptInRange(float.NegativeInfinity, float.PositiveInfinity);

    /// <summary>Removes keys that repeat their neighbours.</summary>
    public KeyframeTrack Optimize()
    {
        float[] times = [.. _times], values = [.. _values];
        int size = GetValueSize(), last = times.Length - 1, write = 1;
        for (int i = 1; i < last; i++)
        {
            float time = times[i];
            bool keep = time != times[i + 1] && (i != 1 || time != times[0]);
            if (keep && _interpolation != Interpolation.Smooth)
            {
                ReadOnlySpan<float> key = values.AsSpan(i * size, size);
                keep = !key.SequenceEqual(values.AsSpan((i - 1) * size, size)) || !key.SequenceEqual(values.AsSpan((i + 1) * size, size));
            }

            if (keep) Move(i, write++);
        }

        if (last > 0) Move(last, write++);
        Replace(times[..write], values[..(write * size)]);
        return this;

        void Move(int from, int to)
        {
            times[to] = times[from];
            Array.Copy(values, from * size, values, to * size, size);
        }
    }

    /// <summary>An independent copy.</summary>
    public KeyframeTrack Clone() => With([.. _times], [.. _values]);

    /// <summary>A track with the same name and type and other keys.</summary>
    internal KeyframeTrack With(float[] times, float[] values) => Create(times, values, _interpolation);

    private protected abstract KeyframeTrack Create(float[] times, float[] values, Interpolation interpolation);

    private protected virtual bool Supports(Interpolation interpolation) => Enum.IsDefined(interpolation);

    /// <summary>The values for a change in place.</summary>
    internal Span<float> OwnValues()
    {
        Own();
        return _values;
    }

    private static string? Problem(string name, ReadOnlySpan<float> times, ReadOnlySpan<float> values, Interpolation interpolation)
    {
        if (times.IsEmpty) return $"No keys in track {name}.";
        if (values.IsEmpty || values.Length % times.Length != 0) return $"Track {name} has {times.Length} times and {values.Length} values.";
        if (interpolation == Interpolation.CubicSpline && values.Length / times.Length % 3 != 0)
            return $"Track {name} needs two tangents and a value for every key.";
        float previous = float.NegativeInfinity;
        foreach (float time in times)
        {
            if (!float.IsFinite(time) || time < previous) return $"The keys of track {name} are not in order.";
            previous = time;
        }

        return null;
    }

    private void Report(Interpolation interpolation) =>
        Debug.WriteLine($"THREE.KeyframeTrack: {ValueTypeName} track {Name} cannot use {interpolation} interpolation.");

    private float[] OwnTimes()
    {
        Own();
        return _times;
    }

    private void Own()
    {
        if (!_own) (_times, _values, _own) = ([.. _times], [.. _values], true);
        Version++;
    }

    private void Replace(float[] times, float[] values)
    {
        (_times, _values, _own) = (times, values, true);
        Version++;
    }
}

/// <summary>The path of a track and the kind of value it brings. Holds no keys.</summary>
internal readonly record struct TrackTarget(string Path, int Size, uint Mix, bool IsText);
