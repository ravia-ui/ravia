using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>Private token. Worker finalization revokes it without destroying owner-thread GPU resources.</summary>
internal sealed class DynamicBridgeHandle : SafeHandle
{
    private DynamicBridgeHandle(nint token) : base(0, ownsHandle: true) => SetHandle(token);

    public override bool IsInvalid => handle == 0;

    protected override bool ReleaseHandle() => ThreeNative.DynamicDestroy(handle) == ThreeNativeStatus.Ok;

    internal static DynamicBridgeHandle? Create(SafeHandle renderer)
    {
        bool held = false;
        try
        {
            renderer.DangerousAddRef(ref held);
            return ThreeNative.DynamicCreate(renderer.DangerousGetHandle(), out nint token) == ThreeNativeStatus.Ok
                ? new DynamicBridgeHandle(token)
                : null;
        }
        finally
        {
            if (held) renderer.DangerousRelease();
        }
    }
}
