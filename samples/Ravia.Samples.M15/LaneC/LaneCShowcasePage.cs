using System.Runtime.CompilerServices;
using Ravia.Controls;

namespace Ravia.Samples.M15.LaneC;

/// <summary>
/// Isolated Wave 8 showcase page owned by Lane C (<c>C8a</c> / <c>C8b</c>), strictly using public
/// <see cref="FrameBuilder"/> and <see cref="Ravia.Controls"/> APIs (non-friend) inside a compact
/// 2-column layout (<c>960 × 620</c>) covering Wave 8A interaction/button helpers and Wave 8B
/// <see cref="Slider"/> &amp; <see cref="NumericField"/> pilots (<c>0 B</c> steady-state GC).
/// </summary>
public sealed class LaneCShowcasePage : RaviaComponent
{
    /// <summary>Default single-target counter button key (<c>1</c>).</summary>
    public const uint CounterKey = 1u;

    /// <summary>Stepper decrement button key.</summary>
    public const uint StepDownKey = 2u;

    /// <summary>Stepper increment button key.</summary>
    public const uint StepUpKey = 3u;

    /// <summary>Toggle button switching the disabled-control sample between enabled and disabled.</summary>
    public const uint ToggleDisabledKey = 4u;

    /// <summary>Disabled-pattern sample button key.</summary>
    public const uint DisabledSampleKey = 5u;

    /// <summary>Toggle button injecting an intentional duplicate target key for live diagnostics.</summary>
    public const uint ToggleDuplicateDemoKey = 6u;

    /// <summary>Toggle button switching the Wave 8B <see cref="Slider"/> and <see cref="NumericField"/> pilots between enabled and disabled.</summary>
    public const uint TogglePilotsDisabledKey = 7u;

    /// <summary>Toggle button switching the Wave 8B <see cref="NumericField"/> pilot between editable and read-only.</summary>
    public const uint ToggleNumericReadOnlyKey = 8u;

    /// <summary>Toggle button applying M16 Probe #4 reset overrides (<c>p-4 px-5 border-0 bg-transparent</c>) to the Wave 8B pilots.</summary>
    public const uint TogglePilotStyleResetKey = 9u;

    private const uint SliderChildTypeId = 1001u;
    private const uint NumericChildTypeId = 1002u;

    private static readonly RaviaCallbackDelegate<double> s_onSliderChanged = OnSliderChanged;
    private static readonly RaviaCallbackDelegate<double> s_onSliderCommitted = OnSliderCommitted;
    private static readonly RaviaCallbackDelegate<double> s_onNumericChanged = OnNumericChanged;

    private readonly RaviaCallback<double> _onSliderChanged;
    private readonly RaviaCallback<double> _onSliderCommitted;
    private readonly RaviaCallback<double> _onNumericChanged;

    private int _counter;
    private int _stepperValue = 10;
    private int _disabledSampleClicks;
    private bool _sampleDisabled = true;
    private bool _injectDuplicateDemo;

    private double _sliderValue = 35.0;
    private double _sliderLastCommitted = 35.0;
    private int _sliderChangeCount;
    private int _sliderCommitCount;
    private double _numericValue = 24.0;
    private int _numericChangeCount;
    private bool _pilotsDisabled;
    private bool _numericReadOnly;
    private bool _usePilotStyleReset;

    /// <summary>Initializes a new <see cref="LaneCShowcasePage"/> with zero-GC static callback bindings.</summary>
    public LaneCShowcasePage()
    {
        _onSliderChanged = new RaviaCallback<double>(this, s_onSliderChanged);
        _onSliderCommitted = new RaviaCallback<double>(this, s_onSliderCommitted);
        _onNumericChanged = new RaviaCallback<double>(this, s_onNumericChanged);
    }

    /// <summary>Current default-key counter value.</summary>
    public int Counter => _counter;

    /// <summary>Current keyed stepper value.</summary>
    public int StepperValue => _stepperValue;

    /// <summary>Number of clicks handled by the enabled/disabled sample button.</summary>
    public int DisabledSampleClicks => _disabledSampleClicks;

    /// <summary>Whether the disabled-pattern sample button is currently disabled.</summary>
    public bool SampleDisabled => _sampleDisabled;

    /// <summary>Whether the live duplicate-target diagnostic demo is currently injecting a colliding key.</summary>
    public bool InjectDuplicateDemo => _injectDuplicateDemo;

    /// <summary>Current live value of the Wave 8B <see cref="Slider"/> pilot.</summary>
    public double SliderValue => _sliderValue;

    /// <summary>Most recent value committed by the Wave 8B <see cref="Slider"/> pilot.</summary>
    public double SliderLastCommitted => _sliderLastCommitted;

    /// <summary>Total number of <see cref="Slider.ValueChanged"/> callbacks observed.</summary>
    public int SliderChangeCount => _sliderChangeCount;

    /// <summary>Total number of <see cref="Slider.ValueCommitted"/> callbacks observed.</summary>
    public int SliderCommitCount => _sliderCommitCount;

    /// <summary>Current live value of the Wave 8B <see cref="NumericField"/> pilot.</summary>
    public double NumericValue => _numericValue;

    /// <summary>Total number of <see cref="NumericField.ValueChanged"/> callbacks observed.</summary>
    public int NumericChangeCount => _numericChangeCount;

    /// <summary>Whether the Wave 8B <see cref="Slider"/> and <see cref="NumericField"/> pilots are disabled.</summary>
    public bool PilotsDisabled => _pilotsDisabled;

    /// <summary>Whether the Wave 8B <see cref="NumericField"/> pilot is read-only.</summary>
    public bool NumericReadOnly => _numericReadOnly;

    /// <summary>Whether M16 Probe #4 reset overrides (<c>p-4 px-5 border-0 bg-transparent</c>) are active on the pilots.</summary>
    public bool UsePilotStyleReset => _usePilotStyleReset;

    /// <summary>Mounted Wave 8B <see cref="Slider"/> pilot instance (available after first render).</summary>
    public Slider? MountedSlider { get; private set; }

    /// <summary>Mounted Wave 8B <see cref="NumericField"/> pilot instance (available after first render).</summary>
    public NumericField? MountedNumericField { get; private set; }

    /// <summary>Component identifier of <see cref="MountedSlider"/>.</summary>
    public ComponentId MountedSliderId { get; private set; }

    /// <summary>Component identifier of <see cref="MountedNumericField"/>.</summary>
    public ComponentId MountedNumericFieldId { get; private set; }

    /// <summary>Result of the most recent <see cref="FrameBuilder.TryFindDuplicateTarget"/> scan.</summary>
    public bool LastHadDuplicateTarget { get; private set; }

    /// <summary>Last diagnostic captured when <see cref="LastHadDuplicateTarget"/> was <c>true</c>.</summary>
    public DuplicateTargetDiagnostic LastDuplicateDiagnostic { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        bool isOwned = b.OwnerId.IsValid;
        uint ownerValue = isOwned ? b.OwnerId.Value : selfId.Value;

        Style cardStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            GapRow = 8f,
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style titleStyle = Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        Style subtitleStyle = Style.Default with { FontSize = 11f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        Style sectionStyle = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        Style rowStyle = Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 8f };
        Style columnsStyle = Style.Default with { Width = Dimension.Percent(100f), Direction = FlexDirection.Row, AlignItems = AlignItems.Stretch, GapColumn = 12f };
        Style columnCardStyle = Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Column,
            Padding = Edges.All(10f),
            GapRow = 7f,
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };

        _ = b.OpenCol(in cardStyle, ownerValue, 100u);
        try
        {
            _ = b.Text(in titleStyle, "Lane C — Wave 8A Buttons & Wave 8B Slider / NumericField Pilots"u8);
            _ = b.Text(
                in subtitleStyle,
                isOwned
                    ? "Owner scope active: live GetInteraction, Button overloads, and ported Slider/NumericField pilots."u8
                    : "Pre-A8a standalone mode (OwnerId=None): public InteractionPresets, SimpleEventSlot, OnEvent & TryFindDuplicateTarget."u8);

            // Compact 2-column layout fitting 960 x 620 — both columns emit BEFORE TryFindDuplicateTarget.
            _ = b.OpenRow(in columnsStyle);
            try
            {
                // Left column: Wave 8A (C8a) interaction queries, buttons, disabled pattern & duplicate demo.
                _ = b.OpenCol(in columnCardStyle);
                try
                {
                    RenderWave8ASection(ref b, isOwned, ownerValue, in titleStyle, in subtitleStyle, in sectionStyle, in rowStyle);
                }
                finally { b.CloseCol(); }

                // Right column: Wave 8B (C8b) ported Slider & NumericField pilots.
                _ = b.OpenCol(in columnCardStyle);
                try
                {
                    RenderWave8BPilotsSection(ref b, selfId, isOwned, ownerValue, in subtitleStyle, in sectionStyle, in rowStyle);
                }
                finally { b.CloseCol(); }
            }
            finally { b.CloseRow(); }

            // Live zero-GC duplicate-target scan across BOTH Wave 8A and Wave 8B subtrees.
            bool hasDuplicate = b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic diag);
            LastHadDuplicateTarget = hasDuplicate;
            LastDuplicateDiagnostic = diag;
            Style statusStyle = Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(hasDuplicate ? ThemeColorId.Warning : ThemeColorId.StatusSuccess),
            };
            if (hasDuplicate)
            {
                _ = b.Text(in statusStyle, $"Duplicate target detected: key={diag.StableKey}, nodes=({diag.FirstNodeIndex}, {diag.DuplicateNodeIndex})");
            }
            else
            {
                _ = b.Text(in statusStyle, "Duplicate targets: none (0 collisions across Wave 8A + 8B)"u8);
            }
        }
        finally { b.CloseCol(); }
    }

    private void RenderWave8ASection(
        scoped ref FrameBuilder b,
        bool isOwned,
        uint ownerValue,
        in Style titleStyle,
        in Style subtitleStyle,
        in Style sectionStyle,
        in Style rowStyle)
    {
        // 1. Default-key single-target Counter button (key = 1).
        _ = b.Text(in sectionStyle, "1. Default-Key Counter (key = 1)"u8);
        _ = b.OpenRow(in rowStyle);
        try
        {
            if (isOwned) { _ = b.Button($"Count: {_counter}"); }
            else { RenderFallbackButton(ref b, ownerValue, CounterKey, $"Count: {_counter}"); }
        }
        finally { b.CloseRow(); }

        // 2. Keyed Down / Up Stepper row with live InteractionState indicators.
        _ = b.Text(in sectionStyle, "2. Keyed Stepper (Down=2, Up=3) + Interaction"u8);
        InteractionState downState = QueryState(in b, isOwned, ownerValue, StepDownKey);
        InteractionState upState = QueryState(in b, isOwned, ownerValue, StepUpKey);
        _ = b.OpenRow(in rowStyle);
        try
        {
            if (isOwned)
            {
                _ = b.Button("Decrease"u8, key: StepDownKey);
                _ = b.Text(in titleStyle, $"Val: {_stepperValue}");
                _ = b.Button($"Increase ({_stepperValue})", key: StepUpKey);
            }
            else
            {
                RenderFallbackButton(ref b, ownerValue, StepDownKey, "Decrease"u8);
                _ = b.Text(in titleStyle, $"Val: {_stepperValue}");
                RenderFallbackButton(ref b, ownerValue, StepUpKey, $"Increase ({_stepperValue})");
            }
        }
        finally { b.CloseRow(); }

        _ = b.Text(
            in subtitleStyle,
            $"Down[H={Flag(downState.IsHovered)} P={Flag(downState.IsPressed)} F={Flag(downState.IsFocused)} R={Flag(downState.ShowFocusRing)}] Up[H={Flag(upState.IsHovered)} P={Flag(upState.IsPressed)} F={Flag(upState.IsFocused)} R={Flag(upState.ShowFocusRing)}]");

        // 3. Disabled control pattern (omits GetInteraction, interactive flags, and event slot when disabled).
        _ = b.Text(in sectionStyle, "3. Disabled Control Pattern"u8);
        _ = b.OpenRow(in rowStyle);
        try
        {
            ReadOnlySpan<byte> toggleLabel = _sampleDisabled ? "Enable Sample"u8 : "Disable Sample"u8;
            if (isOwned) { _ = b.Button(toggleLabel, key: ToggleDisabledKey); }
            else { RenderFallbackButton(ref b, ownerValue, ToggleDisabledKey, toggleLabel); }

            if (_sampleDisabled)
            {
                Style disabledStyle = FrameBuilder.ButtonDefaultStyle with
                {
                    MinHeight = Dimension.Px(36f),
                    FlexShrink = 0f,
                    Padding = new Edges(8f, 14f, 8f, 14f),
                    BorderWidth = 1f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                    BorderRadius = Corners.All(8f),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                };
                Style disabledText = Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted) };
                _ = b.OpenBox(in disabledStyle, ownerValue, DisabledSampleKey, InteractionPresets.None, ElementNode.NoEventSlot);
                try { _ = b.Text(in disabledText, $"Disabled ({_disabledSampleClicks})"); }
                finally { b.CloseBox(); }
            }
            else if (isOwned) { _ = b.Button($"Enabled ({_disabledSampleClicks})", key: DisabledSampleKey); }
            else { RenderFallbackButton(ref b, ownerValue, DisabledSampleKey, $"Enabled ({_disabledSampleClicks})"); }
        }
        finally { b.CloseRow(); }

        // 4. Duplicate-target injection demo trigger.
        _ = b.Text(in sectionStyle, "4. Duplicate-Target Diagnostic Demo"u8);
        _ = b.OpenRow(in rowStyle);
        try
        {
            ReadOnlySpan<byte> dupToggleLabel = _injectDuplicateDemo ? "Clear Duplicate"u8 : "Inject Duplicate Key"u8;
            if (isOwned)
            {
                _ = b.Button(dupToggleLabel, key: ToggleDuplicateDemoKey);
                if (_injectDuplicateDemo) { _ = b.Button("Colliding Key"u8, key: ToggleDuplicateDemoKey); }
            }
            else
            {
                RenderFallbackButton(ref b, ownerValue, ToggleDuplicateDemoKey, dupToggleLabel);
                if (_injectDuplicateDemo) { RenderFallbackButton(ref b, ownerValue, ToggleDuplicateDemoKey, "Colliding Key"u8); }
            }
        }
        finally { b.CloseRow(); }
    }

    private void RenderWave8BPilotsSection(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        bool isOwned,
        uint ownerValue,
        in Style subtitleStyle,
        in Style sectionStyle,
        in Style rowStyle)
    {
        _ = b.Text(in sectionStyle, "5. Wave 8B Pilots — Controls & StyleOverride Toggles"u8);
        _ = b.OpenRow(in rowStyle);
        try
        {
            ReadOnlySpan<byte> disabledLabel = _pilotsDisabled ? "Enable Pilots"u8 : "Disable Pilots"u8;
            ReadOnlySpan<byte> readOnlyLabel = _numericReadOnly ? "ReadOnly: On"u8 : "ReadOnly: Off"u8;
            ReadOnlySpan<byte> resetLabel = _usePilotStyleReset ? "Reset: On"u8 : "Reset: Off"u8;

            if (isOwned)
            {
                _ = b.Button(disabledLabel, key: TogglePilotsDisabledKey);
                _ = b.Button(readOnlyLabel, key: ToggleNumericReadOnlyKey);
                _ = b.Button(resetLabel, key: TogglePilotStyleResetKey);
            }
            else
            {
                RenderFallbackButton(ref b, ownerValue, TogglePilotsDisabledKey, disabledLabel);
                RenderFallbackButton(ref b, ownerValue, ToggleNumericReadOnlyKey, readOnlyLabel);
                RenderFallbackButton(ref b, ownerValue, TogglePilotStyleResetKey, resetLabel);
            }
        }
        finally { b.CloseRow(); }

        StyleOverride pilotStyle = _usePilotStyleReset ? BuildPilotResetStyle() : BuildPilotDefaultStyle();

        // 6. Ported Slider pilot (GetInteraction + InteractionPresets.Drag + SimpleEventSlot -> OnEvent).
        _ = b.Text(in sectionStyle, "6. Slider Pilot (Drag, Keyboard, Commit)"u8);
        if (!b.TryGetChild(selfId, SliderChildTypeId, 1u, out Slider? slider, out ComponentId sliderId))
        {
            slider = new Slider();
            sliderId = b.MountChild(selfId, SliderChildTypeId, 1u, slider);
        }

        MountedSlider = slider;
        MountedSliderId = sliderId;
        slider.Value = _sliderValue;
        slider.Min = 0.0;
        slider.Max = 100.0;
        slider.Step = 5.0;
        slider.ShowValueLabel = true;
        slider.ValueFormat = "F0";
        slider.Disabled = _pilotsDisabled;
        slider.AriaLabel = "Pilot slider";
        slider.TestId = "lane-c-pilot-slider";
        slider.ValueChanged = _onSliderChanged;
        slider.ValueCommitted = _onSliderCommitted;
        slider.Style = pilotStyle;
        b.RenderChild(slider, sliderId, paramsChanged: true);

        _ = b.Text(
            in subtitleStyle,
            $"Slider={_sliderValue:F0} changes={_sliderChangeCount} commits={_sliderCommitCount} committed={_sliderLastCommitted:F0}");

        // 7. Ported NumericField pilot (SimpleEventSlot steppers + specialized TextInputUtf8Sync/IME).
        _ = b.Text(in sectionStyle, "7. NumericField Pilot (Steppers, IME, ReadOnly)"u8);
        if (!b.TryGetChild(selfId, NumericChildTypeId, 1u, out NumericField? numeric, out ComponentId numericId))
        {
            numeric = new NumericField();
            numericId = b.MountChild(selfId, NumericChildTypeId, 1u, numeric);
        }

        MountedNumericField = numeric;
        MountedNumericFieldId = numericId;
        numeric.Value = _numericValue;
        numeric.Min = 0.0;
        numeric.Max = 200.0;
        numeric.Step = 1.0;
        numeric.Decimals = 1;
        numeric.Suffix = "pt";
        numeric.Disabled = _pilotsDisabled;
        numeric.ReadOnly = _numericReadOnly;
        numeric.AriaLabel = "Pilot numeric field";
        numeric.TestId = "lane-c-pilot-numeric";
        numeric.ValueChanged = _onNumericChanged;
        numeric.Style = pilotStyle;
        b.RenderChild(numeric, numericId, paramsChanged: true);

        _ = b.Text(
            in subtitleStyle,
            $"Numeric={_numericValue:F1}pt changes={_numericChangeCount} disabled={Flag(_pilotsDisabled)} readonly={Flag(_numericReadOnly)}");
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        switch (e.StableKey)
        {
            case CounterKey: _counter++; break;
            case StepDownKey: _stepperValue--; break;
            case StepUpKey: _stepperValue++; break;
            case ToggleDisabledKey: _sampleDisabled = !_sampleDisabled; break;
            case DisabledSampleKey when !_sampleDisabled: _disabledSampleClicks++; break;
            case ToggleDuplicateDemoKey: _injectDuplicateDemo = !_injectDuplicateDemo; break;
            case TogglePilotsDisabledKey: _pilotsDisabled = !_pilotsDisabled; break;
            case ToggleNumericReadOnlyKey: _numericReadOnly = !_numericReadOnly; break;
            case TogglePilotStyleResetKey: _usePilotStyleReset = !_usePilotStyleReset; break;
            default: return;
        }

        StateHasChanged();
    }

    private static StyleOverride BuildPilotResetStyle()
    {
        Style baseValues = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            BorderWidth = 1f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        var baseOverride = new StyleOverride(
            in baseValues,
            StyleOverrideMask.Width |
            StyleOverrideMask.PaddingTop |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.PaddingBottom |
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);

        Style resetValues = Style.Default with
        {
            Padding = new Edges(0f, 20f, 0f, 20f),
            BorderWidth = 0f,
            Background = ColorToken.Transparent,
        };
        var resetOverride = new StyleOverride(
            in resetValues,
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);

        return StyleOverride.Merge(in baseOverride, in resetOverride);
    }

    private static StyleOverride BuildPilotDefaultStyle() =>
        StyleOverride.None.WithWidth(Dimension.Percent(100f));

    private static void OnSliderChanged(object owner, double value)
    {
        var self = (LaneCShowcasePage)owner;
        self._sliderValue = value;
        self._sliderChangeCount++;
        self.StateHasChanged();
    }

    private static void OnSliderCommitted(object owner, double value)
    {
        var self = (LaneCShowcasePage)owner;
        self._sliderLastCommitted = value;
        self._sliderCommitCount++;
        self.StateHasChanged();
    }

    private static void OnNumericChanged(object owner, double value)
    {
        var self = (LaneCShowcasePage)owner;
        self._numericValue = value;
        self._numericChangeCount++;
        self.StateHasChanged();
    }

    private static InteractionState QueryState(scoped in FrameBuilder b, bool isOwned, uint ownerValue, uint key)
    {
        if (isOwned) { return b.GetInteraction(key); }
        if (b.IsInteractionSuppressed) { return default; }
        return new InteractionState(
            b.IsHovered(ownerValue, key),
            b.IsPressed(ownerValue, key),
            b.IsFocused(ownerValue, key),
            b.ShouldShowFocusRing(ownerValue, key));
    }

    private static void RenderFallbackButton(ref FrameBuilder b, uint ownerValue, uint key, scoped ReadOnlySpan<byte> label)
    {
        bool suppressed = b.IsInteractionSuppressed;
        Style style = BuildFallbackStyle(in b, ownerValue, key, suppressed);
        Style textStyle = FallbackLabelStyle;
        _ = b.OpenButton(in style, ownerValue, key, InteractionPresets.Button, ElementNode.SimpleEventSlot, applyDefaultFocusRing: !suppressed);
        try { _ = b.Text(in textStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot); }
        finally { b.CloseButton(); }
    }

    private static void RenderFallbackButton(
        ref FrameBuilder b,
        uint ownerValue,
        uint key,
        [InterpolatedStringHandlerArgument(nameof(b))] scoped ArenaInterpolatedStringHandler label)
    {
        bool suppressed = b.IsInteractionSuppressed;
        Style style = BuildFallbackStyle(in b, ownerValue, key, suppressed);
        Style textStyle = FallbackLabelStyle;
        _ = b.OpenButton(in style, ownerValue, key, InteractionPresets.Button, ElementNode.SimpleEventSlot, applyDefaultFocusRing: !suppressed);
        try { _ = b.Text(in textStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot); }
        finally { b.CloseButton(); }
    }

    private static Style BuildFallbackStyle(scoped in FrameBuilder b, uint ownerValue, uint key, bool suppressed)
    {
        bool pressed = !suppressed && b.IsPressed(ownerValue, key);
        bool hovered = !suppressed && b.IsHovered(ownerValue, key);
        ThemeColorId bg = pressed ? ThemeColorId.SurfaceElevated : hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface;
        return FrameBuilder.ButtonDefaultStyle with
        {
            MinHeight = Dimension.Px(36f),
            FlexShrink = 0f,
            Padding = new Edges(8f, 14f, 8f, 14f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(bg),
        };
    }

    private static Style FallbackLabelStyle => Style.Default with
    {
        FontSize = 13f,
        FontWeight = 600,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static ReadOnlySpan<byte> Flag(bool value) => value ? "1"u8 : "0"u8;
}
