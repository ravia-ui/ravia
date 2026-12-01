namespace Ravia.Samples.M3b;

/// <summary>
/// Sample-local, zero-GC interactive video scrubber bar demonstrating custom pointer-capture
/// scrubbing against an <see cref="IVideoController"/> without per-render closure allocations.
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

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (_lastTrackNodeIndex != ElementNode.NoneIndex &&
            b.TryGetPreviousLayoutBox(_lastTrackNodeIndex, out LayoutBox prevBox) &&
            prevBox.Width > 1f)
        {
            _trackLeft = prevBox.X;
            _trackWidth = prevBox.Width;
        }

        float clamped = Math.Clamp(float.IsFinite(Progress) ? Progress : 0f, 0f, 1f);

        Style trackStyle = Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Px(10f),
            BorderRadius = Corners.All(5f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Overflow = OverflowMode.Clip,
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
        };

        Style fillStyle = Style.Default with
        {
            Width = Dimension.Percent(clamped * 100f),
            Height = Dimension.Percent(100f),
            BorderRadius = Corners.All(5f),
            Background = ColorToken.FromTheme(ThemeColorId.Accent),
        };

        _lastTrackNodeIndex = b.OpenBox(
            in trackStyle,
            componentId: selfId.Value,
            stableKey: TrackKey,
            interaction: InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Hoverable,
            eventSlotId: TrackSlotId);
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
                _dragging = true;
                SeekFromPointerX(e.PointerX);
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
