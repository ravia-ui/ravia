using System.Globalization;

namespace Ravia.Samples.M16.LaneC;

/// <summary>
/// Custom third-party-style rotary <see cref="CustomKnob"/> control (<c>LaneC/Knob</c>) built
/// strictly over public <c>Ravia</c> APIs (zero <c>internal</c> engine/helper access), publishing
/// opt-in <c>@part dial</c> and <c>@part indicator</c>, supporting <c>@scope</c>, <c>StyleVariant</c>,
/// <c>PublicClass</c>, <c>Unstyled</c>, single-slot GPU <see cref="VisualEffect"/> composition,
/// reduced-transparency backdrop fallbacks, and an internal private-child refactor toggle
/// (<see cref="UseRefactoredPrivateChildren"/>) proving zero leakage of global <c>Button</c>/<c>Box</c>/<c>Text</c>
/// rules (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("LaneC/Knob")]
[RaviaStylePart("dial")]
[RaviaStylePart("indicator")]
public sealed class CustomKnob : RaviaComponent
{
    /// <summary>Canonical target identifier for <see cref="CustomKnob"/> (<c>LaneC/Knob</c>).</summary>
    public static readonly StyleTargetId TargetId = StyleTargetId.ForQualified("LaneC/Knob");

    /// <summary>Published <c>@part dial</c> identifier for <see cref="CustomKnob"/>.</summary>
    public static readonly StylePartId DialPart = StylePartId.FromName("dial");

    /// <summary>Published <c>@part indicator</c> identifier for <see cref="CustomKnob"/>.</summary>
    public static readonly StylePartId IndicatorPart = StylePartId.FromName("indicator");

    /// <summary>Stable key for the outer root node of <see cref="CustomKnob"/>.</summary>
    public const uint RootKey = 0x4B4E_4252u; // 'KNBR'

    /// <summary>Stable key for the interactive <c>@part dial</c> node.</summary>
    public const uint DialKey = 0x4B4E_4244u; // 'KNBD'

    /// <summary>Stable key for the rotating <c>@part indicator</c> needle node.</summary>
    public const uint IndicatorKey = 0x4B4E_4249u; // 'KNBI'

    /// <summary>Stable key for the private internal chrome wrapper (used in refactor isolation proofs).</summary>
    public const uint PrivateWrapperKey = 0x4B4E_4250u; // 'KNBP'

    /// <summary>Stable key for the private internal readout text node.</summary>
    public const uint PrivateReadoutKey = 0x4B4E_4254u; // 'KNBT'

    private const float PointerDialSizePt = 34f;
    private const float TouchMinTargetPt = 44f;
    private const float DisabledOpacity = 0.55f;

    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f))
        .WithPadding(Edges.Symmetric(4f, 8f));

    private static readonly StyleOverride s_dialIdleDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
        .WithBorderWidth(1.5f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderStrong))
        .WithBorderRadius(Corners.All(999f));

    private static readonly StyleOverride s_dialHoverDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover))
        .WithBorderWidth(1.5f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderRadius(Corners.All(999f));

    private static readonly StyleOverride s_indicatorVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderRadius(Corners.All(2f));

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => TargetId;

    /// <summary>Current rotary knob value clamped to [<see cref="Min"/>, <see cref="Max"/>].</summary>
    [Parameter]
    public double Value { get; set; } = 50.0;

    /// <summary>Minimum allowed value (default <c>0</c>).</summary>
    [Parameter]
    public double Min { get; set; }

    /// <summary>Maximum allowed value (default <c>100</c>).</summary>
    [Parameter]
    public double Max { get; set; } = 100.0;

    /// <summary>Step delta for click and keyboard increments (default <c>5</c>).</summary>
    [Parameter]
    public double Step { get; set; } = 5.0;

    /// <summary>When <c>true</c>, disables interaction and dims the root in a single <see cref="VisualEffect"/> slot.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional accessibility label attached to the interactive dial.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional <c>TestId</c> attached to the interactive dial.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional local <see cref="StyleOverride"/> bound from <c>Class</c> or <c>Style</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against <c>LaneC/Knob.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and global/scoped root+part rules while preserving structure, focus, semantics, and local overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>
    /// Internal refactor proof switch: swaps private implementation wrapper children (between a private
    /// <c>Box</c>+<c>Text</c> layout and a nested private <c>Box</c>+<c>Button</c>+<c>Text</c> layout)
    /// without altering public root or <c>@part</c> contracts.
    /// </summary>
    [Parameter]
    public bool UseRefactoredPrivateChildren { get; set; }

    /// <summary>Zero-GC callback invoked whenever the knob value changes.</summary>
    [Parameter]
    public RaviaCallback<double> ValueChanged { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        double min = double.IsFinite(Min) ? Min : 0.0;
        double max = double.IsFinite(Max) && Max >= min ? Max : min + 100.0;
        double clamped = double.IsFinite(Value) ? Math.Clamp(Value, min, max) : min;
        float fraction = max > min ? (float)Math.Clamp((clamped - min) / (max - min), 0.0, 1.0) : 0f;

        InteractionState dialInteraction = Disabled ? default : b.GetInteraction(DialKey);
        bool hovered = dialInteraction.IsHovered;
        bool focused = dialInteraction.ShowFocusRing;
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in dialInteraction, Disabled);
        b.MarkStyledRootConditions(conditions);

        StyleOverride localStyle = Style;
        ComponentStyleContext ctx;
        StyleOverride resolvedRoot;
        if (Unstyled && !PublicClass.IsValid)
        {
            // Fast path: 0 ReadsStyle / ReadsBreakpoint dependencies recorded on ComponentHost.
            ctx = new ComponentStyleContext(
                provider: null,
                target: StyleTargetId.None,
                variant: StyleVariant,
                isUnstyled: true,
                activeConditions: conditions,
                breakpoint: StyleBreakpointBucket.None,
                scopes: StyleScopeChain.Empty);
            resolvedRoot = localStyle.HasAny ? localStyle : StyleOverride.None;
        }
        else
        {
            IStyleProvider? provider = b.ActiveStyleProvider;
            StyleBreakpointBucket breakpoint = provider is not null &&
                ((!Unstyled && provider.HasTarget(TargetId)) ||
                 (PublicClass.IsValid && provider.HasPublicClass(PublicClass)))
                ? b.GetActiveBreakpointBucket()
                : StyleBreakpointBucket.None;

            ctx = b.GetComponentStyle(
                TargetId,
                variant: StyleVariant,
                unstyled: Unstyled,
                conditions: conditions,
                breakpoint: breakpoint);
            resolvedRoot = ctx.ResolveRoot(in s_rootVisualDefaults, in localStyle, PublicClass, out _);
        }

        Style rootStructural = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            FlexShrink = 0f,
        };
        Style rootStyle = Disabled
            ? resolvedRoot.Apply(in rootStructural)
            : b.BuildStyle(in rootStructural, in resolvedRoot);
        if (Disabled)
        {
            VisualEffect dimFx = VisualEffect.Identity;
            resolvedRoot.ApplyVisualEffectTo(ref dimFx);
            dimFx.Opacity = Math.Clamp(dimFx.Opacity * DisabledOpacity, 0f, 1f);
            b.AttachVisualEffect(ref rootStyle, in dimFx);
        }

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        b.MarkStyledRootNode(rootIdx);
        ApplyChannelsWithFallback(ref b, rootIdx, in resolvedRoot, ThemeColorId.Surface);

        float dialMinPt = _viewport.InputModality == InputModality.Touch ? TouchMinTargetPt : PointerDialSizePt;
        ref readonly StyleOverride dialDefaults = ref (hovered ? ref s_dialHoverDefaults : ref s_dialIdleDefaults);
        StyleOverride resolvedDial = ctx.ResolvePart(
            DialPart,
            in dialDefaults,
            StyleOverride.None,
            out _);
        Style dialStructural = Ravia.Style.Default with
        {
            Width = Dimension.Px(dialMinPt),
            Height = Dimension.Px(dialMinPt),
            MinWidth = Dimension.Px(dialMinPt),
            MinHeight = Dimension.Px(dialMinPt),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        Style dialStyle = b.BuildStyle(in dialStructural, in resolvedDial);
        if (_viewport.InputModality == InputModality.Touch)
        {
            if (dialStyle.MinWidth.Unit == DimensionUnit.Auto ||
                (dialStyle.MinWidth.Unit == DimensionUnit.Pixels && !(dialStyle.MinWidth.Value >= TouchMinTargetPt)))
            {
                dialStyle.MinWidth = Dimension.Px(TouchMinTargetPt);
            }

            if (dialStyle.MinHeight.Unit == DimensionUnit.Auto ||
                (dialStyle.MinHeight.Unit == DimensionUnit.Pixels && !(dialStyle.MinHeight.Value >= TouchMinTargetPt)))
            {
                dialStyle.MinHeight = Dimension.Px(TouchMinTargetPt);
            }

            if (dialStyle.Width.Unit == DimensionUnit.Pixels && !(dialStyle.Width.Value >= TouchMinTargetPt))
            {
                dialStyle.Width = Dimension.Px(TouchMinTargetPt);
            }

            if (dialStyle.Height.Unit == DimensionUnit.Pixels && !(dialStyle.Height.Value >= TouchMinTargetPt))
            {
                dialStyle.Height = Dimension.Px(TouchMinTargetPt);
            }
        }

        dialStyle.JustifyContent = JustifyContent.Center;
        dialStyle.AlignItems = AlignItems.Center;
        dialStyle.FlexShrink = 0f;
        dialStyle.Flags |= StyleFlags.RoleButton;
        if (focused)
        {
            dialStyle.BorderWidth = MathF.Max(dialStyle.BorderWidth, 2f);
            dialStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
        }

        InteractionFlags dialFlags = Disabled
            ? InteractionPresets.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput;
        uint dialIdx = b.OpenBox(
            in dialStyle,
            selfId.Value,
            DialKey,
            dialFlags,
            Disabled ? ElementNode.NoEventSlot : ElementNode.SimpleEventSlot);
        ApplyChannelsWithFallback(ref b, dialIdx, in resolvedDial, ThemeColorId.SurfaceElevated, clearPerSideBorders: focused);
        b.SetAccessibilityRole(dialIdx, selfId.Value, DialKey, AccessibilityRole.Slider);
        b.SetAccessibilityState(dialIdx, selfId.Value, DialKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(dialIdx, selfId.Value, DialKey, AriaLabel);
        }

        b.SetTestId(dialIdx, selfId.Value, DialKey, TestId);

        Span<byte> valueUtf8 = stackalloc byte[32];
        int valueLen = clamped.TryFormat(valueUtf8, out int written, "F0".AsSpan(), CultureInfo.InvariantCulture) ? written : 0;
        b.SetAccessibilityValue(dialIdx, selfId.Value, DialKey, valueUtf8[..valueLen]);

        // @part indicator: single-slot GPU rotation composed with resolved part VisualEffect.
        StyleOverride resolvedIndicator = ctx.ResolvePart(
            IndicatorPart,
            in s_indicatorVisualDefaults,
            StyleOverride.None,
            out _);
        Style indStructural = Ravia.Style.Default with
        {
            Width = Dimension.Px(4f),
            Height = Dimension.Px(14f),
            FlexShrink = 0f,
        };
        Style indStyle = resolvedIndicator.Apply(in indStructural);
        float angleRad = (-135f + (fraction * 270f)) * (MathF.PI / 180f);
        VisualEffect indFx = VisualEffect.Identity;
        resolvedIndicator.ApplyVisualEffectTo(ref indFx);
        indFx.RotationRadians += angleRad;
        indFx.OriginX = 0.5f;
        indFx.OriginY = 0.5f;
        b.AttachVisualEffect(ref indStyle, in indFx);
        uint indIdx = b.Box(in indStyle, selfId.Value, IndicatorKey);
        ApplyChannelsWithFallback(ref b, indIdx, in resolvedIndicator, ThemeColorId.Accent);
        b.CloseBox(); // dial

        // Private internal readout wrapper — never consults GetComponentStyle and never inherits Button/Box/Text rules.
        Style readoutStyle = Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            MinWidth = Dimension.Px(24f),
            TextColor = ColorToken.FromTheme(Disabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
            FlexShrink = 0f,
        };
        if (UseRefactoredPrivateChildren)
        {
            Style outerPrivateBox = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in outerPrivateBox);
            Style innerPrivateButton = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Background = ColorToken.Transparent,
                BorderWidth = 0f,
            };
            _ = b.OpenButton(
                in innerPrivateButton,
                selfId.Value,
                PrivateWrapperKey,
                InteractionPresets.None,
                ElementNode.NoEventSlot);
            _ = b.Text(in readoutStyle, valueUtf8[..valueLen], selfId.Value, PrivateReadoutKey);
            b.CloseButton();
            b.CloseBox();
        }
        else
        {
            Style privateWrap = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Background = ColorToken.Transparent,
                BorderWidth = 0f,
            };
            _ = b.OpenBox(in privateWrap, selfId.Value, PrivateWrapperKey);
            _ = b.Text(in readoutStyle, valueUtf8[..valueLen], selfId.Value, PrivateReadoutKey);
            b.CloseBox();
        }

        b.CloseBox(); // root
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (Disabled || (e.StableKey != DialKey && e.StableKey != 0u))
        {
            return;
        }

        double min = double.IsFinite(Min) ? Min : 0.0;
        double max = double.IsFinite(Max) && Max >= min ? Max : min + 100.0;
        double step = double.IsFinite(Step) && Step > 0.0 ? Step : 5.0;
        double current = double.IsFinite(Value) ? Math.Clamp(Value, min, max) : min;
        double next;

        if (e.Kind == UiEventKind.Click)
        {
            next = current + step > max + 1e-9 ? min : Math.Clamp(current + step, min, max);
        }
        else if (e.Kind == UiEventKind.KeyDown)
        {
            next = (KeyCode)e.KeyCode switch
            {
                KeyCode.Right or KeyCode.Up => Math.Clamp(current + step, min, max),
                KeyCode.Left or KeyCode.Down => Math.Clamp(current - step, min, max),
                KeyCode.Home => min,
                KeyCode.End => max,
                _ => current,
            };
        }
        else
        {
            return;
        }

        if (Math.Abs(next - current) > 1e-9)
        {
            Value = next;
            ValueChanged.Invoke(next);
            StateHasChanged();
        }
    }

    private static void ApplyChannelsWithFallback(
        scoped ref FrameBuilder b,
        uint nodeIndex,
        in StyleOverride resolved,
        ThemeColorId fallbackColor,
        bool clearPerSideBorders = false)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        bool hasNonStyle =
            resolved.HasNodeExt ||
            resolved.HasGradient ||
            resolved.HasEffects ||
            resolved.HasLayoutPatch ||
            resolved.HasFxPatch ||
            (resolved.Mask & StyleOverrideMask.BorderWidth) != 0;

        if (hasNonStyle)
        {
            b.ApplyStyleChannels(nodeIndex, in resolved, applyFxPatch: true);

            bool hasActiveGlass =
                (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0 &&
                resolved.FxPatch.BackdropFxKind != GpuFxKind.None;
            bool hasActiveBlur =
                (resolved.Effects.Mask & NodeEffectPatchMask.BackdropBlur) != 0 &&
                resolved.Effects.BackdropBlurPx > 0f;

            if ((hasActiveGlass || hasActiveBlur) &&
                (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackColor) == 0)
            {
                var fallback = new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropFallbackColor,
                    backdropFallbackColor: ColorToken.FromTheme(fallbackColor),
                    backdropFallbackSolid: false);
                b.ApplyNodeEffectPatch(nodeIndex, in fallback);
            }
        }

        if (clearPerSideBorders)
        {
            b.ClearNodePerSideBorders(nodeIndex);
        }
    }
}
