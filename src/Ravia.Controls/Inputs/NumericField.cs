using System.Globalization;

namespace Ravia.Controls;

/// <summary>
/// Numeric <see cref="double"/> spin-button field with optional <c>-</c>/<c>+</c> steppers,
/// <see cref="Prefix"/>/<see cref="Suffix"/> adornments, keyboard <c>Up</c>/<c>Down</c> stepping
/// (<c>Shift</c> = 10×), zero-GC Frame-1 UTF-8 <c>&lt;TextInput&gt;</c> synchronization, and
/// <see cref="AccessibilityRole.SpinButton"/> container semantics (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("NumericField")]
[RaviaStylePart("input")]
[RaviaStylePart("decrement")]
[RaviaStylePart("increment")]
public sealed class NumericField : RaviaComponent
{
    private static readonly StyleOverride s_rootVisualDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(8f));

    // Strictly non-typography defaults so root ApplyTextTypography and Disabled TextMuted are never clobbered.
    private static readonly StyleOverride s_inputVisualDefaults = StyleOverride.Empty
        .WithPadding(new Edges(4f, 6f, 4f, 6f))
        .WithBackground(ColorToken.Transparent);

    private static readonly StyleOverride s_stepperIdleDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated));

    private static readonly StyleOverride s_stepperHoverDefaults = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceHover));

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.NumericField;

    private const uint RootKey = 0x4E55_4D52u; // 'NUMR'
    private const uint InputKey = 0x4E55_4D49u; // 'NUMI'
    private const uint DecBtnKey = 0x4E55_4D44u; // 'NUMD'
    private const uint IncBtnKey = 0x4E55_4D50u; // 'NUMP'
    private const ushort InputSlotId = 1;
    private const ushort DecSlotId = 2;
    private const ushort IncSlotId = 3;

    private static readonly string[] DecimalFormats = ["F0", "F1", "F2", "F3", "F4", "F5", "F6"];

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private bool _userEditing;

    /// <summary>Current numeric value.</summary>
    [Parameter]
    public double Value { get; set; }

    /// <summary>Zero-GC callback invoked when a valid numeric change commits (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<double> ValueChanged { get; set; }

    /// <summary>Minimum inclusive bound (default unbounded).</summary>
    [Parameter]
    public double Min { get; set; } = double.NegativeInfinity;

    /// <summary>Maximum inclusive bound (default unbounded).</summary>
    [Parameter]
    public double Max { get; set; } = double.PositiveInfinity;

    /// <summary>Increment/decrement step size (default <c>1</c>).</summary>
    [Parameter]
    public double Step { get; set; } = 1.0;

    /// <summary>Fixed decimal precision in <c>0..6</c> (default <c>0</c>).</summary>
    [Parameter]
    public int Decimals { get; set; }

    /// <summary>Optional leading unit/currency prefix (e.g., <c>"$"</c>).</summary>
    [Parameter]
    public string? Prefix { get; set; }

    /// <summary>Optional trailing unit suffix (e.g., <c>"%"</c>, <c>"pt"</c>).</summary>
    [Parameter]
    public string? Suffix { get; set; }

    /// <summary>When <c>true</c> (default), renders <c>-</c> and <c>+</c> stepper buttons.</summary>
    [Parameter]
    public bool ShowSteppers { get; set; } = true;

    /// <summary>When <c>true</c>, disables editing and stepper buttons.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>When <c>true</c>, prevents user edits while keeping the value readable/focusable.</summary>
    [Parameter]
    public bool ReadOnly { get; set; }

    /// <summary>Optional placeholder shown when input is cleared during editing.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>Optional explicit accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key attached strictly to the editable input element.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>NumericField.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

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
        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);
        double clamped = ClampAndRound(Value);
        bool effectiveReadOnly = Disabled || ReadOnly;
        if (effectiveReadOnly || b.IsInteractionSuppressed)
        {
            _userEditing = false;
        }

        Span<byte> formattedBuf = stackalloc byte[64];
        int formattedLen = FormatNumberUtf8(clamped, Decimals, formattedBuf);
        ReadOnlySpan<byte> formattedSpan = formattedBuf[..formattedLen];

        InteractionState inputInteraction = Disabled ? default : b.GetInteraction(InputKey);
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in inputInteraction, Disabled);
        Style structuralRoot = BuildRootStructuralDefaults(minH);
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRootWithContext(
            ref b,
            in structuralRoot,
            in s_rootVisualDefaults,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            conditions,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved,
            out ComponentStyleContext rootCtx);
        ControlRootStyleHelper.EnforceTouchMinSize(ref rootStyle, _viewport.InputModality, enforceMinHeight: true);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rootStyle, in resolved);
        }

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.SpinButton);
        b.SetAccessibilityState(rootIdx, selfId.Value, RootKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        b.SetAccessibilityValue(rootIdx, selfId.Value, RootKey, formattedSpan);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, AriaLabel);
        }

        bool canDec = !effectiveReadOnly && (!double.IsFinite(Min) || clamped > Min + 1e-12);
        bool canInc = !effectiveReadOnly && (!double.IsFinite(Max) || clamped < Max - 1e-12);

        if (ShowSteppers)
        {
            RenderStepperButton(
                ref b,
                selfId,
                in rootCtx,
                RaviaControlStyleTargets.NumericFieldDecrement,
                DecBtnKey,
                RaviaIcon.Minus,
                "Decrease value",
                canDec,
                minH);
        }

        if (!string.IsNullOrEmpty(Prefix))
        {
            Style affStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(0f, 0f, 0f, 8f),
                FlexShrink = 0f,
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in affStyle, $"{Prefix}");
        }

        Style inputStructural = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(36f),
            Height = Dimension.Px(minH - 2f),
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(Disabled ? ThemeColorId.TextMuted : ThemeColorId.TextPrimary),
        };
        ControlRootStyleHelper.ApplyTextTypography(ref inputStructural, in rootStyle, in resolved);
        Style inputStyle = ControlRootStyleHelper.ResolvePart(
            ref b,
            in rootCtx,
            RaviaControlStyleTargets.NumericFieldInput,
            in inputStructural,
            in s_inputVisualDefaults,
            attachVisualEffect: true,
            out StyleOverride resolvedInput);
        inputStyle.FlexGrow = 1f;
        inputStyle.FlexShrink = 1f;
        if (inputStyle.MinWidth.Unit == DimensionUnit.Auto ||
            (inputStyle.MinWidth.Unit == DimensionUnit.Pixels && !(inputStyle.MinWidth.Value >= 36f)))
        {
            inputStyle.MinWidth = Dimension.Px(36f);
        }

        inputStyle.Height = Dimension.Px(minH - 2f);

        Span<byte> placeholderBuf = stackalloc byte[128];
        ReadOnlySpan<byte> placeholderSpan = EncodeShortPlaceholder(Placeholder, placeholderBuf);

        uint inputIdx = b.TextInputUtf8Sync(
            in inputStyle,
            syncUtf8: formattedSpan,
            applySyncUtf8: !_userEditing,
            placeholderUtf8: placeholderSpan,
            isPassword: false,
            isReadOnly: effectiveReadOnly,
            componentId: selfId.Value,
            stableKey: InputKey,
            interaction: Disabled
                ? InteractionPresets.None
                : InteractionFlags.Clickable |
                  InteractionFlags.Hoverable |
                  InteractionFlags.Focusable |
                  InteractionFlags.KeyInput |
                  InteractionFlags.PointerCapture,
            eventSlotId: Disabled ? ElementNode.NoEventSlot : InputSlotId,
            applyDefaultFocusRing: !Disabled && !b.IsInteractionSuppressed);
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, inputIdx, in resolved);
        ControlRootStyleHelper.ApplyPartChannels(ref b, inputIdx, in resolvedInput, glassFallbackColor: ThemeColorId.Surface);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(inputIdx, selfId.Value, InputKey, AriaLabel);
        }

        b.SetTestId(inputIdx, selfId.Value, InputKey, TestId);

        if (!string.IsNullOrEmpty(Suffix))
        {
            Style affStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                Padding = new Edges(0f, 8f, 0f, 0f),
                FlexShrink = 0f,
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in affStyle, $"{Suffix}");
        }

        if (ShowSteppers)
        {
            RenderStepperButton(
                ref b,
                selfId,
                in rootCtx,
                RaviaControlStyleTargets.NumericFieldIncrement,
                IncBtnKey,
                RaviaIcon.Plus,
                "Increase value",
                canInc,
                minH);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == ElementNode.SimpleEventSlot)
        {
            base.DispatchEvent(slotId, in e);
            return;
        }

        if (Disabled || ReadOnly)
        {
            return;
        }

        if (slotId == DecSlotId && e.Kind == UiEventKind.Click)
        {
            StepBy(-1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
            return;
        }

        if (slotId == IncSlotId && e.Kind == UiEventKind.Click)
        {
            StepBy(+1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
            return;
        }

        if (slotId != InputSlotId)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.Input:
                _userEditing = true;
                break;

            case UiEventKind.KeyDown:
                KeyCode key = (KeyCode)e.KeyCode;
                if (key == KeyCode.Up)
                {
                    StepBy(+1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
                }
                else if (key == KeyCode.Down)
                {
                    StepBy(-1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
                }

                break;

            case UiEventKind.Submit:
            case UiEventKind.Blur:
            case UiEventKind.Change:
                CommitFromInputBuffer();
                break;
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (Disabled || ReadOnly || e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == DecBtnKey)
        {
            StepBy(-1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
        }
        else if (e.StableKey == IncBtnKey)
        {
            StepBy(+1.0, (e.ModifierFlags & KeyModifiers.Shift) != 0);
        }
    }

    private void StepBy(double direction, bool fast)
    {
        double baseVal = ClampAndRound(Value);
        if (_userEditing && TryReadParsedBuffer(out double edited))
        {
            baseVal = ClampAndRound(edited);
        }

        _userEditing = false;
        double step = double.IsFinite(Step) && Step > 0.0 ? Step : 1.0;
        double delta = direction * step * (fast ? 10.0 : 1.0);
        double next = ClampAndRound(baseVal + delta);

        SyncCanonicalBuffer(next);
        if (Math.Abs(next - Value) > 1e-12 || !double.IsFinite(Value))
        {
            ValueChanged.Invoke(next);
        }

        StateHasChanged();
    }

    private void CommitFromInputBuffer()
    {
        _userEditing = false;
        double currentClamped = ClampAndRound(Value);
        if (TryReadParsedBuffer(out double parsed))
        {
            double next = ClampAndRound(parsed);
            SyncCanonicalBuffer(next);
            if (Math.Abs(next - Value) > 1e-12 || !double.IsFinite(Value))
            {
                ValueChanged.Invoke(next);
            }
        }
        else
        {
            // Invalid or empty text reverts cleanly to the last valid clamped value.
            SyncCanonicalBuffer(currentClamped);
        }

        StateHasChanged();
    }

    private bool TryReadParsedBuffer(out double parsed)
    {
        if (!TryGetInputUtf8(InputKey, out ReadOnlySpan<byte> utf8))
        {
            parsed = 0.0;
            return false;
        }

        // Trim leading/trailing ASCII whitespace without allocating.
        int start = 0;
        int end = utf8.Length;
        while (start < end && utf8[start] <= (byte)' ') start++;
        while (end > start && utf8[end - 1] <= (byte)' ') end--;
        ReadOnlySpan<byte> trimmed = utf8.Slice(start, end - start);
        if (trimmed.IsEmpty)
        {
            parsed = 0.0;
            return false;
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
            double.IsFinite(parsed);
    }

    private void SyncCanonicalBuffer(double value)
    {
        Span<byte> buf = stackalloc byte[64];
        int len = FormatNumberUtf8(value, Decimals, buf);
        _ = SetInputUtf8(InputKey, buf[..len]);
    }

    private double ClampAndRound(double raw)
    {
        double min = double.IsNaN(Min) ? double.NegativeInfinity : Min;
        double max = double.IsNaN(Max) ? double.PositiveInfinity : Max;
        if (max < min)
        {
            max = min;
        }

        double safe = double.IsFinite(raw) ? raw : (double.IsFinite(min) ? min : 0.0);
        double clamped = Math.Clamp(safe, min, max);
        int dec = Math.Clamp(Decimals, 0, 6);
        clamped = Math.Round(clamped, dec, MidpointRounding.AwayFromZero);
        return Math.Clamp(clamped, min, max);
    }

    private static Style BuildRootStructuralDefaults(float minH) =>
        global::Ravia.Style.Default with
        {
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };

    private void RenderStepperButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        in ComponentStyleContext rootCtx,
        StylePartId partId,
        uint key,
        RaviaIcon icon,
        string ariaLabel,
        bool enabled,
        float height)
    {
        float btnW = ControlMetrics.ResolveMinWidth(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
        InteractionState interaction = enabled ? b.GetInteraction(key) : default;
        bool hovered = interaction.IsHovered;
        bool focused = interaction.ShowFocusRing;
        StyleConditionFlags partConds = StyleConditionFlagsHelper.FromInteraction(in interaction, isDisabled: !enabled);
        ComponentStyleContext partCtx = ControlRootStyleHelper.WithPartConditions(in rootCtx, partConds);

        Style btnStructural = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(btnW),
            Height = Dimension.Px(height - 2f),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        ref readonly StyleOverride stepperDefaults = ref (hovered ? ref s_stepperHoverDefaults : ref s_stepperIdleDefaults);
        Style btnStyle = ControlRootStyleHelper.ResolvePart(
            ref b,
            in partCtx,
            partId,
            in btnStructural,
            in stepperDefaults,
            attachVisualEffect: true,
            out StyleOverride resolvedBtn);
        btnStyle.Height = Dimension.Px(height - 2f);
        btnStyle.JustifyContent = JustifyContent.Center;
        btnStyle.AlignItems = AlignItems.Center;
        btnStyle.FlexShrink = 0f;
        btnStyle.Flags |= StyleFlags.RoleButton;
        ControlRootStyleHelper.EnforceTouchMinSize(ref btnStyle, _viewport.InputModality, enforceMinHeight: false, enforceMinWidth: true);
        if (_viewport.InputModality == InputModality.Touch &&
            btnStyle.Width.Unit == DimensionUnit.Pixels &&
            !(btnStyle.Width.Value >= ControlMetrics.MinTouchTargetPt))
        {
            btnStyle.Width = Dimension.Px(ControlMetrics.MinTouchTargetPt);
        }

        if (focused)
        {
            ControlRootStyleHelper.ApplyFocusRingBorder(ref btnStyle, minWidth: 2f);
        }

        InteractionFlags flags = enabled
            ? InteractionPresets.Button | InteractionFlags.Ripple
            : InteractionPresets.None;

        uint btnIdx = b.OpenBox(
            in btnStyle,
            selfId.Value,
            key,
            flags,
            enabled ? ElementNode.SimpleEventSlot : ElementNode.NoEventSlot);
        ControlRootStyleHelper.ApplyPartChannels(
            ref b,
            btnIdx,
            in resolvedBtn,
            glassFallbackColor: ThemeColorId.SurfaceElevated,
            clearPerSideBorders: focused);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, key, ariaLabel);
        b.SetAccessibilityState(btnIdx, selfId.Value, key, enabled ? AccessibilityStates.None : AccessibilityStates.Disabled);

        ColorToken iconColor = (resolvedBtn.Mask & StyleOverrideMask.TextColor) != 0
            ? btnStyle.TextColor
            : ColorToken.FromTheme(enabled ? ThemeColorId.TextPrimary : ThemeColorId.TextMuted);
        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = iconColor,
        };
        _ = b.Icon(in iconStyle, icon);
        b.CloseBox();
    }

    private static int FormatNumberUtf8(double value, int decimals, Span<byte> destination)
    {
        int dec = Math.Clamp(decimals, 0, DecimalFormats.Length - 1);
        double safe = Math.Abs(value) < 1e-12 ? 0.0 : value;
        return safe.TryFormat(destination, out int written, DecimalFormats[dec].AsSpan(), CultureInfo.InvariantCulture)
            ? written
            : 0;
    }

    private static ReadOnlySpan<byte> EncodeShortPlaceholder(string? text, Span<byte> buffer)
    {
        if (string.IsNullOrEmpty(text))
        {
            return ReadOnlySpan<byte>.Empty;
        }

        int byteCount = System.Text.Encoding.UTF8.GetByteCount(text);
        if (byteCount > buffer.Length)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        int written = System.Text.Encoding.UTF8.GetBytes(text, buffer);
        return buffer[..written];
    }
}
