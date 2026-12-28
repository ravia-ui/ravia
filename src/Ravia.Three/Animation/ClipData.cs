using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// The keys of a clip in native memory, where the evaluator reads them in every frame. Freed when the last mixer gives them
/// back, or by the garbage collector together with the clip.
/// </summary>
internal sealed unsafe class ClipData : SafeHandle
{
    private readonly AnimationClip _clip;
    private readonly int _version;
    private readonly (int Times, int Values)[] _starts;

    internal ClipData(AnimationClip clip)
        : base(nint.Zero, ownsHandle: true)
    {
        _clip = clip;
        _version = clip.Version;
        KeyframeTrack[] tracks = clip.TrackArray;
        _starts = new (int, int)[tracks.Length];
        // The tracks of a file share arrays; each is copied once.
        var places = new Dictionary<float[], int>(ReferenceEqualityComparer.Instance);
        int floats = 0;
        for (int i = 0; i < tracks.Length; i++) _starts[i] = (Place(tracks[i].TimeArray), Place(tracks[i].ValueArray));

        Bytes = floats * 4L;
        SetHandle((nint)NativeMemory.Alloc((nuint)Math.Max(floats, 1), sizeof(float)));
        var block = new Span<float>((void*)handle, floats);
        foreach ((float[] keys, int start) in places) keys.CopyTo(block[start..]);

        int Place(float[] keys)
        {
            if (places.TryGetValue(keys, out int start)) return start;
            places.Add(keys, start = floats);
            floats = checked(floats + keys.Length);
            return start;
        }
    }

    /// <summary>Size of the block (tests).</summary>
    internal long Bytes { get; }

    /// <summary>
    /// How many cached actions use this block. Guarded by the clip. A mixer that is dropped without a word stays in this number;
    /// the garbage collector then frees the block after its last user.
    /// </summary>
    internal int Users { get; set; }

    /// <summary>False after a track of the clip was changed.</summary>
    internal bool IsCurrent => !IsClosed && _version == _clip.Version;

    public override bool IsInvalid => handle == nint.Zero;

    /// <summary>Fills in everything of a track record that only depends on the clip.</summary>
    internal void Describe(int index, ref ThreeAnimTrack record)
    {
        KeyframeTrack track = _clip.TrackArray[index];
        float* block = (float*)handle;
        record.Times = (ulong)(block + _starts[index].Times);
        record.Values = (ulong)(block + _starts[index].Values);
        record.Keys = (uint)track.Times.Length;
        record.Floats = (uint)track.Values.Length;
        record.Interpolation = track.Interpolation switch
        {
            Interpolation.Discrete => ThreeAnimation.Step,
            Interpolation.Smooth => ThreeAnimation.Smooth,
            Interpolation.CubicSpline => ThreeAnimation.CubicSpline,
            _ => track.Mix == ThreeAnimation.MixQuaternion ? ThreeAnimation.Slerp : ThreeAnimation.Linear
        };
    }

    protected override bool ReleaseHandle()
    {
        NativeMemory.Free((void*)handle);
        return true;
    }
}
