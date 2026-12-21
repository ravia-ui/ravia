using System.Runtime.CompilerServices;

namespace Ravia.Samples.M15.LaneC;

/// <summary>
/// Isolated Wave 8 showcase page owned by Lane C (<c>C8a</c> / <c>C8b</c>), strictly using public
/// <see cref="FrameBuilder"/> APIs (non-friend) so it compiles and runs both before and after <c>A8a</c>
/// enables automatic <see cref="FrameBuilder.OwnerId"/> entry on <see cref="ComponentHost"/>.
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

    private int _counter;
    private int _stepperValue = 10;
    private int _disabledSampleClicks;
    private bool _sampleDisabled = true;
    private bool _injectDuplicateDemo;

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
            Direction = FlexDirection.Column,
            Padding = Edges.All(16f),
            GapRow = 10f,
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style titleStyle = Style.Default with { FontSize = 15f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        Style subtitleStyle = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        Style sectionStyle = Style.Default with { FontSize = 12f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        Style rowStyle = Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 8f };

        _ = b.OpenCol(in cardStyle, ownerValue, 100u);
        try
        {
            _ = b.Text(in titleStyle, "Lane C — Interaction Queries, Simple Buttons & Target Diagnostics (C8a)"u8);
            _ = b.Text(
                in subtitleStyle,
                isOwned
                    ? "Owner scope active: live FrameBuilder.GetInteraction + FrameBuilder.Button overloads."u8
                    : "Pre-A8a standalone mode (OwnerId=None): public InteractionPresets, SimpleEventSlot, OnEvent & TryFindDuplicateTarget."u8);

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
            _ = b.Text(in sectionStyle, "2. Keyed Stepper Row (Down=2, Up=3) + Interaction Indicators"u8);
            InteractionState downState = QueryState(in b, isOwned, ownerValue, StepDownKey);
            InteractionState upState = QueryState(in b, isOwned, ownerValue, StepUpKey);
            _ = b.OpenRow(in rowStyle);
            try
            {
                if (isOwned)
                {
                    _ = b.Button("Decrease"u8, key: StepDownKey);
                    _ = b.Text(in titleStyle, $"Value: {_stepperValue}");
                    _ = b.Button($"Increase ({_stepperValue})", key: StepUpKey);
                }
                else
                {
                    RenderFallbackButton(ref b, ownerValue, StepDownKey, "Decrease"u8);
                    _ = b.Text(in titleStyle, $"Value: {_stepperValue}");
                    RenderFallbackButton(ref b, ownerValue, StepUpKey, $"Increase ({_stepperValue})");
                }
            }
            finally { b.CloseRow(); }

            _ = b.Text(
                in subtitleStyle,
                $"Down[H={Flag(downState.IsHovered)} P={Flag(downState.IsPressed)} F={Flag(downState.IsFocused)} R={Flag(downState.ShowFocusRing)}]  Up[H={Flag(upState.IsHovered)} P={Flag(upState.IsPressed)} F={Flag(upState.IsFocused)} R={Flag(upState.ShowFocusRing)}]");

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
                        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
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

            // 4. Live zero-GC duplicate-target diagnostic check.
            _ = b.Text(in sectionStyle, "4. Live Zero-GC Duplicate-Target Diagnostics"u8);
            _ = b.OpenRow(in rowStyle);
            try
            {
                ReadOnlySpan<byte> dupToggleLabel = _injectDuplicateDemo ? "Clear Duplicate Demo"u8 : "Inject Duplicate Key"u8;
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
                _ = b.Text(in statusStyle, "Duplicate targets: none (0 collisions)"u8);
            }
        }
        finally { b.CloseCol(); }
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
            default: return;
        }

        StateHasChanged();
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
