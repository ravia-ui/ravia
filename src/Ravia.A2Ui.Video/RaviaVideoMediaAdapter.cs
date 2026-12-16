namespace Ravia.A2Ui.Video;

/// <summary>
/// Optional <see cref="IA2UiMediaAdapter"/> mounting Ravia's hardware-accelerated <see cref="Ravia.Video.Video"/>
/// control for A2UI v1.0 Basic Catalog <c>Video</c> components.
/// URLs have already been validated against <see cref="A2UiUrlPolicy"/> before reaching this adapter.
/// </summary>
public sealed class RaviaVideoMediaAdapter : IA2UiMediaAdapter
{
    private const uint VideoCallSiteId = 0x4132_5644u; // 'A2VD'

    /// <summary>Shared default <see cref="RaviaVideoMediaAdapter"/> instance.</summary>
    public static RaviaVideoMediaAdapter Instance { get; } = new();

    /// <summary>Whether mounted videos start playing automatically (default <c>false</c> for safe agent-generated streams).</summary>
    public bool AutoPlay { get; init; }

    /// <summary>Whether mounted videos display built-in transport controls (default <c>true</c>).</summary>
    public bool ShowControls { get; init; } = true;

    /// <inheritdoc />
    public bool TryRenderVideo(
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        string validatedUrl,
        string? title,
        in Style containerStyle)
    {
        if (string.IsNullOrWhiteSpace(validatedUrl))
        {
            return false;
        }

        if (!b.TryGetChild(ownerId, VideoCallSiteId, stableKey, out global::Ravia.Video.Video? video, out ComponentId childId))
        {
            video = new global::Ravia.Video.Video
            {
                AutoPlay = AutoPlay,
                ShowControls = ShowControls,
                Loop = false,
            };
            childId = b.MountChild(ownerId, VideoCallSiteId, stableKey, video);
        }

        bool changed = !string.Equals(video.Source, validatedUrl, StringComparison.Ordinal) ||
                       !string.Equals(video.Title, title, StringComparison.Ordinal) ||
                       video.ShowControls != ShowControls;

        if (changed)
        {
            video.Source = validatedUrl;
            video.Title = title;
            video.ShowControls = ShowControls;
        }

        Style wrapper = global::Ravia.Style.Default with
        {
            Width = containerStyle.Width,
            MinHeight = containerStyle.MinHeight,
            FlexGrow = containerStyle.FlexGrow,
        };
        uint wrapperIdx = b.OpenBox(in wrapper, ownerId.Value, stableKey);
        b.SetAccessibilityRole(wrapperIdx, ownerId.Value, stableKey, AccessibilityRole.Group);
        b.SetAccessibilityLabel(wrapperIdx, ownerId.Value, stableKey, string.IsNullOrEmpty(title) ? "Video player" : title);
        b.RenderChild(video, childId, paramsChanged: changed);
        b.CloseBox();
        return true;
    }

    /// <inheritdoc />
    public bool TryRenderAudio(
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        string validatedUrl,
        string? description,
        in Style containerStyle)
    {
        _ = b;
        _ = ownerId;
        _ = stableKey;
        _ = validatedUrl;
        _ = description;
        _ = containerStyle;
        return false;
    }
}

/// <summary>
/// Convenience extensions attaching <see cref="RaviaVideoMediaAdapter"/> to <see cref="A2UiSurfaceOptions"/>.
/// </summary>
public static class A2UiSurfaceOptionsVideoExtensions
{
    /// <summary>Configures <paramref name="options"/> to render A2UI <c>Video</c> components using <c>Ravia.Video</c>.</summary>
    public static A2UiSurfaceOptions UseRaviaVideo(
        this A2UiSurfaceOptions options,
        bool autoPlay = false,
        bool showControls = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.MediaAdapter = new RaviaVideoMediaAdapter
        {
            AutoPlay = autoPlay,
            ShowControls = showControls,
        };
        return options;
    }
}
