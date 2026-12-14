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
    /// Optional native view-controller handle to attach as a child view controller on iOS
    /// (e.g., a SwiftUI <c>UIHostingController*</c> or custom <c>UIViewController*</c>), or <c>0</c>
    /// when mounting a plain view directly.
    /// </summary>
    nint NativeViewControllerHandle => 0;

    /// <summary>
    /// Arena node key (<see cref="NativeHostNodeKey.Compose"/> of the owning <c>ComponentId</c> and stable key) used by the
    /// overlay occlusion scan to map arena nodes to backend entries.
    /// </summary>
    ulong NodeKey { get; }
}

/// <summary>
/// Optional, additive Lane-D contract implemented by interactive overlay surfaces that want synchronous UI-thread
/// notifications whenever a Ravia <c>OverlayPortal</c> starts or stops occluding the overlay.
/// </summary>
/// <remarks>
/// Platform host backends invoke <see cref="OnOcclusionChanged"/> with <c>true</c> immediately <b>before</b> hiding
/// the native overlay view so 1-shot snapshot captures observe the committed native frame, and with <c>false</c> when
/// occlusion clears or when an occluded overlay is detached. Implementations must be UI-thread-only and allocation-free
/// on steady-state no-op transitions.
/// </remarks>
public interface INativeOverlayOcclusionListener
{
    /// <summary>
    /// Invoked on the UI thread when occlusion transitions between unoccluded (<c>false</c>) and occluded (<c>true</c>).
    /// </summary>
    /// <param name="occluded"><c>true</c> when an <c>OverlayPortal</c> now covers this overlay; otherwise <c>false</c>.</param>
    void OnOcclusionChanged(bool occluded);

    /// <summary>
    /// Optional: when <c>true</c> while occluded, indicates a 1-shot frozen occlusion snapshot is still capturing or
    /// awaiting its first GPU frame. Platform hosts defer hiding the native overlay view until this returns
    /// <c>false</c> (immediately after the GPU frame containing the frozen snapshot renders, or on capture
    /// failure/cancellation) so the handoff from live native view to frozen GPU snapshot has zero blank flash.
    /// Defaults to <c>false</c> (hide immediately).
    /// </summary>
    bool IsOcclusionSnapshotPending => false;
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
