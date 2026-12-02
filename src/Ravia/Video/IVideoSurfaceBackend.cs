namespace Ravia;

/// <summary>
/// Thread-safe wakeup sink attached to active <see cref="IVideoPlayer"/> instances so asynchronous
/// decoders can request a zero-relayout cached frame redraw while preserving 0.0% idle CPU when paused.
/// </summary>
public interface IVideoInvalidationHost
{
    /// <summary>Marks video surfaces dirty for presentation and wakes the host event loop.</summary>
    void RequestVideoRedraw();
}

/// <summary>
/// Native GPU backend seam for single-pass YUV (<c>NV12</c>/<c>P010</c>) video surfaces.
/// Implemented by <c>Ravia.Gpu.RaviaGpuSurface</c> and <c>Ravia.Gpu.RaviaHeadlessRenderer</c>.
/// </summary>
public interface IVideoSurfaceBackend
{
    /// <summary>Configures the video VRAM byte budget (<c>MaxVideoBytes</c>).</summary>
    void SetVideoBudget(ulong maxBytes);

    /// <summary>Registers a new logical video surface handle (0 GPU bytes until first frame arrives).</summary>
    VideoHandle CreateVideo();

    /// <summary>Destroys a logical video surface handle and releases its GPU textures and retained frames.</summary>
    void DestroyVideo(VideoHandle handle);

    /// <summary>
    /// Submits CPU or direct-buffer semi-planar <c>NV12</c> / <c>P010</c> planes into <paramref name="handle"/>.
    /// Returns <c>false</c> cleanly when the upload would exceed <c>MaxVideoBytes</c> (0 B GC).
    /// </summary>
    bool TrySubmitVideoYuvPlanes(
        VideoHandle handle,
        in VideoFrameMeta meta,
        ReadOnlySpan<byte> yPlane,
        ReadOnlySpan<byte> uvPlane,
        uint yStrideBytes,
        uint uvStrideBytes);

    /// <summary>
    /// Imports a borrowed Apple <c>CVPixelBufferRef</c> zero-copy via <c>CVMetalTextureCache</c>.
    /// The native layer calls <c>CVBufferRetain</c> on success; the caller must still call
    /// <c>CVBufferRelease</c> on its own reference in <c>finally</c>.
    /// Returns <c>true</c> on success, or <c>false</c> when unsupported/over-budget.
    /// </summary>
    bool TryImportApplePixelBuffer(
        VideoHandle handle,
        nint cvPixelBufferRef,
        in VideoFrameMeta overrideMeta);

    /// <summary>
    /// Validated ABI hook for Android <c>AHardwareBuffer*</c> import (returns <c>false</c> in M3b Path A,
    /// allowing Android clear video to use zero-GC direct-buffer <see cref="TrySubmitVideoYuvPlanes"/>).
    /// </summary>
    bool TryImportAndroidHardwareBuffer(VideoHandle handle, nint aHardwareBufferPtr);

    /// <summary>Purges resident GPU video textures and CoreVideo caches on background / critical memory pressure.</summary>
    void PurgeVideos(bool aggressive);

    /// <summary>Returns current video VRAM and zero-copy import telemetry.</summary>
    VideoGpuStats GetVideoStats();
}

/// <summary>
/// Imperative playback control handle optionally bound to <c>&lt;Video Controller="@_ctrl" /&gt;</c>
/// for zero-GC scrubbing, seeking, and live telemetry queries.
/// </summary>
public interface IVideoController
{
    /// <summary>Current playback state.</summary>
    VideoPlaybackState State { get; }

    /// <summary>Current playback timestamp in seconds.</summary>
    double PositionSeconds { get; }

    /// <summary>Total media duration in seconds (<c>0</c> if live or unknown).</summary>
    double DurationSeconds { get; }

    /// <summary>Normalized playback progress in <c>[0, 1]</c>.</summary>
    float Progress => DurationSeconds > 0.001 ? Math.Clamp((float)(PositionSeconds / DurationSeconds), 0f, 1f) : 0f;

    /// <summary>Coded video width in pixels (<c>0</c> until metadata is ready).</summary>
    uint VideoWidth { get; }

    /// <summary>Coded video height in pixels (<c>0</c> until metadata is ready).</summary>
    uint VideoHeight { get; }

    /// <summary>True when an imperative <see cref="Seek"/> request is awaiting consumption by the video slot.</summary>
    bool HasPendingSeek => false;

    /// <summary>Registers or clears a zero-GC wakeup callback invoked when <see cref="Seek"/> is called while paused.</summary>
    void AttachSeekWakeup(Action? wakeup)
    {
        _ = wakeup;
    }

    /// <summary>Registers or clears a zero-GC wakeup callback invoked when imperative playback commands (<see cref="Play"/>, <see cref="Pause"/>, <see cref="TogglePlay"/>, <see cref="SetMuted"/>, <see cref="ToggleMute"/>) arrive while paused.</summary>
    void AttachCommandWakeup(Action? wakeup)
    {
        _ = wakeup;
    }

    /// <summary>Clears the registered command wakeup only if it still matches <paramref name="expected"/>, preventing an unmounting <c>&lt;Video&gt;</c> from clobbering a newly mounted instance sharing the same controller.</summary>
    void DetachCommandWakeup(Action expected)
    {
        _ = expected;
    }

    /// <summary>Requests imperative playback start/resume (consumed by the built-in <c>&lt;Video&gt;</c> control; ignored by raw <c>&lt;VideoSurface&gt;</c>).</summary>
    void Play()
    {
    }

    /// <summary>Requests imperative pause (consumed by the built-in <c>&lt;Video&gt;</c> control; ignored by raw <c>&lt;VideoSurface&gt;</c>).</summary>
    void Pause()
    {
    }

    /// <summary>Requests imperative play/pause toggle (consumed by the built-in <c>&lt;Video&gt;</c> control; ignored by raw <c>&lt;VideoSurface&gt;</c>).</summary>
    void TogglePlay()
    {
    }

    /// <summary>Requests imperative mute/unmute state (consumed by the built-in <c>&lt;Video&gt;</c> control; ignored by raw <c>&lt;VideoSurface&gt;</c>).</summary>
    void SetMuted(bool muted)
    {
        _ = muted;
    }

    /// <summary>Requests imperative mute toggle (consumed by the built-in <c>&lt;Video&gt;</c> control; ignored by raw <c>&lt;VideoSurface&gt;</c>).</summary>
    void ToggleMute()
    {
    }

    /// <summary>Consumes a pending imperative playback or audio command if queued since the last frame (0 B GC).</summary>
    bool TryConsumePendingCommand(out VideoControlCommand command)
    {
        command = VideoControlCommand.None;
        return false;
    }

    /// <summary>Requests an imperative seek to <paramref name="positionSeconds"/>.</summary>
    void Seek(double positionSeconds);

    /// <summary>Consumes a pending seek request if one was queued since the last frame (0 B GC).</summary>
    bool TryConsumePendingSeek(out double positionSeconds);

    /// <summary>Updates live telemetry from the bound <see cref="IVideoPlayer"/> (0 B GC).</summary>
    void UpdateTelemetry(
        VideoPlaybackState state,
        double positionSeconds,
        double durationSeconds,
        uint videoWidth,
        uint videoHeight);
}

/// <summary>
/// Platform or synthetic media decoder backing a mounted <c>&lt;Video&gt;</c> element.
/// Steady-state <see cref="Tick"/> and <see cref="SubmitLatestFrame"/> calls must allocate 0 B on the GC heap.
/// </summary>
public interface IVideoPlayer : IDisposable
{
    /// <summary>True when actively playing and requiring vsync-paced <see cref="Tick"/> polling.</summary>
    bool WantsTick { get; }

    /// <summary>True when a new decoded frame is ready to be submitted to <see cref="IVideoSurfaceBackend"/>.</summary>
    bool HasNewFrame { get; }

    /// <summary>Current playback state.</summary>
    VideoPlaybackState State { get; }

    /// <summary>Current playback position in seconds.</summary>
    double PositionSeconds { get; }

    /// <summary>Total media duration in seconds (<c>0</c> if live or unknown).</summary>
    double DurationSeconds { get; }

    /// <summary>Coded video width in pixels (<c>0</c> until decoded).</summary>
    uint VideoWidth { get; }

    /// <summary>Coded video height in pixels (<c>0</c> until decoded).</summary>
    uint VideoHeight { get; }

    /// <summary>Structured non-zero error code when <see cref="State"/> is <see cref="VideoPlaybackState.Error"/>.</summary>
    int LastErrorCode { get; }

    /// <summary>
    /// Optional OS-protected underlay surface exposed when <c>DrmProtected="true"</c>
    /// (e.g., <c>AVPlayerLayer</c> on Apple or secure <c>SurfaceView</c> on Android).
    /// </summary>
    INativeHostSurface? DrmUnderlaySurface { get; }

    /// <summary>Attaches or clears the thread-safe invalidation host.</summary>
    void AttachInvalidationHost(IVideoInvalidationHost? host);

    /// <summary>Reconciles declarative <c>&lt;Video&gt;</c> properties with the underlying decoder (0 B GC when unchanged).</summary>
    void ApplyProps(in VideoProps props);

    /// <summary>Seeks playback to <paramref name="positionSeconds"/>.</summary>
    void Seek(double positionSeconds);

    /// <summary>
    /// Advances playback state by <paramref name="deltaTimeSeconds"/> on vsync when <see cref="WantsTick"/> is true.
    /// Returns <c>true</c> if a new GPU frame is ready for zero-relayout submission.
    /// </summary>
    bool Tick(float deltaTimeSeconds);

    /// <summary>
    /// Submits the latest decoded frame into <paramref name="backend"/> for <paramref name="handle"/> with 0 B GC.
    /// Returns <c>true</c> if a GPU frame was submitted.
    /// </summary>
    bool SubmitLatestFrame(IVideoSurfaceBackend backend, VideoHandle handle);

    /// <summary>Notifies the player that the GPU device or cached textures were purged so the next tick resubmits cleanly.</summary>
    void NotifySurfacePurged();
}

/// <summary>
/// AOT-safe factory creating platform-appropriate <see cref="IVideoPlayer"/> instances for mounted <c>&lt;Video&gt;</c> slots.
/// </summary>
public interface IVideoPlayerFactory
{
    /// <summary>Creates a new <see cref="IVideoPlayer"/> instance for the requested <paramref name="source"/> and <paramref name="drmProtected"/> mode.</summary>
    IVideoPlayer CreatePlayer(string? source, bool drmProtected);
}
