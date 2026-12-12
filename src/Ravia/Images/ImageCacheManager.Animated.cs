using System.Runtime.InteropServices;

namespace Ravia;

public sealed partial class ImageCacheManager
{
    internal enum DecodePayloadKind : byte
    {
        StaticRgba8 = 0,
        Animated = 1,
        Compressed = 2,
        UnmanagedRgba8 = 3,
    }

    private readonly struct PlaybackControl
    {
        public readonly bool IsPlaying;
        public readonly bool? LoopOverride;

        public PlaybackControl(bool isPlaying, bool? loopOverride)
        {
            IsPlaying = isPlaying;
            LoopOverride = loopOverride;
        }
    }

    private sealed class AnimatedPlaybackState
    {
        public CacheKey Key;
        public NaturalSizeKey SourceKey;
        public ImageHandle Handle;
        public nint AnimPtr;
        public uint FrameCount;
        public uint NativeLoopCount;
        public uint CurrentFrameIndex;
        public uint CompletedLoops;
        public bool IsPlaying = true;
        public bool? LoopOverride;
        public bool IsVisible = true;
        public bool IsFinished;
        public double NextFrameDeadlineSeconds = -1.0;
        public int[] FrameDelaysMs = [];

        public double CurrentDelaySeconds =>
            FrameDelaysMs.Length > 0
                ? FrameDelaysMs[(int)(CurrentFrameIndex % (uint)FrameDelaysMs.Length)] / 1000.0
                : 0.1;
    }

    private readonly Dictionary<CacheKey, AnimatedPlaybackState> _animatedByKey = new(8);
    private readonly List<AnimatedPlaybackState> _animatedList = new(8);
    private readonly Dictionary<NaturalSizeKey, PlaybackControl> _playbackControls = new(8);
    private IPlatformImageDecoderHook? _platformDecoderHook;

    /// <summary>
    /// Optional thread-safe platform image decoder hook (e.g., Android <c>ImageDecoder</c> for
    /// HEIC/AVIF) invoked when the native decoder cannot decode a payload.
    /// </summary>
    public IPlatformImageDecoderHook? PlatformDecoderHook
    {
        get => Volatile.Read(ref _platformDecoderHook);
        set => Volatile.Write(ref _platformDecoderHook, value);
    }

    /// <summary>True when at least one decoded animated image is tracked in this cache.</summary>
    public bool HasAnyAnimatedImages => _animatedList.Count > 0;

    /// <summary>
    /// Controls playback (<paramref name="isPlaying"/> and optional <paramref name="loop"/> override)
    /// for any animated image matching <paramref name="source"/> (0 B steady-state GC).
    /// </summary>
    public void SetAnimatedPlayback(in ImageSource source, bool isPlaying, bool? loop = null)
    {
        if (_disposed || source.IsEmpty || string.IsNullOrEmpty(source.Location))
        {
            return;
        }

        var srcKey = new NaturalSizeKey(source.Kind, source.ResourceOwner, source.Location);
        _playbackControls[srcKey] = new PlaybackControl(isPlaying, loop);

        for (int i = 0; i < _animatedList.Count; i++)
        {
            AnimatedPlaybackState state = _animatedList[i];
            if (!state.SourceKey.Equals(srcKey))
            {
                continue;
            }

            bool wasPlaying = state.IsPlaying;
            state.IsPlaying = isPlaying;
            state.LoopOverride = loop;
            if (!isPlaying)
            {
                state.NextFrameDeadlineSeconds = -1.0;
            }
            else if (!wasPlaying)
            {
                if (state.IsFinished)
                {
                    state.CurrentFrameIndex = 0;
                    state.CompletedLoops = 0;
                    state.IsFinished = false;
                }

                state.NextFrameDeadlineSeconds = -1.0;
            }
        }
    }

    /// <summary>Returns the active frame index for an animated <paramref name="source"/> when loaded.</summary>
    public bool TryGetAnimatedFrameIndex(in ImageSource source, out uint frameIndex)
    {
        frameIndex = 0;
        if (_disposed || source.IsEmpty || string.IsNullOrEmpty(source.Location))
        {
            return false;
        }

        var srcKey = new NaturalSizeKey(source.Kind, source.ResourceOwner, source.Location);
        for (int i = 0; i < _animatedList.Count; i++)
        {
            if (_animatedList[i].SourceKey.Equals(srcKey))
            {
                frameIndex = _animatedList[i].CurrentFrameIndex;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Updates per-animated-image visibility from post-layout <paramref name="slots"/> so offscreen
    /// or unmounted animated images immediately drop to <c>0.0%</c> idle CPU (0 B GC).
    /// </summary>
    internal void SyncAnimatedSlotVisibility(ImageSlotTable slots, uint currentFrame)
    {
        if (_animatedList.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _animatedList.Count; i++)
        {
            AnimatedPlaybackState state = _animatedList[i];
            bool visible = slots.IsHandleOrSourceVisible(state.Handle, in state.SourceKey, currentFrame);
            if (state.IsVisible != visible)
            {
                state.IsVisible = visible;
                if (!visible)
                {
                    state.NextFrameDeadlineSeconds = -1.0;
                }
            }
        }
    }

    /// <summary>
    /// Returns the shortest remaining delay (in seconds) until the next visible, playing animated
    /// image frame deadline, or <c>-1</c> when idle (<c>0.0%</c> idle CPU, 0 B GC).
    /// </summary>
    internal float GetNextAnimatedDelaySeconds(double nowSeconds)
    {
        if (_disposed || _animatedList.Count == 0)
        {
            return -1f;
        }

        float minDelay = -1f;
        for (int i = 0; i < _animatedList.Count; i++)
        {
            AnimatedPlaybackState state = _animatedList[i];
            if (!state.IsPlaying || !state.IsVisible || state.IsFinished || state.FrameCount <= 1)
            {
                continue;
            }

            if (state.NextFrameDeadlineSeconds < 0.0)
            {
                state.NextFrameDeadlineSeconds = nowSeconds + state.CurrentDelaySeconds;
            }

            float remaining = MathF.Max(0f, (float)(state.NextFrameDeadlineSeconds - nowSeconds));
            if (minDelay < 0f || remaining < minDelay)
            {
                minDelay = remaining;
            }
        }

        return minDelay;
    }

    /// <summary>
    /// Advances any visible, playing animated images whose monotonic frame deadline has elapsed,
    /// staging the next frame in place and marking subscribed components dirty (0 B GC).
    /// </summary>
    internal bool TickAnimatedImages(ComponentHost host, double nowSeconds)
    {
        if (_disposed || _animatedList.Count == 0 || _decoder is not IAnimatedImageDecoderBackend animBackend)
        {
            return false;
        }

        bool anyAdvanced = false;
        for (int i = 0; i < _animatedList.Count; i++)
        {
            AnimatedPlaybackState state = _animatedList[i];
            if (!state.IsPlaying || !state.IsVisible || state.IsFinished || state.FrameCount <= 1)
            {
                continue;
            }

            if (state.NextFrameDeadlineSeconds < 0.0)
            {
                state.NextFrameDeadlineSeconds = nowSeconds + state.CurrentDelaySeconds;
                continue;
            }

            if (nowSeconds + 1e-6 < state.NextFrameDeadlineSeconds)
            {
                continue;
            }

            uint nextFrame = state.CurrentFrameIndex + 1;
            if (nextFrame >= state.FrameCount)
            {
                uint effectiveLoops = state.LoopOverride.HasValue
                    ? (state.LoopOverride.Value ? 0u : 1u)
                    : state.NativeLoopCount;
                state.CompletedLoops++;
                if (effectiveLoops > 0 && state.CompletedLoops >= effectiveLoops)
                {
                    state.IsFinished = true;
                    state.NextFrameDeadlineSeconds = -1.0;
                    continue;
                }

                nextFrame = 0;
            }

            if (!animBackend.TryStageAnimatedFrameOnUiThread(state.AnimPtr, nextFrame, state.Handle, out ImageHandle updatedHandle) ||
                !updatedHandle.IsValid)
            {
                continue;
            }

            state.Handle = updatedHandle;
            state.CurrentFrameIndex = nextFrame;
            state.NextFrameDeadlineSeconds = nowSeconds + state.CurrentDelaySeconds;
            anyAdvanced = true;

            if (_entries.TryGetValue(state.Key, out CacheEntry? entry))
            {
                entry.Handle = updatedHandle;
                MarkSubscribersDirty(host, entry);
            }
        }

        return anyAdvanced;
    }

    private bool TryDecodeEncodedExtended(
        ReadOnlySpan<byte> encodedBytes,
        CacheKey key,
        out DecodePayloadKind payloadKind,
        out nint payloadPtr,
        out int payloadByteLength,
        out DecodedImageMetadata metadata,
        out AnimatedImageMetadata animatedMetadata)
    {
        payloadKind = DecodePayloadKind.StaticRgba8;
        payloadPtr = 0;
        payloadByteLength = 0;
        metadata = default;
        animatedMetadata = default;

        if (_decoder is IAnimatedImageDecoderBackend animBackend)
        {
            if (animBackend.IsAnimatedImage(encodedBytes))
            {
                if (animBackend.TryDecodeAnimatedOffThread(
                        encodedBytes,
                        key.TargetWidthPx,
                        key.TargetHeightPx,
                        key.BucketPx,
                        out nint animPtr,
                        out AnimatedImageMetadata animMeta))
                {
                    payloadKind = DecodePayloadKind.Animated;
                    payloadPtr = animPtr;
                    animatedMetadata = animMeta;
                    metadata = new DecodedImageMetadata(
                        animMeta.NaturalWidth,
                        animMeta.NaturalHeight,
                        animMeta.DecodedWidth,
                        animMeta.DecodedHeight);
                    return true;
                }

                return false;
            }

            if (animBackend.IsCompressedTexture(encodedBytes))
            {
                if (animBackend.TryDecodeCompressedOffThread(
                        encodedBytes,
                        out nint compPtr,
                        out CompressedImageMetadata compMeta))
                {
                    payloadKind = DecodePayloadKind.Compressed;
                    payloadPtr = compPtr;
                    metadata = new DecodedImageMetadata(
                        compMeta.NaturalWidth,
                        compMeta.NaturalHeight,
                        compMeta.NaturalWidth,
                        compMeta.NaturalHeight);
                    return true;
                }

                return false;
            }
        }

        if (DecodeEncodedSpan(encodedBytes, key, out payloadPtr, out metadata))
        {
            payloadKind = DecodePayloadKind.StaticRgba8;
            return true;
        }

        IPlatformImageDecoderHook? hook = Volatile.Read(ref _platformDecoderHook);
        if (hook is not null &&
            hook.TryDecodeToUnmanagedRgba8(
                encodedBytes,
                key.TargetWidthPx,
                key.TargetHeightPx,
                key.BucketPx,
                out nint unmanagedPtr,
                out int byteLen,
                out DecodedImageMetadata hookMeta) &&
            unmanagedPtr != 0 &&
            byteLen > 0)
        {
            payloadKind = DecodePayloadKind.UnmanagedRgba8;
            payloadPtr = unmanagedPtr;
            payloadByteLength = byteLen;
            metadata = hookMeta;
            return true;
        }

        return false;
    }

    private unsafe bool TryStageCompletionPayloadOnUiThread(
        in DecodeCompletion item,
        in ImageSource source,
        out ImageHandle handle)
    {
        handle = ImageHandle.None;
        if (!item.Success || item.DecodedPtr == 0)
        {
            return false;
        }

        switch (item.PayloadKind)
        {
            case DecodePayloadKind.StaticRgba8:
                return _decoder.TryStageOnUiThread(item.DecodedPtr, out handle) && handle.IsValid;

            case DecodePayloadKind.Animated:
                if (_decoder is not IAnimatedImageDecoderBackend animBackend)
                {
                    return false;
                }

                if (!animBackend.TryStageAnimatedFrameOnUiThread(item.DecodedPtr, 0, ImageHandle.None, out handle) ||
                    !handle.IsValid)
                {
                    animBackend.FreeAnimated(item.DecodedPtr);
                    return false;
                }

                RegisterAnimatedPlaybackState(item.Key, in source, handle, item.DecodedPtr, item.AnimatedMetadata, animBackend);
                return true;

            case DecodePayloadKind.Compressed:
                if (_decoder is not IAnimatedImageDecoderBackend compBackend)
                {
                    return false;
                }

                return compBackend.TryStageCompressedOnUiThread(item.DecodedPtr, out handle) && handle.IsValid;

            case DecodePayloadKind.UnmanagedRgba8:
                try
                {
                    if (_decoder is IAnimatedImageDecoderBackend rawBackend)
                    {
                        var span = new ReadOnlySpan<byte>((void*)item.DecodedPtr, item.PayloadByteLength);
                        return rawBackend.TryStageRawRgba8OnUiThread(
                                   span,
                                   item.Metadata.DecodedWidth,
                                   item.Metadata.DecodedHeight,
                                   out handle) &&
                               handle.IsValid;
                    }

                    return false;
                }
                finally
                {
                    NativeMemory.Free((void*)item.DecodedPtr);
                }

            default:
                return false;
        }
    }

    private unsafe void FreeUnstagedPayload(in DecodeCompletion item)
    {
        if (item.DecodedPtr == 0)
        {
            return;
        }

        switch (item.PayloadKind)
        {
            case DecodePayloadKind.StaticRgba8:
                _decoder.FreeDecoded(item.DecodedPtr);
                break;

            case DecodePayloadKind.Animated:
                if (_decoder is IAnimatedImageDecoderBackend animBackend)
                {
                    animBackend.FreeAnimated(item.DecodedPtr);
                }

                break;

            case DecodePayloadKind.Compressed:
                if (_decoder is IAnimatedImageDecoderBackend compBackend)
                {
                    compBackend.FreeCompressed(item.DecodedPtr);
                }

                break;

            case DecodePayloadKind.UnmanagedRgba8:
                NativeMemory.Free((void*)item.DecodedPtr);
                break;
        }
    }

    private int DrainFailedImagesOnUiThread(ComponentHost host)
    {
        if (_disposed || _handleToKey.Count == 0 || _decoder is not IAnimatedImageDecoderBackend backend)
        {
            return 0;
        }

        Span<ImageHandle> failed = stackalloc ImageHandle[64];
        int totalFailed = 0;
        bool anyTransitioned = false;
        while (true)
        {
            int count = backend.DrainFailedImages(failed);
            if (count <= 0)
            {
                break;
            }

            for (int i = 0; i < count; i++)
            {
                ImageHandle handle = failed[i];
                if (_handleToKey.Remove(handle, out CacheKey key) &&
                    _entries.TryGetValue(key, out CacheEntry? entry) &&
                    entry.Handle == handle)
                {
                    RemoveAnimatedStateForKey(key);
                    entry.Status = ImageLoadStatus.Failed;
                    entry.Handle = ImageHandle.None;
                    anyTransitioned = true;
                    MarkSubscribersDirty(host, entry);
                }

                totalFailed++;
            }

            if (count < failed.Length)
            {
                break;
            }
        }

        if (anyTransitioned)
        {
            host.ImageSlots.DispatchPendingStatusEvents(host, this);
        }

        return totalFailed;
    }

    private void RegisterAnimatedPlaybackState(
        CacheKey key,
        in ImageSource source,
        ImageHandle handle,
        nint animPtr,
        AnimatedImageMetadata animMeta,
        IAnimatedImageDecoderBackend animBackend)
    {
        RemoveAnimatedStateForKey(key);

        int count = (int)Math.Max(1u, animMeta.FrameCount);
        int[] delays = new int[count];
        for (int i = 0; i < count; i++)
        {
            delays[i] = animBackend.TryGetAnimatedFrameInfo(animPtr, (uint)i, out AnimatedImageFrameInfo fi)
                ? (int)Math.Max(16u, fi.DelayMs)
                : 100;
        }

        var srcKey = new NaturalSizeKey(source.Kind, source.ResourceOwner, source.Location ?? string.Empty);
        var state = new AnimatedPlaybackState
        {
            Key = key,
            SourceKey = srcKey,
            Handle = handle,
            AnimPtr = animPtr,
            FrameCount = animMeta.FrameCount,
            NativeLoopCount = animMeta.LoopCount,
            CurrentFrameIndex = 0,
            CompletedLoops = 0,
            IsPlaying = true,
            IsVisible = true,
            IsFinished = false,
            NextFrameDeadlineSeconds = -1.0,
            FrameDelaysMs = delays,
        };

        if (_playbackControls.TryGetValue(srcKey, out PlaybackControl ctrl))
        {
            state.IsPlaying = ctrl.IsPlaying;
            state.LoopOverride = ctrl.LoopOverride;
        }

        _animatedByKey[key] = state;
        _animatedList.Add(state);
    }

    private void RemoveAnimatedStateForKey(CacheKey key)
    {
        if (_animatedByKey.Remove(key, out AnimatedPlaybackState? existing))
        {
            _animatedList.Remove(existing);
            if (existing.AnimPtr != 0 && _decoder is IAnimatedImageDecoderBackend animBackend)
            {
                animBackend.FreeAnimated(existing.AnimPtr);
                existing.AnimPtr = 0;
            }
        }
    }

    private void DisposeAnimatedStates()
    {
        if (_decoder is IAnimatedImageDecoderBackend animBackend)
        {
            for (int i = 0; i < _animatedList.Count; i++)
            {
                nint ptr = _animatedList[i].AnimPtr;
                if (ptr != 0)
                {
                    animBackend.FreeAnimated(ptr);
                    _animatedList[i].AnimPtr = 0;
                }
            }
        }

        _animatedList.Clear();
        _animatedByKey.Clear();
        _playbackControls.Clear();
    }
}
