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
    private RaviaWebHost? _attachedHost;
    private byte[] _eventUtf8Scratch = new byte[1024];
    private bool _disposed;

    /// <summary>Loads the <c>ravia-web.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.Web/ravia-web.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    /// <summary>
    /// Attaches a <see cref="RaviaWebHost"/> so browser DOM events delegate directly into
    /// <see cref="RaviaWebHost.DispatchWebEvent"/> / <see cref="RaviaWebHost.DispatchTextInputEvent(uint, uint, ushort, ReadOnlySpan{byte}, UiEventKind)"/>
    /// and demand-driven renders schedule via <c>requestAnimationFrame</c>.
    /// </summary>
    public void AttachHost(RaviaWebHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _attachedHost = host;
        SetEventCallbackJs(OnBrowserEvent);
        SetFrameCallbackJs(OnAnimationFrame);
        host.SetWakeupCallback(RequestDemandFrame);
    }

    /// <summary>Requests a single demand-driven browser <c>requestAnimationFrame</c> callback.</summary>
    public void RequestDemandFrame()
    {
        if (!_disposed)
        {
            RequestDemandFrameJs();
        }
    }

    private void OnBrowserEvent(string meta, string value)
    {
        if (_disposed || _attachedHost is null || string.IsNullOrEmpty(meta))
        {
            return;
        }

        if (!TryParseEventMeta(meta.AsSpan(), out uint compId, out uint stableKey, out ushort slotId, out UiEventKind eventKind))
        {
            return;
        }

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
        out UiEventKind kind)
    {
        compId = 0u;
        stableKey = 0u;
        slotId = 0;
        kind = UiEventKind.None;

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
            !byte.TryParse(rest2.Slice(p3 + 1), out byte kindByte))
        {
            return false;
        }

        kind = (UiEventKind)kindByte;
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

        // Copy only if caller's buffer is read-only; JSImport MemoryView takes Span<byte> directly.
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
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _attachedHost = null;
            DisposeRootJs();
        }
    }

    private byte[] _staging = new byte[32 * 1024];

    [JSImport("setEventCallback", ModuleName)]
    private static partial void SetEventCallbackJs(
        [JSMarshalAs<JSType.Function<JSType.String, JSType.String>>]
        Action<string, string> callback);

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
}
