namespace Ravia.Video;

/// <summary>
/// Built-in zero-GC interactive timeline scrubber bar for <see cref="Video"/> and custom
/// <c>&lt;Controls Context="v"&gt;</c> templates. Supports pointer-capture drag seeking and
/// compile-time Tailwind <c>Class="..."</c> styling via <see cref="Style"/>.
/// </summary>
public sealed class VideoScrubber : RaviaComponent
{
    private const uint TrackKey = 0x5653_4352u; // 'VSCR'
    private const ushort TrackSlotId = 1;

    private uint _lastTrackNodeIndex = ElementNode.NoneIndex;
    private float _trackLeft;
    private float _trackWidth = 320f;
    private bool _dragging;

    /// <summary>Normalized playback progress in <c>[0, 1]</c>.</summary>
    [Parameter]
    public float Progress { get; set; }

    /// <summary>Imperative video controller receiving zero-GC seek requests.</summary>
    [Parameter]
    public IVideoController? Controller { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> on <c>&lt;VideoScrubber&gt;</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (_lastTrackNodeIndex != ElementNode.NoneIndex &&
            b.TryGetPreviousLayoutBox(_lastTrackNodeIndex, out LayoutBox prevBox) &&
            prevBox.Width > 1f)
        {
            _trackLeft = prevBox.X;
            _trackWidth = prevBox.Width;
        }

        bool hasDuration = Controller is { DurationSeconds: > 0.001 };
        float clamped = hasDuration && float.IsFinite(Progress) ? Math.Clamp(Progress, 0f, 1f) : 0f;

        Style trackStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Px(10f),
            BorderRadius = Corners.All(5f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Overflow = OverflowMode.Clip,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };
        Style.ApplyTo(ref trackStyle);

        Style fillStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(clamped * 100f),
            Height = Dimension.Percent(100f),
            BorderRadius = trackStyle.BorderRadius,
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
        };

        InteractionFlags interaction = hasDuration
            ? InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Hoverable
            : InteractionFlags.None;

        _lastTrackNodeIndex = b.OpenBox(
            in trackStyle,
            componentId: selfId.Value,
            stableKey: TrackKey,
            interaction: interaction,
            eventSlotId: TrackSlotId);
        // Passive layout-box tracking (NaN expected size never triggers dirtying, yet stays rebase-safe across memoized replays and Frame-1 paused clicks).
        b.RegisterLayoutSettleWaiter(selfId, _lastTrackNodeIndex, float.NaN, float.NaN);
        b.SetAccessibilityLabel(_lastTrackNodeIndex, selfId.Value, TrackKey, "Video timeline scrubber");
        _ = b.OpenBox(in fillStyle);
        b.CloseBox();
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId != TrackSlotId)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                if (Controller is { DurationSeconds: > 0.001 })
                {
                    _dragging = true;
                    SeekFromPointerX(e.PointerX);
                }

                break;

            case UiEventKind.PointerMove:
                if (_dragging)
                {
                    SeekFromPointerX(e.PointerX);
                }

                break;

            case UiEventKind.PointerUp:
                if (_dragging)
                {
                    _dragging = false;
                    SeekFromPointerX(e.PointerX);
                }

                break;
        }
    }

    private void SeekFromPointerX(float pointerX)
    {
        IVideoController? controller = Controller;
        if (TryGetSettledLayoutBox(out LayoutBox settled) && settled.Width > 1f)
        {
            _trackLeft = settled.X;
            _trackWidth = settled.Width;
        }

        if (controller is null || _trackWidth <= 1f)
        {
            return;
        }

        float fraction = Math.Clamp((pointerX - _trackLeft) / _trackWidth, 0f, 1f);
        double duration = controller.DurationSeconds;
        if (duration > 0.001)
        {
            controller.Seek(fraction * duration);
            StateHasChanged();
        }
    }
}
