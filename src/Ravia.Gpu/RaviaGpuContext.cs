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
public sealed unsafe class RaviaGpuContext : ITextMetricsProvider, IImageDecoderBackend, IDisposable
{
    private readonly Lock _attachLock = new();
    private nint _handle;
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
    /// Computes Flexbox layout for the active frame in <paramref name="arena"/> and writes global
    /// logical <see cref="LayoutBox"/> bounds back into the active half-arena with 0 GC allocations.
    /// </summary>
    public RaviaStatus TryComputeLayout(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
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
