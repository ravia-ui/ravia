using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;

namespace Ravia.Web;

/// <summary>
/// Zero-GC, zero-JSON browser DOM transport using <c>[JSImport]</c> with
/// <c>[JSMarshalAs&lt;JSType.MemoryView&gt;] Span&lt;byte&gt;</c> into <c>wwwroot/ravia-web.js</c>.
/// Annotated with <see cref="SupportedOSPlatformAttribute"/>(<c>"browser"</c>) so desktop/mobile NativeAOT
/// builds stay 100% <c>CA1416</c>-clean.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebDomBackend : IRaviaWebDomBackend
{
    private const string ModuleName = "ravia-web";
    private const byte SpaLinkClickEventKind = 250;
    private const byte CustomTextInputEventKind = 251;
    private const int InboundBufferBytes = 64;
    private const byte InboundTagRichEvent = 1;
    private const byte InboundTagViewport = 2;
    private const byte InboundTagMediaPrefs = 3;
    private const byte InboundTagScrollSync = 4;
    private const byte InboundTagDragEvent = 5;
    private const byte InboundTagLayoutMeasure = 6;

    private RaviaWebHost? _attachedHost;
    private byte[] _eventUtf8Scratch = new byte[1024];
    private byte[] _staging = new byte[32 * 1024];
    private bool _disposed;

    /// <summary>Loads the <c>ravia-web.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.Web/ravia-web.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    /// <summary>
    /// Attaches a <see cref="RaviaWebHost"/> so browser DOM events, <c>ResizeObserver</c>, <c>matchMedia</c>,
    /// scroll sync, and HTML5 drag-and-drop delegate directly into <paramref name="host"/> with 0 B GC,
    /// and demand-driven renders schedule via <c>requestAnimationFrame</c>.
    /// </summary>
    public void AttachHost(RaviaWebHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _attachedHost = host;
        SetEventCallbackJs(OnBrowserEvent);
        SetInboundBinaryCallbackJs(OnInboundBinary);
        SetFrameCallbackJs(OnAnimationFrame);
        host.SetWakeupCallback(RequestDemandFrame);

        WebViewportSnapshot initialVp = GetViewportSnapshot();
        _ = host.UpdateViewport(in initialVp);
    }

    /// <summary>Requests a single demand-driven browser <c>requestAnimationFrame</c> callback.</summary>
    public void RequestDemandFrame()
    {
        if (!_disposed)
        {
            RequestDemandFrameJs();
        }
    }

    private bool OnInboundBinary(int payloadLength)
    {
        if (_disposed || _attachedHost is null || payloadLength <= 0 || payloadLength > InboundBufferBytes)
        {
            return false;
        }

        Span<byte> buf = stackalloc byte[InboundBufferBytes];
        CopyInboundPayloadJs(buf);
        ReadOnlySpan<byte> payload = buf.Slice(0, payloadLength);

        byte tag = payload[0];
        switch (tag)
        {
            case InboundTagRichEvent when payloadLength >= 40:
                return HandleInboundRichEvent(payload);

            case InboundTagViewport when payloadLength >= 36:
                return HandleInboundViewport(payload);

            case InboundTagMediaPrefs when payloadLength >= 8:
                return HandleInboundMediaPrefs(payload);

            case InboundTagScrollSync when payloadLength >= 36:
                return HandleInboundScrollSync(payload);

            case InboundTagDragEvent when payloadLength >= 36:
                return HandleInboundDragEvent(payload);

            case InboundTagLayoutMeasure when payloadLength >= 28:
                return HandleInboundLayoutMeasure(payload);

            default:
                return false;
        }
    }

    private bool HandleInboundRichEvent(ReadOnlySpan<byte> payload)
    {
        UiEventKind kind = (UiEventKind)payload[1];
        byte modifiers = payload[2];
        bool isRepeat = (payload[3] & 1) != 0;
        uint compId = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
        uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8, 4));
        ushort slotId = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(12, 2));
        ushort keyCode = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(14, 2));
        float pointerX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4));
        float pointerY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4));
        float scrollDeltaX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4));
        float scrollDeltaY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4));
        float deltaX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4));
        float deltaY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(36, 4));

        if (kind == UiEventKind.Close)
        {
            return _attachedHost!.DispatchOverlayClose(compId, stableKey, slotId);
        }

        var ev = new WebInputEvent(
            compId,
            stableKey,
            slotId,
            kind,
            pointerX,
            pointerY,
            keyCode,
            modifiers,
            scrollDeltaX,
            scrollDeltaY,
            deltaX,
            deltaY,
            isRepeat);
        return _attachedHost!.DispatchWebEvent(in ev);
    }

    private bool HandleInboundViewport(ReadOnlySpan<byte> payload)
    {
        WebViewportSnapshot snapshot = DecodeViewportPayload(payload);
        return _attachedHost!.UpdateViewport(in snapshot);
    }

    private bool HandleInboundMediaPrefs(ReadOnlySpan<byte> payload)
    {
        byte flags = payload[1];
        float osTextScale = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(4, 4));
        var prefs = new AccessibilityPreferences(
            prefersReducedMotion: (flags & (1 << 1)) != 0,
            prefersReducedTransparency: (flags & (1 << 2)) != 0,
            prefersHighContrast: (flags & (1 << 3)) != 0,
            invertColors: (flags & (1 << 4)) != 0,
            systemColorScheme: (flags & (1 << 0)) != 0 ? SystemColorScheme.Dark : SystemColorScheme.Light,
            osTextScale: osTextScale);
        return _attachedHost!.UpdateMediaPreferences(in prefs);
    }

    private bool HandleInboundScrollSync(ReadOnlySpan<byte> payload)
    {
        uint compId = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
        uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8, 4));
        float offX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(12, 4));
        float offY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4));
        float vpW = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4));
        float vpH = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4));
        float contentW = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4));
        float contentH = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4));
        return _attachedHost!.DispatchScrollSync(compId, stableKey, offX, offY, vpW, vpH, contentW, contentH);
    }

    private bool HandleInboundDragEvent(ReadOnlySpan<byte> payload)
    {
        WebDragEventKind dragKind = (WebDragEventKind)payload[1];
        byte modifiers = payload[2];
        uint compId = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
        uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8, 4));
        float pointerX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(12, 4));
        float pointerY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4));
        float rectX = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4));
        float rectY = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4));
        float rectW = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4));
        float rectH = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4));
        return _attachedHost!.DispatchDragEvent(dragKind, compId, stableKey, pointerX, pointerY, rectX, rectY, rectW, rectH, modifiers);
    }

    private bool HandleInboundLayoutMeasure(ReadOnlySpan<byte> payload)
    {
        uint compId = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
        uint stableKey = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8, 4));
        float x = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(12, 4));
        float y = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4));
        float w = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4));
        float h = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4));
        return _attachedHost!.DispatchLayoutMeasure(compId, stableKey, x, y, w, h);
    }

    private static WebViewportSnapshot DecodeViewportPayload(ReadOnlySpan<byte> payload)
    {
        InputModality modality = payload[1] == 1 ? InputModality.Touch : InputModality.Pointer;
        float w = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(4, 4));
        float h = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(8, 4));
        float dpr = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(12, 4));
        float sTop = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4));
        float sRight = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4));
        float sBottom = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4));
        float sLeft = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4));
        float kbBottom = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4));
        var safeArea = SafeAreaInsets.Sanitize(sTop, sRight, sBottom, sLeft, kbBottom);
        return new WebViewportSnapshot(w, h, dpr, modality, safeArea);
    }

    private void OnBrowserEvent(string meta, string value)
    {
        if (_disposed || _attachedHost is null || string.IsNullOrEmpty(meta))
        {
            return;
        }

        if (!TryParseEventMeta(meta.AsSpan(), out uint compId, out uint stableKey, out ushort slotId, out byte kindByte))
        {
            return;
        }

        if (kindByte == SpaLinkClickEventKind)
        {
            ReadOnlySpan<char> valSpan = (value ?? string.Empty).AsSpan();
            int sep = valSpan.LastIndexOf('|');
            string targetPath;
            bool replace = false;
            if (sep >= 0)
            {
                targetPath = valSpan.Slice(0, sep).ToString();
                replace = sep + 1 < valSpan.Length && valSpan[sep + 1] == '1';
            }
            else
            {
                targetPath = value ?? string.Empty;
            }

            _ = _attachedHost.DispatchLinkClick(compId, stableKey, slotId, targetPath, replace);
            return;
        }

        if (kindByte == CustomTextInputEventKind)
        {
            string text = value ?? string.Empty;
            int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
            if (_eventUtf8Scratch.Length < maxBytes)
            {
                _eventUtf8Scratch = new byte[Math.Max(maxBytes, _eventUtf8Scratch.Length * 2)];
            }

            int written = Encoding.UTF8.GetBytes(text, _eventUtf8Scratch);
            _ = _attachedHost.DispatchCustomTextInput(compId, stableKey, _eventUtf8Scratch.AsSpan(0, written));
            return;
        }

        UiEventKind eventKind = (UiEventKind)kindByte;

        if (eventKind is UiEventKind.Input or UiEventKind.Change or UiEventKind.Submit)
        {
            string text = value ?? string.Empty;
            int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
            if (_eventUtf8Scratch.Length < maxBytes)
            {
                _eventUtf8Scratch = new byte[Math.Max(maxBytes, _eventUtf8Scratch.Length * 2)];
            }

            int written = Encoding.UTF8.GetBytes(text, _eventUtf8Scratch);
            _attachedHost.DispatchTextInputEvent(
                compId,
                stableKey,
                slotId,
                _eventUtf8Scratch.AsSpan(0, written),
                eventKind);
            return;
        }

        _attachedHost.DispatchWebEvent(new WebInputEvent(compId, stableKey, slotId, eventKind));
    }

    private static bool TryParseEventMeta(
        ReadOnlySpan<char> span,
        out uint compId,
        out uint stableKey,
        out ushort slotId,
        out byte kindByte)
    {
        compId = 0u;
        stableKey = 0u;
        slotId = 0;
        kindByte = 0;

        int p1 = span.IndexOf('|');
        if (p1 <= 0) return false;
        ReadOnlySpan<char> rest1 = span.Slice(p1 + 1);
        int p2 = rest1.IndexOf('|');
        if (p2 <= 0) return false;
        ReadOnlySpan<char> rest2 = rest1.Slice(p2 + 1);
        int p3 = rest2.IndexOf('|');
        if (p3 <= 0) return false;

        if (!uint.TryParse(span.Slice(0, p1), out compId) ||
            !uint.TryParse(rest1.Slice(0, p2), out stableKey) ||
            !ushort.TryParse(rest2.Slice(0, p3), out slotId) ||
            !byte.TryParse(rest2.Slice(p3 + 1), out kindByte))
        {
            return false;
        }

        return true;
    }

    private void OnAnimationFrame()
    {
        if (!_disposed && _attachedHost is not null && _attachedHost.NeedsFrame)
        {
            _ = _attachedHost.RenderFrame();
            if (_attachedHost.NeedsFrame)
            {
                RequestDemandFrame();
            }
        }
    }

    /// <inheritdoc />
    public void MountRootElement(string rootElementId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootElementId);
        MountRootJs(rootElementId);
    }

    /// <inheritdoc />
    public void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer)
    {
        if (_disposed || commandBuffer.IsEmpty)
        {
            return;
        }

        if (_staging.Length < commandBuffer.Length)
        {
            int next = Math.Max(commandBuffer.Length, _staging.Length * 2);
            _staging = new byte[next];
        }

        Span<byte> slice = _staging.AsSpan(0, commandBuffer.Length);
        commandBuffer.CopyTo(slice);
        ApplyBinaryPatchesJs(slice);
    }

    /// <inheritdoc />
    public LayoutBox GetViewportBounds()
    {
        double width = GetViewportWidthJs();
        double height = GetViewportHeightJs();
        float w = (float)Math.Max(1.0, width);
        float h = (float)Math.Max(1.0, height);
        return new LayoutBox(0f, 0f, w, h, w, h);
    }

    /// <inheritdoc />
    public WebViewportSnapshot GetViewportSnapshot()
    {
        if (_disposed)
        {
            return WebViewportSnapshot.Default;
        }

        Span<byte> buf = stackalloc byte[36];
        GetViewportSnapshotJs(buf);
        return DecodeViewportPayload(buf);
    }

    /// <inheritdoc />
    public void SetGeneratedCss(string css)
    {
        if (!_disposed)
        {
            SetGeneratedCssJs(css ?? string.Empty);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _attachedHost = null;
            DisposeRootJs();
        }
    }

    [JSImport("setEventCallback", ModuleName)]
    private static partial void SetEventCallbackJs(
        [JSMarshalAs<JSType.Function<JSType.String, JSType.String>>]
        Action<string, string> callback);

    [JSImport("setInboundBinaryCallback", ModuleName)]
    private static partial void SetInboundBinaryCallbackJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Boolean>>]
        Func<int, bool> onInbound);

    [JSImport("copyInboundPayload", ModuleName)]
    private static partial void CopyInboundPayloadJs([JSMarshalAs<JSType.MemoryView>] Span<byte> dest);

    [JSImport("getViewportSnapshot", ModuleName)]
    private static partial void GetViewportSnapshotJs([JSMarshalAs<JSType.MemoryView>] Span<byte> dest);

    [JSImport("setFrameCallback", ModuleName)]
    private static partial void SetFrameCallbackJs([JSMarshalAs<JSType.Function>] Action callback);

    [JSImport("requestDemandFrame", ModuleName)]
    private static partial void RequestDemandFrameJs();

    [JSImport("mountRoot", ModuleName)]
    private static partial void MountRootJs(string rootElementId);

    [JSImport("applyBinaryPatches", ModuleName)]
    private static partial void ApplyBinaryPatchesJs([JSMarshalAs<JSType.MemoryView>] Span<byte> commandBuffer);

    [JSImport("getViewportWidth", ModuleName)]
    private static partial double GetViewportWidthJs();

    [JSImport("getViewportHeight", ModuleName)]
    private static partial double GetViewportHeightJs();

    [JSImport("disposeRoot", ModuleName)]
    private static partial void DisposeRootJs();

    [JSImport("setGeneratedCss", ModuleName)]
    private static partial void SetGeneratedCssJs(string css);
}
