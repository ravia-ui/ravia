namespace Ravia.Bridge;

/// <summary>
/// Compositing layer requested by a <c>&lt;NativeHost&gt;</c> surface that also implements
/// <see cref="INativeHostLayerSurface"/>.
/// </summary>
public enum NativeHostLayer : byte
{
    /// <summary>Default: the OS surface sits behind Ravia's swapchain inside a punched transparent hole (non-interactive).</summary>
    Underlay = 0,

    /// <summary>
    /// The OS view sits <b>above</b> Ravia's GPU view inside a rectangular clip view and receives native
    /// input, IME, selection, context menus and accessibility directly (e.g. <c>WKWebView</c> / Android <c>WebView</c>).
    /// Hidden (state preserved) while any Ravia <c>OverlayPortal</c> (modal, sheet, menu) intersects it.
    /// </summary>
    InteractiveOverlay = 1,
}

/// <summary>
/// Optional, additive Lane-D contract implemented by <c>INativeHostSurface</c> instances that want to be hosted as
/// interactive overlays rather than underlays. Platform backends test for this interface in <c>AttachUnderlay</c>.
/// </summary>
/// <remarks>
/// <c>Ravia.Bridge</c> has no project references, so this contract only uses primitives. Implementations must be
/// allocation-free on every member (they are read on the per-frame placement path).
/// </remarks>
public interface INativeHostLayerSurface
{
    /// <summary>Requested compositing layer.</summary>
    NativeHostLayer Layer { get; }

    /// <summary>
    /// Native view handle to mount as an overlay (<c>NSView*</c> on macOS, <c>UIView*</c> on iOS), or <c>0</c> when the
    /// platform resolves the view another way (Android uses <c>IAndroidNativeHostSurface.NativeView</c>).
    /// </summary>
    nint NativeViewHandle => 0;

    /// <summary>
    /// Arena node key (<see cref="NativeHostNodeKey.Compose"/> of the owning <c>ComponentId</c> and stable key) used by the
    /// overlay occlusion scan to map arena nodes to backend entries.
    /// </summary>
    ulong NodeKey { get; }
}

/// <summary>Helpers composing and splitting the 64-bit <see cref="INativeHostLayerSurface.NodeKey"/>.</summary>
public static class NativeHostNodeKey
{
    /// <summary>Composes <c>((ulong)componentId &lt;&lt; 32) | stableKey</c> (0 B GC).</summary>
    public static ulong Compose(uint componentId, uint stableKey) => ((ulong)componentId << 32) | stableKey;

    /// <summary>Extracts the component id from a node key.</summary>
    public static uint ComponentIdOf(ulong nodeKey) => (uint)(nodeKey >> 32);

    /// <summary>Extracts the stable key from a node key.</summary>
    public static uint StableKeyOf(ulong nodeKey) => (uint)nodeKey;
}
