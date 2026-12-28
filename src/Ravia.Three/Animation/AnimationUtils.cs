// Ported from three.js r186 (src/animation/AnimationUtils.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: helpers for JavaScript arrays and JSON.

using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>Tools for clips (three.js <c>AnimationUtils</c>).</summary>
public static class AnimationUtils
{
    /// <summary>A new clip from the keys in a range of frames; the last frame is not included.</summary>
    public static AnimationClip Subclip(AnimationClip sourceClip, string name, int startFrame, int endFrame, float fps = 30)
    {
        ArgumentNullException.ThrowIfNull(sourceClip);
        var tracks = new List<KeyframeTrack>();
        float first = float.PositiveInfinity;
        foreach (KeyframeTrack track in sourceClip.TrackArray)
        {
            int from = -1, to = -1;
            for (int i = 0; i < track.Times.Length; i++)
            {
                // Double precision, so that a key at frame n is not taken for one just before it more often than in r186.
                double frame = (double)track.Times[i] * fps;
                if (frame < startFrame || frame >= endFrame) continue;
                if (from < 0) from = i;
                to = i + 1;
            }

            if (from < 0) continue;
            int size = track.GetValueSize();
            tracks.Add(track.With([.. track.Times[from..to]], [.. track.Values[(from * size)..(to * size)]]));
            first = Math.Min(first, track.Times[from]);
        }

        foreach (KeyframeTrack track in tracks) track.Shift(-first);
        return new AnimationClip(name, tracks, blendMode: sourceClip.BlendMode);
    }

    /// <summary>
    /// Turns a clip into one that is added on top of others: every key becomes the difference from the pose of
    /// <paramref name="referenceClip"/> (by default the clip itself) at a frame. Changes and returns the clip.
    /// </summary>
    public static AnimationClip MakeClipAdditive(AnimationClip targetClip, int referenceFrame = 0, AnimationClip? referenceClip = null, float fps = 30)
    {
        ArgumentNullException.ThrowIfNull(targetClip);
        double time = referenceFrame / (double)(fps > 0 ? fps : 30);
        Span<float> buffer = stackalloc float[4];
        foreach (KeyframeTrack reference in (referenceClip ?? targetClip).TrackArray)
        {
            if (reference.Mix == ThreeAnimation.MixSelect) continue;
            KeyframeTrack? target = Array.Find(targetClip.TrackArray, track => track.Name == reference.Name && track.ValueTypeName == reference.ValueTypeName);
            if (target == null || target.PropertySize != reference.PropertySize) continue;
            int size = target.PropertySize, stride = target.GetValueSize(), start = stride == size ? 0 : size;
            Span<float> pose = size <= buffer.Length ? buffer[..size] : new float[size];
            Sample(reference, time, pose);
            Span<float> values = target.OwnValues();
            if (reference.Mix == ThreeAnimation.MixQuaternion)
            {
                Quaternion inverse = new Quaternion().FromArray(pose).Normalize().Conjugate(), key = default;
                for (int i = start; i < values.Length; i += stride)
                {
                    key.FromArray(values, i);
                    key.MultiplyQuaternions(inverse, key).ToArray(values, i);
                }
            }
            else
            {
                for (int i = start; i < values.Length; i += stride)
                    for (int j = 0; j < size; j++) values[i + j] -= pose[j];
            }
        }

        targetClip.BlendMode = AnimationBlendMode.Additive;
        return targetClip;
    }

    /// <summary>The value of a track at one time. At and beyond the ends it is that of the first or the last key.</summary>
    private static unsafe void Sample(KeyframeTrack track, double time, Span<float> result)
    {
        int stride = track.GetValueSize(), last = track.Times.Length - 1;
        if (time <= track.Times[0] || time >= track.Times[last])
        {
            int key = time <= track.Times[0] ? 0 : last, tangent = stride == result.Length ? 0 : result.Length;
            track.Values.Slice((key * stride) + tangent, result.Length).CopyTo(result);
            return;
        }

        var clip = new AnimationClip(string.Empty, [track]);
        ClipData data = clip.Rent();
        uint cursor = 0;
        ThreeAnimTrack record = default;
        data.Describe(0, ref record);
        record.Cursor = (ulong)&cursor;
        ThreeAnimAction action = new() { Time = time, Weight = 1 };
        ThreeAnimBinding binding = new() { Size = (uint)result.Length, Mix = track.Mix };
        Span<float> original = stackalloc float[4];
        Span<double> work = stackalloc double[12];
        if (result.Length > 4)
        {
            original = new float[result.Length];
            work = new double[result.Length * 3];
        }

        fixed (float* before = original, after = result)
        fixed (double* scratch = work)
        {
            ThreeAnimFrame frame = new()
            {
                Tracks = (ulong)&record,
                Actions = (ulong)&action,
                Bindings = (ulong)&binding,
                Original = (ulong)before,
                Output = (ulong)after,
                Work = (ulong)scratch,
                TrackCount = 1,
                ActionCount = 1,
                BindingCount = 1,
                Floats = (uint)result.Length
            };
            ThreeNative.Evaluate(ref frame);
        }

        clip.Return(data);
    }
}
