using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>One ABI v4 light projection, 448 bytes with up to six column-major matrices.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeShadow
{
    /// <summary>Index into the submitted light array.</summary>
    public uint LightIndex;

    /// <summary>Requested texel width of each face.</summary>
    public uint Width;

    /// <summary>Requested texel height of each face.</summary>
    public uint Height;

    /// <summary>Projected texture slot or uint.MaxValue for no map.</summary>
    public uint MapSlot;

    /// <summary>Comparison depth offset.</summary>
    public float Bias;

    /// <summary>Receiver displacement along its world normal.</summary>
    public float NormalBias;

    /// <summary>Filter radius in texels.</summary>
    public float Radius;

    /// <summary>Shadow strength in [0, 1].</summary>
    public float Intensity;

    /// <summary>Near plane of the light camera.</summary>
    public float Near;

    /// <summary>Far plane of the light camera.</summary>
    public float Far;

    /// <summary>Samples per VSM blur axis.</summary>
    public uint BlurSamples;

    /// <summary>Six projections for points, one otherwise.</summary>
    public uint FaceCount;

    /// <summary>Zero padding before the matrices.</summary>
    public fixed uint Reserved[4];

    /// <summary>Six column-major light view-projections, unused entries zeroed.</summary>
    public fixed float Matrices[96];
}
