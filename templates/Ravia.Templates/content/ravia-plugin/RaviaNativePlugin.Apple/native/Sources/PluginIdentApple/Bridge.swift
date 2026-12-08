import Foundation

public typealias RaviaNativePingCallback = @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void

/// Thin C-ABI Swift entrypoint callable from C# `[LibraryImport]` + `[UnmanagedCallersOnly]`
/// with 0 B managed GC overhead on streaming callbacks.
@_cdecl("ravia_native_plugin_ping")
public func ravia_native_plugin_ping(
    _ seed: Int32,
    _ callback: RaviaNativePingCallback?,
    _ userData: UnsafeMutableRawPointer?
) {
    callback?(userData, seed &+ 1)
}
