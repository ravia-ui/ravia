namespace Ravia.Controls;

/// <summary>
/// GPU-rotated circular loading spinner backed by a single cached 270° SVG arc path and
/// <see cref="AnimationPool.UseLoop(ComponentId, uint, float, float, float, in EasingCurve, LoopMode, bool)"/> (<c>0</c> <c>taffy</c> relayouts, auto-paused on unmount/background,
/// <c>0.0%</c> idle CPU when <see cref="Active"/> is <c>false</c>, 0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Spinner")]
public sealed class Spinner : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Spinner;

    private const uint RootKey = 0x5350_4E52u; // 'SPNR'
    private const uint SpinLoopKey = 0x5350_4C50u; // 'SPLP'

    private static ReadOnlySpan<byte> ArcPathUtf8 => "M12 2a10 10 0 1 1-10 10"u8;

    /// <summary>Diameter of the spinner in logical points (default <c>24 pt</c>).</summary>
    [Parameter]
    public float Size { get; set; } = 24f;

    /// <summary>When <c>true</c> (default), spins continuously; when <c>false</c>, stops animating and idles at <c>0.0%</c> CPU.</summary>
    [Parameter]
    public bool Active { get; set; } = true;

    /// <summary>Stroke thickness in <c>24 × 24</c> SVG viewBox units (default <c>2.5</c>).</summary>
    [Parameter]
    public float StrokeWidth { get; set; } = 2.5f;

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Spinner.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Internal isolation flag set when mounted privately inside composite controls.</summary>
    internal bool SuppressGlobalTargetStyle { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float dim = float.IsFinite(Size) && Size > 0f ? Size : 24f;
        float stroke = float.IsFinite(StrokeWidth) && StrokeWidth > 0f ? StrokeWidth : 2.5f;

        Style structuralIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(dim),
            Height = Dimension.Px(dim),
            FlexShrink = 0f,
        };
        StyleOverride localStyle = Style;
        Style iconStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralIcon,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: SuppressGlobalTargetStyle,
            attachVisualEffect: false,
            out StyleOverride resolved);

        if (Active)
        {
            float angle = b.UseLoop(
                selfId,
                SpinLoopKey,
                0f,
                MathF.Tau,
                0.85f,
                EasingCurve.Linear,
                LoopMode.Repeat,
                out _,
                isDecorative: false);
            ControlRootStyleHelper.AttachComposedVisualEffect(
                ref b,
                ref iconStyle,
                in resolved,
                addRotationRadians: angle,
                overrideOriginX: 0.5f,
                overrideOriginY: 0.5f);
        }
        else
        {
            ControlRootStyleHelper.AttachComposedVisualEffect(
                ref b,
                ref iconStyle,
                in resolved,
                multiplyOpacity: 0.35f);
        }

        uint nodeIdx = b.IconPath(in iconStyle, ArcPathUtf8, viewBox: 24f, strokeWidth: stroke, componentId: selfId.Value, stableKey: RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, nodeIdx, in resolved);
        b.SetAccessibilityRole(nodeIdx, selfId.Value, RootKey, AccessibilityRole.Status);
        b.SetAccessibilityValue(nodeIdx, selfId.Value, RootKey, Active ? "Loading"u8 : "Idle"u8);
        b.SetAccessibilityState(
            nodeIdx,
            selfId.Value,
            RootKey,
            Active ? (AccessibilityStates.Busy | AccessibilityStates.LivePolite) : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(nodeIdx, selfId.Value, RootKey, AriaLabel);
        }

        b.SetTestId(nodeIdx, selfId.Value, RootKey, TestId);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
