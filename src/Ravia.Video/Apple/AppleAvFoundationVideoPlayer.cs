using System.Diagnostics.CodeAnalysis;

namespace Ravia.Video.Apple;

/// <summary>
/// Apple (<c>macOS</c> &amp; <c>iOS</c> arm64) hardware-accelerated <see cref="IVideoPlayer"/>
/// powered by <c>AVPlayer</c> + <c>AVPlayerItemVideoOutput</c> (<c>NV12</c> / <c>P010</c> zero-copy
/// <c>CVPixelBuffer</c> → <c>CVMetalTextureCache</c>), with automatic <c>AVPlayerLayer</c>
/// <see cref="INativeHostSurface"/> underlay fallback for FairPlay / <c>DrmProtected="true"</c>.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AppleAvFoundationVideoPlayer : IVideoPlayer
{
    private const nint AvPlayerItemStatusReadyToPlay = 1;
    private const nint AvPlayerItemStatusFailed = 2;

    private readonly bool _drmProtected;
    private readonly nint _selStatus;
    private readonly nint _selCurrentTime;
    private readonly nint _selDuration;
    private readonly nint _selPresentationSize;
    private readonly nint _selItemTimeForHostTime;
    private readonly nint _selHasNewPixelBuffer;
    private readonly nint _selCopyPixelBuffer;
    private readonly nint _selPlay;
    private readonly nint _selPause;
    private readonly nint _selSetRate;
    private readonly nint _selSetMuted;
    private readonly nint _selSetVolume;
    private readonly nint _selSeekToTime;
    private readonly AppleAvPlayerLayerSurface? _drmLayerSurface;

    private nint _player;
    private nint _playerItem;
    private nint _videoOutput;

    private IVideoInvalidationHost? _invalidationHost;
    private bool _playing;
    private bool _muted;
    private bool _loop;
    private float _volume = 1f;
    private float _playbackRate = 1f;
    private VideoPlaybackState _state = VideoPlaybackState.Loading;
    private double _positionSeconds;
    private double _durationSeconds;
    private uint _videoWidth;
    private uint _videoHeight;
    private int _lastErrorCode;
    private bool _hasNewFrame;
    private ApplePendingFrameGate _pendingFrame;
    private bool _loopSeekInFlight;
    private bool _disposed;

    /// <summary>Creates an <see cref="AppleAvFoundationVideoPlayer"/> for <paramref name="source"/>.</summary>
    public AppleAvFoundationVideoPlayer(string source, bool drmProtected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (!AppleAvFoundationRuntime.IsSupportedHost)
        {
            throw new PlatformNotSupportedException("AppleAvFoundationVideoPlayer requires macOS or iOS arm64.");
        }

        _drmProtected = drmProtected;
        _pendingFrame.RequestFrame(drmProtected);
        AppleAvFoundationRuntime.EnsureFrameworksLoaded();

        _selStatus = AppleAvFoundationRuntime.RegisterSelector("status");
        _selCurrentTime = AppleAvFoundationRuntime.RegisterSelector("currentTime");
        _selDuration = AppleAvFoundationRuntime.RegisterSelector("duration");
        _selPresentationSize = AppleAvFoundationRuntime.RegisterSelector("presentationSize");
        _selItemTimeForHostTime = AppleAvFoundationRuntime.RegisterSelector("itemTimeForHostTime:");
        _selHasNewPixelBuffer = AppleAvFoundationRuntime.RegisterSelector("hasNewPixelBufferForItemTime:");
        _selCopyPixelBuffer = AppleAvFoundationRuntime.RegisterSelector("copyPixelBufferForItemTime:itemTimeForDisplay:");
        _selPlay = AppleAvFoundationRuntime.RegisterSelector("play");
        _selPause = AppleAvFoundationRuntime.RegisterSelector("pause");
        _selSetRate = AppleAvFoundationRuntime.RegisterSelector("setRate:");
        _selSetMuted = AppleAvFoundationRuntime.RegisterSelector("setMuted:");
        _selSetVolume = AppleAvFoundationRuntime.RegisterSelector("setVolume:");
        _selSeekToTime = AppleAvFoundationRuntime.RegisterSelector("seekToTime:");

        nint pool = AppleAvFoundationRuntime.AutoreleasePoolPush();
        try
        {
            nint url = AppleAvFoundationRuntime.CreateUrlFromSource(source);
            if (url == 0)
            {
                _state = VideoPlaybackState.Error;
                _lastErrorCode = -1;
                return;
            }

            nint itemCls = AppleAvFoundationRuntime.GetClass("AVPlayerItem");
            nint itemAlloc = AppleAvFoundationRuntime.MsgSend_IntPtr(itemCls, AppleAvFoundationRuntime.RegisterSelector("alloc"));
            _playerItem = AppleAvFoundationRuntime.MsgSend_IntPtr_IntPtr(
                itemAlloc,
                AppleAvFoundationRuntime.RegisterSelector("initWithURL:"),
                url);

            if (!drmProtected && _playerItem != 0)
            {
                // Request bi-planar NV12 ('420v') Metal + IOSurface compatible pixel buffers for zero-copy CVMetalTextureCache import.
                nint mutDictCls = AppleAvFoundationRuntime.GetClass("NSMutableDictionary");
                nint dictCls = AppleAvFoundationRuntime.GetClass("NSDictionary");
                nint numCls = AppleAvFoundationRuntime.GetClass("NSNumber");
                nint attrs = AppleAvFoundationRuntime.MsgSend_IntPtr(mutDictCls, AppleAvFoundationRuntime.RegisterSelector("dictionary"));
                nint selSetObjectForKey = AppleAvFoundationRuntime.RegisterSelector("setObject:forKey:");

                nint keyFormat = AppleAvFoundationRuntime.GetCoreVideoStringConstant("kCVPixelBufferPixelFormatTypeKey", "PixelFormatType");
                nint valFormat = AppleAvFoundationRuntime.MsgSend_IntPtr_UInt(
                    numCls,
                    AppleAvFoundationRuntime.RegisterSelector("numberWithUnsignedInt:"),
                    AppleAvFoundationRuntime.PixelFormat420v);
                AppleAvFoundationRuntime.MsgSend_Void_IntPtr_IntPtr(attrs, selSetObjectForKey, valFormat, keyFormat);

                nint keyMetal = AppleAvFoundationRuntime.GetCoreVideoStringConstant("kCVPixelBufferMetalCompatibilityKey", "MetalCompatibility");
                nint valYes = AppleAvFoundationRuntime.MsgSend_IntPtr_Byte(
                    numCls,
                    AppleAvFoundationRuntime.RegisterSelector("numberWithBool:"),
                    1);
                AppleAvFoundationRuntime.MsgSend_Void_IntPtr_IntPtr(attrs, selSetObjectForKey, valYes, keyMetal);

                nint keyIoSurface = AppleAvFoundationRuntime.GetCoreVideoStringConstant("kCVPixelBufferIOSurfacePropertiesKey", "IOSurfaceProperties");
                nint emptyDict = AppleAvFoundationRuntime.MsgSend_IntPtr(dictCls, AppleAvFoundationRuntime.RegisterSelector("dictionary"));
                AppleAvFoundationRuntime.MsgSend_Void_IntPtr_IntPtr(attrs, selSetObjectForKey, emptyDict, keyIoSurface);

                nint outCls = AppleAvFoundationRuntime.GetClass("AVPlayerItemVideoOutput");
                nint outAlloc = AppleAvFoundationRuntime.MsgSend_IntPtr(outCls, AppleAvFoundationRuntime.RegisterSelector("alloc"));
                _videoOutput = AppleAvFoundationRuntime.MsgSend_IntPtr_IntPtr(
                    outAlloc,
                    AppleAvFoundationRuntime.RegisterSelector("initWithPixelBufferAttributes:"),
                    attrs);

                if (_videoOutput != 0)
                {
                    AppleAvFoundationRuntime.MsgSend_Void_IntPtr(
                        _playerItem,
                        AppleAvFoundationRuntime.RegisterSelector("addOutput:"),
                        _videoOutput);
                }
            }

            nint playerCls = AppleAvFoundationRuntime.GetClass("AVPlayer");
            nint playerAlloc = AppleAvFoundationRuntime.MsgSend_IntPtr(playerCls, AppleAvFoundationRuntime.RegisterSelector("alloc"));
            _player = AppleAvFoundationRuntime.MsgSend_IntPtr_IntPtr(
                playerAlloc,
                AppleAvFoundationRuntime.RegisterSelector("initWithPlayerItem:"),
                _playerItem);

            if (_player == 0)
            {
                AppleAvFoundationRuntime.Release(_videoOutput);
                AppleAvFoundationRuntime.Release(_playerItem);
                _videoOutput = 0;
                _playerItem = 0;
                _state = VideoPlaybackState.Error;
                _lastErrorCode = -2;
                return;
            }

            if (drmProtected)
            {
                nint layerCls = AppleAvFoundationRuntime.GetClass("AVPlayerLayer");
                nint layer = AppleAvFoundationRuntime.MsgSend_IntPtr_IntPtr(
                    layerCls,
                    AppleAvFoundationRuntime.RegisterSelector("playerLayerWithPlayer:"),
                    _player);
                if (layer != 0)
                {
                    _ = AppleAvFoundationRuntime.MsgSend_IntPtr(layer, AppleAvFoundationRuntime.RegisterSelector("retain"));
                    _drmLayerSurface = new AppleAvPlayerLayerSurface(layer);
                }
            }
        }
        finally
        {
            AppleAvFoundationRuntime.AutoreleasePoolPop(pool);
        }
    }

    /// <inheritdoc />
    public bool WantsTick => _pendingFrame.ShouldTick(_disposed, _player != 0, _drmProtected, _state, _playing);

    /// <inheritdoc />
    public bool HasNewFrame => !_disposed && !_drmProtected && _hasNewFrame;

    /// <inheritdoc />
    public VideoPlaybackState State => _state;

    /// <inheritdoc />
    public double PositionSeconds => _positionSeconds;

    /// <inheritdoc />
    public double DurationSeconds => _durationSeconds;

    /// <inheritdoc />
    public uint VideoWidth => _videoWidth;

    /// <inheritdoc />
    public uint VideoHeight => _videoHeight;

    /// <inheritdoc />
    public int LastErrorCode => _lastErrorCode;

    /// <inheritdoc />
    public INativeHostSurface? DrmUnderlaySurface => _drmLayerSurface;

    /// <inheritdoc />
    public void AttachInvalidationHost(IVideoInvalidationHost? host) => _invalidationHost = host;

    /// <inheritdoc />
    public void ApplyProps(in VideoProps props)
    {
        if (_disposed || _player == 0)
        {
            return;
        }

        _loop = props.Loop;
        if (_muted != props.Muted)
        {
            _muted = props.Muted;
            AppleAvFoundationRuntime.MsgSend_Void_Byte(_player, _selSetMuted, _muted ? (byte)1 : (byte)0);
        }

        if (MathF.Abs(_volume - props.Volume) > 0.001f)
        {
            _volume = props.Volume;
            AppleAvFoundationRuntime.MsgSend_Void_Float(_player, _selSetVolume, _volume);
        }

        bool rateChanged = MathF.Abs(_playbackRate - props.PlaybackRate) > 0.001f;
        _playbackRate = props.PlaybackRate;

        if (props.Playing != _playing)
        {
            _playing = props.Playing;
            if (_playing)
            {
                if (_state == VideoPlaybackState.Ended)
                {
                    Seek(0.0);
                }

                AppleAvFoundationRuntime.MsgSend_Void(_player, _selPlay);
                if (MathF.Abs(_playbackRate - 1f) > 0.001f)
                {
                    AppleAvFoundationRuntime.MsgSend_Void_Float(_player, _selSetRate, _playbackRate);
                }

                if (_state is VideoPlaybackState.Ready or VideoPlaybackState.Paused or VideoPlaybackState.Ended)
                {
                    _state = VideoPlaybackState.Playing;
                }
            }
            else
            {
                AppleAvFoundationRuntime.MsgSend_Void(_player, _selPause);
                if (_state == VideoPlaybackState.Playing)
                {
                    _state = VideoPlaybackState.Paused;
                }
            }
        }
        else if (_playing && rateChanged)
        {
            AppleAvFoundationRuntime.MsgSend_Void_Float(_player, _selSetRate, _playbackRate);
        }
    }

    /// <inheritdoc />
    public void Seek(double positionSeconds)
    {
        if (_disposed || _player == 0 || !double.IsFinite(positionSeconds))
        {
            return;
        }

        double target = Math.Max(0.0, positionSeconds);
        if (_durationSeconds > 0.0)
        {
            target = Math.Min(target, _durationSeconds);
        }

        AppleAvFoundationRuntime.CMTime cmTime = AppleAvFoundationRuntime.CMTimeMakeWithSeconds(target, 600);
        AppleAvFoundationRuntime.MsgSend_Void_CMTime(_player, _selSeekToTime, cmTime);
        _positionSeconds = target;
        _pendingFrame.RequestFrame(_drmProtected);
        _hasNewFrame = !_drmProtected;
        _invalidationHost?.RequestVideoRedraw();
    }

    /// <inheritdoc />
    public bool Tick(float deltaTimeSeconds)
    {
        if (_disposed || _player == 0 || _playerItem == 0)
        {
            return false;
        }

        nint itemStatus = AppleAvFoundationRuntime.MsgSend_Nint(_playerItem, _selStatus);
        if (itemStatus == AvPlayerItemStatusFailed)
        {
            _state = VideoPlaybackState.Error;
            _lastErrorCode = -3;
            _playing = false;
            return false;
        }

        if (itemStatus != AvPlayerItemStatusReadyToPlay)
        {
            return false;
        }

        if (_durationSeconds <= 0.0)
        {
            double dur = AppleAvFoundationRuntime.CMTimeGetSeconds(
                AppleAvFoundationRuntime.MsgSend_CMTime(_playerItem, _selDuration));
            if (double.IsFinite(dur) && dur > 0.0)
            {
                _durationSeconds = dur;
            }
        }

        if (_videoWidth == 0 || _videoHeight == 0)
        {
            AppleAvFoundationRuntime.CGSize sz = AppleAvFoundationRuntime.MsgSend_CGSize(_playerItem, _selPresentationSize);
            if (sz.Width > 0 && sz.Height > 0)
            {
                _videoWidth = (uint)Math.Round(sz.Width);
                _videoHeight = (uint)Math.Round(sz.Height);
            }
        }

        if (_state == VideoPlaybackState.Loading)
        {
            _state = _playing ? VideoPlaybackState.Playing : VideoPlaybackState.Ready;
            if (_playing)
            {
                AppleAvFoundationRuntime.MsgSend_Void(_player, _selPlay);
                if (MathF.Abs(_playbackRate - 1f) > 0.001f)
                {
                    AppleAvFoundationRuntime.MsgSend_Void_Float(_player, _selSetRate, _playbackRate);
                }
            }
        }

        double pos = AppleAvFoundationRuntime.CMTimeGetSeconds(
            AppleAvFoundationRuntime.MsgSend_CMTime(_player, _selCurrentTime));
        if (double.IsFinite(pos) && pos >= 0.0)
        {
            _positionSeconds = pos;
            if (_durationSeconds > 0.05 && _positionSeconds < _durationSeconds - 0.15)
            {
                _loopSeekInFlight = false;
            }

            if (_durationSeconds > 0.05 && _positionSeconds >= _durationSeconds - 0.03)
            {
                if (_loop)
                {
                    if (!_loopSeekInFlight)
                    {
                        _loopSeekInFlight = true;
                        Seek(0.0);
                        if (_playing)
                        {
                            AppleAvFoundationRuntime.MsgSend_Void(_player, _selPlay);
                        }
                    }
                }
                else if (_playing)
                {
                    _playing = false;
                    _state = VideoPlaybackState.Ended;
                }
            }
        }

        if (_drmProtected || _videoOutput == 0)
        {
            return false;
        }

        double hostTime = AppleAvFoundationRuntime.CACurrentMediaTime();
        AppleAvFoundationRuntime.CMTime itemTime = AppleAvFoundationRuntime.MsgSend_CMTime_Double(
            _videoOutput,
            _selItemTimeForHostTime,
            hostTime);
        bool hasNew = AppleAvFoundationRuntime.MsgSend_Byte_CMTime(
            _videoOutput,
            _selHasNewPixelBuffer,
            itemTime) != 0;

        if (_pendingFrame.AdvanceAndShouldSubmit(_playing, deltaTimeSeconds, hasNew, _drmProtected))
        {
            _hasNewFrame = true;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
    {
        if (_disposed || _drmProtected || _videoOutput == 0 || !handle.IsValid)
        {
            return false;
        }

        double hostTime = AppleAvFoundationRuntime.CACurrentMediaTime();
        AppleAvFoundationRuntime.CMTime itemTime = AppleAvFoundationRuntime.MsgSend_CMTime_Double(
            _videoOutput,
            _selItemTimeForHostTime,
            hostTime);
        nint pb = AppleAvFoundationRuntime.MsgSend_IntPtr_CMTime_IntPtr(
            _videoOutput,
            _selCopyPixelBuffer,
            itemTime,
            0);
        if (pb == 0 && _player != 0)
        {
            AppleAvFoundationRuntime.CMTime currentTime = AppleAvFoundationRuntime.MsgSend_CMTime(_player, _selCurrentTime);
            pb = AppleAvFoundationRuntime.MsgSend_IntPtr_CMTime_IntPtr(
                _videoOutput,
                _selCopyPixelBuffer,
                currentTime,
                0);
        }

        if (pb == 0)
        {
            // Clear dirty flag so paused/unready states never spin FrameLoopController at 100% CPU;
            // active vsync ticks will re-poll cleanly once VideoToolbox produces a decoded buffer.
            _hasNewFrame = false;
            return false;
        }

        try
        {
            uint pbW = (uint)AppleAvFoundationRuntime.CVPixelBufferGetWidth(pb);
            uint pbH = (uint)AppleAvFoundationRuntime.CVPixelBufferGetHeight(pb);
            if (pbW > 0 && pbH > 0)
            {
                _videoWidth = pbW;
                _videoHeight = pbH;
            }

            // All Auto (0) metadata lets `gpu/video_metal.rs` auto-detect BT.601/709/2020,
            // Limited/Full range, and SDR/PQ/HLG directly from CoreVideo buffer attachments.
            VideoFrameMeta autoMeta = default;
            bool ok = backend.TryImportApplePixelBuffer(handle, pb, in autoMeta);
            if (ok)
            {
                _hasNewFrame = false;
                _pendingFrame.MarkFrameSubmitted();
            }

            return ok;
        }
        finally
        {
            // Ownership contract: `import_apple_pixel_buffer` retained its own ref on success;
            // C# MUST always release the +1 reference returned by `copyPixelBufferForItemTime:`.
            AppleAvFoundationRuntime.CVBufferRelease(pb);
        }
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
        if (!_disposed && !_drmProtected)
        {
            _pendingFrame.RequestFrame(drmProtected: false);
            _hasNewFrame = true;
        }
    }

    /// <summary>Finalizer safety net releasing retained Objective-C player handles if not disposed.</summary>
    ~AppleAvFoundationVideoPlayer()
    {
        ReleaseNativeHandles();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _playing = false;
        _invalidationHost = null;
        ReleaseNativeHandles();
        GC.SuppressFinalize(this);
    }

    private void ReleaseNativeHandles()
    {
        nint player = Interlocked.Exchange(ref _player, 0);
        nint output = Interlocked.Exchange(ref _videoOutput, 0);
        nint item = Interlocked.Exchange(ref _playerItem, 0);

        if (player != 0)
        {
            AppleAvFoundationRuntime.MsgSend_Void(player, _selPause);
        }

        _drmLayerSurface?.Dispose();
        AppleAvFoundationRuntime.Release(output);
        AppleAvFoundationRuntime.Release(player);
        AppleAvFoundationRuntime.Release(item);
    }

    private sealed class AppleAvPlayerLayerSurface(nint layerHandle) : INativeHostSurface, IDisposable
    {
        private nint _layer = layerHandle;

        public nint NativeLayerHandle => _layer;

        public void Dispose()
        {
            if (_layer != 0)
            {
                AppleAvFoundationRuntime.MsgSend_Void(_layer, AppleAvFoundationRuntime.RegisterSelector("removeFromSuperlayer"));
                AppleAvFoundationRuntime.Release(_layer);
                _layer = 0;
            }
        }
    }
}

/// <summary>
/// Bounded, zero-GC demand-driven retry state for awaiting an asynchronous initial, post-seek,
/// or post-purge <c>CVPixelBuffer</c> on a paused/ready Apple <c>AVPlayer</c> without spinning
/// indefinitely on audio-only or broken streams.
/// </summary>
internal struct ApplePendingFrameGate
{
    internal const float MaxWaitSeconds = 1.5f;

    private bool _awaitingFrame;
    private float _elapsedWaitSeconds;

    public readonly bool IsAwaitingFrame => _awaitingFrame;

    public void RequestFrame(bool drmProtected)
    {
        _awaitingFrame = !drmProtected;
        _elapsedWaitSeconds = 0f;
    }

    public void MarkFrameSubmitted()
    {
        _awaitingFrame = false;
        _elapsedWaitSeconds = 0f;
    }

    public readonly bool ShouldTick(
        bool disposed,
        bool hasPlayer,
        bool drmProtected,
        VideoPlaybackState state,
        bool playing)
    {
        if (disposed || !hasPlayer)
        {
            return false;
        }

        if (state == VideoPlaybackState.Loading || (playing && state == VideoPlaybackState.Playing))
        {
            return true;
        }

        return !drmProtected &&
               _awaitingFrame &&
               state is VideoPlaybackState.Ready or VideoPlaybackState.Paused &&
               _elapsedWaitSeconds < MaxWaitSeconds;
    }

    public bool AdvanceAndShouldSubmit(
        bool playing,
        float deltaTimeSeconds,
        bool hasNewPixelBuffer,
        bool drmProtected)
    {
        if (drmProtected)
        {
            _awaitingFrame = false;
            return false;
        }

        if (hasNewPixelBuffer)
        {
            return true;
        }

        if (!_awaitingFrame)
        {
            return false;
        }

        if (playing)
        {
            return true;
        }

        float dt = float.IsFinite(deltaTimeSeconds) && deltaTimeSeconds > 0f ? deltaTimeSeconds : 0.016f;
        _elapsedWaitSeconds += dt;
        if (_elapsedWaitSeconds >= MaxWaitSeconds)
        {
            _awaitingFrame = false;
            return false;
        }

        return true;
    }
}
