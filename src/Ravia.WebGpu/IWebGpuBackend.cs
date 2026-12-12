using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.WebGpu;

/// <summary>
/// Abstraction over browser WebGPU (<c>navigator.gpu</c> via <see cref="BrowserWebGpuBackend"/>)
/// and deterministic headless verification (<see cref="MockWebGpuBackend"/>).
/// Locks Ravia's exact 10-binding WGSL layout (9 <c>@group(0)</c> + 1 <c>@group(1) @binding(0)</c>).
/// </summary>
public interface IWebGpuBackend : IDisposable
{
    /// <summary>Exact total WGSL bind-group binding count (<c>10</c> = 9 in <c>@group(0)</c> + 1 in <c>@group(1)</c>).</summary>
    int BindGroupBindingCount { get; }

    /// <summary>Initializes the WebGPU adapter, device, canvas context, and 10-binding render pipeline.</summary>
    ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Resizes the HiDPI canvas backing store (<c>Math.round(css * dpiScale)</c>).</summary>
    void Resize(float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Uploads only <see cref="ThemePaletteUniform"/> (<c>@group(0) @binding(1)</c>) for O(1) theme swaps.</summary>
    void UploadThemePalette(in ThemePaletteUniform palette);

    /// <summary>Submits a full single-pass frame with all 4 uniform buffers and 80-byte instance buffer (0 B steady-state GC).</summary>
    void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances);
}

/// <summary>
/// Browser WebGPU backend marshaling uniform buffers and <see cref="WebGpuPrimitiveInstance"/> spans
/// directly via <c>[JSImport]</c> <c>MemoryView</c> into <c>wwwroot/ravia-webgpu.js</c>.
/// Guarded with <see cref="SupportedOSPlatformAttribute"/>(<c>"browser"</c>) for CA1416-clean desktop/mobile AOT builds.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebGpuBackend : IWebGpuBackend
{
    private const string ModuleName = "ravia-webgpu";

    private readonly byte[] _viewportStaging = new byte[ViewportUniform.SizeBytes];
    private readonly byte[] _themeStaging = new byte[ThemePaletteUniform.SizeBytes];
    private readonly byte[] _extrasStaging = new byte[FrameExtrasUniform.SizeBytes];
    private readonly byte[] _clipsStaging = new byte[CanvasClipUniform.SizeBytes];
    private byte[] _instanceStaging = new byte[2048 * WebGpuPrimitiveInstance.SizeBytes];
    private RaviaWebGpuHost? _attachedHost;
    private bool _disposed;

    /// <summary>Loads the <c>ravia-webgpu.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.WebGpu/ravia-webgpu.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    /// <summary>
    /// Attaches a <see cref="RaviaWebGpuHost"/> so <c>ResizeObserver</c> events and demand-driven
    /// <c>requestAnimationFrame</c> callbacks route directly into the host.
    /// </summary>
    public void AttachHost(RaviaWebGpuHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _attachedHost = host;
        SetCallbacksJs(OnCanvasResize, OnAnimationFrame);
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

    private void OnCanvasResize(double logicalWidth, double logicalHeight, double dpiScale)
    {
        if (!_disposed && _attachedHost is not null)
        {
            _attachedHost.Resize((float)logicalWidth, (float)logicalHeight, (float)dpiScale);
            RequestDemandFrame();
        }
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
    public int BindGroupBindingCount => 10;

    /// <inheritdoc />
    public async ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canvasElementId);
        return await InitWebGpuJs(canvasElementId, logicalWidth, logicalHeight, dpiScale).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Resize(float logicalWidth, float logicalHeight, float dpiScale) =>
        ResizeWebGpuJs(logicalWidth, logicalHeight, dpiScale);

    /// <inheritdoc />
    public void UploadThemePalette(in ThemePaletteUniform palette)
    {
        if (_disposed) return;
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in palette, 1)).CopyTo(_themeStaging);
        UploadThemePaletteJs(_themeStaging);
    }

    /// <inheritdoc />
    public void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances)
    {
        if (_disposed) return;

        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in viewport, 1)).CopyTo(_viewportStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in themePalette, 1)).CopyTo(_themeStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in frameExtras, 1)).CopyTo(_extrasStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in canvasClips, 1)).CopyTo(_clipsStaging);

        ReadOnlySpan<byte> instBytes = MemoryMarshal.AsBytes(instances);
        if (_instanceStaging.Length < instBytes.Length)
        {
            _instanceStaging = new byte[Math.Max(instBytes.Length, _instanceStaging.Length * 2)];
        }

        Span<byte> instSlice = _instanceStaging.AsSpan(0, instBytes.Length);
        instBytes.CopyTo(instSlice);

        SubmitFrameJs(_viewportStaging, _themeStaging, _extrasStaging, _clipsStaging, instSlice, instances.Length);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _attachedHost = null;
            DisposeWebGpuJs();
        }
    }

    [JSImport("setCallbacks", ModuleName)]
    private static partial void SetCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<double, double, double> onResize,
        [JSMarshalAs<JSType.Function>] Action onFrame);

    [JSImport("requestDemandFrame", ModuleName)]
    private static partial void RequestDemandFrameJs();

    [JSImport("initWebGpu", ModuleName)]
    private static partial Task<bool> InitWebGpuJs(string canvasElementId, double logicalWidth, double logicalHeight, double dpiScale);

    [JSImport("resizeWebGpu", ModuleName)]
    private static partial void ResizeWebGpuJs(double logicalWidth, double logicalHeight, double dpiScale);

    [JSImport("uploadThemePalette", ModuleName)]
    private static partial void UploadThemePaletteJs([JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes);

    [JSImport("submitFrame", ModuleName)]
    private static partial void SubmitFrameJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> viewportBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> extrasBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> clipsBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> instanceBytes,
        int instanceCount);

    [JSImport("disposeWebGpu", ModuleName)]
    private static partial void DisposeWebGpuJs();
}

/// <summary>
/// Zero-GC steady-state mock <see cref="IWebGpuBackend"/> for deterministic headless verification
/// of 80-byte instances, 10-binding uniform uploads, HiDPI backing-store sizing, and O(1) theme swaps.
/// </summary>
public sealed class MockWebGpuBackend : IWebGpuBackend
{
    private WebGpuPrimitiveInstance[] _lastInstances = new WebGpuPrimitiveInstance[512];
    private int _lastInstanceCount;
    private int _submittedFrameCount;
    private int _themeOnlyUploadCount;
    private int _lastViewportBytes;
    private int _lastThemeBytes;
    private int _lastExtrasBytes;
    private int _lastClipsBytes;
    private int _physicalWidth;
    private int _physicalHeight;
    private string _canvasId = string.Empty;
    private bool _initialized;

    /// <inheritdoc />
    public int BindGroupBindingCount => 10;

    /// <summary>True after <see cref="InitializeAsync"/> completes.</summary>
    public bool IsInitialized => _initialized;

    /// <summary>Target canvas DOM element identifier.</summary>
    public string CanvasElementId => _canvasId;

    /// <summary>Physical canvas backing-store width (<c>Math.Round(logicalWidth * dpiScale)</c>).</summary>
    public int PhysicalWidth => _physicalWidth;

    /// <summary>Physical canvas backing-store height (<c>Math.Round(logicalHeight * dpiScale)</c>).</summary>
    public int PhysicalHeight => _physicalHeight;

    /// <summary>Total number of full GPU frames submitted via <see cref="SubmitFrame"/>.</summary>
    public int SubmittedFrameCount => _submittedFrameCount;

    /// <summary>Total number of O(1) theme-only UBO uploads via <see cref="UploadThemePalette"/>.</summary>
    public int ThemeOnlyUploadCount => _themeOnlyUploadCount;

    /// <summary>Byte size of last uploaded <see cref="ViewportUniform"/> (must be 16).</summary>
    public int LastViewportBytes => _lastViewportBytes;

    /// <summary>Byte size of last uploaded <see cref="ThemePaletteUniform"/> (must be 1,024).</summary>
    public int LastThemeBytes => _lastThemeBytes;

    /// <summary>Byte size of last uploaded <see cref="FrameExtrasUniform"/> (must be 16,320).</summary>
    public int LastExtrasBytes => _lastExtrasBytes;

    /// <summary>Byte size of last uploaded <see cref="CanvasClipUniform"/> (must be 4,032).</summary>
    public int LastClipsBytes => _lastClipsBytes;

    /// <summary>Number of 80-byte instances submitted in the most recent frame.</summary>
    public int LastInstanceCount => _lastInstanceCount;

    /// <summary>Read-only span over the instances submitted in the most recent frame.</summary>
    public ReadOnlySpan<WebGpuPrimitiveInstance> LastInstances => _lastInstances.AsSpan(0, _lastInstanceCount);

    /// <inheritdoc />
    public ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canvasElementId);
        _canvasId = canvasElementId;
        Resize(logicalWidth, logicalHeight, dpiScale);
        _initialized = true;
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    public void Resize(float logicalWidth, float logicalHeight, float dpiScale)
    {
        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        _physicalWidth = Math.Max(1, (int)MathF.Round(logicalWidth * safeDpi));
        _physicalHeight = Math.Max(1, (int)MathF.Round(logicalHeight * safeDpi));
    }

    /// <inheritdoc />
    public void UploadThemePalette(in ThemePaletteUniform palette)
    {
        _ = palette;
        _lastThemeBytes = ThemePaletteUniform.SizeBytes;
        _themeOnlyUploadCount++;
    }

    /// <inheritdoc />
    public void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances)
    {
        _ = viewport;
        _ = themePalette;
        _ = frameExtras;
        _ = canvasClips;
        _lastViewportBytes = ViewportUniform.SizeBytes;
        _lastThemeBytes = ThemePaletteUniform.SizeBytes;
        _lastExtrasBytes = FrameExtrasUniform.SizeBytes;
        _lastClipsBytes = CanvasClipUniform.SizeBytes;

        if (_lastInstances.Length < instances.Length)
        {
            _lastInstances = new WebGpuPrimitiveInstance[Math.Max(instances.Length, _lastInstances.Length * 2)];
        }

        instances.CopyTo(_lastInstances);
        _lastInstanceCount = instances.Length;
        _submittedFrameCount++;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _initialized = false;
        _lastInstanceCount = 0;
    }
}
