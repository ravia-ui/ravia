using System.Runtime.InteropServices;

namespace Ravia.Host.iOS;

/// <summary>
/// Minimal, NativeAOT-clean <c>libobjc</c> P/Invoke interop internalized inside <c>Ravia.Host.iOS</c>
/// so the iOS host has zero compile-time or runtime dependency on any desktop host assembly (<c>M9.1D</c> <c>D4.1</c>).
/// </summary>
internal static partial class IosObjCInterop
{
    private const string LibObjc = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(LibObjc, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetClass(string name);

    [LibraryImport(LibObjc, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint RegisterSelector(string name);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial void MsgSend_Void_IntPtr(nint receiver, nint selector, nint arg1);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr(nint receiver, nint selector);

    [LibraryImport(LibObjc, EntryPoint = "objc_msgSend")]
    internal static partial nint MsgSend_IntPtr_IntPtr(nint receiver, nint selector, nint arg1);
}
