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

    /// <summary>Configured atlas and VRAM budget options.</summary>
    WebGpuAtlasOptions AtlasOptions => WebGpuAtlasOptions.Default;

    /// <summary>Initializes the WebGPU adapter, device, canvas context, and 10-binding render pipeline.</summary>
    ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Resizes the HiDPI canvas backing store (<c>Math.round(css * dpiScale)</c>).</summary>
    void Resize(float logicalWidth, float logicalHeight, float dpiScale);

    /// <summary>Registers a CSS font stack (and optional embedded font bytes) for <paramref name="familyId"/>.</summary>
    void RegisterFontFamily(ushort familyId, string cssFontStack, ReadOnlySpan<byte> fontBytes = default)
    {
        _ = familyId;
        _ = cssFontStack;
        _ = fontBytes;
    }

    /// <summary>
    /// Synchronously rasterizes a UTF-8 grapheme cluster or shaped word run into <c>binding(2)</c>
    /// (<c>r8unorm</c>) or <c>binding(6)</c> (premultiplied <c>rgba8unorm</c> emoji) and returns integer texel metrics.
    /// </summary>
    bool TryRasterizeGlyph(
        ReadOnlySpan<byte> utf8Bytes,
        ushort fontFamilyId,
        float fontSizePx,
        ushort fontWeight,
        WebGpuGlyphFlags flags,
        float dpiScale,
        out WebGpuGlyphMetrics metrics)
    {
        _ = utf8Bytes;
        _ = fontFamilyId;
        _ = fontSizePx;
        _ = fontWeight;
        _ = flags;
        _ = dpiScale;
        metrics = default;
        return false;
    }

    /// <summary>
    /// Synchronously rasterizes a monochrome SVG icon path into <c>binding(2)</c> (<c>r8unorm</c>)
    /// using stroked (<paramref name="strokeWidth"/> &gt; 0) or filled (<c>0</c>) <c>Path2D</c> rendering.
    /// </summary>
    bool TryRasterizeIcon(
        ReadOnlySpan<byte> svgPathUtf8,
        float viewBox,
        float strokeWidth,
        float physWidth,
        float physHeight,
        out WebGpuGlyphMetrics metrics)
    {
        _ = svgPathUtf8;
        _ = viewBox;
        _ = strokeWidth;
        _ = physWidth;
        _ = physHeight;
        metrics = default;
        return false;
    }

    /// <summary>Synchronously uploads straight-alpha <c>RGBA8</c> pixels into shelf (<c>binding(4)</c>) or standalone LRU.</summary>
    bool TryUploadImageRgba8(
        uint imageId,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        _ = imageId;
        _ = rgba8;
        _ = width;
        _ = height;
        _ = currentFrame;
        result = default;
        return false;
    }

    /// <summary>Synchronously stages a pre-decoded browser <c>ImageBitmap</c> into shelf or standalone LRU.</summary>
    bool TryStageDecodedBitmap(
        uint imageId,
        uint jsStagingBitmapId,
        uint width,
        uint height,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        _ = imageId;
        _ = jsStagingBitmapId;
        _ = width;
        _ = height;
        _ = currentFrame;
        result = default;
        return false;
    }

    /// <summary>Synchronously rasterizes simple inline SVG markup onto <c>OffscreenCanvas</c> for Frame-1 residency.</summary>
    bool TryRasterizeSvgSync(
        uint imageId,
        ReadOnlySpan<byte> svgUtf8,
        uint targetWidthPx,
        uint targetHeightPx,
        uint currentFrame,
        out WebGpuImageUploadResult result)
    {
        _ = imageId;
        _ = svgUtf8;
        _ = targetWidthPx;
        _ = targetHeightPx;
        _ = currentFrame;
        result = default;
        return false;
    }

    /// <summary>Schedules async browser decode + GPU upload for raw compressed bytes or complex SVG markup.</summary>
    bool TryBeginAsyncDecodeImageBytes(
        uint imageId,
        uint generation,
        ReadOnlySpan<byte> encodedBytes,
        bool isSvg,
        uint maxWidthPx,
        uint maxHeightPx)
    {
        _ = imageId;
        _ = generation;
        _ = encodedBytes;
        _ = isSvg;
        _ = maxWidthPx;
        _ = maxHeightPx;
        return false;
    }

    /// <summary>Registers callback invoked when an async image byte decode completes or fails.</summary>
    void SetImageAsyncCallback(Action<uint, uint, bool, WebGpuImageUploadResult>? onCompleted)
    {
        _ = onCompleted;
    }

    /// <summary>Explicitly releases a resident image slot or standalone <c>GPUTexture</c>.</summary>
    void ReleaseImageTexture(uint imageId)
    {
        _ = imageId;
    }

    /// <summary>
    /// Releases an unconsumed pre-decoded JS <c>ImageBitmap</c> staged by <c>fetchAndDecodeImage</c>
    /// when a fetch is cancelled or freed without staging.
    /// </summary>
    void ReleaseStagedBitmap(uint jsStagingBitmapId)
    {
        _ = jsStagingBitmapId;
    }

    /// <summary>Drains LRU-evicted image IDs into <paramref name="evictedIds"/> with 0 B GC.</summary>
    int DrainEvictedImageIds(Span<uint> evictedIds)
    {
        _ = evictedIds;
        return 0;
    }

    /// <summary>Uploads only <see cref="ThemePaletteUniform"/> (<c>@group(0) @binding(1)</c>) for O(1) theme swaps.</summary>
    void UploadThemePalette(in ThemePaletteUniform palette);

    /// <summary>Submits a full single-pass frame with all 4 uniform buffers and 80-byte instance buffer (0 B steady-state GC).</summary>
    void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances);

    /// <summary>Submits a batched single-pass frame switching <c>@group(1) @binding(0)</c> only at standalone image boundaries.</summary>
    void SubmitFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances,
        ReadOnlySpan<WebGpuDrawBatch> batches)
    {
        _ = batches;
        SubmitFrame(in viewport, in themePalette, in frameExtras, in canvasClips, instances);
    }
}
