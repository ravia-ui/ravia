using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Determinate and indeterminate progress bar driven strictly by post-layout GPU
/// <see cref="VisualEffect"/> (<c>ScaleX</c> for determinate, <c>TranslateX</c> loop for indeterminate)
/// with <c>0</c> <c>taffy</c> relayouts, automatic loop pruning when <see cref="Indeterminate"/> turns off
/// (<c>0.0%</c> idle CPU), and <see cref="AccessibilityRole.ProgressBar"/> semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("ProgressBar")]
public sealed class ProgressBar : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ProgressBar;

    private const uint TrackKey = 0x5052_4742u; // 'PRGB'
    private const uint ValueTweenKey = 0x5052_5457u; // 'PRTW'
    private const uint IndeterminateLoopKey = 0x5052_4C50u; // 'PRLP'

    private float _settledWidth;
    private float _settledHeight;
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    /// <summary>Current determinate value in <c>[0, Max]</c>.</summary>
    [Parameter]
    public double Value { get; set; }

    /// <summary>Maximum determinate value (default <c>100</c>).</summary>
    [Parameter]
    public double Max { get; set; } = 100.0;

    /// <summary>When <c>true</c>, plays a continuous GPU-translated indeterminate sweep.</summary>
    [Parameter]
    public bool Indeterminate { get; set; }

    /// <summary>When <c>true</c> (default), smoothly tweens determinate value changes.</summary>
    [Parameter]
    public bool Animated { get; set; } = true;

    /// <summary>Bar thickness in logical points (default <c>6 pt</c>).</summary>
    [Parameter]
    public float Height { get; set; } = 6f;

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>ProgressBar.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b) =>
        ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (TryGetSettledLayoutBox(out LayoutBox settled, TrackKey) && settled.Width > 1f)
        {
            _settledWidth = settled.Width;
            _settledHeight = settled.Height;
        }

        float barH = float.IsFinite(Height) && Height > 0f ? Height : 6f;
        float radius = barH * 0.5f;

        Style structuralTrack = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(barH),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        StyleOverride visualDefaults = StyleOverride.Empty
            .WithBorderRadius(Corners.All(radius))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));
        StyleOverride localStyle = Style;
        Style trackStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralTrack,
            in visualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        bool highContrast = ControlAccessibilityStyle.IsHighContrast(in _a11y);
        if (highContrast)
        {
            trackStyle.BorderWidth = MathF.Max(trackStyle.BorderWidth, 1f);
            trackStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong);
        }

        uint trackIdx = b.OpenBox(in trackStyle, selfId.Value, TrackKey);
        ControlRootStyleHelper.ApplyChannels(
            ref b,
            trackIdx,
            in resolved,
            glassFallbackColor: ThemeColorId.SurfaceElevated,
            clearPerSideBorders: highContrast);
        b.RegisterLayoutSettleWaiter(selfId, trackIdx, _settledWidth, _settledHeight, TrackKey);
        b.SetAccessibilityRole(trackIdx, selfId.Value, TrackKey, AccessibilityRole.ProgressBar);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(trackIdx, selfId.Value, TrackKey, AriaLabel);
        }

        b.SetTestId(trackIdx, selfId.Value, TrackKey, TestId);

        if (Indeterminate)
        {
            b.SetAccessibilityValue(trackIdx, selfId.Value, TrackKey, "Busy"u8);
            b.SetAccessibilityState(trackIdx, selfId.Value, TrackKey, AccessibilityStates.Busy);
            bool isRtl = b.IsRtl;
            float trackW = _settledWidth > 1f ? _settledWidth : 200f;
            float segW = trackW * 0.35f;
            float translateX;
            if (_a11y.PrefersReducedMotion || _a11y.LowPowerMode)
            {
                // Release the indeterminate loop lease (0.0% idle CPU) and keep the busy segment centered and visible.
                float halfSpan = (trackW - segW) * 0.5f;
                translateX = isRtl ? -halfSpan : halfSpan;
            }
            else
            {
                float phase = b.UseLoopPhase(selfId, IndeterminateLoopKey, 1.4f, LoopMode.Repeat, out _);
                translateX = isRtl
                    ? (segW - (phase * (trackW + segW)))
                    : ((-segW) + (phase * (trackW + segW)));
            }

            Style barStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(35f),
                Height = Dimension.Percent(100f),
                BorderRadius = trackStyle.BorderRadius,
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            var fx = new VisualEffect(translateX, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref barStyle, in fx);
            _ = b.Box(in barStyle);
        }
        else
        {
            b.SetAccessibilityState(trackIdx, selfId.Value, TrackKey, AccessibilityStates.None);
            double max = double.IsFinite(Max) && Max > 0.0 ? Max : 100.0;
            double val = double.IsFinite(Value) ? Math.Clamp(Value, 0.0, max) : 0.0;
            float targetFrac = (float)Math.Clamp(val / max, 0.0, 1.0);
            float displayFrac = Animated
                ? Math.Clamp(b.UseTween(selfId, ValueTweenKey, targetFrac, 0.18f, EasingCurve.EaseOut, out _), 0f, 1f)
                : targetFrac;

            Span<byte> pctBuf = stackalloc byte[16];
            int pctInt = (int)Math.Round(targetFrac * 100.0, MidpointRounding.AwayFromZero);
            if (pctInt.TryFormat(pctBuf, out int written, provider: CultureInfo.InvariantCulture) &&
                written < pctBuf.Length)
            {
                pctBuf[written++] = (byte)'%';
                b.SetAccessibilityValue(trackIdx, selfId.Value, TrackKey, pctBuf[..written]);
            }

            Style barStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                BorderRadius = trackStyle.BorderRadius,
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            var fx = new VisualEffect(0f, 0f, displayFrac, 1f, 1f, 0f, originX: 0f, originY: 0.5f);
            b.AttachVisualEffect(ref barStyle, in fx);
            _ = b.Box(in barStyle);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
