using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.WebGpu;

/// <summary>
/// Browser WebGPU backend marshaling uniform buffers, <see cref="WebGpuPrimitiveInstance"/> spans,
/// draw batches, glyph/icon rasterization, and bounded image uploads directly via
/// <c>SYSLIB1072</c>-compliant <c>[JSImport]</c> <c>MemoryView</c> calls into
/// <c>wwwroot/ravia-webgpu.js</c> with 0 B steady-state GC and zero <c>IJSRuntime</c>.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebGpuBackend : IWebGpuBackend
{
    private const string ModuleName = "ravia-webgpu";

    private readonly WebGpuAtlasOptions _atlasOptions;
    private readonly byte[] _viewportStaging = new byte[ViewportUniform.SizeBytes];
    private readonly byte[] _themeStaging = new byte[ThemePaletteUniform.SizeBytes];
    private readonly byte[] _extrasStaging = new byte[FrameExtrasUniform.SizeBytes];
    private readonly byte[] _clipsStaging = new byte[CanvasClipUniform.SizeBytes];
    private readonly byte[] _glyphMetricsStaging = new byte[WebGpuGlyphMetrics.SizeBytes];
    private readonly byte[] _imageResultStaging = new byte[WebGpuImageUploadResult.SizeBytes];
    private readonly byte[] _evictionStaging = new byte[64 * sizeof(int)];
    private byte[] _utf8Staging = new byte[4096];
    private byte[] _uploadStaging = new byte[64 * 1024];
    private byte[] _instanceStaging = new byte[2048 * WebGpuPrimitiveInstance.SizeBytes];
    private byte[] _batchStaging = new byte[64 * WebGpuDrawBatch.SizeBytes];
    private RaviaWebGpuHost? _attachedHost;
    private Action<uint, uint, bool, WebGpuImageUploadResult>? _onImageAsyncCompleted;
    private bool _supportsCompute;
    private bool _disposed;

    /// <summary>Creates a <see cref="BrowserWebGpuBackend"/> with optional atlas/VRAM bounds.</summary>
    public BrowserWebGpuBackend(WebGpuAtlasOptions? atlasOptions = null)
    {
        _atlasOptions = atlasOptions ?? WebGpuAtlasOptions.Default;
    }

    /// <summary>Loads the <c>ravia-webgpu.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureModuleLoadedAsync(string moduleUrl = "../_content/Ravia.WebGpu/ravia-webgpu.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    /// <summary>
    /// Attaches a <see cref="RaviaWebGpuHost"/> so <c>ResizeObserver</c> events, async image
    /// upload completions, and demand-driven <c>requestAnimationFrame</c> callbacks route into the host.
    /// </summary>
    public void AttachHost(RaviaWebGpuHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _attachedHost = host;
        SetCallbacksJs(OnCanvasResize, OnAnimationFrame);
        SetImageAsyncCallbackJs(OnImageAsyncCompletedFromJs);
        AttachInteractiveCallbacks();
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

    private void OnImageAsyncCompletedFromJs(int imageId, int generation, bool success)
    {
        if (_disposed || _onImageAsyncCompleted is null)
        {
            return;
        }

        WebGpuImageUploadResult result = default;
        if (success && ReadLastAsyncImageResultJs(_imageResultStaging))
        {
            result = MemoryMarshal.Read<WebGpuImageUploadResult>(_imageResultStaging);
        }

        _onImageAsyncCompleted((uint)imageId, (uint)generation, success, result);
    }

    /// <inheritdoc />
    public int BindGroupBindingCount => 10;

    /// <inheritdoc />
    public WebGpuAtlasOptions AtlasOptions => _atlasOptions;

    /// <inheritdoc />
    public bool SupportsCompute => _supportsCompute;

    /// <inheritdoc />
    public async ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(canvasElementId);
        ConfigureAtlasOptionsJs(
            _atlasOptions.EffectiveInitialGlyphDim,
            _atlasOptions.MaxGlyphAtlasDimension,
            _atlasOptions.EffectiveInitialEmojiDim,
            _atlasOptions.MaxColorEmojiAtlasDimension,
            _atlasOptions.ImageShelfDimension,
            _atlasOptions.StandaloneImageThresholdPx,
            (double)_atlasOptions.MaxStandaloneImageVramBytes,
            _atlasOptions.MaxStandaloneImageCount);
        bool ok = await InitWebGpuJs(canvasElementId, logicalWidth, logicalHeight, dpiScale).ConfigureAwait(false);
        if (ok)
        {
            _supportsCompute = GetSupportsComputeJs();
            SetImageAsyncCallbackJs(OnImageAsyncCompletedFromJs);
            AttachInteractiveCallbacks();
        }
        else
        {
            _supportsCompute = false;
        }

        return ok;
    }

    /// <inheritdoc />
    public void Resize(float logicalWidth, float logicalHeight, float dpiScale) =>
        ResizeWebGpuJs(logicalWidth, logicalHeight, dpiScale);

    /// <inheritdoc />
    public void RegisterFontFamily(ushort familyId, string cssFontStack, ReadOnlySpan<byte> fontBytes = default)
    {
        if (_disposed || string.IsNullOrWhiteSpace(cssFontStack))
        {
            return;
        }

        if (fontBytes.IsEmpty)
        {
            RegisterFontFamilyJs(familyId, cssFontStack, Span<byte>.Empty, 0);
            return;
        }

        EnsureUploadCapacity(fontBytes.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, fontBytes.Length);
        fontBytes.CopyTo(slice);
        RegisterFontFamilyJs(familyId, cssFontStack, slice, fontBytes.Length);
    }

    /// <inheritdoc />
    public bool TryRasterizeGlyph(
        ReadOnlySpan<byte> utf8Bytes,
        ushort fontFamilyId,
        float fontSizePx,
        ushort fontWeight,
        WebGpuGlyphFlags flags,
        float dpiScale,
        out WebGpuGlyphMetrics metrics)
    {
        metrics = default;
        if (_disposed || utf8Bytes.IsEmpty)
        {
            return false;
        }

        EnsureUtf8Capacity(utf8Bytes.Length);
        Span<byte> utf8Slice = _utf8Staging.AsSpan(0, utf8Bytes.Length);
        utf8Bytes.CopyTo(utf8Slice);

        bool ok = RasterizeGlyphJs(
            utf8Slice,
            utf8Bytes.Length,
            fontFamilyId,
            fontSizePx,
            fontWeight,
            (int)flags,
            dpiScale,
            _glyphMetricsStaging);
        if (!ok)
        {
            return false;
        }

        metrics = MemoryMarshal.Read<WebGpuGlyphMetrics>(_glyphMetricsStaging);
        return true;
    }

    /// <inheritdoc />
    public bool TryRasterizeIcon(
        ReadOnlySpan<byte> svgPathUtf8,
        float viewBox,
        float strokeWidth,
        float physWidth,
        float physHeight,
        out WebGpuGlyphMetrics metrics)
    {
        metrics = default;
        if (_disposed || svgPathUtf8.IsEmpty)
        {
            return false;
        }

        EnsureUtf8Capacity(svgPathUtf8.Length);
        Span<byte> utf8Slice = _utf8Staging.AsSpan(0, svgPathUtf8.Length);
        svgPathUtf8.CopyTo(utf8Slice);

        bool ok = RasterizeIconJs(
            utf8Slice,
            svgPathUtf8.Length,
            viewBox,
            strokeWidth,
            physWidth,
            physHeight,
            _glyphMetricsStaging);
        if (!ok)
        {
            return false;
        }

        metrics = MemoryMarshal.Read<WebGpuGlyphMetrics>(_glyphMetricsStaging);
        return true;
    }

    /// <inheritdoc />
    public bool TryUploadImageRgba8(
        uint imageId,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        result = default;
        if (_disposed || rgba8.IsEmpty || width == 0 || height == 0)
        {
            return false;
        }

        EnsureUploadCapacity(rgba8.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, rgba8.Length);
        rgba8.CopyTo(slice);

        bool ok = UploadImageRgba8Js(
            unchecked((int)imageId),
            slice,
            rgba8.Length,
            (int)width,
            (int)height,
            unchecked((int)currentFrame),
            _imageResultStaging);
        if (!ok)
        {
            return false;
        }

        result = MemoryMarshal.Read<WebGpuImageUploadResult>(_imageResultStaging);
        return true;
    }

    /// <inheritdoc />
    public bool TryStageDecodedBitmap(
        uint imageId,
        uint jsStagingBitmapId,
        uint width,
        uint height,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        result = default;
        if (_disposed || jsStagingBitmapId == 0)
        {
            return false;
        }

        bool ok = StageDecodedBitmapJs(
            unchecked((int)imageId),
            unchecked((int)jsStagingBitmapId),
            (int)width,
            (int)height,
            unchecked((int)currentFrame),
            _imageResultStaging);
        if (!ok)
        {
            return false;
        }

        result = MemoryMarshal.Read<WebGpuImageUploadResult>(_imageResultStaging);
        return true;
    }

    /// <inheritdoc />
    public bool TryRasterizeSvgSync(
        uint imageId,
        ReadOnlySpan<byte> svgUtf8,
        uint targetWidthPx,
        uint targetHeightPx,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        result = default;
        if (_disposed || svgUtf8.IsEmpty || targetWidthPx == 0 || targetHeightPx == 0)
        {
            return false;
        }

        EnsureUploadCapacity(svgUtf8.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, svgUtf8.Length);
        svgUtf8.CopyTo(slice);

        bool ok = RasterizeSvgSyncJs(
            unchecked((int)imageId),
            slice,
            svgUtf8.Length,
            (int)targetWidthPx,
            (int)targetHeightPx,
            unchecked((int)currentFrame),
            _imageResultStaging);
        if (!ok)
        {
            return false;
        }

        result = MemoryMarshal.Read<WebGpuImageUploadResult>(_imageResultStaging);
        return true;
    }

    /// <inheritdoc />
    public bool TryBeginAsyncDecodeImageBytes(
        uint imageId,
        uint generation,
        ReadOnlySpan<byte> encodedBytes,
        bool isSvg,
        uint maxWidthPx,
        uint maxHeightPx)
    {
        if (_disposed || encodedBytes.IsEmpty)
        {
            return false;
        }

        EnsureUploadCapacity(encodedBytes.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, encodedBytes.Length);
        encodedBytes.CopyTo(slice);

        return BeginAsyncDecodeImageBytesJs(
            unchecked((int)imageId),
            unchecked((int)generation),
            slice,
            encodedBytes.Length,
            isSvg,
            (int)maxWidthPx,
            (int)maxHeightPx);
    }

    /// <inheritdoc />
    public void SetImageAsyncCallback(Action<uint, uint, bool, WebGpuImageUploadResult>? onCompleted) =>
        _onImageAsyncCompleted = onCompleted;

    /// <inheritdoc />
    public void ReleaseImageTexture(uint imageId)
    {
        if (!_disposed && imageId != 0)
        {
            ReleaseImageTextureJs(unchecked((int)imageId));
        }
    }

    /// <inheritdoc />
    public void ReleaseStagedBitmap(uint jsStagingBitmapId)
    {
        if (!_disposed && jsStagingBitmapId != 0)
        {
            ReleaseStagedBitmapJs(unchecked((int)jsStagingBitmapId));
        }
    }

    /// <inheritdoc />
    public int DrainEvictedImageIds(Span<uint> evictedIds)
    {
        if (_disposed || evictedIds.IsEmpty)
        {
            return 0;
        }

        int maxCount = Math.Min(evictedIds.Length, _evictionStaging.Length / sizeof(int));
        int count = DrainEvictedImageIdsJs(_evictionStaging, maxCount);
        if (count <= 0)
        {
            return 0;
        }

        ReadOnlySpan<uint> src = MemoryMarshal.Cast<byte, uint>(_evictionStaging.AsSpan(0, count * sizeof(uint)));
        src.CopyTo(evictedIds);
        return count;
    }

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
        WebGpuDrawBatch singleBatch = new(0u, (uint)instances.Length, 0u);
        SubmitFrame(
            in viewport,
            in themePalette,
            in frameExtras,
            in canvasClips,
            instances,
            MemoryMarshal.CreateReadOnlySpan(in singleBatch, instances.Length > 0 ? 1 : 0));
    }

    /// <inheritdoc />
    public void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances,
        ReadOnlySpan<WebGpuDrawBatch> batches)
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

        ReadOnlySpan<byte> batchBytes = MemoryMarshal.AsBytes(batches);
        if (_batchStaging.Length < batchBytes.Length)
        {
            _batchStaging = new byte[Math.Max(batchBytes.Length, _batchStaging.Length * 2)];
        }

        Span<byte> batchSlice = _batchStaging.AsSpan(0, batchBytes.Length);
        batchBytes.CopyTo(batchSlice);

        SubmitFrameBatchedJs(
            _viewportStaging,
            _themeStaging,
            _extrasStaging,
            _clipsStaging,
            instSlice,
            instances.Length,
            batchSlice,
            batches.Length);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _supportsCompute = false;
            _attachedHost = null;
            _onImageAsyncCompleted = null;
            DisposeM13State();
            DisposeInteractiveCallbacks();
            DisposeWebGpuJs();
        }
    }

    private void EnsureUtf8Capacity(int required)
    {
        if (_utf8Staging.Length < required)
        {
            _utf8Staging = new byte[Math.Max(required, _utf8Staging.Length * 2)];
        }
    }

    private void EnsureUploadCapacity(int required)
    {
        if (_uploadStaging.Length < required)
        {
            _uploadStaging = new byte[Math.Max(required, _uploadStaging.Length * 2)];
        }
    }

    [JSImport("setCallbacks", ModuleName)]
    private static partial void SetCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<double, double, double> onResize,
        [JSMarshalAs<JSType.Function>] Action onFrame);

    [JSImport("setImageAsyncCallback", ModuleName)]
    private static partial void SetImageAsyncCallbackJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Boolean>>] Action<int, int, bool> onImageCompleted);

    [JSImport("readLastAsyncImageResult", ModuleName)]
    private static partial bool ReadLastAsyncImageResultJs([JSMarshalAs<JSType.MemoryView>] Span<byte> resultBytes);

    [JSImport("configureAtlasOptions", ModuleName)]
    private static partial void ConfigureAtlasOptionsJs(
        int initialGlyphDim,
        int maxGlyphDim,
        int initialEmojiDim,
        int maxEmojiDim,
        int imageShelfDim,
        int standaloneThresholdPx,
        double maxStandaloneVramBytes,
        int maxStandaloneCount);

    [JSImport("requestDemandFrame", ModuleName)]
    private static partial void RequestDemandFrameJs();

    [JSImport("initWebGpu", ModuleName)]
    private static partial Task<bool> InitWebGpuJs(string canvasElementId, double logicalWidth, double logicalHeight, double dpiScale);

    [JSImport("resizeWebGpu", ModuleName)]
    private static partial void ResizeWebGpuJs(double logicalWidth, double logicalHeight, double dpiScale);

    [JSImport("registerFontFamily", ModuleName)]
    private static partial void RegisterFontFamilyJs(
        int familyId,
        string cssFontStack,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> fontBytes,
        int fontByteLen);

    [JSImport("rasterizeGlyph", ModuleName)]
    private static partial bool RasterizeGlyphJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> utf8Bytes,
        int utf8Len,
        int fontFamilyId,
        double fontSizePx,
        int fontWeight,
        int flags,
        double dpiScale,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outMetrics);

    [JSImport("rasterizeIcon", ModuleName)]
    private static partial bool RasterizeIconJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> pathUtf8,
        int pathLen,
        double viewBox,
        double strokeWidth,
        double physWidth,
        double physHeight,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outMetrics);

    [JSImport("uploadImageRgba8", ModuleName)]
    private static partial bool UploadImageRgba8Js(
        int imageId,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba8Bytes,
        int byteLen,
        int width,
        int height,
        int currentFrame,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outResult);

    [JSImport("stageDecodedBitmap", ModuleName)]
    private static partial bool StageDecodedBitmapJs(
        int imageId,
        int stagingBitmapId,
        int width,
        int height,
        int currentFrame,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outResult);

    [JSImport("rasterizeSvgSync", ModuleName)]
    private static partial bool RasterizeSvgSyncJs(
        int imageId,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> svgUtf8,
        int byteLen,
        int targetWidthPx,
        int targetHeightPx,
        int currentFrame,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outResult);

    [JSImport("beginAsyncDecodeImageBytes", ModuleName)]
    private static partial bool BeginAsyncDecodeImageBytesJs(
        int imageId,
        int generation,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> encodedBytes,
        int byteLen,
        bool isSvg,
        int maxWidthPx,
        int maxHeightPx);

    [JSImport("releaseImageTexture", ModuleName)]
    private static partial void ReleaseImageTextureJs(int imageId);

    [JSImport("releaseStagedBitmap", ModuleName)]
    private static partial void ReleaseStagedBitmapJs(int stagingBitmapId);

    [JSImport("drainEvictedImageIds", ModuleName)]
    private static partial int DrainEvictedImageIdsJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> outIdsBytes,
        int maxCount);

    [JSImport("uploadThemePalette", ModuleName)]
    private static partial void UploadThemePaletteJs([JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes);

    [JSImport("submitFrameBatched", ModuleName)]
    private static partial void SubmitFrameBatchedJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> viewportBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> extrasBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> clipsBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> instanceBytes,
        int instanceCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> batchBytes,
        int batchCount);

    [JSImport("disposeWebGpu", ModuleName)]
    private static partial void DisposeWebGpuJs();
}
