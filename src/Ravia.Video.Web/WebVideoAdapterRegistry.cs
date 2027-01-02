using Ravia.Web;

namespace Ravia.Video.Web;

/// <summary>
/// Zero-reflection, zero-GC <see cref="RaviaWebHost"/> adapter registry for <see cref="Ravia.Video.Video"/>
/// synchronizing HTML5 <c>&lt;video&gt;</c>, HLS, Picture-in-Picture, <c>MediaSession</c>,
/// <see cref="IVideoController"/> commands/telemetry, and deterministic post-prune unmount cleanup.
/// </summary>
public sealed class WebVideoAdapterRegistry : IWebVideoControllerService, IDisposable
{
    private const uint WrapperStableKey = 0x5756_5752u; // 'WVWR'
    private const uint SurfaceStableKey = 0x5756_5346u; // 'WVSF'
    private static readonly ReadOnlyMemory<byte> s_defaultWrapperClass = "relative w-full h-[220px] rounded-xl overflow-hidden bg-black"u8.ToArray();

    private sealed class VideoSession
    {
        public readonly uint ComponentIdValue;
        public readonly ComponentId ComponentId;
        public readonly Ravia.Video.Video Component;
        public readonly Action SeekWakeup;

        public IVideoController? AttachedController;
        public string? LastRawSource;
        public string? LastResolvedSource;
        public bool HasResolvedSource;
        public bool LastUseHlsJs;
        public bool LastPlaying;
        public bool LastMuted;
        public bool LastLoop;
        public float LastVolume;
        public float LastPlaybackRate;
        public bool LastShowControls;
        public string? LastTitle;
        public bool HasSyncedOnce;
        public bool IsInPip;

        public VideoSession(ComponentId componentId, Ravia.Video.Video component, Action seekWakeup)
        {
            ComponentId = componentId;
            ComponentIdValue = componentId.Value;
            Component = component;
            SeekWakeup = seekWakeup;
        }
    }

    private readonly RaviaWebHost _host;
    private readonly IWebVideoInterop _interop;
    private readonly WebVideoOptions _options;
    private readonly List<VideoSession> _sessions = new(4);
    private readonly double[] _telemetryScratch = new double[6];
    private readonly RaviaCallback _sweepCallback;
    private ComponentId _armedRootId;
    private bool _sweepArmed;
    private bool _disposed;

    internal WebVideoAdapterRegistry(RaviaWebHost host, IWebVideoInterop interop, WebVideoOptions options)
    {
        _host = host;
        _interop = interop;
        _options = options;
        _sweepCallback = new RaviaCallback(this, static owner => ((WebVideoAdapterRegistry)owner).SweepUnmountedSessions());
        _interop.RegisterPlayerCallbacks(OnJsStateOrError, OnJsTelemetryUpdated);
    }

    /// <inheritdoc />
    public bool IsPictureInPictureSupported => _options.EnablePictureInPicture && _interop.IsPictureInPictureSupported;

    /// <inheritdoc />
    public bool IsInPictureInPicture(IVideoController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        for (int i = 0; i < _sessions.Count; i++)
        {
            VideoSession s = _sessions[i];
            if (ReferenceEquals(s.AttachedController, controller))
            {
                return s.IsInPip;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public ValueTask<bool> TryEnterPictureInPictureAsync(IVideoController controller, CancellationToken ct = default) =>
        SetPictureInPictureForControllerAsync(controller, enabled: true, ct);

    /// <inheritdoc />
    public ValueTask<bool> TryExitPictureInPictureAsync(IVideoController controller, CancellationToken ct = default) =>
        SetPictureInPictureForControllerAsync(controller, enabled: false, ct);

    internal void RenderVideo(Ravia.Video.Video video, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (_disposed)
        {
            return;
        }

        video.ReconcileForWeb(
            out IVideoController activeController,
            out bool effectivePlaying,
            out bool effectiveMuted,
            out VideoPlaybackState state,
            out double positionSeconds,
            out double durationSeconds,
            out uint videoWidth,
            out uint videoHeight);

        if (!TryFindSession(selfId.Value, out VideoSession? session) || session is null)
        {
            ComponentId capturedId = selfId;
            session = new VideoSession(selfId, video, () => OnControllerSeekRequested(capturedId));
            _sessions.Add(session);
        }

        if (!ReferenceEquals(session.AttachedController, activeController))
        {
            IVideoController? previousController = session.AttachedController;
            session.AttachedController = activeController;
            RebindOrDetachControllerWakeup(previousController);
            activeController.AttachSeekWakeup(session.SeekWakeup);
        }

        ArmPostPruneSweep(b.ComponentHost);

        string? resolvedSource;
        if (session.HasResolvedSource && string.Equals(session.LastRawSource, video.Source, StringComparison.Ordinal))
        {
            resolvedSource = session.LastResolvedSource;
        }
        else
        {
            resolvedSource = ResolveVideoSource(video.Source);
            session.LastRawSource = video.Source;
            session.HasResolvedSource = true;
        }

        bool isHls = _options.EnableHls && IsHlsUrl(resolvedSource);
        bool useHlsJs = isHls && !_interop.IsNativeHlsSupported;
        bool nativeShowControls = video.ShowControls && !video.Controls.HasValue;

        ReadOnlySpan<byte> wrapperClass = b.CurrentChildClassHint.IsEmpty
            ? s_defaultWrapperClass.Span
            : b.CurrentChildClassHint;

        _ = b.OpenElement(
            WebNodeKind.Box,
            selfId.Value,
            WrapperStableKey,
            wrapperClass,
            ariaLabel: video.Title ?? "Video Player");

        // When hls.js owns MSE playback, pass source: null so OP_SYNC_VIDEO never overwrites el.src.
        b.VideoSurface(
            selfId.Value,
            SurfaceStableKey,
            "ravia-video w-full h-full object-cover"u8,
            source: useHlsJs ? null : resolvedSource,
            showControls: nativeShowControls,
            autoPlay: video.AutoPlay && effectivePlaying,
            muted: effectiveMuted,
            loop: video.Loop);

        if (video.Overlay.HasValue || video.Controls.HasValue)
        {
            float progress = durationSeconds > 0.001
                ? Math.Clamp((float)(positionSeconds / durationSeconds), 0f, 1f)
                : 0f;

            var ctx = new VideoControlsContext(
                playing: effectivePlaying,
                muted: effectiveMuted,
                drmProtected: video.DrmProtected,
                state: state,
                positionSeconds: positionSeconds,
                durationSeconds: durationSeconds,
                progress: progress,
                videoWidth: videoWidth,
                videoHeight: videoHeight,
                controller: activeController,
                togglePlay: new UiCommand(selfId, Ravia.Video.Video.WebPlayEventSlot),
                toggleMute: new UiCommand(selfId, Ravia.Video.Video.WebMuteEventSlot));

            if (video.Overlay.HasValue)
            {
                RenderFragment<VideoControlsContext> overlay = video.Overlay;
                b.InvokeFragment(in overlay, in ctx);
            }

            if (video.Controls.HasValue)
            {
                RenderFragment<VideoControlsContext> controls = video.Controls;
                b.InvokeFragment(in controls, in ctx);
            }
        }

        b.CloseElement();

        bool needsSync = !session.HasSyncedOnce ||
            !string.Equals(session.LastResolvedSource, resolvedSource, StringComparison.Ordinal) ||
            session.LastUseHlsJs != useHlsJs ||
            session.LastPlaying != effectivePlaying ||
            session.LastMuted != effectiveMuted ||
            session.LastLoop != video.Loop ||
            MathF.Abs(session.LastVolume - video.Volume) > 0.001f ||
            MathF.Abs(session.LastPlaybackRate - video.PlaybackRate) > 0.001f ||
            session.LastShowControls != nativeShowControls ||
            !string.Equals(session.LastTitle, video.Title, StringComparison.Ordinal);

        if (needsSync)
        {
            session.HasSyncedOnce = true;
            session.LastResolvedSource = resolvedSource;
            session.LastUseHlsJs = useHlsJs;
            session.LastPlaying = effectivePlaying;
            session.LastMuted = effectiveMuted;
            session.LastLoop = video.Loop;
            session.LastVolume = video.Volume;
            session.LastPlaybackRate = video.PlaybackRate;
            session.LastShowControls = nativeShowControls;
            session.LastTitle = video.Title;

            _interop.SyncPlayer(
                selfId.Value,
                SurfaceStableKey,
                resolvedSource,
                useHlsJs,
                _options.HlsModuleUrl,
                _options.AllowDefaultCdnFallback,
                effectivePlaying,
                effectiveMuted,
                video.Loop,
                video.Volume,
                video.PlaybackRate,
                nativeShowControls,
                _options.EnableMediaSession,
                video.Title,
                _options.DefaultMediaSessionArtist);
        }

        if (activeController.TryConsumePendingSeek(out double seekSeconds))
        {
            _interop.Seek(selfId.Value, seekSeconds);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _sessions.Count; i++)
        {
            VideoSession s = _sessions[i];
            IVideoController? previousController = s.AttachedController;
            s.AttachedController = null;
            previousController?.AttachSeekWakeup(null);
            _interop.DetachPlayer(s.ComponentIdValue);
        }

        _sessions.Clear();
    }

    private ValueTask<bool> SetPictureInPictureForControllerAsync(IVideoController controller, bool enabled, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (_disposed || !IsPictureInPictureSupported)
        {
            return ValueTask.FromResult(false);
        }

        for (int i = 0; i < _sessions.Count; i++)
        {
            VideoSession s = _sessions[i];
            if (ReferenceEquals(s.AttachedController, controller))
            {
                return _interop.SetPictureInPictureAsync(s.ComponentIdValue, enabled, ct);
            }
        }

        return ValueTask.FromResult(false);
    }

    private bool TryFindSession(uint componentId, out VideoSession? session)
    {
        for (int i = 0; i < _sessions.Count; i++)
        {
            VideoSession s = _sessions[i];
            if (s.ComponentIdValue == componentId)
            {
                session = s;
                return true;
            }
        }

        session = null;
        return false;
    }

    private void OnControllerSeekRequested(ComponentId componentId)
    {
        if (_disposed || !TryFindSession(componentId.Value, out VideoSession? session) || session is null)
        {
            return;
        }

        if (session.AttachedController is not null &&
            session.AttachedController.TryConsumePendingSeek(out double pos))
        {
            _interop.Seek(componentId.Value, pos);
        }

        _host.Components.MarkComponentDirty(componentId);
    }

    private void OnJsStateOrError(uint componentId, int eventKind, int arg)
    {
        if (_disposed || !TryFindSession(componentId, out VideoSession? session) || session is null)
        {
            return;
        }

        IVideoController? ctrl = session.AttachedController;
        switch (eventKind)
        {
            case WebVideoEventCodes.StateChanged:
                {
                    var state = (VideoPlaybackState)(arg & 0xFF);
                    int errCode = (arg >> 8) & 0xFFFF;
                    PullTelemetryIntoController(componentId, session, out double pos, out double dur);
                    var uiEvent = new UiEvent(
                        UiEventKind.VideoStateChanged,
                        stableKey: SurfaceStableKey,
                        mediaPositionSeconds: pos,
                        mediaDurationSeconds: dur,
                        mediaState: state,
                        mediaErrorCode: errCode);
                    session.Component.ApplyWebSurfaceEvent(in uiEvent);
                    break;
                }

            case WebVideoEventCodes.Ended:
                {
                    PullTelemetryIntoController(componentId, session, out double pos, out double dur);
                    var uiEvent = new UiEvent(
                        UiEventKind.VideoEnded,
                        stableKey: SurfaceStableKey,
                        mediaPositionSeconds: pos,
                        mediaDurationSeconds: dur,
                        mediaState: VideoPlaybackState.Ended);
                    session.Component.ApplyWebSurfaceEvent(in uiEvent);
                    break;
                }

            case WebVideoEventCodes.Error:
                {
                    PullTelemetryIntoController(componentId, session, out double pos, out double dur);
                    var uiEvent = new UiEvent(
                        UiEventKind.VideoError,
                        stableKey: SurfaceStableKey,
                        mediaPositionSeconds: pos,
                        mediaDurationSeconds: dur,
                        mediaState: VideoPlaybackState.Error,
                        mediaErrorCode: arg);
                    session.Component.ApplyWebSurfaceEvent(in uiEvent);
                    break;
                }

            case WebVideoEventCodes.MediaSessionPlay:
                ctrl?.Play();
                break;

            case WebVideoEventCodes.MediaSessionPause:
                ctrl?.Pause();
                break;

            case WebVideoEventCodes.MediaSessionSeekDeltaMs:
                if (ctrl is not null)
                {
                    ctrl.Seek(ctrl.PositionSeconds + (arg / 1000.0));
                }

                break;

            case WebVideoEventCodes.MediaSessionSeekToMs:
                ctrl?.Seek(arg / 1000.0);
                break;

            case WebVideoEventCodes.PictureInPictureChanged:
                session.IsInPip = arg != 0;
                _host.Components.MarkComponentDirty(session.ComponentId);
                break;
        }
    }

    private void OnJsTelemetryUpdated(uint componentId)
    {
        if (_disposed || !TryFindSession(componentId, out VideoSession? session) || session is null)
        {
            return;
        }

        if (!PullTelemetryIntoController(componentId, session, out double pos, out double dur))
        {
            return;
        }

        var state = (VideoPlaybackState)(int)_telemetryScratch[0];
        var uiEvent = new UiEvent(
            UiEventKind.VideoTimeUpdated,
            stableKey: SurfaceStableKey,
            mediaPositionSeconds: pos,
            mediaDurationSeconds: dur,
            mediaState: state);
        session.Component.ApplyWebSurfaceEvent(in uiEvent);
    }

    private bool PullTelemetryIntoController(uint componentId, VideoSession session, out double pos, out double dur)
    {
        if (!_interop.ReadTelemetry(componentId, _telemetryScratch))
        {
            pos = session.AttachedController?.PositionSeconds ?? 0.0;
            dur = session.AttachedController?.DurationSeconds ?? 0.0;
            return false;
        }

        var state = (VideoPlaybackState)(int)_telemetryScratch[0];
        pos = _telemetryScratch[1];
        dur = _telemetryScratch[2];
        uint w = _telemetryScratch[3] > 0 ? (uint)_telemetryScratch[3] : 0u;
        uint h = _telemetryScratch[4] > 0 ? (uint)_telemetryScratch[4] : 0u;
        session.IsInPip = _telemetryScratch[5] > 0.5;
        session.AttachedController?.UpdateTelemetry(state, pos, dur, w, h);
        return true;
    }

    private void ArmPostPruneSweep(ComponentHost components)
    {
        if (_sweepArmed && components.RootId != _armedRootId)
        {
            _sweepArmed = false;
            SweepUnmountedSessions();
        }

        if (!_sweepArmed && _sessions.Count > 0)
        {
            _sweepArmed = true;
            _armedRootId = components.RootId;
            components.EnqueuePostPruneCallback(_sweepCallback);
        }
    }

    private void SweepUnmountedSessions()
    {
        _sweepArmed = false;
        if (_disposed || _sessions.Count == 0)
        {
            return;
        }

        for (int i = _sessions.Count - 1; i >= 0; i--)
        {
            VideoSession session = _sessions[i];
            if (!_host.Components.IsMounted(session.ComponentId))
            {
                _sessions.RemoveAt(i);
                IVideoController? previousController = session.AttachedController;
                session.AttachedController = null;
                RebindOrDetachControllerWakeup(previousController);
                _interop.DetachPlayer(session.ComponentIdValue);
            }
        }

        // Self-re-arm while any mounted session remains so the exact future unmount frame sweeps cleanly (0 B GC).
        if (_sessions.Count > 0)
        {
            ArmPostPruneSweep(_host.Components);
        }
    }

    private void RebindOrDetachControllerWakeup(IVideoController? previousController)
    {
        if (previousController is null)
        {
            return;
        }

        for (int i = _sessions.Count - 1; i >= 0; i--)
        {
            VideoSession remaining = _sessions[i];
            if (ReferenceEquals(remaining.AttachedController, previousController) &&
                _host.Components.IsMounted(remaining.ComponentId))
            {
                previousController.AttachSeekWakeup(remaining.SeekWakeup);
                return;
            }
        }

        previousController.AttachSeekWakeup(null);
    }

    private static string? ResolveVideoSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        if (source.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            return RaviaWebAssetRegistry.ResolveAssetUrl(source);
        }

        return source;
    }

    private static bool IsHlsUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return false;
        }

        int queryIdx = url.IndexOf('?');
        ReadOnlySpan<char> path = queryIdx >= 0 ? url.AsSpan(0, queryIdx) : url.AsSpan();
        int hashIdx = path.IndexOf('#');
        if (hashIdx >= 0)
        {
            path = path.Slice(0, hashIdx);
        }

        return path.EndsWith(".m3u8".AsSpan(), StringComparison.OrdinalIgnoreCase);
    }
}
