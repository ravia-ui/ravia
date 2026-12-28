using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>Records and constants of the native keyframe evaluator (<c>ravia_three::animation</c>).</summary>
internal static class ThreeAnimation
{
    internal const uint Version = 1;
    internal const uint Step = 0, Linear = 1, Smooth = 2, CubicSpline = 3, Slerp = 4;
    internal const uint ZeroCurvature = 0, ZeroSlope = 1, WrapAround = 2;
    internal const uint MixNumber = 0, MixQuaternion = 1, MixSelect = 2;
}

/// <summary>One track of a playing action. 48 B.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ThreeAnimTrack
{
    public ulong Times;
    public ulong Values;
    public ulong Cursor;
    public uint Keys;
    public uint Interpolation;
    public uint Action;
    public uint Binding;
    public uint Base;
    public uint Floats;
}

/// <summary>One playing action. 32 B.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ThreeAnimAction
{
    public double Time;
    public double Weight;
    public uint Additive;
    public uint EndingStart;
    public uint EndingEnd;
    public uint Reserved;
}

/// <summary>One animated property. 32 B.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ThreeAnimBinding
{
    public uint Offset;
    public uint Size;
    public uint Mix;
    public uint Changed;
    public double Weight;
    public double Additive;
}

/// <summary>The tables of one mixer update. 72 B.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ThreeAnimFrame
{
    public uint StructSize;
    public uint Version;
    public ulong Tracks;
    public ulong Actions;
    public ulong Bindings;
    public ulong Original;
    public ulong Output;
    public ulong Work;
    public uint TrackCount;
    public uint ActionCount;
    public uint BindingCount;
    public uint Floats;
}

internal static partial class ThreeNative
{
    [LibraryImport(LibraryName, EntryPoint = "ravia_three_animation_evaluate")]
    private static unsafe partial ThreeNativeStatus EvaluateAnimation(ThreeAnimFrame* frame);

    /// <summary>Samples and blends one frame. Only a fault in Ravia can make this fail.</summary>
    internal static unsafe void Evaluate(ref ThreeAnimFrame frame)
    {
        frame.StructSize = (uint)sizeof(ThreeAnimFrame);
        frame.Version = ThreeAnimation.Version;
        ThreeNativeStatus status;
        fixed (ThreeAnimFrame* pointer = &frame) status = EvaluateAnimation(pointer);
        if (status != ThreeNativeStatus.Ok) throw new InvalidOperationException($"THREE.AnimationMixer: the native evaluator refused a frame ({status}).");
    }
}
