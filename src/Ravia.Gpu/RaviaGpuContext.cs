using System.Text;

namespace Ravia.Gpu;

/// <summary>
/// Internal detach hook implemented by GPU renderers so disposing a shared <see cref="RaviaGpuContext"/>
/// releases its cached GPU image textures and glyph atlas slot immediately before native destruction.
/// </summary>
internal interface IRaviaContextDetachTarget
{
    void DetachContextByHandle(nint contextHandle);
}

/// <summary>
/// Reusable native Flexbox layout and glyph-atlas context (<c>ravia_native::RaviaContext</c>).
/// </summary>
/// <remarks>
/// Allocate once per UI thread and reuse across all frames for 0 steady-state GC and Rust heap allocations.
/// </remarks>
public sealed unsafe partial class RaviaGpuContext : ITextMetricsProvider, IImageDecoderBackend, IDisposable
{
    private static long s_clearedSvgRemovalEpoch;

    private readonly Lock _attachLock = new();
    private readonly List<RaviaFontRegistry.RegisteredFontRecord> _pendingFontScratch = new(16);
    private nint _handle;
    private long _syncedFontEpoch = -1;
    private long _syncedFontSequence;
    private long _syncedRemovalEpoch;
    private RaviaStatus _lastFontSyncStatus = RaviaStatus.Ok;
    private int _failedFontSyncCount;
    private object? _imageManagerOwner;
    private WeakReference<IRaviaContextDetachTarget>? _primaryRenderer;
    private List<WeakReference<IRaviaContextDetachTarget>>? _extraRenderers;

    /// <summary>Creates a new native layout and typography context.</summary>
    public RaviaGpuContext()
    {
        nint handle = 0;
        RaviaStatus status = NativeMethods.ContextCreate(&handle);
        RaviaNativeException.ThrowIfFailed("ravia_context_create", status);
        _handle = handle;
    }

    /// <summary>Raw opaque native pointer.</summary>
    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle == 0, this);
            return _handle;
        }
    }

    /// <summary>
    /// Status returned by the most recent failed native font registration during
    /// <see cref="SyncRegisteredFontsIfNeeded"/>, or <see cref="RaviaStatus.Ok"/> when all synced cleanly.
    /// </summary>
    public RaviaStatus LastFontSyncStatus => _lastFontSyncStatus;

    /// <summary>
    /// Number of native font registrations that failed on this context since creation or last full resync.
    /// </summary>
    public int FailedFontSyncCount => _failedFontSyncCount;

    /// <summary>
    /// Lazily synchronizes newly registered fonts from <see cref="RaviaFontRegistry"/> into this
    /// native context, purging and resyncing if a collectible <c>AssemblyLoadContext</c> unloaded.
    /// Fast path is a single <c>Volatile.Read</c> epoch comparison (<c>0 B</c> steady-state GC).
    /// </summary>
    public void SyncRegisteredFontsIfNeeded()
    {
        long currentEpoch = RaviaFontRegistry.FontEpoch;
        if (Volatile.Read(ref _syncedFontEpoch) == currentEpoch)
        {
            return;
        }

        nint handle = Handle;
        lock (_attachLock)
        {
            long latestEpoch = RaviaFontRegistry.FontEpoch;
            if (_syncedFontEpoch == latestEpoch)
            {
                return;
            }

            long snapshotEpoch = RaviaFontRegistry.CopyEntriesAfter(
                _syncedFontSequence,
                _pendingFontScratch,
                out long snapshotRemovalEpoch);

            if (snapshotRemovalEpoch != _syncedRemovalEpoch)
            {
                RaviaStatus clearStatus = NativeMethods.FontClearCustom(handle);
                if (clearStatus != RaviaStatus.Ok)
                {
                    _pendingFontScratch.Clear();
                    _lastFontSyncStatus = clearStatus;
                    _failedFontSyncCount++;
                    return;
                }

                if (TryAdvanceClearedSvgRemovalEpoch(snapshotRemovalEpoch))
                {
                    _ = NativeMethods.SvgClearCustomFonts();
                }

                _syncedRemovalEpoch = snapshotRemovalEpoch;
                _syncedFontSequence = 0;
                _failedFontSyncCount = 0;
                _lastFontSyncStatus = RaviaStatus.Ok;
                snapshotEpoch = RaviaFontRegistry.CopyEntriesAfter(
                    0,
                    _pendingFontScratch,
                    out snapshotRemovalEpoch);
            }

            long maxSeq = _syncedFontSequence;
            bool hasTransientFailure = false;
            for (int i = 0; i < _pendingFontScratch.Count; i++)
            {
                RaviaFontRegistry.RegisteredFontRecord entry = _pendingFontScratch[i];
                RaviaStatus status = RaviaStatus.Ok;
                if (entry.Bytes is { Length: > 0 } fontBytes)
                {
                    fixed (byte* ptr = fontBytes)
                    {
                        status = NativeMethods.FontRegisterMemory(handle, entry.FamilyId, ptr, (uint)fontBytes.Length);
                    }
                }
                else if (!string.IsNullOrEmpty(entry.FilePath))
                {
                    status = RegisterFilePathToNative(handle, entry.FamilyId, entry.FilePath);
                }

                if (status == RaviaStatus.Ok)
                {
                    if (entry.Sequence > maxSeq)
                    {
                        maxSeq = entry.Sequence;
                    }
                }
                else if (status is RaviaStatus.OutOfMemory or RaviaStatus.InternalPanic)
                {
                    // Transient native failure: preserve sequence/epoch so a later frame retries.
                    _lastFontSyncStatus = status;
                    _failedFontSyncCount++;
                    hasTransientFailure = true;
                    break;
                }
                else
                {
                    // Permanent bad font data/path: record diagnostic status and advance past the
                    // broken entry so steady-state frames stay O(1) 0-GC without retrying at 120 Hz.
                    _lastFontSyncStatus = status;
                    _failedFontSyncCount++;
                    if (entry.Sequence > maxSeq)
                    {
                        maxSeq = entry.Sequence;
                    }
                }
            }

            _pendingFontScratch.Clear();
            _syncedFontSequence = maxSeq;
            if (!hasTransientFailure && snapshotRemovalEpoch == _syncedRemovalEpoch)
            {
                Volatile.Write(ref _syncedFontEpoch, snapshotEpoch);
            }
        }
    }

    private static RaviaStatus RegisterFilePathToNative(nint handle, ushort familyId, string filePath)
    {
        int maxBytes = Encoding.UTF8.GetMaxByteCount(filePath.Length);
        if (maxBytes <= 1024)
        {
            Span<byte> stackPath = stackalloc byte[maxBytes];
            int written = Encoding.UTF8.GetBytes(filePath, stackPath);
            fixed (byte* ptr = stackPath)
            {
                return NativeMethods.FontRegisterFile(handle, familyId, ptr, (uint)written);
            }
        }

        byte[] pathUtf8 = Encoding.UTF8.GetBytes(filePath);
        fixed (byte* ptr = pathUtf8)
        {
            return NativeMethods.FontRegisterFile(handle, familyId, ptr, (uint)pathUtf8.Length);
        }
    }

    /// <summary>
    /// Computes Flexbox layout for the active frame in <paramref name="arena"/> and writes global
    /// logical <see cref="LayoutBox"/> bounds back into the active half-arena with 0 GC allocations.
    /// </summary>
    public RaviaStatus TryComputeLayout(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.NodeExtCount > 0)
        {
            SyncRegisteredFontsIfNeeded();
        }

        nint handle = Handle;
        FramePacket packet = arena.BuildPacket();
        return NativeMethods.LayoutCompute(handle, &packet);
    }

    /// <summary>
    /// Computes Flexbox layout for the active frame in <paramref name="arena"/>, throwing
    /// <see cref="RaviaNativeException"/> on failure.
    /// </summary>
    public void ComputeLayout(FrameArena arena)
    {
        RaviaStatus status = TryComputeLayout(arena);
        RaviaNativeException.ThrowIfFailed("ravia_layout_compute", status);
    }

    /// <summary>
    /// Cumulative number of full <c>taffy</c> layout solves executed on this context
    /// (stays constant across frames where only post-layout visual/transform/opacity/color fields change).
    /// </summary>
    public ulong LayoutSolveCount
    {
        get
        {
            nint handle = Handle;
            ulong count = 0;
            RaviaStatus status = NativeMethods.ContextGetLayoutSolveCount(handle, &count);
            RaviaNativeException.ThrowIfFailed("ravia_context_get_layout_solve_count", status);
            return count;
        }
    }

    /// <inheritdoc />
    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || byteIndex <= 0)
        {
            return 0f;
        }

        nint handle = Handle;
        uint clampedIndex = (uint)Math.Clamp(byteIndex, 0, utf8Text.Length);
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float caretX = 0f;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextMeasureCaretX(
                handle,
                ptr,
                (uint)utf8Text.Length,
                clampedIndex,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &caretX);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_caret_x", status);
        }

        return caretX;
    }

    /// <inheritdoc />
    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || !float.IsFinite(logicalX) || logicalX <= 0f)
        {
            return 0;
        }

        nint handle = Handle;
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint byteIndex = 0;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextHitTestX(
                handle,
                ptr,
                (uint)utf8Text.Length,
                logicalX,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &byteIndex);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_x", status);
        }

        return (int)Math.Min(byteIndex, (uint)utf8Text.Length);
    }

    /// <inheritdoc />
    public MultilineCaretMetrics MeasureMultilineCaret(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale = 1f)
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint clampedByte = (uint)Math.Clamp(byteIndex, 0, utf8Text.Length);
        MultilineCaretMetrics metrics = default;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextMeasureMultilineCaret(
                _handle,
                ptr,
                (uint)utf8Text.Length,
                clampedByte,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &metrics);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_multiline_caret", status);
        }

        return metrics;
    }

    /// <inheritdoc />
    public int HitTestMultiline(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale = 1f)
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        if (utf8Text.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint byteIndex = 0;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextHitTestMultiline(
                _handle,
                ptr,
                (uint)utf8Text.Length,
                logicalX,
                logicalY,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &byteIndex);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_multiline", status);
        }

        return (int)Math.Min(byteIndex, (uint)utf8Text.Length);
    }

    /// <inheritdoc />
    public int MeasureMultilineSelectionRects(
        ReadOnlySpan<byte> utf8Text,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale,
        Span<SelectionRect> outRects)
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        if (utf8Text.IsEmpty || outRects.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint clampedStart = (uint)Math.Clamp(startByte, 0, utf8Text.Length);
        uint clampedEnd = (uint)Math.Clamp(endByte, 0, utf8Text.Length);
        uint count = 0;
        fixed (byte* ptr = utf8Text)
        fixed (SelectionRect* rectPtr = outRects)
        {
            RaviaStatus status = NativeMethods.TextMeasureMultilineSelection(
                _handle,
                ptr,
                (uint)utf8Text.Length,
                clampedStart,
                clampedEnd,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                rectPtr,
                (uint)outRects.Length,
                &count);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_multiline_selection", status);
        }

        return (int)Math.Min(count, (uint)outRects.Length);
    }

    /// <inheritdoc />
    public TextHitTestExtResult HitTestTextExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        float logicalX,
        float logicalY,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale)
    {
        if (hasExt || !spans.IsEmpty)
        {
            SyncRegisteredFontsIfNeeded();
        }

        nint handle = Handle;
        if (utf8Text.IsEmpty)
        {
            return new TextHitTestExtResult(0, -1, 0);
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float safeOs = float.IsFinite(osTextScale) && osTextScale > 0f ? osTextScale : 1f;
        NodeExt localExt = ext;
        uint byteIndex = 0;
        uint spanIndex = uint.MaxValue;
        ushort linkId = 0;
        fixed (byte* ptr = utf8Text)
        fixed (RichTextSpan* spansPtr = spans)
        {
            RaviaStatus status = NativeMethods.TextHitTestExt(
                handle,
                ptr,
                (uint)utf8Text.Length,
                hasExt ? &localExt : null,
                spans.IsEmpty ? null : spansPtr,
                (uint)spans.Length,
                logicalX,
                logicalY,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                noWrap ? (byte)1 : (byte)0,
                safeDpi,
                safeOs,
                &byteIndex,
                &spanIndex,
                &linkId);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_ext", status);
        }

        int clampedByte = (int)Math.Min(byteIndex, (uint)utf8Text.Length);
        int resolvedSpan = spanIndex == uint.MaxValue ? -1 : (int)spanIndex;
        return new TextHitTestExtResult(clampedByte, resolvedSpan, linkId);
    }

    /// <inheritdoc />
    public int MeasureSelectionExt(
        ReadOnlySpan<byte> utf8Text,
        in NodeExt ext,
        bool hasExt,
        ReadOnlySpan<RichTextSpan> spans,
        int startByte,
        int endByte,
        float maxWidthLogical,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        bool noWrap,
        float dpiScale,
        float osTextScale,
        Span<SelectionRect> outRects)
    {
        if (hasExt || !spans.IsEmpty)
        {
            SyncRegisteredFontsIfNeeded();
        }

        nint handle = Handle;
        if (utf8Text.IsEmpty || outRects.IsEmpty)
        {
            return 0;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float safeOs = float.IsFinite(osTextScale) && osTextScale > 0f ? osTextScale : 1f;
        uint clampedStart = (uint)Math.Clamp(startByte, 0, utf8Text.Length);
        uint clampedEnd = (uint)Math.Clamp(endByte, 0, utf8Text.Length);
        NodeExt localExt = ext;
        uint count = 0;
        fixed (byte* ptr = utf8Text)
        fixed (RichTextSpan* spansPtr = spans)
        fixed (SelectionRect* rectPtr = outRects)
        {
            RaviaStatus status = NativeMethods.TextMeasureSelectionExt(
                handle,
                ptr,
                (uint)utf8Text.Length,
                hasExt ? &localExt : null,
                spans.IsEmpty ? null : spansPtr,
                (uint)spans.Length,
                clampedStart,
                clampedEnd,
                maxWidthLogical,
                fontSize,
                lineHeight,
                fontWeight,
                noWrap ? (byte)1 : (byte)0,
                safeDpi,
                safeOs,
                rectPtr,
                (uint)outRects.Length,
                &count);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_selection_ext", status);
        }

        return (int)Math.Min(count, (uint)outRects.Length);
    }

    /// <summary>
    /// Statelessly decodes compressed image bytes off-thread into an owned opaque native buffer.
    /// Touches zero <see cref="RaviaGpuContext"/> state and is safe from concurrent worker threads.
    /// </summary>
    public static bool TryDecodeImageOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxTargetPx,
        RaviaImageDecoderMode mode,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (encodedBytes.IsEmpty)
        {
            return false;
        }

        nint nativeDecoded = 0;
        RaviaDecodedImageInfo info = default;
        fixed (byte* ptr = encodedBytes)
        {
            RaviaStatus status = NativeMethods.ImageDecode(
                ptr,
                (nuint)encodedBytes.Length,
                maxTargetPx,
                mode,
                &nativeDecoded,
                &info);
            if (status != RaviaStatus.Ok || nativeDecoded == 0)
            {
                return false;
            }
        }

        decodedPtr = nativeDecoded;
        metadata = new DecodedImageMetadata(
            info.NaturalWidth,
            info.NaturalHeight,
            info.DecodedWidth,
            info.DecodedHeight);
        return true;
    }

    /// <inheritdoc />
    public bool TryDecodeOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata) =>
        TryDecodeImageOffThread(encodedBytes, maxTargetPx, RaviaImageDecoderMode.Auto, out decodedPtr, out metadata);

    /// <inheritdoc />
    public void FreeDecoded(nint decodedPtr)
    {
        if (decodedPtr != 0)
        {
            _ = NativeMethods.DecodedImageFree(decodedPtr);
        }
    }

    /// <inheritdoc />
    public bool TryRasterizeSvgOffThread(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint maxTargetPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (svgUtf8Bytes.IsEmpty)
        {
            return false;
        }

        nint ptr = 0;
        RaviaDecodedImageInfo info = default;
        fixed (byte* svgPtr = svgUtf8Bytes)
        {
            RaviaStatus status = NativeMethods.SvgRasterize(
                svgPtr,
                (nuint)svgUtf8Bytes.Length,
                maxTargetPx,
                &ptr,
                &info);
            if (status != RaviaStatus.Ok || ptr == 0)
            {
                return false;
            }
        }

        decodedPtr = ptr;
        metadata = new DecodedImageMetadata(
            info.NaturalWidth,
            info.NaturalHeight,
            info.DecodedWidth,
            info.DecodedHeight);
        return true;
    }

    /// <summary>
    /// Statelessly rasterizes UTF-8 SVG bytes fitted inside asymmetric (<paramref name="targetWidthPx"/>,
    /// <paramref name="targetHeightPx"/>) physical bounds while preserving <c>viewBox</c> aspect ratio.
    /// </summary>
    public bool TryRasterizeSvgFitOffThread(
        ReadOnlySpan<byte> svgUtf8Bytes,
        uint targetWidthPx,
        uint targetHeightPx,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        decodedPtr = 0;
        metadata = default;
        if (svgUtf8Bytes.IsEmpty || targetWidthPx == 0 || targetHeightPx == 0)
        {
            return false;
        }

        nint ptr = 0;
        RaviaDecodedImageInfo info = default;
        fixed (byte* svgPtr = svgUtf8Bytes)
        {
            RaviaStatus status = NativeMethods.SvgRasterizeFit(
                svgPtr,
                (nuint)svgUtf8Bytes.Length,
                targetWidthPx,
                targetHeightPx,
                &ptr,
                &info);
            if (status != RaviaStatus.Ok || ptr == 0)
            {
                return false;
            }
        }

        decodedPtr = ptr;
        metadata = new DecodedImageMetadata(
            info.NaturalWidth,
            info.NaturalHeight,
            info.DecodedWidth,
            info.DecodedHeight);
        return true;
    }

    private static bool TryAdvanceClearedSvgRemovalEpoch(long removalEpoch)
    {
        while (true)
        {
            long current = Volatile.Read(ref s_clearedSvgRemovalEpoch);
            if (removalEpoch <= current)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref s_clearedSvgRemovalEpoch, removalEpoch, current) == current)
            {
                return true;
            }
        }
    }

    /// <inheritdoc />
    public bool TryStageRawRgba8OnUiThread(
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        out ImageHandle handle)
    {
        handle = ImageHandle.None;
        nint ctxHandle = _handle;
        if (ctxHandle == 0 || rgba8.IsEmpty || width == 0 || height == 0)
        {
            return false;
        }

        ImageHandle staged = default;
        fixed (byte* ptr = rgba8)
        {
            RaviaStatus status = NativeMethods.ImageStageRgba8(
                ctxHandle,
                ptr,
                (nuint)rgba8.Length,
                width,
                height,
                &staged);
            if (status != RaviaStatus.Ok || !staged.IsValid)
            {
                return false;
            }
        }

        handle = staged;
        return true;
    }

    /// <summary>
    /// UI-thread only: stages caller-supplied straight-alpha <c>RGBA8</c> pixels directly into this
    /// context and returns a generation-tagged <see cref="ImageHandle"/>.
    /// </summary>
    public ImageHandle StageRawRgba8(ReadOnlySpan<byte> rgba8, uint width, uint height)
    {
        nint ctxHandle = Handle;
        ImageHandle staged = default;
        fixed (byte* ptr = rgba8)
        {
            RaviaStatus status = NativeMethods.ImageStageRgba8(
                ctxHandle,
                ptr,
                (nuint)rgba8.Length,
                width,
                height,
                &staged);
            RaviaNativeException.ThrowIfFailed("ravia_image_stage_rgba8", status);
        }

        return staged;
    }

    /// <inheritdoc />
    public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (decodedPtr == 0)
        {
            return false;
        }

        nint ctxHandle = _handle;
        if (ctxHandle == 0)
        {
            _ = NativeMethods.DecodedImageFree(decodedPtr);
            return false;
        }

        ImageHandle staged = default;
        RaviaStatus status = NativeMethods.ImageStage(ctxHandle, decodedPtr, &staged);
        if (status != RaviaStatus.Ok || !staged.IsValid)
        {
            return false;
        }

        handle = staged;
        return true;
    }

    /// <inheritdoc />
    public void ReleaseImage(ImageHandle handle)
    {
        nint ctxHandle = _handle;
        if (ctxHandle != 0 && handle.IsValid)
        {
            _ = NativeMethods.ImageRelease(ctxHandle, handle);
        }
    }

    /// <inheritdoc />
    public bool TryClaimImageManagerOwner(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        object? previous = Interlocked.CompareExchange(ref _imageManagerOwner, owner, null);
        return previous is null || ReferenceEquals(previous, owner);
    }

    /// <inheritdoc />
    public void ReleaseImageManagerOwner(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ = Interlocked.CompareExchange(ref _imageManagerOwner, null, owner);
    }

    /// <inheritdoc />
    public int DrainEvictedImages(Span<ImageHandle> destination)
    {
        nint ctxHandle = _handle;
        if (ctxHandle == 0 || destination.IsEmpty)
        {
            return 0;
        }

        uint drained = 0;
        fixed (ImageHandle* ptr = destination)
        {
            RaviaStatus status = NativeMethods.ContextDrainEvictedImages(
                ctxHandle,
                ptr,
                (uint)destination.Length,
                &drained);
            if (status != RaviaStatus.Ok)
            {
                return 0;
            }
        }

        return (int)Math.Min(drained, (uint)destination.Length);
    }

    /// <summary>
    /// Registers a GPU renderer weakly so disposing this context releases any GPU image cache and
    /// glyph atlas entries owned by this context in 0 B GC steady state.
    /// </summary>
    internal void RegisterAttachedRenderer(IRaviaContextDetachTarget renderer)
    {
        WeakReference<IRaviaContextDetachTarget>? primaryRef = Volatile.Read(ref _primaryRenderer);
        if (primaryRef is not null &&
            primaryRef.TryGetTarget(out IRaviaContextDetachTarget? primary) &&
            ReferenceEquals(primary, renderer))
        {
            return;
        }

        lock (_attachLock)
        {
            if (_handle == 0)
            {
                return;
            }

            if (_primaryRenderer is null)
            {
                Volatile.Write(ref _primaryRenderer, new WeakReference<IRaviaContextDetachTarget>(renderer));
                return;
            }

            if (!_primaryRenderer.TryGetTarget(out IRaviaContextDetachTarget? lockedPrimary))
            {
                // Reuse the existing WeakReference handle in-place (0 B GC) when a prior renderer is collected.
                _primaryRenderer.SetTarget(renderer);
                if (_extraRenderers is not null)
                {
                    for (int i = _extraRenderers.Count - 1; i >= 0; i--)
                    {
                        if (!_extraRenderers[i].TryGetTarget(out IRaviaContextDetachTarget? existing) ||
                            ReferenceEquals(existing, renderer))
                        {
                            _extraRenderers.RemoveAt(i);
                        }
                    }
                }

                return;
            }

            if (ReferenceEquals(lockedPrimary, renderer))
            {
                return;
            }

            _extraRenderers ??= [];
            for (int i = _extraRenderers.Count - 1; i >= 0; i--)
            {
                if (!_extraRenderers[i].TryGetTarget(out IRaviaContextDetachTarget? existing))
                {
                    _extraRenderers.RemoveAt(i);
                }
                else if (ReferenceEquals(existing, renderer))
                {
                    return;
                }
            }

            _extraRenderers.Add(new WeakReference<IRaviaContextDetachTarget>(renderer));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        nint handle = Interlocked.Exchange(ref _handle, 0);
        if (handle == 0)
        {
            return;
        }

        WeakReference<IRaviaContextDetachTarget>? primaryRef;
        List<WeakReference<IRaviaContextDetachTarget>>? extras;
        lock (_attachLock)
        {
            primaryRef = _primaryRenderer;
            extras = _extraRenderers;
            _primaryRenderer = null;
            _extraRenderers = null;
        }

        if (primaryRef is not null && primaryRef.TryGetTarget(out IRaviaContextDetachTarget? primary))
        {
            primary.DetachContextByHandle(handle);
        }

        if (extras is not null)
        {
            for (int i = 0; i < extras.Count; i++)
            {
                if (extras[i].TryGetTarget(out IRaviaContextDetachTarget? extra))
                {
                    extra.DetachContextByHandle(handle);
                }
            }
        }

        _ = NativeMethods.ContextDestroy(handle);
    }
}
