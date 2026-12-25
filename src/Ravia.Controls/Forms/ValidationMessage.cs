namespace Ravia.Controls;

/// <summary>
/// Displays the current validation error for <see cref="Field"/> from a cascaded (or explicitly passed)
/// <see cref="FormContext"/> with <see cref="AccessibilityRole.Status"/> semantics and <c>0</c> emitted
/// nodes when valid (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("ValidationMessage")]
public sealed class ValidationMessage : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ValidationMessage;

    private const uint RootKey = 0x564D_5347u; // 'VMSG'

    private FormContext? _cascadedContext;
    private IRaviaObservable? _observedForm;

    /// <summary>Field name matched against <see cref="FormContext.GetError"/>.</summary>
    [Parameter]
    public string Field { get; set; } = string.Empty;

    /// <summary>Optional explicit <see cref="FormContext"/> overriding the cascaded context from <see cref="Form"/>.</summary>
    [Parameter]
    public FormContext? Context { get; set; }

    /// <summary>When <c>true</c> (default), displays a leading <see cref="RaviaIcon.Error"/> icon beside the message.</summary>
    [Parameter]
    public bool ShowIcon { get; set; } = true;

    /// <summary>
    /// When <c>true</c> (default), suppresses messages until either <see cref="FormContext.IsSubmitted"/>
    /// or <see cref="FormContext.IsTouched"/> is <c>true</c> for <see cref="Field"/>.
    /// </summary>
    [Parameter]
    public bool OnlyWhenTouchedOrSubmitted { get; set; } = true;

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>ValidationMessage.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        SyncObservation();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncObservation();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out FormContext? next) && !ReferenceEquals(_cascadedContext, next))
        {
            _cascadedContext = next;
            SyncObservation();
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        FormContext? ctx = Context ?? _cascadedContext;
        SyncObservation();
        if (ctx is null || string.IsNullOrEmpty(Field))
        {
            return;
        }

        if (OnlyWhenTouchedOrSubmitted && !ctx.IsSubmitted && !ctx.IsTouched(Field))
        {
            return;
        }

        string? error = ctx.GetError(Field);
        if (string.IsNullOrEmpty(error))
        {
            return;
        }

        Style structuralRow = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
        };
        StyleOverride localStyle = Style;
        Style rowStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRow,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint rootIdx = b.OpenBox(in rowStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Status);
        b.SetAccessibilityState(rootIdx, selfId.Value, RootKey, AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid);
        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        ColorToken effectiveFg = (resolved.Mask & StyleOverrideMask.TextColor) != 0
            ? rowStyle.TextColor
            : ColorToken.FromTheme(ThemeColorId.Danger);

        if (ShowIcon)
        {
            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(14f),
                Height = Dimension.Px(14f),
                TextColor = effectiveFg,
                FlexShrink = 0f,
            };
            _ = b.Icon(in iconStyle, RaviaIcon.Error);
        }

        Style txtStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 500,
            TextColor = effectiveFg,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
        };
        ControlRootStyleHelper.ApplyTextTypography(ref txtStyle, in rowStyle, in resolved);
        uint txtIdx = b.Text(in txtStyle, $"{error}");
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, txtIdx, in resolved);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    private void SyncObservation()
    {
        FormContext? effective = Context ?? _cascadedContext;
        Observe(ref _observedForm, effective);
    }
}
