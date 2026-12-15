using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>ABI v5 scoped background, binding, cube, filter, capture or dynamic publication.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeEnvironmentRecord
{
    internal uint Kind, Slot, Source, Flags;
    internal uint A, B, C, D;
    internal fixed float P[16];
    internal ulong Data, Length, Result, Reserved;
}
