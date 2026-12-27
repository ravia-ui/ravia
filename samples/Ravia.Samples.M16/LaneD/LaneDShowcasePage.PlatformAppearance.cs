using Acme.Controls;
using Ravia.Host;

namespace Ravia.Samples.M16.LaneD;

public sealed partial class LaneDShowcasePage
{
    /// <summary>Stable key for the focused <c>&lt;TextInput&gt;</c> inside the <c>D9b</c> sandbox.</summary>
    public const uint FocusedInputKey = 500u;

    /// <summary>Stable key for switching appearance while keeping <see cref="FocusedInputKey"/> focused.</summary>
    public const uint SwitchWhileFocusedKey = 501u;

    /// <summary>Stable key for the active <c>PointerCapture</c> drag pad.</summary>
    public const uint DragPadKey = 502u;

    /// <summary>Stable key for toggling simulated OS High Contrast.</summary>
    public const uint ToggleHighContrastKey = 503u;

    /// <summary>Stable key for toggling simulated OS Reduced Transparency.</summary>
    public const uint ToggleReducedTransparencyKey = 504u;

    /// <summary>Stable key for probing <see cref="HostAppearanceCoordinator.TryReloadProvider"/> invalid-reload rejection.</summary>
    public const uint InvalidReloadProbeKey = 505u;

    private static readonly IStyleProvider s_invalidReloadProbe = new InvalidReloadProbeProvider();

    private IAppearanceService? _hostAppearance;
    private bool _inProgrammaticAppearanceSwitch;
    private bool _awaitingPostSwitchRender;
    private bool _focusedInputActive;
    private bool _focusedInputPreservedAfterSwitch;
    private bool _switchProbeAppliedToHostWindow;
    private int _hostSwitchCount;
    private int _inputEventCount;
    private int _inputSyntheticCommitCount;
    private bool _dragPadCaptured;
    private int _dragPadMoveCount;
    private bool _simulateHighContrast;
    private bool _simulateReducedTransparency;
    private bool _invalidReloadRejected;
    private bool _invalidReloadRetainedLastGood;

    /// <summary>Total <c>Input</c>/<c>Change</c>/<c>Submit</c> events observed from the displayed <see cref="FocusedInputKey"/> <c>&lt;TextInput&gt;</c>.</summary>
    public int InputEventCount => _inputEventCount;

    /// <summary>Count of synthetic input commits observed during programmatic appearance switches (must stay <c>0</c>).</summary>
    public int InputSyntheticCommitCount => _inputSyntheticCommitCount;

    /// <summary>True when the displayed <see cref="FocusedInputKey"/> <c>&lt;TextInput&gt;</c> currently owns focus on this page's host window.</summary>
    public bool FocusedInputActive => _focusedInputActive;

    /// <summary>True when the displayed <see cref="FocusedInputKey"/> <c>&lt;TextInput&gt;</c> remained focused through the post-switch frame.</summary>
    public bool FocusedInputPreservedAfterSwitch => _focusedInputPreservedAfterSwitch;

    /// <summary>True when <see cref="SwitchWhileFocusedKey"/> switched the real host <see cref="IAppearanceService"/> owning the displayed input.</summary>
    public bool SwitchProbeAppliedToHostWindow => _switchProbeAppliedToHostWindow;

    /// <summary>Count of programmatic appearance switches applied to the page's owning host window.</summary>
    public int HostSwitchCount => _hostSwitchCount;

    /// <summary>True while the interactive <c>PointerCapture</c> drag pad currently holds active capture.</summary>
    public bool DragPadCaptured => _dragPadCaptured;

    /// <summary>Count of pointer-move events delivered to the drag pad while captured.</summary>
    public int DragPadMoveCount => _dragPadMoveCount;

    /// <summary>True when simulated OS High Contrast is enabled on the sandboxed windows.</summary>
    public bool SimulateHighContrast => _simulateHighContrast;

    /// <summary>True when simulated OS Reduced Transparency is enabled on the sandboxed windows.</summary>
    public bool SimulateReducedTransparency => _simulateReducedTransparency;

    /// <summary>True after <see cref="InvalidReloadProbeKey"/> confirmed invalid reload rejection.</summary>
    public bool InvalidReloadRejected => _invalidReloadRejected;

    /// <summary>True after <see cref="InvalidReloadProbeKey"/> confirmed last-good retention through an OS scheme switch.</summary>
    public bool InvalidReloadRetainedLastGood => _invalidReloadRetainedLastGood;

    private void RenderPlatformAppearanceSection(ref FrameBuilder b)
    {
        if (!b.TryReadCascadingValue(name: null, out IAppearanceService? liveAppearance) || liveAppearance is null)
        {
            _ = Bridge.TryGetService<IAppearanceService>(out liveAppearance);
        }

        _hostAppearance = liveAppearance;
        _focusedInputActive =
            b.Interaction.FocusedComponentId == b.OwnerId.Value &&
            b.Interaction.FocusedStableKey == FocusedInputKey;
        if (_awaitingPostSwitchRender)
        {
            _awaitingPostSwitchRender = false;
            _inProgrammaticAppearanceSwitch = false;
            _focusedInputPreservedAfterSwitch = _focusedInputActive;
        }

        var prefs = new AccessibilityPreferences(
            prefersReducedTransparency: _simulateReducedTransparency,
            prefersHighContrast: _simulateHighContrast,
            systemColorScheme: _coordinator.OsColorScheme);
        FramePacketFlags packetFlags = prefs.ToFramePacketFlags();
        ColorToken padBackground = prefs.ShouldDegradeGlass
            ? FxFallbackPolicy.ResolveFallbackFill(
                explicitFallback: ColorToken.FromTheme(ThemeColorId.Surface),
                baseBackground: ColorToken.FromHexRgba(0xFFFFFF20u),
                defaultSurface: ColorToken.FromTheme(ThemeColorId.Surface))
            : ColorToken.FromTheme(_dragPadCaptured ? ThemeColorId.Accent : ThemeColorId.Surface);

        Ravia.Style section = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 6f,
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in section, stableKey: 510u);

        Ravia.Style head = Ravia.Style.Default with
        {
            FontSize = 13.5f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in head, "D9b Platform Appearance (Focused Input, Pointer Capture, HC/RT Opaque Fallback, F5 Reload Seam)"u8, stableKey: 511u);

        Ravia.Style controlsRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 6f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenRow(in controlsRow, stableKey: 520u);

        Ravia.Style inputStyle = Ravia.Style.Default with
        {
            Width = Dimension.Px(220f),
            Height = Dimension.Px(30f),
            Padding = Edges.Symmetric(4f, 8f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            FontSize = 13f,
        };
        _ = b.TextInput(
            in inputStyle,
            value: null,
            hasControlledValue: false,
            componentId: b.OwnerId.Value,
            stableKey: FocusedInputKey,
            eventSlotId: ElementNode.SimpleEventSlot);

        RenderChip(ref b, "Switch While Focused"u8, active: false, SwitchWhileFocusedKey, 525u, focusable: false, preserveFocus: true);
        RenderChip(ref b, _simulateHighContrast ? "HC: ON"u8 : "HC: OFF"u8, _simulateHighContrast, ToggleHighContrastKey, 526u);
        RenderChip(ref b, _simulateReducedTransparency ? "RT: ON"u8 : "RT: OFF"u8, _simulateReducedTransparency, ToggleReducedTransparencyKey, 527u);
        RenderChip(ref b, "F5 Invalid Reload"u8, _invalidReloadRetainedLastGood, InvalidReloadProbeKey, 528u);

        b.CloseRow();

        Ravia.Style dragRow = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenRow(in dragRow, stableKey: 530u);

        Ravia.Style padStyle = Ravia.Style.Default with
        {
            Width = Dimension.Px(190f),
            Height = Dimension.Px(32f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(_dragPadCaptured ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = padBackground,
        };
        _ = b.OpenBox(
            in padStyle,
            componentId: b.OwnerId.Value,
            stableKey: DragPadKey,
            interaction: InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.PointerMove | InteractionFlags.Hoverable,
            eventSlotId: ElementNode.SimpleEventSlot);
        Ravia.Style padText = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in padText, _dragPadCaptured ? "Drag Pad (CAPTURED)"u8 : "Drag Pad (Hold & Switch)"u8, stableKey: 531u);
        b.CloseBox();

        Ravia.Style status = Ravia.Style.Default with
        {
            FontSize = 12.5f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(
            in status,
            $"Glass: {(prefs.ShouldDegradeGlass ? "OPAQUE" : "active")} | Flags: 0x{(uint)packetFlags:X} | Moves: {_dragPadMoveCount} | SynthCommits: {_inputSyntheticCommitCount} | F5: {(_invalidReloadRetainedLastGood ? "RETAINED" : (_invalidReloadRejected ? "rejected" : "idle"))}",
            stableKey: 532u);

        b.CloseRow();
        b.CloseCol();
    }

    private bool HandlePlatformAppearanceEvent(in UiEvent e)
    {
        if (e.StableKey == FocusedInputKey)
        {
            if (e.Kind is UiEventKind.Input or UiEventKind.Change or UiEventKind.Submit)
            {
                _inputEventCount++;
                if (_inProgrammaticAppearanceSwitch || _awaitingPostSwitchRender)
                {
                    _inputSyntheticCommitCount++;
                }

                return true;
            }

            return false;
        }

        if (e.StableKey == DragPadKey)
        {
            switch (e.Kind)
            {
                case UiEventKind.PointerDown:
                    _dragPadCaptured = true;
                    return true;
                case UiEventKind.PointerMove:
                    if (_dragPadCaptured)
                    {
                        _dragPadMoveCount++;
                        return true;
                    }

                    return false;
                case UiEventKind.PointerUp:
                case UiEventKind.PointerCancel:
                    _dragPadCaptured = false;
                    return true;
                default:
                    return false;
            }
        }

        if (e.Kind != UiEventKind.Click)
        {
            return false;
        }

        switch (e.StableKey)
        {
            case SwitchWhileFocusedKey:
                RunSwitchWhileFocused();
                return true;
            case ToggleHighContrastKey:
                _simulateHighContrast = !_simulateHighContrast;
                ApplySimulatedAccessibilityPreferences();
                return true;
            case ToggleReducedTransparencyKey:
                _simulateReducedTransparency = !_simulateReducedTransparency;
                ApplySimulatedAccessibilityPreferences();
                return true;
            case InvalidReloadProbeKey:
                RunInvalidReloadProbe();
                return true;
            default:
                return false;
        }
    }

    private void RunSwitchWhileFocused()
    {
        _inProgrammaticAppearanceSwitch = true;
        _awaitingPostSwitchRender = true;

        if (_hostAppearance is not null)
        {
            _switchProbeAppliedToHostWindow = true;
            AppearanceSnapshot hostSnap = _hostAppearance.Current;
            bool hostToCompactDark = hostSnap.EffectiveColorScheme != SystemColorScheme.Dark;
            if (_hostAppearance.TryGetProvider(M16FakeStyleProviders.CompactId, out IStyleProvider? compactProvider) &&
                _hostAppearance.TryGetProvider(M16FakeStyleProviders.GlassId, out IStyleProvider? glassProvider))
            {
                _ = compactProvider;
                _ = glassProvider;
                _ = _hostAppearance.SetDesignSystem(
                    hostToCompactDark ? M16FakeStyleProviders.CompactId : M16FakeStyleProviders.GlassId);
            }

            _ = _hostAppearance.SetColorScheme(hostToCompactDark ? ColorScheme.Dark : ColorScheme.Light);
            _hostSwitchCount++;
        }
        else
        {
            _switchProbeAppliedToHostWindow = false;
        }

        AppearanceSnapshot snap = _winA.Handle.Current;
        bool toCompactDark = snap.EffectiveSystemId != M16FakeStyleProviders.CompactId;
        _ = _winA.Handle.SetDesignSystem(toCompactDark ? M16FakeStyleProviders.CompactId : M16FakeStyleProviders.GlassId);
        _ = _winA.Handle.SetColorScheme(toCompactDark ? ColorScheme.Dark : ColorScheme.Light);
        FlushAndStepAll();
    }

    private void ApplySimulatedAccessibilityPreferences()
    {
        var prefs = new AccessibilityPreferences(
            prefersReducedTransparency: _simulateReducedTransparency,
            prefersHighContrast: _simulateHighContrast,
            systemColorScheme: _coordinator.OsColorScheme);
        _ = _winA.Controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);
        _ = _winB.Controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);
        if (_winC is not null && !_winC.Handle.IsDisposed)
        {
            _ = _winC.Controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);
        }

        FlushAndStepAll();
    }

    private void RunInvalidReloadProbe()
    {
        IStyleProvider? before = _coordinator.ActiveProvider;
        _invalidReloadRejected = !_coordinator.TryReloadProvider(s_invalidReloadProbe);
        _coordinator.SetOsColorScheme(
            _coordinator.OsColorScheme == SystemColorScheme.Dark
                ? SystemColorScheme.Light
                : SystemColorScheme.Dark);
        FlushAndStepAll();
        _invalidReloadRetainedLastGood = _invalidReloadRejected && ReferenceEquals(_coordinator.ActiveProvider, before);
    }

    private void ResetPlatformAppearanceState()
    {
        _inProgrammaticAppearanceSwitch = false;
        _awaitingPostSwitchRender = false;
        _focusedInputActive = false;
        _focusedInputPreservedAfterSwitch = false;
        _switchProbeAppliedToHostWindow = false;
        _hostSwitchCount = 0;
        _inputEventCount = 0;
        _inputSyntheticCommitCount = 0;
        _dragPadCaptured = false;
        _dragPadMoveCount = 0;
        _simulateHighContrast = false;
        _simulateReducedTransparency = false;
        _invalidReloadRejected = false;
        _invalidReloadRetainedLastGood = false;
    }

    private sealed class InvalidReloadProbeProvider : IStyleProvider
    {
        public DesignSystemId Id => M16FakeStyleProviders.GlassId;
        public string Name => "Glass";
        public uint Version => 0u;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            _ = key;
            _ = target;
            _ = impact;
            return false;
        }

        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact)
        {
            _ = classId;
            _ = state;
            _ = breakpoint;
            _ = target;
            _ = impact;
            return false;
        }
    }
}
