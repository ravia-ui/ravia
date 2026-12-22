using System.Runtime.CompilerServices;

namespace Ravia.Video;

/// <summary>
/// Batteries-included, zero-GC <c>&lt;Video /&gt;</c> control with automatic controller lifecycle,
/// aspect-ratio-locked edge-to-edge video framing in any parent layout, compile-time Tailwind
/// <c>Class="..."</c> styling, optional controlled two-way <see cref="Playing"/>/<see cref="Muted"/>
/// state, and composable <see cref="Controls"/> / <see cref="Overlay"/> <see cref="RenderFragment{TContext}"/> slots.
/// </summary>
public sealed class Video : RaviaComponent
{
    private const uint VideoKey = 0x5649_4445u; // 'VIDE'
    private const uint FallbackSurfaceKey = 0x5649_4642u; // 'VIFB'
    private const uint PlayButtonKey = 0x5649_504Cu; // 'VIPL'
    private const uint MuteButtonKey = 0x5649_4D54u; // 'VIMT'
    private const uint ScrubberCallSiteId = 1u;

    private const ushort VideoEventSlot = 1;
    private const ushort PlayEventSlot = 2;
    private const ushort MuteEventSlot = 3;

    private const float FrameBorderPx = 1f;
    private const float DefaultAspectRatio = 16f / 9f;

    private readonly Action _commandWakeup;
    private VideoController? _ownedController;
    private IVideoController? _attachedController;

    private string? _lastSource;
    private bool _uncontrolledInitialized;
    private bool _uncontrolledPlaying = true;
    private bool _uncontrolledMuted;

    private VideoPlaybackState _state;
    private double _positionSeconds;
    private double _durationSeconds;
    private uint _videoWidth;
    private uint _videoHeight;

    /// <summary>Initializes a new <see cref="Video"/> control.</summary>
    public Video()
    {
        _commandWakeup = StateHasChanged;
    }

    /// <summary>Media source file path, bundle asset, or streaming URI.</summary>
    [Parameter]
    public string? Source { get; set; }

    /// <summary>Optional external imperative controller (an internal <see cref="VideoController"/> is created automatically when omitted).</summary>
    [Parameter]
    public IVideoController? Controller { get; set; }

    /// <summary>
    /// Optional controlled playback state. Leave <c>null</c> for self-managed playback initialized from <see cref="AutoPlay"/>,
    /// or pair with <see cref="OnPlayingChanged"/> for two-way controlled binding.
    /// </summary>
    [Parameter]
    public bool? Playing { get; set; }

    /// <summary>Optional callback invoked when playback state changes or a toggle is requested.</summary>
    [Parameter]
    public Action<bool>? OnPlayingChanged { get; set; }

    /// <summary>Initial uncontrolled playback state when mounted or when <see cref="Source"/> changes (defaults to <c>true</c>).</summary>
    [Parameter]
    public bool AutoPlay { get; set; } = true;

    /// <summary>
    /// Optional controlled audio mute state. Leave <c>null</c> for self-managed mute state,
    /// or pair with <see cref="OnMutedChanged"/> for two-way controlled binding.
    /// </summary>
    [Parameter]
    public bool? Muted { get; set; }

    /// <summary>Optional callback invoked when mute state changes or a toggle is requested.</summary>
    [Parameter]
    public Action<bool>? OnMutedChanged { get; set; }

    /// <summary>Whether playback restarts automatically on completion (defaults to <c>true</c>).</summary>
    [Parameter]
    public bool Loop { get; set; } = true;

    /// <summary>Audio gain in <c>[0, 1]</c> (defaults to <c>1.0</c>).</summary>
    [Parameter]
    public float Volume { get; set; } = 1f;

    /// <summary>Playback rate multiplier (defaults to <c>1.0</c>).</summary>
    [Parameter]
    public float PlaybackRate { get; set; } = 1f;

    /// <summary>When <c>true</c>, routes through the OS DRM underlay path (<c>&lt;NativeHost&gt;</c>).</summary>
    [Parameter]
    public bool DrmProtected { get; set; }

    /// <summary>Shows the default transport bar when no custom <see cref="Controls"/> fragment is supplied (defaults to <c>true</c>).</summary>
    [Parameter]
    public bool ShowControls { get; set; } = true;

    /// <summary>Shows the default top-left HUD pill when <see cref="Title"/> is set and no custom <see cref="Overlay"/> fragment is supplied (defaults to <c>true</c>).</summary>
    [Parameter]
    public bool ShowHud { get; set; } = true;

    /// <summary>Optional title displayed in the default top-left HUD pill when no custom <see cref="Overlay"/> fragment is supplied.</summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>Compile-time Tailwind <c>Class="..."</c> override applied to the outer stage container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional custom transport controls slot (<c>&lt;Controls Context="v"&gt;...&lt;/Controls&gt;</c>).</summary>
    [Parameter]
    public RenderFragment<VideoControlsContext> Controls { get; set; }

    /// <summary>Optional custom HUD/overlay slot (<c>&lt;Overlay Context="v"&gt;...&lt;/Overlay&gt;</c>).</summary>
    [Parameter]
    public RenderFragment<VideoControlsContext> Overlay { get; set; }

    /// <summary>
    /// Optional fallback fragment rendered inside the aspect-fitted video stage when GPU video
    /// playback is unavailable (e.g., <c>M14</c> <see cref="RenderCapabilities.None"/> CPU mode).
    /// </summary>
    [Parameter]
    public RenderFragment<VideoControlsContext> Fallback { get; set; }

    /// <summary>Optional callback invoked when <see cref="VideoPlaybackState"/> transitions.</summary>
    [Parameter]
    public Action<VideoPlaybackState>? OnStateChanged { get; set; }

    /// <summary>Optional callback invoked on playback time updates (<c>(positionSeconds, durationSeconds)</c>).</summary>
    [Parameter]
    public Action<double, double>? OnTimeUpdated { get; set; }

    /// <summary>Optional callback invoked when playback reaches end of stream.</summary>
    [Parameter]
    public Action? OnEnded { get; set; }

    /// <summary>Optional callback invoked on decoder or playback errors (receives platform error code).</summary>
    [Parameter]
    public Action<int>? OnError { get; set; }

    /// <summary>
    /// Computes the exact bordered frame size (<paramref name="frameWidth"/> x <paramref name="frameHeight"/>)
    /// that fits inside (<paramref name="availableWidth"/>, <paramref name="availableHeight"/>) while locking
    /// the inner video surface strictly to <paramref name="videoWidth"/> / <paramref name="videoHeight"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ComputeAspectFittedFrame(
        float availableWidth,
        float availableHeight,
        uint videoWidth,
        uint videoHeight,
        float borderThickness,
        out float frameWidth,
        out float frameHeight)
    {
        float aspect = ResolveAspectRatio(videoWidth, videoHeight);
        float borderTotal = MathF.Max(0f, borderThickness) * 2f;
        float maxInnerW = MathF.Max(1f, availableWidth - borderTotal);
        float maxInnerH = MathF.Max(1f, availableHeight - borderTotal);

        float innerW;
        float innerH;
        if (maxInnerW / maxInnerH > aspect)
        {
            innerH = maxInnerH;
            innerW = innerH * aspect;
        }
        else
        {
            innerW = maxInnerW;
            innerH = innerW / aspect;
        }

        frameWidth = innerW + borderTotal;
        frameHeight = innerH + borderTotal;
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        DetachActiveController();
    }

    internal void ReconcileForWeb(
        out IVideoController activeController,
        out bool effectivePlaying,
        out bool effectiveMuted,
        out VideoPlaybackState state,
        out double positionSeconds,
        out double durationSeconds,
        out uint videoWidth,
        out uint videoHeight)
    {
        EnsureSourceAndControllerState(out activeController);
        DrainPendingControllerCommands(activeController);
        effectivePlaying = Playing ?? _uncontrolledPlaying;
        effectiveMuted = Muted ?? _uncontrolledMuted;
        state = _state;
        positionSeconds = _positionSeconds;
        durationSeconds = _durationSeconds;
        videoWidth = _videoWidth;
        videoHeight = _videoHeight;
    }

    internal void ApplyWebSurfaceEvent(in UiEvent e) => HandleVideoSurfaceEvent(in e);

    internal static ushort WebPlayEventSlot => PlayEventSlot;

    internal static ushort WebMuteEventSlot => MuteEventSlot;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        EnsureSourceAndControllerState(out IVideoController activeController);
        DrainPendingControllerCommands(activeController);

        bool effectivePlaying = Playing ?? _uncontrolledPlaying;
        bool effectiveMuted = Muted ?? _uncontrolledMuted;

        Style stageStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Overflow = OverflowMode.Clip,
        };
        Style.ApplyTo(ref stageStyle);

        bool isAutoHeight = stageStyle.Height.Unit == DimensionUnit.Auto &&
                            stageStyle.FlexGrow <= 0f;

        bool hasMeasured = b.TryGetSettledLayoutSize(selfId, out float measuredW, out float measuredH);
        float availW = hasMeasured && measuredW > 1f ? measuredW : MathF.Max(1f, b.ViewportWidth);
        float frameW;
        float frameH;
        float expectedStageH;

        if (isAutoHeight)
        {
            if (stageStyle.MaxHeight.Unit == DimensionUnit.Pixels && stageStyle.MaxHeight.Value > 1f)
            {
                ComputeAspectFittedFrame(availW, stageStyle.MaxHeight.Value, _videoWidth, _videoHeight, FrameBorderPx, out frameW, out frameH);
            }
            else
            {
                float aspect = ResolveAspectRatio(_videoWidth, _videoHeight);
                float borderTotal = FrameBorderPx * 2f;
                float innerW = MathF.Max(1f, availW - borderTotal);
                float innerH = innerW / aspect;
                frameW = innerW + borderTotal;
                frameH = innerH + borderTotal;
            }

            expectedStageH = frameH;
        }
        else
        {
            float availH = hasMeasured && measuredH > 1f ? measuredH : MathF.Max(1f, b.ViewportHeight);
            ComputeAspectFittedFrame(availW, availH, _videoWidth, _videoHeight, FrameBorderPx, out frameW, out frameH);
            expectedStageH = availH;
        }

        Style frameStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(frameW),
            Height = Dimension.Px(frameH),
            FlexShrink = 0f,
            BorderRadius = Corners.All(12f),
            BorderWidth = FrameBorderPx,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromRgba(0, 0, 0, 255),
            Overflow = OverflowMode.Clip,
        };

        Style videoStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            BorderRadius = Corners.All(11f),
            Overflow = OverflowMode.Clip,
            ImageFit = ImageFit.Cover,
        };

        var videoProps = new VideoProps(
            source: Source,
            controller: activeController,
            playing: effectivePlaying,
            muted: effectiveMuted,
            loop: Loop,
            volume: Volume,
            playbackRate: PlaybackRate,
            drmProtected: DrmProtected);

        uint stageNodeIndex = b.OpenBox(in stageStyle);
        b.RegisterLayoutSettleWaiter(selfId, stageNodeIndex, availW, expectedStageH);

        _ = b.OpenBox(in frameStyle);

        bool gpuVideoSupported = b.ActiveCapabilities != RenderCapabilities.None;
        float progress = _durationSeconds > 0.001
            ? Math.Clamp((float)(_positionSeconds / _durationSeconds), 0f, 1f)
            : 0f;

        bool controlsPlaying = gpuVideoSupported && effectivePlaying;
        var ctx = new VideoControlsContext(
            playing: controlsPlaying,
            muted: effectiveMuted,
            drmProtected: DrmProtected,
            state: _state,
            positionSeconds: _positionSeconds,
            durationSeconds: _durationSeconds,
            progress: progress,
            videoWidth: _videoWidth,
            videoHeight: _videoHeight,
            controller: activeController,
            togglePlay: new UiCommand(selfId, PlayEventSlot),
            toggleMute: new UiCommand(selfId, MuteEventSlot));

        if (gpuVideoSupported)
        {
            _ = b.OpenVideo(
                in videoStyle,
                in videoProps,
                componentId: selfId.Value,
                stableKey: VideoKey,
                interaction: InteractionFlags.None,
                eventSlotId: VideoEventSlot,
                ariaLabel: "Video Player Surface");
            b.CloseVideo();

            if (Overlay.HasValue)
            {
                Overlay.Invoke(ref b, in ctx);
            }
            else if (ShowHud && !string.IsNullOrEmpty(Title))
            {
                RenderDefaultOverlay(ref b, Title, _state, cpuUnavailable: false, drmProtected: DrmProtected);
            }

            if (Controls.HasValue)
            {
                Controls.Invoke(ref b, in ctx);
            }
            else if (ShowControls)
            {
                RenderDefaultControls(ref b, selfId, controlsPlaying, effectiveMuted, progress, activeController);
            }
        }
        else if (Fallback.HasValue)
        {
            Fallback.Invoke(ref b, in ctx);

            if (Overlay.HasValue)
            {
                Overlay.Invoke(ref b, in ctx);
            }

            if (Controls.HasValue)
            {
                Controls.Invoke(ref b, in ctx);
            }
        }
        else
        {
            RenderCpuFallbackSurface(ref b, selfId, DrmProtected);

            if (Overlay.HasValue)
            {
                Overlay.Invoke(ref b, in ctx);
            }
            else if (ShowHud && !string.IsNullOrEmpty(Title))
            {
                RenderDefaultOverlay(ref b, Title, _state, cpuUnavailable: true, drmProtected: DrmProtected);
            }

            if (Controls.HasValue)
            {
                Controls.Invoke(ref b, in ctx);
            }
            else if (ShowControls)
            {
                RenderDefaultControls(ref b, selfId, controlsPlaying, effectiveMuted, progress, activeController);
            }
        }

        b.CloseBox();
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        switch (slotId)
        {
            case VideoEventSlot:
                HandleVideoSurfaceEvent(in e);
                break;

            case PlayEventSlot when e.Kind == UiEventKind.Click:
                ApplyPlayingChange(!(Playing ?? _uncontrolledPlaying), notifyDirty: true);
                break;

            case MuteEventSlot when e.Kind == UiEventKind.Click:
                ApplyMutedChange(!(Muted ?? _uncontrolledMuted), notifyDirty: true);
                break;
        }
    }

    private void EnsureSourceAndControllerState(out IVideoController activeController)
    {
        if (!_uncontrolledInitialized)
        {
            _uncontrolledInitialized = true;
            _uncontrolledPlaying = AutoPlay;
            _lastSource = Source;
        }
        else if (!string.Equals(_lastSource, Source, StringComparison.Ordinal))
        {
            _lastSource = Source;
            _state = VideoPlaybackState.Idle;
            _positionSeconds = 0.0;
            _durationSeconds = 0.0;
            _videoWidth = 0;
            _videoHeight = 0;
            if (!Playing.HasValue)
            {
                _uncontrolledPlaying = AutoPlay;
            }
        }

        if (Controller is not null)
        {
            activeController = Controller;
        }
        else
        {
            _ownedController ??= new VideoController();
            activeController = _ownedController;
        }

        if (!ReferenceEquals(_attachedController, activeController))
        {
            _attachedController?.DetachCommandWakeup(_commandWakeup);
            _attachedController = activeController;
            _attachedController.AttachCommandWakeup(_commandWakeup);
        }
    }

    private void DetachActiveController()
    {
        if (_attachedController is not null)
        {
            _attachedController.DetachCommandWakeup(_commandWakeup);
            _attachedController = null;
        }
    }

    private void DrainPendingControllerCommands(IVideoController controller)
    {
        while (controller.TryConsumePendingCommand(out VideoControlCommand cmd))
        {
            switch (cmd)
            {
                case VideoControlCommand.Play:
                    ApplyPlayingChange(true, notifyDirty: false);
                    break;
                case VideoControlCommand.Pause:
                    ApplyPlayingChange(false, notifyDirty: false);
                    break;
                case VideoControlCommand.TogglePlay:
                    ApplyPlayingChange(!(Playing ?? _uncontrolledPlaying), notifyDirty: false);
                    break;
                case VideoControlCommand.Mute:
                    ApplyMutedChange(true, notifyDirty: false);
                    break;
                case VideoControlCommand.Unmute:
                    ApplyMutedChange(false, notifyDirty: false);
                    break;
                case VideoControlCommand.ToggleMute:
                    ApplyMutedChange(!(Muted ?? _uncontrolledMuted), notifyDirty: false);
                    break;
            }
        }
    }

    private void ApplyPlayingChange(bool nextPlaying, bool notifyDirty)
    {
        if (Playing.HasValue)
        {
            if (Playing.Value != nextPlaying)
            {
                OnPlayingChanged?.Invoke(nextPlaying);
            }
        }
        else if (_uncontrolledPlaying != nextPlaying)
        {
            _uncontrolledPlaying = nextPlaying;
            OnPlayingChanged?.Invoke(nextPlaying);
            if (notifyDirty)
            {
                StateHasChanged();
            }
        }
    }

    private void ApplyMutedChange(bool nextMuted, bool notifyDirty)
    {
        if (Muted.HasValue)
        {
            if (Muted.Value != nextMuted)
            {
                OnMutedChanged?.Invoke(nextMuted);
            }
        }
        else if (_uncontrolledMuted != nextMuted)
        {
            _uncontrolledMuted = nextMuted;
            OnMutedChanged?.Invoke(nextMuted);
            if (notifyDirty)
            {
                StateHasChanged();
            }
        }
    }

    private void HandleVideoSurfaceEvent(in UiEvent e)
    {
        IVideoController? ctrl = _attachedController;
        switch (e.Kind)
        {
            case UiEventKind.VideoStateChanged:
                {
                    VideoPlaybackState nextState = e.MediaState;
                    uint nextWidth = ctrl is { VideoWidth: > 0, VideoHeight: > 0 } ? ctrl.VideoWidth : _videoWidth;
                    uint nextHeight = ctrl is { VideoWidth: > 0, VideoHeight: > 0 } ? ctrl.VideoHeight : _videoHeight;
                    double nextPos = double.IsFinite(e.MediaPositionSeconds) ? Math.Max(0.0, e.MediaPositionSeconds) : _positionSeconds;
                    double nextDur = double.IsFinite(e.MediaDurationSeconds) && e.MediaDurationSeconds > 0.0 ? e.MediaDurationSeconds : _durationSeconds;

                    bool changed = nextState != _state ||
                                   nextWidth != _videoWidth ||
                                   nextHeight != _videoHeight ||
                                   Math.Abs(nextPos - _positionSeconds) >= 0.001 ||
                                   Math.Abs(nextDur - _durationSeconds) >= 0.001;
                    _state = nextState;
                    _videoWidth = nextWidth;
                    _videoHeight = nextHeight;
                    _positionSeconds = nextPos;
                    _durationSeconds = nextDur;
                    OnStateChanged?.Invoke(_state);
                    if (changed)
                    {
                        StateHasChanged();
                    }

                    break;
                }

            case UiEventKind.VideoTimeUpdated:
                {
                    double nextPos = double.IsFinite(e.MediaPositionSeconds) ? Math.Max(0.0, e.MediaPositionSeconds) : _positionSeconds;
                    double nextDur = double.IsFinite(e.MediaDurationSeconds) ? Math.Max(0.0, e.MediaDurationSeconds) : _durationSeconds;
                    uint nextWidth = ctrl is { VideoWidth: > 0, VideoHeight: > 0 } ? ctrl.VideoWidth : _videoWidth;
                    uint nextHeight = ctrl is { VideoWidth: > 0, VideoHeight: > 0 } ? ctrl.VideoHeight : _videoHeight;

                    bool changed = nextWidth != _videoWidth ||
                                   nextHeight != _videoHeight ||
                                   Math.Abs(nextPos - _positionSeconds) >= 0.001 ||
                                   Math.Abs(nextDur - _durationSeconds) >= 0.001;
                    _positionSeconds = nextPos;
                    _durationSeconds = nextDur;
                    _videoWidth = nextWidth;
                    _videoHeight = nextHeight;
                    OnTimeUpdated?.Invoke(_positionSeconds, _durationSeconds);
                    if (changed)
                    {
                        StateHasChanged();
                    }

                    break;
                }

            case UiEventKind.VideoEnded:
                _state = VideoPlaybackState.Ended;
                if (!Loop && !Playing.HasValue && _uncontrolledPlaying)
                {
                    _uncontrolledPlaying = false;
                    OnPlayingChanged?.Invoke(false);
                }

                OnEnded?.Invoke();
                StateHasChanged();
                break;

            case UiEventKind.VideoError:
                _state = VideoPlaybackState.Error;
                OnError?.Invoke(e.MediaErrorCode);
                StateHasChanged();
                break;
        }
    }

    private static void RenderCpuFallbackSurface(scoped ref FrameBuilder b, ComponentId selfId, bool drmProtected)
    {
        Style fallbackStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = new Edges(16f, 16f, 16f, 16f),
            GapRow = 6f,
            BorderRadius = Corners.All(11f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Overflow = OverflowMode.Clip,
        };

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        Style detailStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 400,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };

        uint node = b.OpenBox(in fallbackStyle, selfId.Value, FallbackSurfaceKey);
        if (node != ElementNode.NoneIndex)
        {
            b.SetAccessibilityRole(node, selfId.Value, FallbackSurfaceKey, AccessibilityRole.Group);
            b.SetAccessibilityLabel(
                node,
                selfId.Value,
                FallbackSurfaceKey,
                drmProtected
                    ? "Protected video unavailable in CPU mode — hardware GPU required"
                    : "Video playback unavailable in CPU mode — GPU acceleration required");
        }

        if (drmProtected)
        {
            _ = b.Text(in titleStyle, "Protected Video Unavailable"u8);
            _ = b.Text(in detailStyle, "DRM playback requires hardware GPU acceleration (zero CPU readback)."u8);
        }
        else
        {
            _ = b.Text(in titleStyle, "Video Unavailable in CPU Mode"u8);
            _ = b.Text(in detailStyle, "Hardware GPU acceleration is required for live video playback."u8);
        }

        b.CloseBox();
    }

    private static void RenderDefaultOverlay(
        scoped ref FrameBuilder b,
        string title,
        VideoPlaybackState state,
        bool cpuUnavailable,
        bool drmProtected)
    {
        Style hudPillStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            Position = PositionMode.Absolute,
            Inset = new Edges(12f, float.NaN, float.NaN, 12f),
            Padding = new Edges(6f, 12f, 6f, 12f),
            Background = ColorToken.FromRgba(0, 0, 0, 153),
            BorderRadius = Corners.All(9999f),
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };

        Style stateStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 400,
            TextColor = ColorToken.FromRgba(220, 226, 238, 255),
        };

        _ = b.OpenRow(in hudPillStyle);
        _ = b.Text(in titleStyle, $"{title}");
        ReadOnlySpan<byte> statusUtf8 = cpuUnavailable
            ? (drmProtected ? "DRM Unavailable (CPU)"u8 : "Unavailable (CPU)"u8)
            : FormatStateUtf8(state);
        _ = b.Text(in stateStyle, statusUtf8);
        b.CloseRow();
    }

    private void RenderDefaultControls(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        bool playing,
        bool muted,
        float progress,
        IVideoController controller)
    {
        Style transportBarStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            Position = PositionMode.Absolute,
            Inset = new Edges(float.NaN, 12f, 12f, 12f),
            Padding = new Edges(8f, 12f, 8f, 12f),
            Background = ColorToken.FromRgba(0, 0, 0, 153),
            BorderRadius = Corners.All(8f),
            AlignItems = AlignItems.Center,
            GapColumn = 12f,
        };

        Style playBtnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            Padding = new Edges(4f, 12f, 4f, 12f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
            BorderRadius = Corners.All(6f),
            FlexShrink = 0f,
        };

        Style muteBtnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            Padding = new Edges(4f, 10f, 4f, 10f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderRadius = Corners.All(6f),
            FlexShrink = 0f,
        };

        Style primaryTextStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };

        Style secondaryTextStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        _ = b.OpenRow(in transportBarStyle);

        uint playNode = b.OpenButton(
            in playBtnStyle,
            componentId: selfId.Value,
            stableKey: PlayButtonKey,
            eventSlotId: PlayEventSlot);
        b.SetAccessibilityLabel(playNode, selfId.Value, PlayButtonKey, "Toggle Playback");
        _ = b.Text(in primaryTextStyle, playing ? "Pause"u8 : "Play"u8);
        b.CloseButton();

        uint muteNode = b.OpenButton(
            in muteBtnStyle,
            componentId: selfId.Value,
            stableKey: MuteButtonKey,
            eventSlotId: MuteEventSlot);
        b.SetAccessibilityLabel(muteNode, selfId.Value, MuteButtonKey, "Toggle Mute");
        _ = b.Text(in secondaryTextStyle, muted ? "Unmute"u8 : "Mute"u8);
        b.CloseButton();

        if (!b.TryGetChild<VideoScrubber>(selfId, ScrubberCallSiteId, 0u, out VideoScrubber? scrubber, out ComponentId scrubberId))
        {
            scrubber = new VideoScrubber();
            scrubberId = b.MountChild(selfId, ScrubberCallSiteId, 0u, scrubber);
        }

        bool scrubberChanged = false;
        if (RaviaParameterComparer.For(scrubber.Progress).HasChanged(progress, out float nextProgress))
        {
            scrubber.Progress = nextProgress;
            scrubberChanged = true;
        }

        if (RaviaParameterComparer.For(scrubber.Controller).HasChanged(controller, out IVideoController? nextController))
        {
            scrubber.Controller = nextController;
            scrubberChanged = true;
        }

        b.RenderChild(scrubber, scrubberId, scrubberChanged);

        _ = b.Text(in primaryTextStyle, $"{_positionSeconds:F1}s / {_durationSeconds:F1}s");
        b.CloseRow();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ResolveAspectRatio(uint videoWidth, uint videoHeight)
    {
        float aspect = (videoWidth > 0 && videoHeight > 0)
            ? (float)videoWidth / videoHeight
            : DefaultAspectRatio;
        return float.IsFinite(aspect) && aspect > 0.01f ? aspect : DefaultAspectRatio;
    }

    private static ReadOnlySpan<byte> FormatStateUtf8(VideoPlaybackState state) => state switch
    {
        VideoPlaybackState.Loading => "Loading..."u8,
        VideoPlaybackState.Ready => "Ready"u8,
        VideoPlaybackState.Playing => "Playing"u8,
        VideoPlaybackState.Paused => "Paused"u8,
        VideoPlaybackState.Ended => "Ended"u8,
        VideoPlaybackState.Error => "Error"u8,
        _ => "Idle"u8,
    };
}
