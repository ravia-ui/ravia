namespace Ravia;

/// <summary>
/// Implemented by a text service that is backed by a live native layout and font context, so that optional engine parts
/// (3D text) can shape with the fonts of the UI.
/// </summary>
internal interface INativeTextContext
{
    /// <summary>
    /// The native context with all registered fonts loaded, or 0 when it is disposed. Call it on the UI thread, outside
    /// native calls, and do not keep the handle.
    /// </summary>
    nint AcquireTextContext();
}
