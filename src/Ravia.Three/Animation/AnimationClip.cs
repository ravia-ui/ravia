// Ported from three.js r186 (src/animation/AnimationClip.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: the list of tracks is fixed when a clip is made. Not ported: parse/toJSON and the helpers that make clips from
// morph target names (morph targets arrive with skinning).

namespace Ravia.Three;

/// <summary>A named set of tracks that play together, such as "Walk" (three.js <c>AnimationClip</c>).</summary>
public sealed class AnimationClip
{
    private readonly Lock _gate = new();
    // Weak, so that a mixer nobody keeps does not hold the keys for as long as the clip lives.
    private WeakReference<ClipData>? _data;

    /// <summary>Creates a clip. Without a duration it lasts until the last key.</summary>
    public AnimationClip(string name, IEnumerable<KeyframeTrack> tracks, double duration = -1, AnimationBlendMode blendMode = AnimationBlendMode.Normal)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(tracks);
        Name = name;
        TrackArray = [.. tracks];
        Tracks = Array.AsReadOnly(TrackArray);
        BlendMode = blendMode;
        Duration = duration;
        if (duration < 0) ResetDuration();
    }

    /// <summary>The name, by which <see cref="FindByName"/> finds it.</summary>
    public string Name { get; set; }

    /// <summary>The animated properties.</summary>
    public IReadOnlyList<KeyframeTrack> Tracks { get; }

    /// <summary>Length in seconds.</summary>
    public double Duration
    {
        get;
        set => field = double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>How actions of this clip are combined with others, unless they are made with another mode.</summary>
    public AnimationBlendMode BlendMode { get; set; }

    internal KeyframeTrack[] TrackArray { get; }

    internal int Version
    {
        get
        {
            int version = 0;
            foreach (KeyframeTrack track in TrackArray) version += track.Version;
            return version;
        }
    }

    /// <summary>The first clip with this name, or null.</summary>
    public static AnimationClip? FindByName(IReadOnlyList<AnimationClip> clips, string name)
    {
        ArgumentNullException.ThrowIfNull(clips);
        for (int i = 0; i < clips.Count; i++)
            if (string.Equals(clips[i].Name, name, StringComparison.Ordinal)) return clips[i];
        return null;
    }

    /// <summary>Sets the duration to the time of the last key.</summary>
    public AnimationClip ResetDuration()
    {
        float duration = 0;
        foreach (KeyframeTrack track in TrackArray) duration = Math.Max(duration, track.Times[^1]);
        Duration = duration;
        return this;
    }

    /// <summary>Removes keys after the duration.</summary>
    public AnimationClip Trim()
    {
        foreach (KeyframeTrack track in TrackArray) track.Trim(0, Duration);
        return this;
    }

    /// <summary>Removes keys that repeat their neighbours.</summary>
    public AnimationClip Optimize()
    {
        foreach (KeyframeTrack track in TrackArray) track.Optimize();
        return this;
    }

    /// <summary>Whether all values are numbers.</summary>
    public bool Validate() => Array.TrueForAll(TrackArray, static track => track.Validate());

    /// <summary>An independent copy.</summary>
    public AnimationClip Clone() => new(Name, Array.ConvertAll(TrackArray, static track => track.Clone()), Duration, BlendMode);

    /// <summary>The keys in native memory, shared by all mixers that know this clip. Give them back with <see cref="Return"/>.</summary>
    internal ClipData Rent()
    {
        lock (_gate)
        {
            if (_data?.TryGetTarget(out ClipData? data) != true || !data!.IsCurrent) _data = new WeakReference<ClipData>(data = new ClipData(this));
            data.Users++;
            return data;
        }
    }

    internal void Return(ClipData data)
    {
        lock (_gate)
        {
            if (--data.Users == 0) data.Dispose();
        }
    }
}
