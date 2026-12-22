using System.Globalization;

namespace Ravia.Samples.M15.LaneA;

/// <summary>
/// Public-API-only Wave 8B (<c>A8b</c>) interactive canvas control with two independently measured
/// <see cref="CanvasScope"/> surfaces: a draggable marker slider (key <c>1</c>, <see cref="InteractionMode.Drag"/>)
/// and a distinct-size clickable budget telemetry surface (key <c>2</c>, <see cref="InteractionMode.Click"/>)
/// allocating <c>0 B</c> in steady state.
/// </summary>
public sealed class LaneACanvasMarkerControl : RaviaComponent
{
    /// <summary>Component-local key for the interactive <see cref="InteractionMode.Drag"/> marker canvas.</summary>
    public const uint MarkerCanvasKey = 1u;

    /// <summary>Component-local key for the distinct-size <see cref="InteractionMode.Click"/> telemetry canvas.</summary>
    public const uint TelemetryCanvasKey = 2u;

    private readonly CanvasPath _accentPath = new();
    private uint _lastMarkerStableKey = MarkerCanvasKey;
    private uint _lastTelemetryStableKey = TelemetryCanvasKey;
    private float _fraction = 0.5f;
    private float _dragStartFraction = 0.5f;
    private bool _dragging;
    private int _telemetryClicks;

    /// <summary>Current normalized marker position in <c>[0, 1]</c>.</summary>
    public float Fraction => _fraction;

    /// <summary>True while a pointer drag gesture is active on the marker canvas.</summary>
    public bool IsDragging => _dragging;

    /// <summary>Total clicks routed to the distinct-size telemetry canvas.</summary>
    public int TelemetryClicks => _telemetryClicks;

    /// <summary>Last settled width observed on the marker canvas.</summary>
    public float LastMarkerWidth { get; private set; }

    /// <summary>Last settled height observed on the marker canvas.</summary>
    public float LastMarkerHeight { get; private set; }

    /// <summary>Last emitted arena node index for the marker canvas.</summary>
    public uint LastMarkerNodeIndex { get; private set; } = ElementNode.NoneIndex;

    /// <summary>Last resolved stable key observed on the marker canvas.</summary>
    public uint LastMarkerStableKey => _lastMarkerStableKey;

    /// <summary>Last interaction snapshot captured by the marker canvas scope.</summary>
    public InteractionState LastMarkerState { get; private set; }

    /// <summary>Last settled width observed on the telemetry canvas.</summary>
    public float LastTelemetryWidth { get; private set; }

    /// <summary>Last settled height observed on the telemetry canvas.</summary>
    public float LastTelemetryHeight { get; private set; }

    /// <summary>Last emitted arena node index for the telemetry canvas.</summary>
    public uint LastTelemetryNodeIndex { get; private set; } = ElementNode.NoneIndex;

    /// <summary>Last resolved stable key observed on the telemetry canvas.</summary>
    public uint LastTelemetryStableKey => _lastTelemetryStableKey;

    /// <summary>Last remaining <see cref="CanvasBudget"/> captured inside the telemetry canvas scope.</summary>
    public CanvasBudget LastTelemetryBudget { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (b.IsInteractionSuppressed)
        {
            _dragging = false;
        }

        Style panelStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Padding = Edges.All(10f),
            GapRow = 8f,
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };

        _ = b.OpenCol(in panelStyle, b.OwnerId.Value, 10u);
        try
        {
            _ = b.Text(SectionTitleStyle(), "A8b — Scoped Interactive Canvas"u8);
            int pct = (int)MathF.Round(_fraction * 100f);
            _ = b.Text(SubtleStyle(), $"Marker={pct}% (drag={_dragging}) | Telemetry clicks={_telemetryClicks}");

            RenderMarkerCanvas(ref b, pct);
            RenderTelemetryCanvas(ref b);

            _ = b.Text(SubtleStyle(), "Drag/Left/Right adjusts marker; Esc cancels drag; click lower canvas to cycle."u8);
        }
        finally
        {
            b.CloseCol();
        }
    }

    private void RenderMarkerCanvas(scoped ref FrameBuilder b, int pct)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(340f),
            Height = Dimension.Px(74f),
            BorderRadius = Corners.All(8f),
        };

        uint nodeIndex;
        uint stableKey;
        var c = b.Canvas(in style, InteractionMode.Drag, key: MarkerCanvasKey);
        try
        {
            nodeIndex = c.NodeIndex;
            stableKey = c.StableKey;
            LastMarkerNodeIndex = nodeIndex;
            LastMarkerWidth = c.Width;
            LastMarkerHeight = c.Height;
            LastMarkerState = c.State;
            _lastMarkerStableKey = stableKey != 0u ? stableKey : MarkerCanvasKey;

            if (c.IsOpen && c.Width > 0f && c.Height > 0f)
            {
                if (c.RemainingBudget.CanFit(commands: 10u, points: 12u, gradients: 1u, utf8Bytes: 32u))
                {
                    c.PushClipRoundedRect(0f, 0f, c.Width, c.Height, 8f);
                    GradientSpec bg = GradientSpec.Linear(
                        0f,
                        ColorToken.FromTheme(ThemeColorId.Surface),
                        ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
                    c.FillRectGradient(0f, 0f, c.Width, c.Height, in bg);

                    float trackLeft = 12f;
                    float trackRight = MathF.Max(trackLeft + 1f, c.Width - 12f);
                    float midY = c.Height * 0.56f;
                    c.DrawLine(trackLeft, midY, trackRight, midY, 3f, ColorToken.FromTheme(ThemeColorId.BorderStrong));

                    float cx = trackLeft + ((trackRight - trackLeft) * _fraction);
                    c.DrawLine(trackLeft, midY, cx, midY, 3.5f, ColorToken.FromTheme(ThemeColorId.Accent));

                    _accentPath.Clear();
                    _accentPath.MoveTo(cx, 12f);
                    _accentPath.LineTo(cx + 6f, 22f);
                    _accentPath.LineTo(cx - 6f, 22f);
                    _accentPath.Close();
                    // Explicit RGBA on the rasterized vector chevron preserves the O(1) GPU ThemeSwap cached-redraw path.
                    c.FillPath(_accentPath, ColorToken.FromRgba(59, 130, 246, 255));

                    ColorToken knob = c.State.IsPressed || _dragging
                        ? ColorToken.FromTheme(ThemeColorId.Accent)
                        : c.State.IsHovered
                            ? ColorToken.FromTheme(ThemeColorId.AccentHover)
                            : ColorToken.FromTheme(ThemeColorId.TextPrimary);
                    c.DrawCircle(cx, midY, 8f, knob, ColorToken.FromTheme(ThemeColorId.Surface), 2f);

                    if (c.State.ShowFocusRing)
                    {
                        c.StrokeRect(1f, 1f, c.Width - 2f, c.Height - 2f, ColorToken.FromTheme(ThemeColorId.FocusRing), 2f, radius: 7f);
                    }

                    c.DrawText(8f, 6f, c.Width - 16f, 11f, ColorToken.FromTheme(ThemeColorId.TextSecondary), $"Marker {pct}%");
                    c.PopClip();
                }
                else if (c.RemainingBudget.CanFit(commands: 1u))
                {
                    c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Surface));
                }
            }
        }
        finally
        {
            c.Dispose();
        }

        if (nodeIndex != ElementNode.NoneIndex)
        {
            _ = b.TryAttachCursorStyle(nodeIndex, _dragging ? CursorStyle.Grabbing : CursorStyle.Grab);
            b.SetAccessibilityRole(nodeIndex, b.OwnerId.Value, stableKey, AccessibilityRole.Slider);
            b.SetAccessibilityLabel(nodeIndex, b.OwnerId.Value, stableKey, "Lane A Marker");
            Span<byte> valBuf = stackalloc byte[16];
            if (pct.TryFormat(valBuf, out int written, provider: CultureInfo.InvariantCulture) && written < valBuf.Length)
            {
                valBuf[written++] = (byte)'%';
                b.SetAccessibilityValue(nodeIndex, b.OwnerId.Value, stableKey, valBuf[..written]);
            }

            b.SetTestId(nodeIndex, b.OwnerId.Value, stableKey, "lane-a-marker-canvas");
        }
    }

    private void RenderTelemetryCanvas(scoped ref FrameBuilder b)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(308f),
            Height = Dimension.Px(92f),
            BorderRadius = Corners.All(8f),
        };

        uint nodeIndex;
        uint stableKey;
        var c = b.Canvas(in style, InteractionMode.Click, key: TelemetryCanvasKey);
        try
        {
            nodeIndex = c.NodeIndex;
            stableKey = c.StableKey;
            LastTelemetryNodeIndex = nodeIndex;
            LastTelemetryWidth = c.Width;
            LastTelemetryHeight = c.Height;
            _lastTelemetryStableKey = stableKey != 0u ? stableKey : TelemetryCanvasKey;

            if (c.IsOpen && c.Width > 0f && c.Height > 0f)
            {
                if (c.RemainingBudget.CanFit(commands: 8u, points: 5u, gradients: 1u, utf8Bytes: 72u))
                {
                    c.PushClipRoundedRect(0f, 0f, c.Width, c.Height, 8f);
                    GradientSpec panelGrad = (_telemetryClicks & 1) == 0
                        ? GradientSpec.Linear(135f, ColorToken.FromRgba(15, 23, 42, 255), ColorToken.FromRgba(30, 41, 59, 255))
                        : GradientSpec.Linear(135f, ColorToken.FromRgba(30, 27, 75, 255), ColorToken.FromRgba(15, 23, 42, 255));
                    c.FillRectGradient(0f, 0f, c.Width, c.Height, in panelGrad);

                    float waveShift = (_telemetryClicks % 4) * 6f;
                    Span<CanvasPoint> spark = stackalloc CanvasPoint[5];
                    spark[0] = new CanvasPoint(12f, 70f - waveShift);
                    spark[1] = new CanvasPoint(c.Width * 0.28f, 48f + (waveShift * 0.5f));
                    spark[2] = new CanvasPoint(c.Width * 0.52f, 64f - (waveShift * 0.4f));
                    spark[3] = new CanvasPoint(c.Width * 0.76f, 44f + (waveShift * 0.6f));
                    spark[4] = new CanvasPoint(c.Width - 14f, 56f - (waveShift * 0.5f));
                    c.DrawPolyline(spark, 2.5f, ColorToken.FromRgba(56, 189, 248, 255), roundCapsAndJoins: true);

                    CanvasBudget rem = c.RemainingBudget;
                    LastTelemetryBudget = rem;
                    c.DrawText(
                        10f,
                        8f,
                        c.Width - 20f,
                        11f,
                        ColorToken.FromRgba(248, 250, 252, 255),
                        $"Budget C:{rem.RemainingCommands} P:{rem.RemainingPoints} G:{rem.RemainingGradients}");
                    c.DrawText(
                        10f,
                        24f,
                        c.Width - 20f,
                        11f,
                        ColorToken.FromRgba(148, 163, 184, 255),
                        $"UTF8:{rem.RemainingUtf8Bytes}B | Clicks:{_telemetryClicks}");

                    if (c.State.ShowFocusRing || c.State.IsHovered)
                    {
                        ColorToken outline = c.State.ShowFocusRing
                            ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                            : ColorToken.FromRgba(56, 189, 248, 200);
                        c.StrokeRect(1f, 1f, c.Width - 2f, c.Height - 2f, outline, 2f, radius: 7f);
                    }

                    c.PopClip();
                }
                else if (c.RemainingBudget.CanFit(commands: 1u))
                {
                    LastTelemetryBudget = c.RemainingBudget;
                    c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Surface));
                }
            }
        }
        finally
        {
            c.Dispose();
        }

        if (nodeIndex != ElementNode.NoneIndex)
        {
            _ = b.TryAttachCursorStyle(nodeIndex, CursorStyle.Pointer);
            b.SetAccessibilityRole(nodeIndex, b.OwnerId.Value, stableKey, AccessibilityRole.Button);
            b.SetAccessibilityLabel(nodeIndex, b.OwnerId.Value, stableKey, "Lane A Budget Telemetry");
            b.SetTestId(nodeIndex, b.OwnerId.Value, stableKey, "lane-a-telemetry-canvas");
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.StableKey == _lastTelemetryStableKey)
        {
            if (e.Kind == UiEventKind.Click)
            {
                _telemetryClicks++;
                StateHasChanged();
            }

            return;
        }

        if (e.StableKey != _lastMarkerStableKey)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.PointerDown:
                _dragStartFraction = _fraction;
                _dragging = true;
                UpdateFromPointerX(e.PointerX);
                StateHasChanged();
                break;
            case UiEventKind.PointerMove when _dragging:
                UpdateFromPointerX(e.PointerX);
                break;
            case UiEventKind.PointerUp when _dragging:
                if (!e.IsRepeat)
                {
                    UpdateFromPointerX(e.PointerX);
                }

                _dragging = false;
                StateHasChanged();
                break;
            case UiEventKind.PointerCancel when _dragging:
                _fraction = _dragStartFraction;
                _dragging = false;
                StateHasChanged();
                break;
            case UiEventKind.KeyDown:
                KeyCode key = (KeyCode)e.KeyCode;
                if (key == KeyCode.Escape && _dragging)
                {
                    _fraction = _dragStartFraction;
                    _dragging = false;
                    StateHasChanged();
                }
                else if (key == KeyCode.Left)
                {
                    _fraction = Math.Clamp(_fraction - 0.05f, 0f, 1f);
                    StateHasChanged();
                }
                else if (key == KeyCode.Right)
                {
                    _fraction = Math.Clamp(_fraction + 0.05f, 0f, 1f);
                    StateHasChanged();
                }

                break;
        }
    }

    private void UpdateFromPointerX(float viewportX)
    {
        if (!TryGetSettledLayoutBox(out LayoutBox box, _lastMarkerStableKey) || box.Width <= 24f || !float.IsFinite(viewportX))
        {
            return;
        }

        float next = Math.Clamp((viewportX - (box.X + 12f)) / (box.Width - 24f), 0f, 1f);
        if (MathF.Abs(next - _fraction) > 1e-4f)
        {
            _fraction = next;
            StateHasChanged();
        }
    }

    private static Style SectionTitleStyle() =>
        Style.Default with { FontSize = 13f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };

    private static Style SubtleStyle() =>
        Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
}
