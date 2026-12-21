using System.Globalization;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// True non-friend external consumer verification suite (<c>Ravia.Compiler.Tests</c> has zero
/// <c>InternalsVisibleTo</c> on <c>Ravia</c> and no <c>Ravia.Gpu</c> reference) proving
/// <c>A8b-MF5</c> (M16 Probe #5 custom draggable canvas control + <see cref="CanvasBudget"/> exact-fit /
/// one-short across all 4 resources), <c>A8b-MF6</c> (preflight &amp; atomic post-rejection fallback on
/// <see cref="CanvasScope.DrawPolyline"/>, <see cref="CanvasScope.FillPath(CanvasPath, ColorToken, CanvasFillRule, float, CanvasBlendMode)"/>,
/// dual-gradient <see cref="CanvasScope.DrawPath(CanvasPath, in GradientSpec, in GradientSpec, ColorToken, ColorToken, float, CanvasFillRule, CanvasLineCap, CanvasLineJoin, float, float, float, float, float, CanvasBlendMode)"/>,
/// <see cref="CanvasScope.FillRectGradient"/>, <see cref="CanvasScope.DrawText(float, float, float, float, ColorToken, ReadOnlySpan{byte}, ushort, ushort, bool, TextAlign, bool, float, float, float, bool, CanvasBlendMode)"/>,
/// and <see cref="CanvasScope.PushClipRect"/> plus empty-vs-failed open distinction), and <c>A8b-MF8</c> (<c>0 B</c> GC).
/// </summary>
public sealed class LaneAM15NonFriendCanvasTests
{
    private sealed class PublicOnlyDraggableMarker : RaviaComponent
    {
        public const uint MarkerKey = 1u;

        private readonly CanvasPath _accentPath = new();
        private uint _lastStableKey = MarkerKey;
        private float _fraction = 0.5f;
        private float _dragStartFraction = 0.5f;
        private bool _dragging;

        public float Fraction => _fraction;
        public bool IsDragging => _dragging;
        public uint LastNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint LastStableKey => _lastStableKey;
        public float LastWidth { get; private set; }
        public float LastHeight { get; private set; }
        public InteractionState LastState { get; private set; }
        public CanvasBudget LastPreDrawBudget { get; private set; }
        public CanvasBudget LastPostDrawBudget { get; private set; }
        public bool LastTruncated { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Padding = Edges.All(12f), GapRow = 8f };
            _ = b.OpenCol(in root, b.OwnerId.Value, 10u);
            try
            {
                Style style = Style.Default with
                {
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(64f),
                    BorderRadius = Corners.All(8f),
                };

                uint nodeIndex;
                uint stableKey;
                var c = b.Canvas(in style, InteractionMode.Drag, key: MarkerKey);
                try
                {
                    nodeIndex = c.NodeIndex;
                    stableKey = c.StableKey;
                    LastNodeIndex = nodeIndex;
                    _lastStableKey = stableKey != 0u ? stableKey : MarkerKey;
                    LastWidth = c.Width;
                    LastHeight = c.Height;
                    LastState = c.State;
                    LastPreDrawBudget = c.RemainingBudget;

                    if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                    {
                        if (c.RemainingBudget.CanFit(commands: 9u, points: 12u, gradients: 1u, utf8Bytes: 24u))
                        {
                            c.PushClipRoundedRect(0f, 0f, c.Width, c.Height, 8f);
                            GradientSpec bg = GradientSpec.Linear(
                                0f,
                                ColorToken.FromTheme(ThemeColorId.Surface),
                                ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
                            c.FillRectGradient(0f, 0f, c.Width, c.Height, in bg);
                            c.DrawLine(12f, c.Height * 0.5f, c.Width - 12f, c.Height * 0.5f, 3f, ColorToken.FromTheme(ThemeColorId.BorderStrong));
                            float cx = 12f + ((c.Width - 24f) * _fraction);
                            _accentPath.Clear();
                            _accentPath.MoveTo(cx, 10f);
                            _accentPath.LineTo(cx + 6f, 18f);
                            _accentPath.LineTo(cx - 6f, 18f);
                            _accentPath.Close();
                            c.FillPath(_accentPath, ColorToken.FromTheme(ThemeColorId.Accent));
                            ColorToken knob = c.State.IsPressed || _dragging
                                ? ColorToken.FromTheme(ThemeColorId.Accent)
                                : ColorToken.FromTheme(ThemeColorId.TextPrimary);
                            c.DrawCircle(cx, c.Height * 0.5f, 8f, knob);
                            if (c.State.ShowFocusRing)
                            {
                                c.StrokeRect(1f, 1f, c.Width - 2f, c.Height - 2f, ColorToken.FromTheme(ThemeColorId.FocusRing), 2f, radius: 7f);
                            }

                            c.DrawText(8f, 6f, c.Width - 16f, 11f, ColorToken.FromTheme(ThemeColorId.TextSecondary), $"{(int)MathF.Round(_fraction * 100f)}%");
                            c.PopClip();
                        }
                        else if (c.RemainingBudget.CanFit(commands: 1u))
                        {
                            c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Surface));
                        }
                    }

                    LastPostDrawBudget = c.RemainingBudget;
                    LastTruncated = c.Truncated;
                }
                finally
                {
                    c.Dispose();
                }

                if (nodeIndex != ElementNode.NoneIndex)
                {
                    _ = b.TryAttachCursorStyle(nodeIndex, _dragging ? CursorStyle.Grabbing : CursorStyle.Grab);
                    b.SetAccessibilityRole(nodeIndex, b.OwnerId.Value, stableKey, AccessibilityRole.Slider);
                    b.SetAccessibilityLabel(nodeIndex, b.OwnerId.Value, stableKey, "External Marker");
                    Span<byte> valBuf = stackalloc byte[16];
                    int pct = (int)MathF.Round(_fraction * 100f);
                    if (pct.TryFormat(valBuf, out int written, provider: CultureInfo.InvariantCulture) && written < valBuf.Length)
                    {
                        valBuf[written++] = (byte)'%';
                        b.SetAccessibilityValue(nodeIndex, b.OwnerId.Value, stableKey, valBuf[..written]);
                    }

                    b.SetTestId(nodeIndex, b.OwnerId.Value, stableKey, "non-friend-marker");
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey != _lastStableKey)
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
                    UpdateFromPointerX(e.PointerX);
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
            if (!TryGetSettledLayoutBox(out LayoutBox box, _lastStableKey) || box.Width <= 24f || !float.IsFinite(viewportX))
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
    }

    private enum BudgetScenario
    {
        ExactFitAllFour,
        PreflightFallback,
        AtomicPolylineFallback,
        AtomicFillPathFallback,
        AtomicDualGradientPathFallback,
        AtomicGradientRectFallback,
        AtomicDrawTextFallback,
        AtomicPushClipRectFallback,
        EmptyVsFailedOpen,
    }

    private sealed class BudgetScenarioComponent : RaviaComponent
    {
        private readonly CanvasPath _bigPath = new();
        private readonly CanvasPath _smallPath = new();
        private readonly CanvasPoint[] _chunk64 = new CanvasPoint[64];
        private readonly byte[] _utf8Chunk = new byte[4096];

        public BudgetScenario Scenario { get; set; }
        public bool Passed { get; private set; }
        public string FailureDetail { get; private set; } = string.Empty;
        public uint SiblingNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public BudgetScenarioComponent()
        {
            for (int i = 0; i < _chunk64.Length; i++)
            {
                _chunk64[i] = new CanvasPoint(i, i);
            }

            Array.Fill(_utf8Chunk, (byte)'A');

            _smallPath.MoveTo(0f, 0f);
            _smallPath.LineTo(10f, 0f);
            _smallPath.Close(); // 5 packets (MoveTo=2, LineTo=2, Close=1)

            _bigPath.MoveTo(0f, 0f);
            _bigPath.LineTo(10f, 0f);
            _bigPath.LineTo(10f, 10f);
            _bigPath.LineTo(0f, 10f);
            _bigPath.Close(); // 9 packets
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            Passed = false;
            FailureDetail = string.Empty;
            SiblingNodeIndex = ElementNode.NoneIndex;

            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 100u);
            try
            {
                switch (Scenario)
                {
                    case BudgetScenario.ExactFitAllFour:
                        RunExactFitAllFour(ref b);
                        break;
                    case BudgetScenario.PreflightFallback:
                        RunPreflightFallback(ref b);
                        break;
                    case BudgetScenario.AtomicPolylineFallback:
                        RunAtomicPolylineFallback(ref b);
                        break;
                    case BudgetScenario.AtomicFillPathFallback:
                        RunAtomicFillPathFallback(ref b);
                        break;
                    case BudgetScenario.AtomicDualGradientPathFallback:
                        RunAtomicDualGradientPathFallback(ref b);
                        break;
                    case BudgetScenario.AtomicGradientRectFallback:
                        RunAtomicGradientRectFallback(ref b);
                        break;
                    case BudgetScenario.AtomicDrawTextFallback:
                        RunAtomicDrawTextFallback(ref b);
                        break;
                    case BudgetScenario.AtomicPushClipRectFallback:
                        RunAtomicPushClipRectFallback(ref b);
                        break;
                    case BudgetScenario.EmptyVsFailedOpen:
                        RunEmptyVsFailedOpen(ref b);
                        break;
                }

                // Following sibling must always render cleanly after every scenario.
                SiblingNodeIndex = b.Text(Style.Default, "following-sibling"u8);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private void RunExactFitAllFour(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromRgba(255, 0, 0, 255), ColorToken.FromRgba(0, 0, 255, 255));
            Style canvasStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

            // Earlier siblings consume UTF-8 (20 B) and 1 gradient before our CanvasScope opens.
            uint textIdx = b.Text(Style.Default, "Earlier sibling text"u8);
            uint gradBox = b.Box(Style.Default);
            if (textIdx == ElementNode.NoneIndex || !b.TryAttachGradient(gradBox, in grad))
            {
                FailureDetail = "Earlier sibling setup failed.";
                return;
            }

            CanvasBudget pre = b.RemainingCanvasBudget;
            if (pre.RemainingCommands != FrameArena.MaxCanvasCommands ||
                pre.RemainingPoints != FrameArena.MaxCanvasPoints ||
                pre.RemainingGradients != FrameArena.MaxGradients - 1u ||
                pre.RemainingUtf8Bytes != FrameArena.Utf8CapacityBytes - 20u)
            {
                FailureDetail = $"Unexpected pre-canvas budget: {pre.RemainingCommands}/{pre.RemainingPoints}/{pre.RemainingGradients}/{pre.RemainingUtf8Bytes}";
                return;
            }

            // 1. Gradients exact-fit & one-short.
            var cGrad = b.Canvas(in canvasStyle, InteractionMode.None, key: 1u);
            try
            {
                if (cGrad.RemainingBudget != pre)
                {
                    FailureDetail = "Initial CanvasScope budget did not match FrameBuilder.RemainingCanvasBudget.";
                    return;
                }

                while (cGrad.RemainingBudget.RemainingGradients > 1u)
                {
                    cGrad.FillRectGradient(0f, 0f, 8f, 8f, in grad);
                }

                if (!cGrad.RemainingBudget.CanFit(commands: 1u, gradients: 1u) ||
                    cGrad.RemainingBudget.CanFit(commands: 1u, gradients: 2u))
                {
                    FailureDetail = "Gradient exact-fit/one-short mismatch.";
                    return;
                }

                cGrad.FillRectGradient(0f, 0f, 8f, 8f, in grad);
                if (cGrad.RemainingBudget.RemainingGradients != 0u || cGrad.Truncated)
                {
                    FailureDetail = "Gradient exact-fit draw unexpectedly truncated.";
                    return;
                }
            }
            finally
            {
                cGrad.Dispose();
            }

            // 2. Points exact-fit & one-short.
            var cPts = b.Canvas(in canvasStyle, InteractionMode.None, key: 2u);
            try
            {
                while (cPts.RemainingBudget.RemainingPoints > 64u)
                {
                    cPts.DrawPolyline(_chunk64, 1f, white);
                }

                uint remPts = cPts.RemainingBudget.RemainingPoints;
                if (remPts != 64u)
                {
                    FailureDetail = $"Expected 64 remaining points, got {remPts}.";
                    return;
                }

                // Consume 62 points -> 2 left.
                cPts.DrawPolyline(_chunk64.AsSpan(0, 62), 1f, white);
                if (!cPts.RemainingBudget.CanFit(commands: 1u, points: 2u) ||
                    cPts.RemainingBudget.CanFit(commands: 1u, points: 3u))
                {
                    FailureDetail = "Points exact-fit/one-short mismatch.";
                    return;
                }

                cPts.DrawPolyline(_chunk64.AsSpan(0, 2), 1f, white);
                if (cPts.RemainingBudget.RemainingPoints != 0u || cPts.Truncated)
                {
                    FailureDetail = "Points exact-fit draw unexpectedly truncated.";
                    return;
                }
            }
            finally
            {
                cPts.Dispose();
            }

            // 3. UTF-8 exact-fit & one-short (leaving room for following-sibling text outside!).
            var cUtf8 = b.Canvas(in canvasStyle, InteractionMode.None, key: 3u);
            try
            {
                while (cUtf8.RemainingBudget.RemainingUtf8Bytes > 4096u + 64u)
                {
                    cUtf8.DrawText(0f, 0f, 100f, 12f, white, _utf8Chunk);
                }

                uint remUtf8 = cUtf8.RemainingBudget.RemainingUtf8Bytes;
                if (!cUtf8.RemainingBudget.CanFit(commands: 1u, utf8Bytes: remUtf8) ||
                    cUtf8.RemainingBudget.CanFit(commands: 1u, utf8Bytes: remUtf8 + 1u))
                {
                    FailureDetail = "UTF-8 exact-fit/one-short mismatch.";
                    return;
                }

                // Consume all but 32 bytes so following-sibling text ("following-sibling", 17 B) still fits.
                uint toWrite = remUtf8 - 32u;
                cUtf8.DrawText(0f, 0f, 100f, 12f, white, _utf8Chunk.AsSpan(0, (int)toWrite));
                if (cUtf8.RemainingBudget.RemainingUtf8Bytes != 32u || cUtf8.Truncated)
                {
                    FailureDetail = "UTF-8 partial exact draw mismatch.";
                    return;
                }
            }
            finally
            {
                cUtf8.Dispose();
            }

            // 4. Commands exact-fit & one-short.
            var cCmd = b.Canvas(in canvasStyle, InteractionMode.None, key: 4u);
            try
            {
                while (cCmd.RemainingBudget.RemainingCommands > 1u)
                {
                    cCmd.FillRect(0f, 0f, 4f, 4f, white);
                }

                if (!cCmd.RemainingBudget.CanFit(commands: 1u) ||
                    cCmd.RemainingBudget.CanFit(commands: 2u))
                {
                    FailureDetail = "Commands exact-fit/one-short mismatch.";
                    return;
                }

                cCmd.FillRect(0f, 0f, 4f, 4f, white);
                if (cCmd.RemainingBudget.RemainingCommands != 0u || cCmd.Truncated)
                {
                    FailureDetail = "Commands exact-fit draw unexpectedly truncated.";
                    return;
                }
            }
            finally
            {
                cCmd.Dispose();
            }

            Passed = true;
        }

        private void RunPreflightFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            GradientSpec grad = GradientSpec.Linear(45f, white, ColorToken.FromRgba(0, 0, 255, 255));
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                while (c.RemainingBudget.RemainingGradients > 1u)
                {
                    c.FillRectGradient(0f, 0f, 4f, 4f, in grad);
                }

                // Requesting 2 gradients fails CanFit preflight without truncating -> draw 1-gradient fallback.
                if (!c.RemainingBudget.CanFit(commands: 1u, gradients: 2u) &&
                    c.RemainingBudget.CanFit(commands: 1u, gradients: 1u))
                {
                    c.FillRectGradient(0f, 0f, 10f, 10f, in grad);
                }

                Passed = !c.Truncated && c.RemainingBudget.RemainingGradients == 0u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicPolylineFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                // Leave exactly 4 points remaining (127 * 64 = 8128, + 60 = 8188 -> 4 points left).
                for (int i = 0; i < 127; i++)
                {
                    c.DrawPolyline(_chunk64, 1f, white);
                }

                c.DrawPolyline(_chunk64.AsSpan(0, 60), 1f, white);
                uint remBefore = c.RemainingBudget.RemainingPoints;
                uint cmdsBefore = c.EmittedCommandCount;

                // Oversized 5-point polyline MUST reject atomically without touching points!
                c.DrawPolyline(_chunk64.AsSpan(0, 5), 1f, white);
                if (!c.Truncated || c.RemainingBudget.RemainingPoints != remBefore || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = $"Polyline not atomic: trunc={c.Truncated} rem={c.RemainingBudget.RemainingPoints} (was {remBefore})";
                    return;
                }

                // Smaller 4-point fallback MUST succeed!
                c.DrawPolyline(_chunk64.AsSpan(0, 4), 1f, white);
                Passed = c.RemainingBudget.RemainingPoints == 0u && c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicFillPathFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                // Leave 6 points remaining (8192 - 6 = 8186 = 127*64 + 58).
                for (int i = 0; i < 127; i++)
                {
                    c.DrawPolyline(_chunk64, 1f, white);
                }

                c.DrawPolyline(_chunk64.AsSpan(0, 58), 1f, white);
                uint remBefore = c.RemainingBudget.RemainingPoints;
                uint cmdsBefore = c.EmittedCommandCount;

                // _bigPath needs 9 packets > 6 -> rejected atomically.
                c.FillPath(_bigPath, white);
                if (!c.Truncated || c.RemainingBudget.RemainingPoints != remBefore || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = "FillPath rejection was not atomic.";
                    return;
                }

                // _smallPath needs 5 packets <= 6 -> succeeds!
                c.FillPath(_smallPath, white);
                Passed = c.RemainingBudget.RemainingPoints == remBefore - (uint)_smallPath.PacketCount &&
                         c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicDualGradientPathFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            GradientSpec g1 = GradientSpec.Linear(0f, white, ColorToken.FromRgba(0, 0, 255, 255));
            GradientSpec g2 = GradientSpec.Linear(90f, ColorToken.FromRgba(0, 255, 0, 255), white);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                while (c.RemainingBudget.RemainingGradients > 1u)
                {
                    c.FillRectGradient(0f, 0f, 4f, 4f, in g1);
                }

                uint ptsBefore = c.RemainingBudget.RemainingPoints;
                uint cmdsBefore = c.EmittedCommandCount;

                // Dual-gradient DrawPath requires 2 gradients while RemainingGradients == 1 -> atomic rejection!
                c.DrawPath(_smallPath, in g1, in g2, strokeWidth: 2f);
                if (!c.Truncated ||
                    c.RemainingBudget.RemainingGradients != 1u ||
                    c.RemainingBudget.RemainingPoints != ptsBefore ||
                    c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = "Dual-gradient DrawPath did not reject atomically.";
                    return;
                }

                // Single-gradient FillPath fallback uses that 1 remaining gradient!
                c.FillPath(_smallPath, in g1);
                Passed = c.RemainingBudget.RemainingGradients == 0u && c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicGradientRectFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            GradientSpec g1 = GradientSpec.Linear(0f, white, ColorToken.FromRgba(0, 0, 255, 255));
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                while (c.RemainingBudget.RemainingGradients > 0u)
                {
                    c.FillRectGradient(0f, 0f, 4f, 4f, in g1);
                }

                uint cmdsBefore = c.EmittedCommandCount;
                c.FillRectGradient(0f, 0f, 10f, 10f, in g1);
                if (!c.Truncated || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = "FillRectGradient overflow did not reject atomically.";
                    return;
                }

                // Solid FillRect fallback succeeds cleanly.
                c.FillRect(0f, 0f, 10f, 10f, white);
                Passed = c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicDrawTextFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                while (c.RemainingBudget.RemainingUtf8Bytes > 4096u + 48u)
                {
                    c.DrawText(0f, 0f, 100f, 12f, white, _utf8Chunk);
                }

                // Leave 40 bytes remaining so 17-byte following-sibling still fits after a 16-byte fallback!
                uint rem = c.RemainingBudget.RemainingUtf8Bytes;
                if (rem > 40u)
                {
                    c.DrawText(0f, 0f, 100f, 12f, white, _utf8Chunk.AsSpan(0, (int)(rem - 40u)));
                }

                uint utf8Before = c.RemainingBudget.RemainingUtf8Bytes;
                uint cmdsBefore = c.EmittedCommandCount;

                // Oversized span DrawText (> 40 bytes) rejects atomically.
                c.DrawText(0f, 0f, 100f, 12f, white, _utf8Chunk.AsSpan(0, (int)utf8Before + 1));
                if (!c.Truncated || c.RemainingBudget.RemainingUtf8Bytes != utf8Before || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = "DrawText(span) overflow did not reject atomically.";
                    return;
                }

                // Oversized interpolated DrawText (> 40 bytes) also rejects atomically without consuming UTF-8.
                string longTail = "01234567890123456789012345678901234567890123456789";
                c.DrawText(0f, 0f, 100f, 12f, white, $"{longTail}");
                if (c.RemainingBudget.RemainingUtf8Bytes != utf8Before || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = "DrawText(interpolated) overflow did not reject atomically.";
                    return;
                }

                // Smaller fallback DrawText (8 bytes) fits and leaves >= 32 bytes for following sibling.
                c.DrawText(0f, 0f, 100f, 12f, white, "Fallback"u8);
                Passed = c.RemainingBudget.RemainingUtf8Bytes == utf8Before - 8u && c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunAtomicPushClipRectFallback(scoped ref FrameBuilder b)
        {
            ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            var c = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                while (c.RemainingBudget.RemainingCommands > 1u)
                {
                    c.FillRect(0f, 0f, 4f, 4f, white);
                }

                uint cmdsBefore = c.EmittedCommandCount;
                // PushClipRect needs 2 slots (push + reserved auto-balance pop) -> rejected with 1 slot left!
                c.PushClipRect(0f, 0f, 20f, 20f);
                if (!c.Truncated || c.RemainingBudget.RemainingCommands != 1u || c.EmittedCommandCount != cmdsBefore)
                {
                    FailureDetail = $"PushClipRect not atomic: trunc={c.Truncated} rem={c.RemainingBudget.RemainingCommands}";
                    return;
                }

                // Balanced PopClip for overflowed push + 1-slot FillRect fallback succeeds cleanly.
                c.PopClip();
                c.FillRect(0f, 0f, 10f, 10f, white);
                Passed = c.RemainingBudget.RemainingCommands == 0u && c.EmittedCommandCount == cmdsBefore + 1u;
            }
            finally
            {
                c.Dispose();
            }
        }

        private void RunEmptyVsFailedOpen(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };

            // 1. Empty successful open.
            var emptyOk = b.Canvas(in s, InteractionMode.None, key: 1u);
            try
            {
                if (!emptyOk.IsOpen || emptyOk.Truncated || emptyOk.EmittedCommandCount != 0u ||
                    emptyOk.NodeIndex == ElementNode.NoneIndex || emptyOk.StableKey != 1u)
                {
                    FailureDetail = "Empty successful open reported wrong state.";
                    return;
                }
            }
            finally
            {
                emptyOk.Dispose();
            }

            // 2. Failed open at MaxDepth (we are already at depth 1 inside root OpenCol).
            int pushed = 0;
            while (b.Depth < FrameBuilder.MaxDepth)
            {
                _ = b.OpenBox(Style.Default);
                pushed++;
            }

            var failed = b.Canvas(in s, InteractionMode.Click, key: 2u);
            try
            {
                if (failed.IsOpen || !failed.Truncated || failed.EmittedCommandCount != 0u ||
                    failed.NodeIndex != ElementNode.NoneIndex || failed.StableKey != 0u ||
                    failed.State != default(InteractionState) || failed.RemainingBudget != default(CanvasBudget))
                {
                    FailureDetail = "Failed open reported wrong state.";
                    return;
                }
            }
            finally
            {
                failed.Dispose();
            }

            for (int i = 0; i < pushed; i++)
            {
                b.CloseBox();
            }

            Passed = true;
        }
    }

    // A8b-MF5: True non-friend external consumer (M16 Probe #5) executes a full custom draggable canvas
    // control using strictly public APIs + proves RemainingBudget exact-fit & one-short across all 4 resources.
    [Fact]
    public unsafe void A8b_MF5_NonFriend_CustomDraggableCanvasControl_M16Probe5_And_RemainingBudgetExactFitOneShort()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var marker = new PublicOnlyDraggableMarker();
        ComponentId rootId = host.MountRoot(marker);
        InteractionSnapshot empty = default;

        // Frame 1: Mount & render strictly via public ComponentHost APIs.
        host.BeginRenderFrame();
        FrameBuilder f1 = arena.BeginFrame(400f, 200f, 1f, in empty, host);
        host.RenderRoot(ref f1, rootId);
        host.PruneUnvisitedChildren();

        Assert.NotEqual(ElementNode.NoneIndex, marker.LastNodeIndex);
        Assert.Equal(PublicOnlyDraggableMarker.MarkerKey, marker.LastStableKey);
        Assert.False(marker.LastTruncated);
        Assert.Equal(240f, marker.LastWidth);
        Assert.Equal(64f, marker.LastHeight);

        // Simulate settled offset layout strictly via public FramePacket.LayoutBoxesOut + SyncLayoutSettleWaiters.
        FramePacket pkt1 = arena.BuildPacket();
        Assert.True(marker.LastNodeIndex < pkt1.NodeCount);
        pkt1.LayoutBoxesOut[0] = new LayoutBox(0f, 0f, 400f, 200f, 400f, 200f);
        pkt1.LayoutBoxesOut[marker.LastNodeIndex] = new LayoutBox(48f, 20f, 240f, 64f, 240f, 64f);
        _ = host.SyncLayoutSettleWaiters(arena);

        // Verify public cursor & Slider a11y + TestId attached post-Dispose.
        ushort extIdx = pkt1.NodeExtIndices[marker.LastNodeIndex];
        Assert.NotEqual((ushort)0, extIdx);
        Assert.Equal(CursorStyle.Grab, pkt1.NodeExts[extIdx - 1].CursorStyle);

        AccessibilityTree tree1 = AccessibilityTreeBuilder.Build(arena, host, in empty);
        AccessibilityNode a11y1 = Assert.Single(
            tree1.Nodes.ToArray(),
            n => n.ComponentId == rootId.Value && n.StableKey == PublicOnlyDraggableMarker.MarkerKey);
        Assert.Equal(AccessibilityRole.Slider, a11y1.Role);
        Assert.Equal("External Marker", a11y1.Label);
        Assert.Equal("50%", a11y1.Value);

        // Offset drag (box.X == 48) -> 75%, verify Grabbing cursor + focus ring state on next frame!
        float x75 = 48f + 12f + ((240f - 24f) * 0.75f);
        var down = new UiEvent(UiEventKind.PointerDown, stableKey: PublicOnlyDraggableMarker.MarkerKey, pointerX: x75, pointerY: 40f);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in down));
        Assert.True(marker.IsDragging);
        Assert.InRange(marker.Fraction, 0.74f, 0.76f);

        InteractionSnapshot activeSnap = new(
            hoveredComponentId: rootId.Value,
            hoveredStableKey: PublicOnlyDraggableMarker.MarkerKey,
            pressedComponentId: rootId.Value,
            pressedStableKey: PublicOnlyDraggableMarker.MarkerKey,
            focusedComponentId: rootId.Value,
            focusedStableKey: PublicOnlyDraggableMarker.MarkerKey,
            isKeyboardFocus: true);
        host.BeginRenderFrame();
        FrameBuilder f2 = arena.BeginFrame(400f, 200f, 1f, in activeSnap, host);
        host.RenderRoot(ref f2, rootId);
        host.PruneUnvisitedChildren();

        Assert.True(marker.LastState.IsHovered);
        Assert.True(marker.LastState.IsPressed);
        Assert.True(marker.LastState.IsFocused);
        Assert.True(marker.LastState.ShowFocusRing);

        FramePacket pkt2 = arena.BuildPacket();
        Assert.Equal(CursorStyle.Grabbing, pkt2.NodeExts[pkt2.NodeExtIndices[marker.LastNodeIndex] - 1].CursorStyle);

        // Escape cancels drag & restores 50%; subsequent PointerMove is ignored until PointerUp.
        var esc = new UiEvent(UiEventKind.KeyDown, stableKey: PublicOnlyDraggableMarker.MarkerKey, keyCode: (ushort)KeyCode.Escape);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in esc));
        Assert.False(marker.IsDragging);
        Assert.InRange(marker.Fraction, 0.49f, 0.51f);
        var ignoredMove = new UiEvent(UiEventKind.PointerMove, stableKey: PublicOnlyDraggableMarker.MarkerKey, pointerX: 400f, pointerY: 40f);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in ignoredMove));
        Assert.InRange(marker.Fraction, 0.49f, 0.51f);

        // Exact-fit & one-short across all 4 resources after earlier siblings.
        var budgetHost = new ComponentHost();
        var budgetComp = new BudgetScenarioComponent { Scenario = BudgetScenario.ExactFitAllFour };
        ComponentId budgetId = budgetHost.MountRoot(budgetComp);
        budgetHost.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(400f, 200f, 1f, in empty, budgetHost);
        budgetHost.RenderRoot(ref fb, budgetId);
        Assert.True(budgetComp.Passed, budgetComp.FailureDetail);
        Assert.NotEqual(ElementNode.NoneIndex, budgetComp.SiblingNodeIndex);
    }

    // A8b-MF6: Oversized batch rejected (preflight CanFit AND atomic post-rejection on DrawPolyline,
    // FillPath, dual-gradient DrawPath, FillRectGradient, DrawText, PushClipRect) leaves budget intact
    // for smaller fallback and renders following sibling cleanly; empty-vs-failed open distinction holds.
    [Fact]
    public void A8b_MF6_NonFriend_OversizedBatchRejected_PreFlightAndAtomicPostRejection_LeavesRoomForFallbackAndSibling()
    {
        using var arena = new FrameArena();
        InteractionSnapshot empty = default;

        BudgetScenario[] scenarios =
        [
            BudgetScenario.PreflightFallback,
            BudgetScenario.AtomicPolylineFallback,
            BudgetScenario.AtomicFillPathFallback,
            BudgetScenario.AtomicDualGradientPathFallback,
            BudgetScenario.AtomicGradientRectFallback,
            BudgetScenario.AtomicDrawTextFallback,
            BudgetScenario.AtomicPushClipRectFallback,
            BudgetScenario.EmptyVsFailedOpen,
        ];

        for (int i = 0; i < scenarios.Length; i++)
        {
            var host = new ComponentHost();
            var comp = new BudgetScenarioComponent { Scenario = scenarios[i] };
            ComponentId id = host.MountRoot(comp);

            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            host.RenderRoot(ref b, id);
            host.PruneUnvisitedChildren();

            Assert.True(comp.Passed, $"Scenario {scenarios[i]} failed: {comp.FailureDetail}");
            Assert.NotEqual(ElementNode.NoneIndex, comp.SiblingNodeIndex);

            if (scenarios[i] == BudgetScenario.EmptyVsFailedOpen)
            {
                FramePacket pkt = arena.BuildPacket();
                Assert.Equal(0u, pkt.CanvasCommandCount);
                Assert.Equal(0u, pkt.NodeExtCount);
            }
        }
    }

    // A8b-MF8 (non-friend): Warmed steady-state render + drag/keyboard dispatch + CanvasScope drawing + RemainingBudget == 0 B GC.
    [Fact]
    public unsafe void A8b_MF8_NonFriend_SteadyState_ZeroManagedGcAllocations()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var marker = new PublicOnlyDraggableMarker();
        ComponentId rootId = host.MountRoot(marker);
        InteractionSnapshot empty = default;

        void RunIteration(float pointerX)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f, in empty, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();

            FramePacket pkt = arena.BuildPacket();
            pkt.LayoutBoxesOut[marker.LastNodeIndex] = new LayoutBox(48f, 20f, 240f, 64f, 240f, 64f);
            _ = host.SyncLayoutSettleWaiters(arena);

            var down = new UiEvent(UiEventKind.PointerDown, stableKey: PublicOnlyDraggableMarker.MarkerKey, pointerX: pointerX, pointerY: 40f);
            var move = new UiEvent(UiEventKind.PointerMove, stableKey: PublicOnlyDraggableMarker.MarkerKey, pointerX: pointerX + 20f, pointerY: 40f);
            var up = new UiEvent(UiEventKind.PointerUp, stableKey: PublicOnlyDraggableMarker.MarkerKey, pointerX: pointerX + 20f, pointerY: 40f);
            var right = new UiEvent(UiEventKind.KeyDown, stableKey: PublicOnlyDraggableMarker.MarkerKey, keyCode: (ushort)KeyCode.Right);
            var left = new UiEvent(UiEventKind.KeyDown, stableKey: PublicOnlyDraggableMarker.MarkerKey, keyCode: (ushort)KeyCode.Left);

            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in down);
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in move);
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in up);
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in right);
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in left);
        }

        for (int i = 0; i < 32; i++)
        {
            RunIteration(90f + ((i & 7) * 16f));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            RunIteration(90f + ((i & 7) * 16f));
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.False(marker.LastTruncated);
        Assert.True(marker.LastPostDrawBudget.RemainingCommands < marker.LastPreDrawBudget.RemainingCommands);
    }

    // Regression for Lens B finding: `scoped in Style` on FrameBuilder.Canvas allows returning CanvasScope from a helper using a local Style without CS8347/CS8352.
    private sealed class HelperOpenedCanvasComponent : RaviaComponent
    {
        public uint LastEmitted { get; private set; }

        private static CanvasScope OpenMarkerCanvas(ref FrameBuilder b, float width, float height, uint key)
        {
            Style localStyle = Style.Default with
            {
                Width = Dimension.Px(width),
                Height = Dimension.Px(height),
            };
            return b.Canvas(in localStyle, InteractionMode.Click, key: key);
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            _ = b.OpenCol(Style.Default);
            try
            {
                CanvasScope scope = OpenMarkerCanvas(ref b, 140f, 48f, 3u);
                try
                {
                    if (scope.IsOpen)
                    {
                        scope.FillRect(0f, 0f, scope.Width, scope.Height, ColorToken.FromRgba(37, 99, 235, 255));
                        LastEmitted = scope.EmittedCommandCount;
                    }
                }
                finally
                {
                    scope.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    [Fact]
    public void A8b_NonFriend_HelperReturningCanvasScopeFromLocalStyle_CompilesAndCommitsCleanly()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new HelperOpenedCanvasComponent();
        ComponentId rootId = host.MountRoot(comp);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(300f, 120f, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        Assert.Equal(1u, comp.LastEmitted);
        Assert.Equal(1u, arena.CanvasCommandCount);
    }
}
