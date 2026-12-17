using System.Runtime.CompilerServices;
using Ravia.Maps;
using Ravia.Web;

namespace Ravia.MapLibre.Web;

/// <summary>
/// Unified per-<see cref="RaviaWebHost"/> overlay coordinator shared by <c>UseWebMapLibre()</c> and
/// <c>UseWebMaps()</c> so calling both in any order shares a single <see cref="MapMarker"/> and
/// <see cref="MapPopup"/> adapter without last-writer-wins clobbering.
/// </summary>
internal sealed class WebMapOverlayCoordinator
{
    private const uint MarkerRootKey = 0x574D_4D4Bu; // 'WMMK'
    private const uint PopupRootKey = 0x574D_5050u;  // 'WMPP'
    private const uint PopupCloseKey = 0x574D_5043u; // 'WMPC'
    private const int AnchorStride = 7;

    private static readonly ConditionalWeakTable<RaviaWebHost, WebMapOverlayCoordinator> s_byHost = new();

    private readonly List<WebMapOverlayAnchor> _anchors = new(16);
    private double[] _packedScratch = new double[16 * AnchorStride];
    private MapLibrePopupHost? _activePopupHost;
    private bool _isCollecting;
    private bool _registered;

    private WebMapOverlayCoordinator()
    {
    }

    public static WebMapOverlayCoordinator GetOrAttach(RaviaWebHost host)
    {
        WebMapOverlayCoordinator coord = s_byHost.GetValue(host, static _ => new WebMapOverlayCoordinator());
        if (!coord._registered)
        {
            coord._registered = true;
            host.RegisterAdapter<MapMarker>(coord.RenderMarker);
            host.RegisterAdapter<MapPopup>(coord.RenderPopup);
        }

        return coord;
    }

    public void BeginCollect(MapLibrePopupHost? popupHost)
    {
        _anchors.Clear();
        popupHost?.Clear();
        _activePopupHost = popupHost;
        _isCollecting = true;
    }

    public int EndCollectAndPack(out Span<double> packedSpan)
    {
        _isCollecting = false;
        _activePopupHost = null;
        int count = _anchors.Count;
        int needed = count * AnchorStride;
        if (_packedScratch.Length < needed)
        {
            int next = _packedScratch.Length * 2;
            while (next < needed) next *= 2;
            _packedScratch = new double[next];
        }

        for (int i = 0; i < count; i++)
        {
            WebMapOverlayAnchor a = _anchors[i];
            int o = i * AnchorStride;
            _packedScratch[o + 0] = unchecked((int)a.ComponentId);
            _packedScratch[o + 1] = unchecked((int)a.StableKey);
            _packedScratch[o + 2] = a.Longitude;
            _packedScratch[o + 3] = a.Latitude;
            _packedScratch[o + 4] = a.AnchorX;
            _packedScratch[o + 5] = a.AnchorY;
            _packedScratch[o + 6] = (a.IsPopup ? 1 : 0) | (a.IsOpen ? 2 : 0);
        }

        packedSpan = _packedScratch.AsSpan(0, needed);
        return count;
    }

    /// <summary>
    /// Computes a deterministic 64-bit FNV-1a hash over packed overlay anchor doubles so steady-state
    /// frames skip redundant <c>[JSImport]</c> <c>MemoryView</c> marshaling when anchors are unchanged.
    /// </summary>
    public static ulong ComputePackedHash(ReadOnlySpan<double> packedSpan, int anchorCount)
    {
        ulong hash = 14695981039346656037UL ^ (uint)anchorCount;
        for (int i = 0; i < packedSpan.Length; i++)
        {
            hash ^= unchecked((ulong)BitConverter.DoubleToInt64Bits(packedSpan[i]));
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private void RenderMarker(MapMarker marker, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (!_isCollecting || (!marker.ChildContent.HasValue && !marker.Template.HasValue))
        {
            return;
        }

        float ax = float.IsFinite(marker.AnchorX) ? Math.Clamp(marker.AnchorX, 0f, 1f) : 0.5f;
        float ay = float.IsFinite(marker.AnchorY) ? Math.Clamp(marker.AnchorY, 0f, 1f) : 1.0f;

        _ = b.OpenElement(
            WebNodeKind.Box,
            selfId.Value,
            MarkerRootKey,
            "ravia-map-marker absolute top-0 left-0 pointer-events-auto"u8,
            ariaLabel: marker.AriaLabel,
            testId: marker.TestId);

        if (marker.Template.HasValue)
        {
            int idx = marker.Index;
            RenderFragment<int> tmpl = marker.Template;
            b.InvokeFragment(in tmpl, in idx);
        }
        else
        {
            RenderFragment content = marker.ChildContent;
            b.InvokeFragment(in content);
        }

        b.CloseElement();

        _anchors.Add(new WebMapOverlayAnchor(
            selfId.Value,
            MarkerRootKey,
            marker.Longitude,
            marker.Latitude,
            ax,
            ay,
            IsPopup: false,
            IsOpen: true));
    }

    private void RenderPopup(MapPopup popup, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (!_isCollecting)
        {
            return;
        }

        _activePopupHost?.Register(popup);

        if (!popup.IsOpen || !popup.ChildContent.HasValue)
        {
            return;
        }

        _ = b.OpenElement(
            WebNodeKind.Box,
            selfId.Value,
            PopupRootKey,
            "ravia-map-popup absolute top-0 left-0 pointer-events-auto p-3 rounded-xl bg-surface-elevated border border-subtle shadow-md"u8,
            ariaLabel: popup.AriaLabel,
            testId: popup.TestId);

        if (popup.ShowCloseButton)
        {
            _ = b.OpenElement(
                WebNodeKind.Button,
                selfId.Value,
                PopupCloseKey,
                "absolute top-1 right-1 px-1.5 py-0.5 text-xs rounded hover:bg-surface"u8,
                eventSlotId: 2,
                flags: InteractionFlags.Clickable | InteractionFlags.Focusable,
                ariaLabel: "Close popup");
            b.TextSpan(selfId.Value, PopupCloseKey + 1u, "×"u8);
            b.CloseElement();
        }

        RenderFragment content = popup.ChildContent;
        b.InvokeFragment(in content);
        b.CloseElement();

        _anchors.Add(new WebMapOverlayAnchor(
            selfId.Value,
            PopupRootKey,
            popup.Longitude,
            popup.Latitude,
            AnchorX: 0.5f,
            AnchorY: 1.0f,
            IsPopup: true,
            IsOpen: true));
    }
}
