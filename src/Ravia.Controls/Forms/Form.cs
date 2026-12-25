namespace Ravia.Controls;

/// <summary>
/// Declarative form container cascading a zero-reflection <see cref="FormContext"/> to descendant
/// <see cref="ValidationMessage"/> and custom field controls and coordinating
/// <see cref="OnValidSubmit"/> / <see cref="OnInvalidSubmit"/> via <see cref="FormContext.RequestSubmit"/>
/// (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Form")]
public sealed class Form : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Form;

    private const uint CascadingFormCallSiteId = 1u;
    private const uint RootKey = 0x4652_4D52u; // 'FRMR'

    private FormContext? _ownedContext;
    private FormContext? _attachedContext;
    private IRaviaObservable? _observedForm;

    /// <summary>Optional external <see cref="FormContext"/>; when omitted, an internal context is created automatically.</summary>
    [Parameter]
    public FormContext? Context { get; set; }

    /// <summary>Zero-GC callback invoked when <see cref="FormContext.RequestSubmit"/> passes validation.</summary>
    [Parameter]
    public RaviaCallback OnValidSubmit { get; set; }

    /// <summary>Zero-GC callback invoked when <see cref="FormContext.RequestSubmit"/> fails validation.</summary>
    [Parameter]
    public RaviaCallback OnInvalidSubmit { get; set; }

    /// <summary>Form content rendered inside the cascading <see cref="FormContext"/> scope.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Form.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Optional accessible name for the form container.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Active <see cref="FormContext"/> (caller-supplied <see cref="Context"/> or internal fallback).</summary>
    public FormContext ActiveContext => Context ?? (_ownedContext ??= new FormContext());

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        SyncContextAttachment();
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncContextAttachment();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _attachedContext?.DetachSubmitCallbacks();
        _attachedContext = null;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        SyncContextAttachment();
        FormContext effective = ActiveContext;

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }
        using (b.PushCascadingValue(selfId, CascadingFormCallSiteId, 0u, in effective, name: null, isFixed: false))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    private void SyncContextAttachment()
    {
        FormContext effective = ActiveContext;
        if (!ReferenceEquals(_attachedContext, effective))
        {
            _attachedContext?.DetachSubmitCallbacks();
            _attachedContext = effective;
        }

        effective.AttachSubmitCallbacks(OnValidSubmit, OnInvalidSubmit);
        Observe(ref _observedForm, effective);
    }
}
