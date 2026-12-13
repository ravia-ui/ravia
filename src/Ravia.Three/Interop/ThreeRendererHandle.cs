using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>
/// Owns one native <c>ravia_three</c> renderer handle and destroys it exactly once. Keeps the raw pointer
/// internal so no caller can forge or reuse a stale handle.
/// </summary>
internal sealed class ThreeRendererHandle : SafeHandle
{
    /// <summary>Wraps a handle returned by <see cref="ThreeNative.Create"/>.</summary>
    internal ThreeRendererHandle(nint handle)
        : base(nint.Zero, ownsHandle: true)
    {
        SetHandle(handle);
    }

    /// <inheritdoc />
    public override bool IsInvalid => handle == nint.Zero;

    /// <inheritdoc />
    protected override bool ReleaseHandle() => ThreeNative.Destroy(handle) == ThreeNativeStatus.Ok;
}
