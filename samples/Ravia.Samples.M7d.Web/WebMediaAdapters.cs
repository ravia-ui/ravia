using System.Globalization;
using System.Text;
using Ravia.Maps;
using Ravia.Web;

namespace Ravia.Samples.M7d.Web;

/// <summary>
/// Reflection-free, zero-GC typed web adapters bridging <see cref="Ravia.Video.Video"/> to native HTML5
/// <c>&lt;video controls&gt;</c> and <see cref="MapView"/>/<see cref="MapMarker"/> to declarative
/// <c>SyncMap</c> (<c>MapLibre GL JS</c>) with zero per-frame JS interop.
/// </summary>
public static class RaviaWebMediaAdapters
{
    private readonly struct CapturedMarker
    {
        public readonly double Latitude;
        public readonly double Longitude;
        public readonly int LabelOffset;
        public readonly int LabelLength;

        public CapturedMarker(double latitude, double longitude, int labelOffset, int labelLength)
        {
            Latitude = latitude;
            Longitude = longitude;
            LabelOffset = labelOffset;
            LabelLength = labelLength;
        }
    }

    private sealed class MapCaptureState
    {
        public readonly List<CapturedMarker> Markers = new(16);
        public byte[] LabelBuffer = new byte[1024];
        public int LabelLength;
        public byte[] JsonBuffer = new byte[4096];
        public int JsonLength;
        public bool IsCollecting;

        public void Begin()
        {
            Markers.Clear();
            LabelLength = 0;
            JsonLength = 0;
            IsCollecting = true;
        }

        public (int Offset, int Length) AppendLabelUtf8(ReadOnlySpan<byte> utf8)
        {
            int offset = LabelLength;
            if (!utf8.IsEmpty)
            {
                EnsureLabelCapacity(LabelLength + utf8.Length);
                utf8.CopyTo(LabelBuffer.AsSpan(LabelLength));
                LabelLength += utf8.Length;
            }

            return (offset, utf8.Length);
        }

        public (int Offset, int Length) AppendLabelUtf16(string? text)
        {
            int offset = LabelLength;
            if (!string.IsNullOrEmpty(text))
            {
                int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
                EnsureLabelCapacity(LabelLength + maxBytes);
                LabelLength += Encoding.UTF8.GetBytes(text, LabelBuffer.AsSpan(LabelLength));
            }

            return (offset, LabelLength - offset);
        }

        public void AppendUtf8(ReadOnlySpan<byte> bytes)
        {
            EnsureCapacity(JsonLength + bytes.Length);
            bytes.CopyTo(JsonBuffer.AsSpan(JsonLength));
            JsonLength += bytes.Length;
        }

        public void AppendDouble(double value)
        {
            EnsureCapacity(JsonLength + 32);
            if (value.TryFormat(JsonBuffer.AsSpan(JsonLength), out int written, "G15", CultureInfo.InvariantCulture))
            {
                JsonLength += written;
            }
        }

        public void AppendJsonUtf8String(ReadOnlySpan<byte> utf8)
        {
            AppendUtf8("\""u8);
            for (int i = 0; i < utf8.Length; i++)
            {
                byte ch = utf8[i];
                switch (ch)
                {
                    case (byte)'"':
                        AppendUtf8("\\\""u8);
                        break;
                    case (byte)'\\':
                        AppendUtf8("\\\\"u8);
                        break;
                    case (byte)'\n':
                        AppendUtf8("\\n"u8);
                        break;
                    case (byte)'\r':
                        AppendUtf8("\\r"u8);
                        break;
                    case (byte)'\t':
                        AppendUtf8("\\t"u8);
                        break;
                    default:
                        if (ch < 0x20)
                        {
                            break;
                        }

                        EnsureCapacity(JsonLength + 1);
                        JsonBuffer[JsonLength++] = ch;
                        break;
                }
            }

            AppendUtf8("\""u8);
        }

        private void EnsureLabelCapacity(int required)
        {
            if (required <= LabelBuffer.Length) return;
            int next = LabelBuffer.Length * 2;
            while (next < required) next *= 2;
            Array.Resize(ref LabelBuffer, next);
        }

        private void EnsureCapacity(int required)
        {
            if (required <= JsonBuffer.Length) return;
            int next = JsonBuffer.Length * 2;
            while (next < required) next *= 2;
            Array.Resize(ref JsonBuffer, next);
        }
    }

    /// <summary>Registers typed web adapters for <see cref="Ravia.Video.Video"/>, <see cref="MapView"/>, and <see cref="MapMarker"/>.</summary>
    public static void Register(RaviaWebHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var state = new MapCaptureState();

        host.RegisterAdapter<Ravia.Video.Video>(static (Ravia.Video.Video video, scoped ref WebTreeBuilder b, ComponentId selfId) =>
        {
            b.VideoSurface(
                selfId.Value,
                stableKey: 1u,
                "ravia-video w-full h-[240px] rounded-xl"u8,
                video.Source,
                showControls: video.ShowControls,
                autoPlay: video.AutoPlay,
                muted: video.Muted ?? false,
                loop: video.Loop);
        });

        host.RegisterAdapter<MapMarker>((MapMarker marker, scoped ref WebTreeBuilder b, ComponentId selfId) =>
        {
            _ = selfId;
            if (!state.IsCollecting)
            {
                return;
            }

            (int labelOff, int labelLen) = !string.IsNullOrEmpty(marker.AriaLabel)
                ? state.AppendLabelUtf16(marker.AriaLabel)
                : ExtractChildTextLabel(marker, ref b, state);
            state.Markers.Add(new CapturedMarker(marker.Latitude, marker.Longitude, labelOff, labelLen));
        });

        host.RegisterAdapter<MapView>((MapView mapView, scoped ref WebTreeBuilder b, ComponentId selfId) =>
        {
            state.Begin();
            try
            {
                RenderFragment childContent = mapView.ChildContent;
                if (childContent.HasValue)
                {
                    b.InvokeFragment(in childContent);
                }
            }
            finally
            {
                state.IsCollecting = false;
            }

            MapController? ctrl = mapView.Controller;
            double lat = ctrl?.Center.Latitude ?? 0.0;
            double lon = ctrl?.Center.Longitude ?? 0.0;
            double zoom = ctrl?.Zoom ?? 2.0;

            state.AppendUtf8("{\"lat\":"u8);
            state.AppendDouble(lat);
            state.AppendUtf8(",\"lon\":"u8);
            state.AppendDouble(lon);
            state.AppendUtf8(",\"zoom\":"u8);
            state.AppendDouble(zoom);
            state.AppendUtf8(",\"markers\":["u8);
            for (int i = 0; i < state.Markers.Count; i++)
            {
                if (i > 0) state.AppendUtf8(","u8);
                CapturedMarker m = state.Markers[i];
                state.AppendUtf8("{\"lat\":"u8);
                state.AppendDouble(m.Latitude);
                state.AppendUtf8(",\"lon\":"u8);
                state.AppendDouble(m.Longitude);
                state.AppendUtf8(",\"label\":"u8);
                state.AppendJsonUtf8String(state.LabelBuffer.AsSpan(m.LabelOffset, m.LabelLength));
                state.AppendUtf8("}"u8);
            }

            state.AppendUtf8("]}"u8);

            ReadOnlySpan<byte> payload = state.JsonBuffer.AsSpan(0, state.JsonLength);
            ulong hash = ComputeFnv1a(payload);
            b.MapView(
                selfId.Value,
                stableKey: 1u,
                "w-full h-[260px] rounded-xl"u8,
                payload,
                hash,
                mapView.AriaLabel,
                mapView.TestId);
        });
    }

    private static (int Offset, int Length) ExtractChildTextLabel(
        MapMarker marker,
        scoped ref WebTreeBuilder b,
        MapCaptureState state)
    {
        RenderFragment childContent = marker.ChildContent;
        if (!childContent.HasValue)
        {
            return (0, 0);
        }

        b.RenderFragmentIntoScratch(in childContent, out FrameArena? arena, out uint nodeStart, out uint nodeEnd);
        if (arena is null)
        {
            return (0, 0);
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;
        int end = Math.Min((int)nodeEnd, nodes.Length);
        for (int i = (int)nodeStart; i < end; i++)
        {
            ref readonly ElementNode node = ref nodes[i];
            if (node.Kind == ElementKind.Text && node.TextUtf8Length > 0)
            {
                int off = (int)node.TextUtf8Offset;
                int len = (int)node.TextUtf8Length;
                if (off >= 0 && off + len <= utf8.Length)
                {
                    return state.AppendLabelUtf8(utf8.Slice(off, len));
                }
            }
        }

        return (0, 0);
    }

    private static ulong ComputeFnv1a(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }
}
