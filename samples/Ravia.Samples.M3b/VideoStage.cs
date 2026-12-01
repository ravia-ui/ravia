using System.Runtime.CompilerServices;

namespace Ravia.Samples.M3b;

/// <summary>
/// Callback delegate receiving <c>&lt;Video&gt;</c> lifecycle and time events with zero boxing.
/// </summary>
public delegate void VideoEventCallback(in UiEvent e);

/// <summary>
/// Zero-GC aspect-locked video viewport stage for M3b.
/// Computes the exact frame rectangle matching the loaded video's aspect ratio inside the
/// available viewport so the frame never stretches past the video's aspect ratio on horizontal
/// or vertical window resizes and the video always fills the frame edge-to-edge.
/// </summary>
public sealed class VideoStage : RaviaComponent
{
    private const uint VideoKey = 0x5653_5447u; // 'VSTG'
    private const uint PlayButtonKey = 0x5653_504Cu; // 'VSPL'
    private const uint MuteButtonKey = 0x5653_4D54u; // 'VSMT'
    private const uint ScrubberCallSiteId = 1u;

    private const ushort VideoEventSlot = 1;
    private const ushort PlayEventSlot = 2;
    private const ushort MuteEventSlot = 3;

    // Matches App.ravia outer layout: p-4 (16px x 2 = 32px) + header h-11 (44px) + gap-3 (12px).
    private const float HorizontalChromePx = 32f;
    private const float VerticalChromePx = 88f;
    private const float FrameBorderPx = 1f;
    private const float DefaultAspectRatio = 16f / 9f;

    /// <summary>Active media source path or URI.</summary>
    [Parameter]
    public string? Source { get; set; }

    /// <summary>Imperative playback controller bound to the video player.</summary>
    [Parameter]
    public IVideoController? Controller { get; set; }

    /// <summary>Whether playback is active.</summary>
    [Parameter]
    public bool Playing { get; set; }

    /// <summary>Whether audio output is muted.</summary>
    [Parameter]
    public bool Muted { get; set; }

    /// <summary>Whether DRM underlay mode is enabled.</summary>
    [Parameter]
    public bool DrmProtected { get; set; }

    /// <summary>Natural pixel width of the loaded video (<c>0</c> before metadata arrives).</summary>
    [Parameter]
    public uint VideoWidth { get; set; }

    /// <summary>Natural pixel height of the loaded video (<c>0</c> before metadata arrives).</summary>
    [Parameter]
    public uint VideoHeight { get; set; }

    /// <summary>HUD label describing the active video source.</summary>
    [Parameter]
    public string? ModeLabel { get; set; }

    /// <summary>HUD label describing the current playback state.</summary>
    [Parameter]
    public string? StateLabel { get; set; }

    /// <summary>Current playback position in seconds.</summary>
    [Parameter]
    public double PositionSeconds { get; set; }

    /// <summary>Total media duration in seconds.</summary>
    [Parameter]
    public double DurationSeconds { get; set; }

    /// <summary>Normalized playback progress in <c>[0, 1]</c>.</summary>
    [Parameter]
    public float Progress { get; set; }

    /// <summary>Cached callback invoked when the Play/Pause button is clicked.</summary>
    [Parameter]
    public Action? OnTogglePlay { get; set; }

    /// <summary>Cached callback invoked when the Mute/Unmute button is clicked.</summary>
    [Parameter]
    public Action? OnToggleMute { get; set; }

    /// <summary>Cached callback invoked for <c>&lt;Video&gt;</c> state, time, ended, and error events.</summary>
    [Parameter]
    public VideoEventCallback? OnVideoEvent { get; set; }

    /// <summary>
    /// Computes the exact bordered frame size (<paramref name="frameWidth"/> x <paramref name="frameHeight"/>)
    /// that fits inside (<paramref name="availableWidth"/>, <paramref name="availableHeight"/>) while locking
    /// the inner content box strictly to <paramref name="videoWidth"/> / <paramref name="videoHeight"/>.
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
        float aspect = (videoWidth > 0 && videoHeight > 0)
            ? (float)videoWidth / videoHeight
            : DefaultAspectRatio;
        if (!float.IsFinite(aspect) || aspect <= 0.01f)
        {
            aspect = DefaultAspectRatio;
        }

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
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float availW = MathF.Max(1f, b.ViewportWidth - HorizontalChromePx);
        float availH = MathF.Max(1f, b.ViewportHeight - VerticalChromePx);
        ComputeAspectFittedFrame(availW, availH, VideoWidth, VideoHeight, FrameBorderPx, out float frameW, out float frameH);

        Style stageStyle = Style.Default with
        {
            FlexGrow = 1f,
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(0f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
        };

        Style frameStyle = Style.Default with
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

        Style videoStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            BorderRadius = Corners.All(11f),
            Overflow = OverflowMode.Clip,
            ImageFit = ImageFit.Cover,
        };

        var videoProps = new VideoProps(
            source: Source,
            controller: Controller,
            playing: Playing,
            muted: Muted,
            loop: true,
            drmProtected: DrmProtected);

        Style hudPillStyle = Style.Default with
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

        Style hudModeTextStyle = Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };

        Style hudStateTextStyle = Style.Default with
        {
            FontSize = 12f,
            FontWeight = 400,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };

        Style transportBarStyle = Style.Default with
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

        Style primaryBtnTextStyle = Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };

        Style secondaryBtnTextStyle = Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        _ = b.OpenBox(in stageStyle);
        _ = b.OpenBox(in frameStyle);

        _ = b.OpenVideo(
            in videoStyle,
            in videoProps,
            componentId: selfId.Value,
            stableKey: VideoKey,
            interaction: InteractionFlags.None,
            eventSlotId: VideoEventSlot,
            ariaLabel: "Video Player Surface");
        b.CloseVideo();

        // Top-left status pill
        _ = b.OpenRow(in hudPillStyle);
        _ = b.Text(in hudModeTextStyle, $"{ModeLabel ?? string.Empty}");
        _ = b.Text(in hudStateTextStyle, $"{StateLabel ?? string.Empty}");
        b.CloseRow();

        // Bottom transport bar
        _ = b.OpenRow(in transportBarStyle);

        uint playNode = b.OpenButton(
            in playBtnStyle,
            componentId: selfId.Value,
            stableKey: PlayButtonKey,
            eventSlotId: PlayEventSlot);
        b.SetAccessibilityLabel(playNode, selfId.Value, PlayButtonKey, "Toggle Playback");
        _ = b.Text(in primaryBtnTextStyle, Playing ? "Pause"u8 : "Play"u8);
        b.CloseButton();

        uint muteNode = b.OpenButton(
            in muteBtnStyle,
            componentId: selfId.Value,
            stableKey: MuteButtonKey,
            eventSlotId: MuteEventSlot);
        b.SetAccessibilityLabel(muteNode, selfId.Value, MuteButtonKey, "Toggle Mute");
        _ = b.Text(in secondaryBtnTextStyle, Muted ? "Unmute"u8 : "Mute"u8);
        b.CloseButton();

        if (!b.TryGetChild<VideoScrubber>(selfId, ScrubberCallSiteId, 0u, out VideoScrubber? scrubber, out ComponentId scrubberId))
        {
            scrubber = new VideoScrubber();
            scrubberId = b.MountChild(selfId, ScrubberCallSiteId, 0u, scrubber);
        }

        bool scrubberChanged = false;
        if (RaviaParameterComparer.For(scrubber.Progress).HasChanged(Progress, out float nextProgress))
        {
            scrubber.Progress = nextProgress;
            scrubberChanged = true;
        }

        if (RaviaParameterComparer.For(scrubber.Controller).HasChanged(Controller, out IVideoController? nextController))
        {
            scrubber.Controller = nextController;
            scrubberChanged = true;
        }

        b.RenderChild(scrubber, scrubberId, scrubberChanged);

        _ = b.Text(in primaryBtnTextStyle, $"{PositionSeconds:F1}s / {DurationSeconds:F1}s");
        b.CloseRow();

        b.CloseBox();
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        switch (slotId)
        {
            case VideoEventSlot:
                OnVideoEvent?.Invoke(in e);
                break;

            case PlayEventSlot when e.Kind == UiEventKind.Click:
                OnTogglePlay?.Invoke();
                break;

            case MuteEventSlot when e.Kind == UiEventKind.Click:
                OnToggleMute?.Invoke();
                break;
        }
    }
}
