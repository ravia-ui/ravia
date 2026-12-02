namespace Ravia.Video;

/// <summary>
/// Zero-GC, value-type template context passed by <c>in</c> reference into <see cref="Video.Controls"/>
/// and <see cref="Video.Overlay"/> <see cref="RenderFragment{TContext}"/> slots.
/// </summary>
public readonly struct VideoControlsContext
{
    /// <summary>True when playback is currently active.</summary>
    public bool Playing { get; }

    /// <summary>True when audio output is currently muted.</summary>
    public bool Muted { get; }

    /// <summary>True when hardware DRM underlay mode is enabled.</summary>
    public bool DrmProtected { get; }

    /// <summary>Current playback lifecycle state.</summary>
    public VideoPlaybackState State { get; }

    /// <summary>Current playback position in seconds.</summary>
    public double PositionSeconds { get; }

    /// <summary>Total media duration in seconds (<c>0</c> until metadata loads).</summary>
    public double DurationSeconds { get; }

    /// <summary>Normalized playback progress in <c>[0, 1]</c>.</summary>
    public float Progress { get; }

    /// <summary>Natural pixel width of the loaded video (<c>0</c> before metadata arrives).</summary>
    public uint VideoWidth { get; }

    /// <summary>Natural pixel height of the loaded video (<c>0</c> before metadata arrives).</summary>
    public uint VideoHeight { get; }

    /// <summary>Active imperative controller (caller-provided or owned by <see cref="Video"/>).</summary>
    public IVideoController Controller { get; }

    /// <summary>
    /// Blittable zero-GC command toggling playback (<c>OnClick="@v.TogglePlay"</c>).
    /// Honors both uncontrolled and controlled (<c>Playing</c> + <c>OnPlayingChanged</c>) modes.
    /// </summary>
    public UiCommand TogglePlay { get; }

    /// <summary>
    /// Blittable zero-GC command toggling audio mute (<c>OnClick="@v.ToggleMute"</c>).
    /// Honors both uncontrolled and controlled (<c>Muted</c> + <c>OnMutedChanged</c>) modes.
    /// </summary>
    public UiCommand ToggleMute { get; }

    /// <summary>Creates a <see cref="VideoControlsContext"/> snapshot for the current frame.</summary>
    public VideoControlsContext(
        bool playing,
        bool muted,
        bool drmProtected,
        VideoPlaybackState state,
        double positionSeconds,
        double durationSeconds,
        float progress,
        uint videoWidth,
        uint videoHeight,
        IVideoController controller,
        UiCommand togglePlay,
        UiCommand toggleMute)
    {
        Playing = playing;
        Muted = muted;
        DrmProtected = drmProtected;
        State = state;
        PositionSeconds = positionSeconds;
        DurationSeconds = durationSeconds;
        Progress = progress;
        VideoWidth = videoWidth;
        VideoHeight = videoHeight;
        Controller = controller;
        TogglePlay = togglePlay;
        ToggleMute = toggleMute;
    }
}
