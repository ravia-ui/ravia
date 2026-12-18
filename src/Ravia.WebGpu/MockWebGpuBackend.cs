using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC steady-state mock <see cref="IWebGpuBackend"/> for deterministic headless verification
/// of 80-byte instances, 10-binding uniform uploads, synthetic glyph/emoji/icon shelf growth &amp;
/// overflow eviction, bounded image shelf/standalone VRAM LRU, batched theme replay, and HiDPI sizing.
/// </summary>
public sealed partial class MockWebGpuBackend : IWebGpuBackend
{
    private struct ShelfPacker
    {
        public int Width;
        public int Height;
        public int MaxDim;
        public int CursorX;
        public int CursorY;
        public int RowHeight;
        public uint Generation;

        public ShelfPacker(int initialDim, int maxDim)
        {
            Width = initialDim;
            Height = initialDim;
            MaxDim = maxDim;
            CursorX = 1;
            CursorY = 1;
            RowHeight = 0;
            Generation = 1u;
        }

        public bool TryPack(int w, int h, out ushort tx, out ushort ty, out bool grew, out bool overflowed, bool allowReset = true)
        {
            grew = false;
            overflowed = false;
            int pw = Math.Clamp(w, 1, MaxDim - 2);
            int ph = Math.Clamp(h, 1, MaxDim - 2);

            while (true)
            {
                if (CursorX + pw + 1 <= Width && CursorY + ph + 1 <= Height)
                {
                    tx = (ushort)CursorX;
                    ty = (ushort)CursorY;
                    CursorX += pw + 1;
                    if (ph > RowHeight) RowHeight = ph;
                    return true;
                }

                // Advance to next shelf row.
                int nextY = CursorY + RowHeight + 1;
                if (1 + pw + 1 <= Width && nextY + ph + 1 <= Height)
                {
                    CursorX = 1;
                    CursorY = nextY;
                    RowHeight = 0;
                    continue;
                }

                // Grow atlas dimension via copyTextureToTexture without bumping generation!
                if (Width < MaxDim || Height < MaxDim)
                {
                    int nextDim = Math.Min(MaxDim, Math.Max(Width, Height) * 2);
                    int oldW = Width;
                    int oldH = Height;
                    Width = nextDim;
                    Height = nextDim;
                    if (oldH + 1 + ph + 1 <= nextDim)
                    {
                        CursorX = 1;
                        CursorY = oldH + 1;
                    }
                    else if (oldW + 1 + pw + 1 <= nextDim)
                    {
                        CursorX = oldW + 1;
                        CursorY = 1;
                    }
                    else
                    {
                        CursorX = 1;
                        CursorY = oldH + 1;
                    }

                    RowHeight = 0;
                    grew = true;
                    continue;
                }

                if (!allowReset)
                {
                    tx = 0;
                    ty = 0;
                    return false;
                }

                // Max dimension reached -> shelf overflow reset with bumped generation.
                Generation++;
                CursorX = 1;
                CursorY = 1;
                RowHeight = 0;
                overflowed = true;
                tx = 1;
                ty = 1;
                CursorX = 1 + pw + 1;
                RowHeight = ph;
                return true;
            }
        }
    }

    private struct MockImageRecord
    {
        public bool Active;
        public uint ImageId;
        public WebGpuImageTier Tier;
        public long VramBytes;
        public uint LastFrame;
        public ushort TexX;
        public ushort TexY;
        public ushort TexW;
        public ushort TexH;
    }

    private readonly WebGpuAtlasOptions _atlasOptions;
    private ShelfPacker _glyphShelf;
    private ShelfPacker _emojiShelf;
    private ShelfPacker _imageShelf;
    private MockImageRecord[] _images = new MockImageRecord[128];
    private uint[] _evictedQueue = new uint[64];
    private int _evictedCount;
    private int _totalEvictions;
    private int _shelfImageCount;
    private int _standaloneImageCount;
    private long _standaloneVramBytes;

    private readonly Dictionary<ushort, string> _fontFamilies = new();
    private WebGpuPrimitiveInstance[] _lastInstances = new WebGpuPrimitiveInstance[512];
    private WebGpuDrawBatch[] _lastBatches = new WebGpuDrawBatch[32];
    private int _lastInstanceCount;
    private int _lastBatchCount;
    private int _lastThemeReplayBatchCount;
    private int _submittedFrameCount;
    private uint _activeFrame = 1u;
    private int _themeOnlyUploadCount;
    private int _glyphRasterizationCount;
    private int _iconRasterizationCount;
    private bool _sawStrokedIcon;
    private bool _sawFilledIcon;
    private int _releasedStagedBitmapCount;
    private int _lastViewportBytes;
    private int _lastThemeBytes;
    private int _lastExtrasBytes;
    private int _lastClipsBytes;
    private FrameExtrasUniform _lastFrameExtras;
    private CanvasClipUniform _lastCanvasClips;
    private int _physicalWidth;
    private int _physicalHeight;
    private string _canvasId = string.Empty;
    private bool _initialized;
    private bool _disposed;
    private Action<uint, uint, bool, WebGpuImageUploadResult>? _onImageAsyncCompleted;
    private readonly List<(uint Id, uint Gen, uint W, uint H)> _pendingAsyncDecodes = [];
    private readonly Dictionary<uint, uint> _asyncImageGenerations = [];

    /// <summary>Creates a <see cref="MockWebGpuBackend"/> with optional atlas and VRAM bounds.</summary>
    public MockWebGpuBackend(WebGpuAtlasOptions? atlasOptions = null)
    {
        _atlasOptions = atlasOptions ?? WebGpuAtlasOptions.Default;
        _glyphShelf = new ShelfPacker(_atlasOptions.EffectiveInitialGlyphDim, _atlasOptions.MaxGlyphAtlasDimension);
        _emojiShelf = new ShelfPacker(_atlasOptions.EffectiveInitialEmojiDim, _atlasOptions.MaxColorEmojiAtlasDimension);
        _imageShelf = new ShelfPacker(_atlasOptions.ImageShelfDimension, _atlasOptions.ImageShelfDimension);
    }

    /// <inheritdoc />
    public int BindGroupBindingCount => 10;

    /// <inheritdoc />
    public WebGpuAtlasOptions AtlasOptions => _atlasOptions;

    /// <summary>True after <see cref="InitializeAsync"/> completes.</summary>
    public bool IsInitialized => _initialized;

    /// <summary>True after <see cref="Dispose"/> is called.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>When true, <see cref="TryBeginAsyncDecodeImageBytes"/> queues pending uploads until manually completed via <see cref="CompleteNextAsyncDecode"/>.</summary>
    public bool DeferAsyncImageDecodes { get; set; }

    /// <summary>Optional hook invoked during <see cref="ReleaseImageTexture"/> to verify dispose ordering.</summary>
    public Action<uint>? OnReleaseImageTexture { get; set; }

    /// <summary>Target canvas DOM element identifier.</summary>
    public string CanvasElementId => _canvasId;

    /// <summary>Physical canvas backing-store width (<c>Math.Round(logicalWidth * dpiScale)</c>).</summary>
    public int PhysicalWidth => _physicalWidth;

    /// <summary>Physical canvas backing-store height (<c>Math.Round(logicalHeight * dpiScale)</c>).</summary>
    public int PhysicalHeight => _physicalHeight;

    /// <summary>Total number of full GPU frames submitted via <c>SubmitFrame</c>.</summary>
    public int SubmittedFrameCount => _submittedFrameCount;

    /// <summary>Total number of O(1) theme-only UBO uploads via <see cref="UploadThemePalette"/>.</summary>
    public int ThemeOnlyUploadCount => _themeOnlyUploadCount;

    /// <summary>Number of batches replayed by the most recent <see cref="UploadThemePalette"/> call.</summary>
    public int LastThemeReplayBatchCount => _lastThemeReplayBatchCount;

    /// <summary>Total monochrome/emoji glyph rasterization calls executed.</summary>
    public int GlyphRasterizationCount => _glyphRasterizationCount;

    /// <summary>Total vector icon rasterization calls executed.</summary>
    public int IconRasterizationCount => _iconRasterizationCount;

    /// <summary>True when at least one stroked icon (<c>strokeWidth &gt; 0</c>) was rasterized.</summary>
    public bool SawStrokedIcon => _sawStrokedIcon;

    /// <summary>True when at least one filled icon (<c>strokeWidth &lt;= 0</c>) was rasterized.</summary>
    public bool SawFilledIcon => _sawFilledIcon;

    /// <summary>Total number of unconsumed staged JS bitmaps released via <see cref="ReleaseStagedBitmap"/>.</summary>
    public int ReleasedStagedBitmapCount => _releasedStagedBitmapCount;

    /// <summary>Live monochrome glyph atlas width in texels.</summary>
    public int GlyphAtlasWidthPx => _glyphShelf.Width;

    /// <summary>Live monochrome glyph atlas generation.</summary>
    public uint GlyphAtlasGeneration => _glyphShelf.Generation;

    /// <summary>Live color-emoji atlas width in texels.</summary>
    public int ColorEmojiAtlasWidthPx => _emojiShelf.Width;

    /// <summary>Live color-emoji atlas generation.</summary>
    public uint ColorEmojiAtlasGeneration => _emojiShelf.Generation;

    /// <summary>Current number of resident shelf-packed images.</summary>
    public int ShelfImageCount => _shelfImageCount;

    /// <summary>Current number of resident standalone <c>@group(1)</c> images.</summary>
    public int StandaloneImageCount => _standaloneImageCount;

    /// <summary>Current standalone <c>@group(1)</c> VRAM bytes resident.</summary>
    public long StandaloneImageVramBytes => _standaloneVramBytes;

    /// <summary>Cumulative number of LRU-evicted image textures.</summary>
    public int TotalImageEvictions => _totalEvictions;

    /// <summary>Number of registered custom font families.</summary>
    public int RegisteredFontFamilyCount => _fontFamilies.Count;

    /// <summary>Looks up a registered CSS font stack by family ID.</summary>
    public bool TryGetRegisteredFontFamily(ushort familyId, out string? cssStack) =>
        _fontFamilies.TryGetValue(familyId, out cssStack);

    /// <summary>Byte size of last uploaded <see cref="ViewportUniform"/> (must be 16).</summary>
    public int LastViewportBytes => _lastViewportBytes;

    /// <summary>Byte size of last uploaded <see cref="ThemePaletteUniform"/> (must be 1,024).</summary>
    public int LastThemeBytes => _lastThemeBytes;

    /// <summary>Byte size of last uploaded <see cref="FrameExtrasUniform"/> (must be 16,320).</summary>
    public int LastExtrasBytes => _lastExtrasBytes;

    /// <summary>Byte size of last uploaded <see cref="CanvasClipUniform"/> (must be 4,032).</summary>
    public int LastClipsBytes => _lastClipsBytes;

    /// <summary>Most recently submitted <see cref="FrameExtrasUniform"/>.</summary>
    public ref readonly FrameExtrasUniform LastFrameExtras => ref _lastFrameExtras;

    /// <summary>Most recently submitted <see cref="CanvasClipUniform"/>.</summary>
    public ref readonly CanvasClipUniform LastCanvasClips => ref _lastCanvasClips;

    /// <summary>Number of 80-byte instances submitted in the most recent frame.</summary>
    public int LastInstanceCount => _lastInstanceCount;

    /// <summary>Read-only span over the instances submitted in the most recent frame.</summary>
    public ReadOnlySpan<WebGpuPrimitiveInstance> LastInstances => _lastInstances.AsSpan(0, _lastInstanceCount);

    /// <summary>Read-only span over the draw batches submitted in the most recent frame.</summary>
    public ReadOnlySpan<WebGpuDrawBatch> LastBatches => _lastBatches.AsSpan(0, _lastBatchCount);

    /// <summary>Number of deferred async image decodes queued (when <see cref="DeferAsyncImageDecodes"/> is true).</summary>
    public int PendingAsyncDecodeCount => _pendingAsyncDecodes.Count;

    /// <summary>Completes or fails the next deferred async image decode for deterministic tests.</summary>
    public bool CompleteNextAsyncDecode(bool success, uint currentFrame = 1u)
    {
        if (_pendingAsyncDecodes.Count == 0)
        {
            return false;
        }

        return CompleteAsyncDecodeAt(0, success, currentFrame);
    }

    /// <summary>Completes or fails the first deferred async image decode matching the given dimensions.</summary>
    public bool CompleteAsyncDecodeByDimensions(uint width, uint height, bool success, uint currentFrame = 1u)
    {
        for (int i = 0; i < _pendingAsyncDecodes.Count; i++)
        {
            if (_pendingAsyncDecodes[i].W == width && _pendingAsyncDecodes[i].H == height)
            {
                return CompleteAsyncDecodeAt(i, success, currentFrame);
            }
        }

        return false;
    }

    private bool CompleteAsyncDecodeAt(int index, bool success, uint currentFrame)
    {
        (uint id, uint gen, uint w, uint h) = _pendingAsyncDecodes[index];
        _pendingAsyncDecodes.RemoveAt(index);
        if (!_asyncImageGenerations.TryGetValue(id, out uint activeGen) || activeGen != gen)
        {
            return true;
        }

        _ = _asyncImageGenerations.Remove(id);
        uint frame = Math.Max(_activeFrame, currentFrame);
        WebGpuImageUploadResult uploadResult = default;
        bool ok = success && AllocateImageSlot(id, w, h, frame, out uploadResult);
        _onImageAsyncCompleted?.Invoke(id, gen, ok, uploadResult);
        return true;
    }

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
    public void RegisterFontFamily(ushort familyId, string cssFontStack, ReadOnlySpan<byte> fontBytes = default)
    {
        _ = fontBytes;
        if (!string.IsNullOrWhiteSpace(cssFontStack))
        {
            _fontFamilies[familyId] = cssFontStack;
        }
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
        _ = fontFamilyId;
        metrics = default;
        if (utf8Bytes.IsEmpty)
        {
            return false;
        }

        float safeDpi = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        float safeFont = fontSizePx > 0f && float.IsFinite(fontSizePx) ? fontSizePx : 14f;
        bool isEmoji = (flags & WebGpuGlyphFlags.ColorEmoji) != 0;
        bool isBold = fontWeight >= 600;

        int scalarCount = CountUtf8Scalars(utf8Bytes);
        float advanceLogical = isEmoji
            ? safeFont * 1.15f
            : MathF.Max(safeFont * 0.35f, scalarCount * safeFont * (isBold ? 0.62f : 0.56f));
        int physW = Math.Max(2, (int)MathF.Ceiling(advanceLogical * safeDpi));
        int physH = Math.Max(2, (int)MathF.Ceiling(safeFont * 1.2f * safeDpi));

        ref ShelfPacker shelf = ref isEmoji ? ref _emojiShelf : ref _glyphShelf;
        _ = shelf.TryPack(physW, physH, out ushort tx, out ushort ty, out bool grew, out bool overflowed);

        uint resultFlags = (isEmoji ? WebGpuGlyphMetrics.FlagColorEmoji : 0u) |
                           (grew ? WebGpuGlyphMetrics.FlagAtlasGrew : 0u) |
                           (overflowed ? WebGpuGlyphMetrics.FlagAtlasOverflowed : 0u);
        metrics = new WebGpuGlyphMetrics
        {
            TexX = tx,
            TexY = ty,
            WidthPx = (ushort)Math.Min(physW, shelf.MaxDim - 2),
            HeightPx = (ushort)Math.Min(physH, shelf.MaxDim - 2),
            BearingX = 0f,
            BearingY = safeFont * 0.85f * safeDpi,
            AdvancePx = advanceLogical,
            AscentPx = safeFont * 0.85f,
            DescentPx = safeFont * 0.25f,
            AtlasWidthPx = shelf.Width,
            AtlasHeightPx = shelf.Height,
            Generation = shelf.Generation,
            Flags = resultFlags,
        };
        _glyphRasterizationCount++;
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
        _ = viewBox;
        metrics = default;
        if (svgPathUtf8.IsEmpty)
        {
            return false;
        }

        if (strokeWidth > 0f) _sawStrokedIcon = true;
        else _sawFilledIcon = true;

        int pw = Math.Max(2, (int)MathF.Ceiling(physWidth));
        int ph = Math.Max(2, (int)MathF.Ceiling(physHeight));
        _ = _glyphShelf.TryPack(pw, ph, out ushort tx, out ushort ty, out bool grew, out bool overflowed);

        uint resultFlags = (grew ? WebGpuGlyphMetrics.FlagAtlasGrew : 0u) |
                           (overflowed ? WebGpuGlyphMetrics.FlagAtlasOverflowed : 0u);
        metrics = new WebGpuGlyphMetrics
        {
            TexX = tx,
            TexY = ty,
            WidthPx = (ushort)Math.Min(pw, _glyphShelf.MaxDim - 2),
            HeightPx = (ushort)Math.Min(ph, _glyphShelf.MaxDim - 2),
            BearingX = 0f,
            BearingY = ph,
            AdvancePx = pw,
            AscentPx = ph,
            DescentPx = 0f,
            AtlasWidthPx = _glyphShelf.Width,
            AtlasHeightPx = _glyphShelf.Height,
            Generation = _glyphShelf.Generation,
            Flags = resultFlags,
        };
        _iconRasterizationCount++;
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
        if (_disposed || imageId == 0 || rgba8.IsEmpty || width == 0 || height == 0)
        {
            return false;
        }

        return AllocateImageSlot(imageId, width, height, currentFrame, out result);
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
        if (_disposed || imageId == 0 || jsStagingBitmapId == 0 || width == 0 || height == 0)
        {
            return false;
        }

        return AllocateImageSlot(imageId, width, height, currentFrame, out result);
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
        if (_disposed || imageId == 0 || svgUtf8.IsEmpty || targetWidthPx == 0 || targetHeightPx == 0)
        {
            return false;
        }

        return AllocateImageSlot(imageId, targetWidthPx, targetHeightPx, currentFrame, out result);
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
        _ = isSvg;
        if (_disposed || imageId == 0 || encodedBytes.IsEmpty)
        {
            return false;
        }

        uint w = maxWidthPx > 0 ? maxWidthPx : 128u;
        uint h = maxHeightPx > 0 ? maxHeightPx : 128u;
        if (DeferAsyncImageDecodes)
        {
            _asyncImageGenerations[imageId] = generation;
            _pendingAsyncDecodes.Add((imageId, generation, w, h));
            return true;
        }

        _ = _asyncImageGenerations.Remove(imageId);
        bool ok = AllocateImageSlot(imageId, w, h, _activeFrame, out WebGpuImageUploadResult result);
        _onImageAsyncCompleted?.Invoke(imageId, generation, ok, result);
        return true;
    }

    /// <inheritdoc />
    public void SetImageAsyncCallback(Action<uint, uint, bool, WebGpuImageUploadResult>? onCompleted) =>
        _onImageAsyncCompleted = onCompleted;

    /// <inheritdoc />
    public void ReleaseImageTexture(uint imageId)
    {
        _ = _asyncImageGenerations.Remove(imageId);
        OnReleaseImageTexture?.Invoke(imageId);
        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i].Active && _images[i].ImageId == imageId)
            {
                if (_images[i].Tier == WebGpuImageTier.Shelf)
                {
                    _shelfImageCount = Math.Max(0, _shelfImageCount - 1);
                }
                else if (_images[i].Tier is WebGpuImageTier.Standalone or WebGpuImageTier.PremultipliedStandalone)
                {
                    _standaloneImageCount = Math.Max(0, _standaloneImageCount - 1);
                    _standaloneVramBytes = Math.Max(0L, _standaloneVramBytes - _images[i].VramBytes);
                }

                _images[i] = default;
                return;
            }
        }
    }

    /// <inheritdoc />
    public void ReleaseStagedBitmap(uint jsStagingBitmapId)
    {
        if (jsStagingBitmapId != 0)
        {
            _releasedStagedBitmapCount++;
        }
    }

    /// <inheritdoc />
    public int DrainEvictedImageIds(Span<uint> evictedIds)
    {
        int n = Math.Min(_evictedCount, evictedIds.Length);
        if (n == 0)
        {
            return 0;
        }

        _evictedQueue.AsSpan(0, n).CopyTo(evictedIds);
        int remaining = _evictedCount - n;
        if (remaining > 0)
        {
            _evictedQueue.AsSpan(n, remaining).CopyTo(_evictedQueue);
        }

        _evictedCount = remaining;
        return n;
    }

    /// <inheritdoc />
    public void UploadThemePalette(in ThemePaletteUniform palette)
    {
        _ = palette;
        _lastThemeBytes = ThemePaletteUniform.SizeBytes;
        _themeOnlyUploadCount++;
        _lastThemeReplayBatchCount = _lastBatchCount;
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
        _ = viewport;
        _ = themePalette;
        _lastFrameExtras = frameExtras;
        _lastCanvasClips = canvasClips;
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

        if (_lastBatches.Length < batches.Length)
        {
            _lastBatches = new WebGpuDrawBatch[Math.Max(batches.Length, _lastBatches.Length * 2)];
        }

        batches.CopyTo(_lastBatches);
        _lastBatchCount = batches.Length;
        for (int b = 0; b < batches.Length; b++)
        {
            uint imgId = batches[b].StandaloneImageId;
            if (imgId != 0)
            {
                TouchImage(imgId, _activeFrame);
            }
        }

        _activeFrame++;
        _submittedFrameCount++;
        ClearM13FrameState();
    }

    /// <summary>Updates last-used frame on an active image for deterministic LRU eviction ordering.</summary>
    internal void TouchImage(uint imageId, uint currentFrame)
    {
        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i].Active && _images[i].ImageId == imageId)
            {
                _images[i].LastFrame = currentFrame;
                return;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _initialized = false;
        _lastInstanceCount = 0;
        _lastBatchCount = 0;
        _activeFrame = 1u;
        _pendingAsyncDecodes.Clear();
        _asyncImageGenerations.Clear();
        DisposeM13State();
        DisposeInteractiveState();
    }

    private bool AllocateImageSlot(uint imageId, uint width, uint height, uint currentFrame, out WebGpuImageUploadResult result)
    {
        ReleaseImageTexture(imageId);
        if (currentFrame > _activeFrame)
        {
            _activeFrame = currentFrame;
        }
        else
        {
            currentFrame = _activeFrame;
        }

        int w = (int)Math.Clamp(width, 1u, 4096u);
        int h = (int)Math.Clamp(height, 1u, 4096u);
        bool fitsShelf = w <= _atlasOptions.StandaloneImageThresholdPx && h <= _atlasOptions.StandaloneImageThresholdPx;

        if (fitsShelf)
        {
            bool shelfPinned = HasShelfEntryPinnedOnFrame(currentFrame);
            if (_imageShelf.TryPack(w, h, out ushort tx, out ushort ty, out _, out bool overflowed, allowReset: !shelfPinned))
            {
                if (overflowed)
                {
                    EvictShelfImagesNotOnFrame(currentFrame);
                }

                RecordImageSlot(imageId, WebGpuImageTier.Shelf, 0L, currentFrame, tx, ty, (ushort)w, (ushort)h);
                float invW = 1f / _imageShelf.Width;
                float invH = 1f / _imageShelf.Height;
                result = new WebGpuImageUploadResult
                {
                    Tier = (uint)WebGpuImageTier.Shelf,
                    TexX = tx,
                    TexY = ty,
                    TexW = (ushort)w,
                    TexH = (ushort)h,
                    U0 = tx * invW,
                    V0 = ty * invH,
                    U1 = (tx + w) * invW,
                    V1 = (ty + h) * invH,
                    AtlasDimPx = (uint)(_imageShelf.Width & 0xFFFF) | ((uint)(_imageShelf.Height & 0xFFFF) << 16),
                };
                return true;
            }
        }

        long neededBytes = (long)w * h * 4L;
        while ((_standaloneImageCount >= _atlasOptions.MaxStandaloneImageCount ||
                _standaloneVramBytes + neededBytes > _atlasOptions.MaxStandaloneImageVramBytes) &&
               TryEvictOldestStandalone(currentFrame, imageId))
        {
        }

        RecordImageSlot(imageId, WebGpuImageTier.Standalone, neededBytes, currentFrame, 0, 0, (ushort)w, (ushort)h);
        result = new WebGpuImageUploadResult
        {
            Tier = (uint)WebGpuImageTier.Standalone,
            TexX = 0,
            TexY = 0,
            TexW = (ushort)w,
            TexH = (ushort)h,
            U0 = 0f,
            V0 = 0f,
            U1 = 1f,
            V1 = 1f,
            AtlasDimPx = (uint)(w & 0xFFFF) | ((uint)(h & 0xFFFF) << 16),
        };
        return true;
    }

    private void RecordImageSlot(uint imageId, WebGpuImageTier tier, long vramBytes, uint currentFrame, ushort tx, ushort ty, ushort tw, ushort th)
    {
        int freeIdx = -1;
        for (int i = 0; i < _images.Length; i++)
        {
            if (!_images[i].Active)
            {
                freeIdx = i;
                break;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _images.Length;
            Array.Resize(ref _images, _images.Length * 2);
        }

        _images[freeIdx] = new MockImageRecord
        {
            Active = true,
            ImageId = imageId,
            Tier = tier,
            VramBytes = vramBytes,
            LastFrame = currentFrame,
            TexX = tx,
            TexY = ty,
            TexW = tw,
            TexH = th,
        };
        if (tier == WebGpuImageTier.Shelf)
        {
            _shelfImageCount++;
        }
        else
        {
            _standaloneImageCount++;
            _standaloneVramBytes += vramBytes;
        }
    }

    private bool TryEvictOldestStandalone(uint currentFrame, uint excludeImageId)
    {
        int oldestIdx = -1;
        uint oldestFrame = uint.MaxValue;
        for (int i = 0; i < _images.Length; i++)
        {
            ref readonly MockImageRecord rec = ref _images[i];
            if (!rec.Active ||
                rec.ImageId == excludeImageId ||
                rec.Tier is not (WebGpuImageTier.Standalone or WebGpuImageTier.PremultipliedStandalone))
            {
                continue;
            }

            // Never evict standalone textures pinned on the active frame.
            if (rec.LastFrame != currentFrame && rec.LastFrame < oldestFrame)
            {
                oldestFrame = rec.LastFrame;
                oldestIdx = i;
            }
        }

        if (oldestIdx < 0)
        {
            return false;
        }

        uint evictedId = _images[oldestIdx].ImageId;
        _standaloneImageCount = Math.Max(0, _standaloneImageCount - 1);
        _standaloneVramBytes = Math.Max(0L, _standaloneVramBytes - _images[oldestIdx].VramBytes);
        _images[oldestIdx] = default;
        PushEvictedId(evictedId);
        return true;
    }

    private bool HasShelfEntryPinnedOnFrame(uint currentFrame)
    {
        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i].Active && _images[i].Tier == WebGpuImageTier.Shelf && _images[i].LastFrame == currentFrame)
            {
                return true;
            }
        }

        return false;
    }

    private void EvictShelfImagesNotOnFrame(uint currentFrame)
    {
        for (int i = 0; i < _images.Length; i++)
        {
            if (_images[i].Active && _images[i].Tier == WebGpuImageTier.Shelf && _images[i].LastFrame != currentFrame)
            {
                uint evictedId = _images[i].ImageId;
                _shelfImageCount = Math.Max(0, _shelfImageCount - 1);
                _images[i] = default;
                PushEvictedId(evictedId);
            }
        }
    }

    private void PushEvictedId(uint imageId)
    {
        if (_evictedCount == _evictedQueue.Length)
        {
            Array.Resize(ref _evictedQueue, _evictedQueue.Length * 2);
        }

        _evictedQueue[_evictedCount++] = imageId;
        _totalEvictions++;
    }

    private static int CountUtf8Scalars(ReadOnlySpan<byte> utf8)
    {
        int count = 0;
        int idx = 0;
        while (idx < utf8.Length)
        {
            if (Rune.DecodeFromUtf8(utf8[idx..], out _, out int consumed) != System.Buffers.OperationStatus.Done || consumed <= 0)
            {
                idx++;
            }
            else
            {
                idx += consumed;
            }

            count++;
        }

        return Math.Max(1, count);
    }
}
