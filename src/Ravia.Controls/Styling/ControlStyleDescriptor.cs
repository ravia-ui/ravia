namespace Ravia.Controls;

/// <summary>Functional category grouping controls across the pre-adoption styling catalog.</summary>
internal enum ControlStyleCategory : byte
{
    Primitive = 0,
    Input = 1,
    Data = 2,
    Navigation = 3,
    Disclosure = 4,
    Overlay = 5,
    Picker = 6,
    List = 7,
    Sliver = 8,
    Feedback = 9,
    Form = 10,
    Media = 11,
    Adaptive = 12,
    Viewer = 13,
    Color = 14,
}

/// <summary>CLR style entry-point signature currently exposed by a control before <c>C9b</c> adoption.</summary>
internal enum ControlStyleEntryPoint : byte
{
    None = 0,
    Primitive = 1,
    StyleOverride = 2,
    NullableStyleOverride = 3,
}

/// <summary>Node receiving the visible keyboard focus ring before <c>C9b</c> adoption.</summary>
internal enum ControlFocusRingTarget : byte
{
    None = 0,
    Root = 1,
    Thumb = 2,
    InnerInputAndSteppers = 3,
    Row = 4,
    InteractiveChild = 5,
}

/// <summary>Style channels and accessibility preference reads supported by a control prior to <c>C9b</c>.</summary>
[Flags]
internal enum ControlStyleChannelSupport : ushort
{
    None = 0,
    StyleOnly = 1 << 0,
    LayoutPatch = 1 << 1,
    FxPatch = 1 << 2,
    VisualEffect = 1 << 3,
    ReadsAccessibilityPreferences = 1 << 4,
    HasExtraStyleSlots = 1 << 5,
}

/// <summary>Non-overridable structural invariants and locked alpha.5 pre-adoption quirks.</summary>
[Flags]
internal enum ControlStructuralInvariants : ushort
{
    None = 0,
    EnforcesZeroRowGap = 1 << 0,
    ForcesLtrDirection = 1 << 1,
    UnclippedHitBox = 1 << 2,
    InnerInputInset2Pt = 1 << 3,
    PreAdoptionFocusBorderOverwriteQuirk = 1 << 4,
    TouchHeight42PtInnerFitQuirk = 1 << 5,
    FixedDefaultRowHeight36Pt = 1 << 6,
    GenericComponent = 1 << 7,
}

/// <summary>Typed structural sizing minima and invariant flags for a control (0 B GC).</summary>
internal readonly struct ControlStructuralMinima
{
    public readonly float PointerMinHeightPt;
    public readonly float TouchMinHeightPt;
    public readonly float MinWidthPt;
    public readonly float MinHeightPt;
    public readonly ControlStructuralInvariants Invariants;

    public ControlStructuralMinima(
        float pointerMinHeightPt = 0f,
        float touchMinHeightPt = 0f,
        float minWidthPt = 0f,
        float minHeightPt = 0f,
        ControlStructuralInvariants invariants = ControlStructuralInvariants.None)
    {
        PointerMinHeightPt = pointerMinHeightPt;
        TouchMinHeightPt = touchMinHeightPt;
        MinWidthPt = minWidthPt;
        MinHeightPt = minHeightPt;
        Invariants = invariants;
    }
}

/// <summary>Typed alpha.5 visual default tokens and focus-ring target for a control (0 B GC).</summary>
internal readonly struct ControlVisualDefaults
{
    public readonly ThemeColorId Background;
    public readonly ThemeColorId BorderColor;
    public readonly float BorderWidthPt;
    public readonly float BorderRadiusPt;
    public readonly ThemeColorId TextColor;
    public readonly float FontSizePt;
    public readonly float DisabledOpacity;
    public readonly ControlFocusRingTarget FocusRingTarget;

    public ControlVisualDefaults(
        ThemeColorId background = ThemeColorId.Transparent,
        ThemeColorId borderColor = ThemeColorId.Transparent,
        float borderWidthPt = 0f,
        float borderRadiusPt = 0f,
        ThemeColorId textColor = ThemeColorId.TextPrimary,
        float fontSizePt = 14f,
        float disabledOpacity = 1f,
        ControlFocusRingTarget focusRingTarget = ControlFocusRingTarget.None)
    {
        Background = background;
        BorderColor = borderColor;
        BorderWidthPt = borderWidthPt;
        BorderRadiusPt = borderRadiusPt;
        TextColor = textColor;
        FontSizePt = fontSizePt;
        DisabledOpacity = disabledOpacity;
        FocusRingTarget = focusRingTarget;
    }
}

/// <summary>
/// Prose-free, zero-allocation inventory descriptor capturing a control's pre-adoption styling contract,
/// structural minima, visual defaults, <c>Variant</c> selector collision status, channel support, and
/// provisional <c>C9c</c> opt-in parts.
/// </summary>
internal readonly struct ControlStyleDescriptor
{
    public readonly StyleTargetId TargetId;
    public readonly string ClrName;
    public readonly ControlStyleCategory Category;
    public readonly ControlStyleEntryPoint EntryPoint;
    public readonly bool RequiresStyleVariantSelector;
    public readonly ControlStructuralMinima Minima;
    public readonly ControlVisualDefaults VisualDefaults;
    public readonly ControlStyleChannelSupport Channels;
    public readonly string PlannedParts;

    public ControlStyleDescriptor(
        StyleTargetId targetId,
        string clrName,
        ControlStyleCategory category,
        ControlStyleEntryPoint entryPoint,
        bool requiresStyleVariantSelector,
        ControlStructuralMinima minima,
        ControlVisualDefaults visualDefaults,
        ControlStyleChannelSupport channels,
        string plannedParts = "")
    {
        TargetId = targetId;
        ClrName = clrName;
        Category = category;
        EntryPoint = entryPoint;
        RequiresStyleVariantSelector = requiresStyleVariantSelector;
        Minima = minima;
        VisualDefaults = visualDefaults;
        Channels = channels;
        PlannedParts = plannedParts;
    }
}
