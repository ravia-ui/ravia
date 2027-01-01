using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

/// <summary>How a fake player hands its frame to the backend.</summary>
public enum FrameSource
{
    Cpu,
    ApplePixelBuffer,
    AndroidHardwareBuffer,
}

/// <summary>Records what the runtime asks of a surface backend. Counts use of handles that are not alive.</summary>
internal sealed class RecordingVideoBackend(uint firstId = 1) : IVideoSurfaceBackend
{
    private readonly HashSet<VideoHandle> _live = new(64);
    private uint _nextId = firstId;

    public int Creates { get; private set; }
    public int Destroys { get; private set; }
    public int InvalidUses { get; private set; }
    public int CpuSubmits { get; private set; }
    public int AppleImports { get; private set; }
    public int AndroidImports { get; private set; }
    public int Purges { get; private set; }
    public int LiveCount => _live.Count;
    public int Frames => CpuSubmits + AppleImports + AndroidImports;
    public VideoHandle LastHandle { get; private set; }
    public VideoFrameMeta LastMeta { get; private set; }
    public nint LastNativeBuffer { get; private set; }

    public bool IsLive(VideoHandle handle) => _live.Contains(handle);

    public void SetVideoBudget(ulong maxBytes)
    {
    }

    public VideoHandle CreateVideo()
    {
        Creates++;
        var handle = new VideoHandle(_nextId++, 1);
        _ = _live.Add(handle);
        return handle;
    }

    public void DestroyVideo(VideoHandle handle)
    {
        Destroys++;
        if (!_live.Remove(handle))
        {
            InvalidUses++;
        }
    }

    public bool TrySubmitVideoYuvPlanes(
        VideoHandle handle,
        in VideoFrameMeta meta,
        ReadOnlySpan<byte> yPlane,
        ReadOnlySpan<byte> uvPlane,
        uint yStrideBytes,
        uint uvStrideBytes)
    {
        CpuSubmits++;
        LastMeta = meta;
        return Use(handle);
    }

    public bool TryImportApplePixelBuffer(VideoHandle handle, nint cvPixelBufferRef, in VideoFrameMeta overrideMeta)
    {
        AppleImports++;
        LastMeta = overrideMeta;
        LastNativeBuffer = cvPixelBufferRef;
        return Use(handle);
    }

    public bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr)
    {
        AndroidImports++;
        LastNativeBuffer = aHardwareBufferPtr;
        return Use(handle);
    }

    public void PurgeVideos(bool aggressive) => Purges++;

    public VideoGpuStats GetVideoStats() => new(0, 0, (uint)_live.Count, 0, 0, 0);

    public void AssertBalanced()
    {
        Assert.Equal(Creates, Destroys);
        Assert.Equal(0, LiveCount);
        Assert.Equal(0, InvalidUses);
    }

    private bool Use(VideoHandle handle)
    {
        LastHandle = handle;
        if (_live.Contains(handle))
        {
            return true;
        }

        InvalidUses++;
        return false;
    }
}

/// <summary>
/// A player from outside the repository. It follows the public <see cref="IVideoPlayer"/> contract and knows
/// nothing about controllers, slots or the manager.
/// </summary>
internal sealed class ThirdPartyPlayer(string? source, bool drm, FrameSource frameSource = FrameSource.Cpu, bool prepared = true) : IVideoPlayer
{
    public const double Duration = SyntheticYuvVideoPlayer.DefaultDurationSeconds;
    public const nint NativeBuffer = 0x5150;
    public static readonly VideoFrameMeta Meta = new(
        64, 36, VideoPixelFormat.P010, VideoColorSpace.Bt2020, VideoColorRange.Limited, VideoTransferFunction.PqHdr10, VideoFrameFlags.FlipY);

    private static readonly byte[] s_plane = new byte[64 * 36 * 2];
    private readonly FakeUnderlay? _underlay = drm ? new FakeUnderlay() : null;
    private bool _prepared = prepared;
    private bool _playing;

    public string? Source => source;
    public bool Drm => drm;
    public IVideoInvalidationHost? Host { get; private set; }
    public int SeekCount { get; private set; }
    public double LastSeek { get; private set; } = double.NaN;
    public int ApplyCount { get; private set; }
    public int TickCount { get; private set; }
    public int SubmitCount { get; private set; }
    public int PurgeCount { get; private set; }
    public int DisposeCount { get; private set; }
    public int UsesAfterDispose { get; private set; }
    public double LastSubmittedPosition { get; private set; } = double.NaN;

    /// <summary>Runs inside <see cref="Seek"/>, after the position changed.</summary>
    public Action<double>? DuringSeek { get; set; }

    /// <summary>Runs inside <see cref="Tick"/>, before the position advances.</summary>
    public Action? DuringTick { get; set; }

    public bool WantsTick => _playing && State == VideoPlaybackState.Playing;
    public bool HasNewFrame { get; private set; } = prepared && !drm;
    public VideoPlaybackState State { get; private set; } = prepared ? VideoPlaybackState.Ready : VideoPlaybackState.Loading;
    public double PositionSeconds { get; private set; }
    public double DurationSeconds => Duration;
    public uint VideoWidth => 64;
    public uint VideoHeight => 36;
    public int LastErrorCode { get; private set; }
    public INativeHostSurface? DrmUnderlaySurface => _underlay;

    public void AttachInvalidationHost(IVideoInvalidationHost? host) => Host = host;

    public void ApplyProps(in VideoProps props)
    {
        CountUse();
        ApplyCount++;
        if (State == VideoPlaybackState.Error)
        {
            return;
        }

        _playing = props.Playing;
        if (!_prepared)
        {
            return;
        }

        if (_playing)
        {
            if (State == VideoPlaybackState.Ended)
            {
                PositionSeconds = 0;
            }

            State = VideoPlaybackState.Playing;
        }
        else if (State == VideoPlaybackState.Playing)
        {
            State = VideoPlaybackState.Paused;
        }
    }

    public void Seek(double positionSeconds)
    {
        CountUse();
        SeekCount++;
        LastSeek = positionSeconds;
        if (!_prepared)
        {
            return;
        }

        PositionSeconds = Math.Clamp(positionSeconds, 0, Duration);
        HasNewFrame = !drm;
        if (State == VideoPlaybackState.Ended && PositionSeconds < Duration)
        {
            State = _playing ? VideoPlaybackState.Playing : VideoPlaybackState.Paused;
        }

        DuringSeek?.Invoke(positionSeconds);
        Host?.RequestVideoRedraw();
    }

    public bool Tick(float deltaTimeSeconds)
    {
        CountUse();
        TickCount++;
        DuringTick?.Invoke();
        if (State != VideoPlaybackState.Playing)
        {
            return false;
        }

        PositionSeconds += deltaTimeSeconds;
        if (PositionSeconds >= Duration)
        {
            PositionSeconds = Duration;
            _playing = false;
            State = VideoPlaybackState.Ended;
        }

        HasNewFrame = !drm;
        return !drm;
    }

    public bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle)
    {
        CountUse();
        SubmitCount++;
        if (!_prepared || State == VideoPlaybackState.Error)
        {
            return false;
        }

        VideoFrameMeta meta = Meta;
        bool submitted = frameSource switch
        {
            FrameSource.ApplePixelBuffer => backend.TryImportApplePixelBuffer(handle, NativeBuffer, in meta),
            FrameSource.AndroidHardwareBuffer => backend.TryImportAndroidHardwareBuffer(handle, NativeBuffer),
            _ => backend.TrySubmitVideoYuvPlanes(handle, in meta, s_plane, s_plane, 128, 128),
        };
        if (submitted)
        {
            HasNewFrame = false;
            LastSubmittedPosition = PositionSeconds;
        }

        return submitted;
    }

    public void NotifySurfacePurged()
    {
        CountUse();
        PurgeCount++;
        HasNewFrame = !drm;
    }

    /// <summary>The media becomes ready, as in the prepared callback of a platform player.</summary>
    public void Prepare()
    {
        _prepared = true;
        State = _playing ? VideoPlaybackState.Playing : VideoPlaybackState.Ready;
        HasNewFrame = !drm;
        Host?.RequestVideoRedraw();
    }

    public void Fail(int errorCode)
    {
        LastErrorCode = errorCode;
        State = VideoPlaybackState.Error;
        HasNewFrame = false;
        _playing = false;
    }

    public void Dispose() => DisposeCount++;

    private void CountUse()
    {
        if (DisposeCount > 0)
        {
            UsesAfterDispose++;
        }
    }

    private sealed class FakeUnderlay : INativeHostSurface;
}

internal sealed class ThirdPartyFactory(FrameSource frameSource = FrameSource.Cpu, bool prepared = true) : IVideoPlayerFactory
{
    public List<ThirdPartyPlayer> Players { get; } = [];
    public ThirdPartyPlayer Last => Players[^1];

    public IVideoPlayer CreatePlayer(string? source, bool drmProtected)
    {
        var player = new ThirdPartyPlayer(source, drmProtected, frameSource, prepared);
        Players.Add(player);
        return player;
    }
}

/// <summary>A controller that implements only the required members, so <c>HasPendingSeek</c> and the wakeup hooks keep their defaults.</summary>
internal sealed class MinimalController : IVideoController
{
    private double _pending = double.NaN;

    public bool StillHoldsSeek => !double.IsNaN(_pending);
    public VideoPlaybackState State { get; private set; }
    public double PositionSeconds { get; private set; }
    public double DurationSeconds { get; private set; }
    public uint VideoWidth { get; private set; }
    public uint VideoHeight { get; private set; }

    public void Seek(double positionSeconds) => _pending = positionSeconds;

    public bool TryConsumePendingSeek(out double positionSeconds)
    {
        positionSeconds = _pending;
        _pending = double.NaN;
        return !double.IsNaN(positionSeconds);
    }

    public void UpdateTelemetry(VideoPlaybackState state, double positionSeconds, double durationSeconds, uint videoWidth, uint videoHeight)
    {
        State = state;
        PositionSeconds = positionSeconds;
        DurationSeconds = durationSeconds;
        VideoWidth = videoWidth;
        VideoHeight = videoHeight;
    }
}

/// <summary>Counts the underlays that the runtime attaches and detaches.</summary>
internal sealed class RecordingUnderlayBackend : INativeHostBackend
{
    public List<INativeHostSurface> Attached { get; } = [];
    public int AttachCount { get; private set; }
    public int DetachCount { get; private set; }

    public void SetUnderlayModeActive(bool active)
    {
    }

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        AttachCount++;
        Attached.Add(surface);
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
    {
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        DetachCount++;
        Assert.True(Attached.Remove(surface), "Detached an underlay that was not attached.");
    }
}
