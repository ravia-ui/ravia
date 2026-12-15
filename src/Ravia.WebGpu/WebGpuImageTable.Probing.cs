using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuImageTable
{
    private ImageHandle[] _pendingForcedEvictions = new ImageHandle[32];
    private int _pendingForcedEvictionCount;

    /// <summary>
    /// Returns <c>true</c> when <paramref name="handle"/> matches an active (resident or pending-async)
    /// slot allocated by this table (0 B GC). Used by <see cref="WebGpuInstanceEmitter"/> to distinguish
    /// tracked pending async handles from unallocated mock handles.
    /// </summary>
    public bool ContainsHandle(ImageHandle handle)
    {
        if (!handle.IsValid)
        {
            return false;
        }

        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length)
            {
                ref readonly SlotRecord slot = ref _slots[handle.Id];
                return slot.Active && slot.Generation == handle.Generation;
            }
        }

        return false;
    }

    /// <summary>
    /// Invalidates every active resident or pending-async slot (e.g., on <c>GPUDevice.lost</c> or
    /// <c>visibilitychange: hidden</c> VRAM purge), queuing exact generational <see cref="ImageHandle"/>s
    /// for <see cref="DrainEvictedImages"/> and purging backend textures + raw eviction queues so
    /// reallocated slot IDs can never suffer use-after-reallocate evictions.
    /// </summary>
    public int InvalidateAllResidentTextures()
    {
        int invalidated = 0;
        int clearedPending = 0;
        lock (_slotLock)
        {
            for (int i = 1; i < _nextSlot; i++)
            {
                ref SlotRecord slot = ref _slots[i];
                if (!slot.Active)
                {
                    continue;
                }

                var handle = new ImageHandle((uint)i, slot.Generation);
                if (slot.HasPendingAsyncUpload)
                {
                    clearedPending++;
                }

                if (_pendingForcedEvictionCount == _pendingForcedEvictions.Length)
                {
                    Array.Resize(ref _pendingForcedEvictions, _pendingForcedEvictions.Length * 2);
                }

                _pendingForcedEvictions[_pendingForcedEvictionCount++] = handle;
                slot = default;
                PushFreeSlot(i);
                _totalEvictions++;
                invalidated++;
            }
        }

        if (clearedPending > 0)
        {
            _ = Interlocked.Add(ref _pendingAsyncUploadCount, -clearedPending);
        }

        _backend.PurgeEvictableImages(aggressive: true);
        return invalidated;
    }

    private int DrainForcedEvictions(Span<ImageHandle> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        int written = 0;
        lock (_slotLock)
        {
            while (written < destination.Length && _pendingForcedEvictionCount > 0)
            {
                destination[written++] = _pendingForcedEvictions[--_pendingForcedEvictionCount];
            }
        }

        return written;
    }

    /// <inheritdoc />
    public bool IsAnimatedImage(ReadOnlySpan<byte> encodedBytes) => false;

    /// <inheritdoc />
    public bool IsCompressedTexture(ReadOnlySpan<byte> encodedBytes) => false;

    /// <inheritdoc />
    public bool TryDecodeAnimatedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        uint maxWidthPx,
        uint maxHeightPx,
        uint maxEdgePx,
        out nint animatedPtr,
        out AnimatedImageMetadata metadata)
    {
        animatedPtr = 0;
        metadata = default;
        return false;
    }

    /// <inheritdoc />
    public void FreeAnimated(nint animatedPtr) => _ = animatedPtr;

    /// <inheritdoc />
    public bool TryGetAnimatedFrameInfo(nint animatedPtr, uint frameIndex, out AnimatedImageFrameInfo info)
    {
        _ = animatedPtr;
        _ = frameIndex;
        info = default;
        return false;
    }

    /// <inheritdoc />
    public bool TryStageAnimatedFrameOnUiThread(
        nint animatedPtr,
        uint frameIndex,
        ImageHandle existingHandle,
        out ImageHandle handle)
    {
        _ = animatedPtr;
        _ = frameIndex;
        _ = existingHandle;
        handle = ImageHandle.None;
        return false;
    }

    /// <inheritdoc />
    public bool TryDecodeCompressedOffThread(
        ReadOnlySpan<byte> encodedBytes,
        out nint compressedPtr,
        out CompressedImageMetadata metadata)
    {
        _ = encodedBytes;
        compressedPtr = 0;
        metadata = default;
        return false;
    }

    /// <inheritdoc />
    public void FreeCompressed(nint compressedPtr) => _ = compressedPtr;

    /// <inheritdoc />
    public bool TryStageCompressedOnUiThread(nint compressedPtr, out ImageHandle handle)
    {
        _ = compressedPtr;
        handle = ImageHandle.None;
        return false;
    }

    /// <inheritdoc />
    public bool TryUpdateRgba8OnUiThread(
        ImageHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height)
    {
        if (!handle.IsValid || rgba8.IsEmpty || width == 0 || height == 0 || (ulong)width * height * 4UL > (ulong)rgba8.Length)
        {
            return false;
        }

        lock (_slotLock)
        {
            if (handle.Id >= (uint)_slots.Length || !_slots[handle.Id].Active || _slots[handle.Id].Generation != handle.Generation)
            {
                return false;
            }
        }

        if (!_backend.TryUploadImageRgba8(handle.Id, rgba8, width, height, _currentFrame, out WebGpuImageUploadResult res) ||
            res.ImageTier == WebGpuImageTier.None)
        {
            return false;
        }

        lock (_slotLock)
        {
            if (handle.Id < (uint)_slots.Length && _slots[handle.Id].Active && _slots[handle.Id].Generation == handle.Generation)
            {
                ref SlotRecord slot = ref _slots[handle.Id];
                slot.NaturalWidth = width;
                slot.NaturalHeight = height;
                slot.DecodedWidth = width;
                slot.DecodedHeight = height;
                slot.Tier = res.ImageTier;
                slot.U0 = res.U0;
                slot.V0 = res.V0;
                slot.U1 = res.U1;
                slot.V1 = res.V1;
                slot.IsResident = true;
                slot.LastUsedFrame = _currentFrame;
                return true;
            }
        }

        return false;
    }

    private static bool AllocatePayloadBuffer(
        ReadOnlySpan<byte> payload,
        bool isSvg,
        uint natW,
        uint natH,
        uint decW,
        uint decH,
        out nint decodedPtr,
        out DecodedImageMetadata metadata)
    {
        nuint totalBytes = (nuint)sizeof(StagedPayloadHeader) + (nuint)payload.Length;
        StagedPayloadHeader* hdr = (StagedPayloadHeader*)NativeMemory.Alloc(totalBytes);
        *hdr = new StagedPayloadHeader
        {
            JsStagingBitmapId = 0u,
            NaturalWidth = natW,
            NaturalHeight = natH,
            DecodedWidth = decW,
            DecodedHeight = decH,
            PayloadLength = (uint)payload.Length,
            IsSvg = isSvg ? (byte)1 : (byte)0,
        };
        payload.CopyTo(new Span<byte>((byte*)(hdr + 1), payload.Length));
        decodedPtr = (nint)hdr;
        metadata = new DecodedImageMetadata(natW, natH, decW, decH);
        return true;
    }

    private static void ComputeFittedTarget(
        uint natW,
        uint natH,
        uint maxW,
        uint maxH,
        uint maxEdge,
        out uint targetW,
        out uint targetH)
    {
        float scale = 1f;
        if (maxW > 0 && natW > maxW) scale = MathF.Min(scale, maxW / (float)natW);
        if (maxH > 0 && natH > maxH) scale = MathF.Min(scale, maxH / (float)natH);
        if (maxEdge > 0)
        {
            uint longest = Math.Max(natW, natH);
            if (longest > maxEdge) scale = MathF.Min(scale, maxEdge / (float)longest);
        }

        targetW = (uint)Math.Clamp((int)MathF.Round(natW * scale), 1, 4096);
        targetH = (uint)Math.Clamp((int)MathF.Round(natH * scale), 1, 4096);
    }

    private static bool LooksLikeSvg(ReadOnlySpan<byte> bytes)
    {
        int i = 0;
        while (i < bytes.Length && (bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' || (i < 3 && bytes[i] >= 0xBB)))
        {
            i++;
        }

        ReadOnlySpan<byte> trimmed = bytes[i..];
        return trimmed.StartsWith("<svg"u8) || trimmed.StartsWith("<?xml"u8);
    }

    /// <summary>Probes natural width &amp; height from PNG/JPEG/WebP headers in pure C# (0 B GC).</summary>
    internal static bool TryProbeImageDimensions(ReadOnlySpan<byte> data, out uint width, out uint height)
    {
        width = 0u;
        height = 0u;
        if (data.Length < 12)
        {
            return false;
        }

        // PNG signature + IHDR chunk.
        if (data.Length >= 24 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[12] == (byte)'I' && data[13] == (byte)'H' && data[14] == (byte)'D' && data[15] == (byte)'R')
        {
            width = BinaryPrimitives.ReadUInt32BigEndian(data[16..20]);
            height = BinaryPrimitives.ReadUInt32BigEndian(data[20..24]);
            return width > 0 && height > 0 && width <= 16384 && height <= 16384;
        }

        // WebP (RIFF .... WEBP VP8X / VP8  / VP8L).
        if (data.Length >= 25 &&
            data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
        {
            if (data.Length >= 30 &&
                data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'X')
            {
                width = (uint)(data[24] | (data[25] << 8) | (data[26] << 16)) + 1u;
                height = (uint)(data[27] | (data[28] << 8) | (data[29] << 16)) + 1u;
                return width > 0 && height > 0;
            }

            if (data.Length >= 30 &&
                data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)' ' &&
                data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
            {
                width = (uint)(BinaryPrimitives.ReadUInt16LittleEndian(data[26..28]) & 0x3FFF);
                height = (uint)(BinaryPrimitives.ReadUInt16LittleEndian(data[28..30]) & 0x3FFF);
                return width > 0 && height > 0;
            }

            if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'L')
            {
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..25]);
                width = (bits & 0x3FFFu) + 1u;
                height = ((bits >> 14) & 0x3FFFu) + 1u;
                return width > 0 && height > 0;
            }
        }

        // JPEG SOF0 / SOF1 / SOF2.
        if (data[0] == 0xFF && data[1] == 0xD8)
        {
            int pos = 2;
            while (pos + 9 < data.Length)
            {
                if (data[pos] != 0xFF) break;
                while (pos < data.Length && data[pos] == 0xFF) pos++;
                if (pos >= data.Length) break;
                byte marker = data[pos++];
                if (marker is 0xD8 or 0xD9 or 0x01 or (>= 0xD0 and <= 0xD7)) continue;
                if (pos + 2 > data.Length) break;
                ushort segLen = BinaryPrimitives.ReadUInt16BigEndian(data[pos..(pos + 2)]);
                if (segLen < 2 || pos + segLen > data.Length) break;
                if (marker is 0xC0 or 0xC1 or 0xC2 && segLen >= 7)
                {
                    height = BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 3)..(pos + 5)]);
                    width = BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 5)..(pos + 7)]);
                    return width > 0 && height > 0;
                }

                pos += segLen;
            }
        }

        return false;
    }

    internal static bool TryProbeSvgDimensions(ReadOnlySpan<byte> svgUtf8, out uint width, out uint height)
    {
        width = 0u;
        height = 0u;
        int vbIdx = svgUtf8.IndexOf("viewBox"u8);
        if (vbIdx >= 0)
        {
            ReadOnlySpan<byte> tail = svgUtf8[(vbIdx + 7)..];
            int q0 = tail.IndexOfAny((byte)'"', (byte)'\'');
            if (q0 >= 0)
            {
                byte quote = tail[q0];
                ReadOnlySpan<byte> inner = tail[(q0 + 1)..];
                int q1 = inner.IndexOf(quote);
                if (q1 > 0 && TryParseFourUtf8Floats(inner[..q1], out _, out _, out float w, out float h) && w > 0f && h > 0f)
                {
                    width = (uint)Math.Clamp((int)MathF.Ceiling(w), 1, 4096);
                    height = (uint)Math.Clamp((int)MathF.Ceiling(h), 1, 4096);
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryParseFourUtf8Floats(ReadOnlySpan<byte> span, out float a, out float b, out float c, out float d)
    {
        a = b = c = d = 0f;
        Span<float> vals = stackalloc float[4];
        Span<char> chars = stackalloc char[32];
        int count = 0;
        int i = 0;
        while (i < span.Length && count < 4)
        {
            while (i < span.Length && span[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)',') i++;
            int start = i;
            while (i < span.Length && span[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)',')) i++;
            if (i > start)
            {
                int sliceLen = Math.Min(chars.Length, i - start);
                int charLen = Encoding.UTF8.GetChars(span.Slice(start, sliceLen), chars);
                if (!float.TryParse(chars[..charLen], NumberStyles.Float, CultureInfo.InvariantCulture, out vals[count]))
                {
                    return false;
                }

                count++;
            }
        }

        if (count != 4) return false;
        a = vals[0];
        b = vals[1];
        c = vals[2];
        d = vals[3];
        return true;
    }
}
