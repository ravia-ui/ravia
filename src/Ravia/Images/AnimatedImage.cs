namespace Ravia;

/// <summary>
/// Zero-GC declarative component for playing animated GIF, APNG, and animated WebP images with
/// explicit <see cref="IsPlaying"/> / <see cref="Loop"/> controls, viewport clip-visibility gating,
/// and <c>0.0%</c> idle CPU when paused, finished, or scrolled offscreen.
/// </summary>
/// <remarks>
/// Compiles as a standard <see cref="RaviaComponent"/> (supporting <c>Class="..."</c> via
/// <see cref="Style"/> with zero <c>Ravia.Compiler</c> changes). Plain <c>&lt;Image&gt;</c> also
/// auto-plays animated payloads while visible; use <see cref="AnimatedImage"/> when you want
/// declarative play/pause or loop controls.
/// </remarks>
public sealed class AnimatedImage : RaviaComponent
{
    private const uint ImageStableKey = 0x414E_494Du; // 'ANIM'
    private const ushort ImageEventSlot = 1;

    /// <summary>Image source (GIF, APNG, animated WebP, or static fallback).</summary>
    [Parameter]
    public ImageSource Src { get; set; }

    /// <summary>When <c>true</c> (default), advances frames on their monotonic deadlines while visible.</summary>
    [Parameter]
    public bool IsPlaying { get; set; } = true;

    /// <summary>When <c>true</c> (default), loops continuously; when <c>false</c>, plays once and stops at the final frame.</summary>
    [Parameter]
    public bool Loop { get; set; } = true;

    /// <summary>Optional image fit override (default <see cref="ImageFit.Contain"/>).</summary>
    [Parameter]
    public ImageFit Fit { get; set; } = ImageFit.Contain;

    /// <summary>Optional placeholder background color while decoding.</summary>
    [Parameter]
    public ColorToken PlaceholderBackground { get; set; }

    /// <summary>Optional accessibility alt text.</summary>
    [Parameter]
    public string? Alt { get; set; }

    /// <summary>Optional explicit <c>TestId</c> for UI automation.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional callback invoked on the UI thread when the image finishes loading.</summary>
    [Parameter]
    public Action? OnLoad { get; set; }

    /// <summary>Optional callback invoked on the UI thread if decoding fails.</summary>
    [Parameter]
    public Action? OnError { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style imgStyle = global::Ravia.Style.Default;
        Style.ApplyTo(ref imgStyle);

        ImageSource src = Src;
        if (!src.IsEmpty)
        {
            b._state.ComponentHost?.Images?.SetAnimatedPlayback(in src, IsPlaying, Loop);
        }

        ushort eventSlot = (OnLoad is not null || OnError is not null) ? ImageEventSlot : ElementNode.NoEventSlot;
        uint nodeIdx = b.Image(
            in imgStyle,
            in src,
            Fit,
            PlaceholderBackground,
            componentId: selfId.Value,
            stableKey: ImageStableKey,
            interaction: InteractionFlags.None,
            eventSlotId: eventSlot,
            altText: Alt);

        if (!string.IsNullOrEmpty(TestId))
        {
            b.SetTestId(nodeIdx, selfId.Value, ImageStableKey, TestId);
        }
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != ImageEventSlot)
        {
            return;
        }

        if (e.Kind == UiEventKind.ImageLoad)
        {
            OnLoad?.Invoke();
        }
        else if (e.Kind == UiEventKind.ImageError)
        {
            OnError?.Invoke();
        }
    }
}
