using Acme.Controls;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Samples.M16.LaneD;

/// <summary>
/// Interactive <c>D9a</c> (<c>M16d.1</c>) Live Appearance Switching showcase demonstrating
/// <see cref="HostAppearanceCoordinator"/>, all 6 steps of the M16 Window Experiment, batched
/// UI-thread coalescing, equal-value pins, unknown-ID rejection, OS scheme fan-out, palette-only
/// cached redraw vs full layout rebuild counters, <c>BuiltInCpu</c> fallback, disposal safety,
/// and <c>0 B</c> steady-state GC allocation.
/// </summary>
public sealed partial class LaneDShowcasePage : RaviaComponent
{
    private const uint AppSystemKeyBase = 100u;
    private const uint AppSchemeKeyBase = 110u;
    private const uint OsSchemeToggleKey = 120u;
    private const uint UnknownIdKey = 121u;
    private const uint WinBPinGlassKey = 200u;
    private const uint WinBPinDarkKey = 201u;
    private const uint WinBClearSystemKey = 202u;
    private const uint WinBClearSchemeKey = 203u;
    private const uint OpenLateCKey = 300u;
    private const uint QueueCloseCKey = 301u;
    private const uint ToggleCpuModeKey = 302u;

    /// <summary>Stable key for the one-click 6-step Window Experiment runner button.</summary>
    public const uint RunSixStepKey = 400u;

    /// <summary>Stable key for the batched <c>Glass + Dark + Compact</c> coalescing button.</summary>
    public const uint BatchCoalesceKey = 401u;

    /// <summary>Stable key for resetting the multi-window appearance sandbox.</summary>
    public const uint ResetKey = 402u;

    private static readonly ViewportMetrics WindowMetrics = ViewportMetrics.FromLogical(320f, 180f, 1f);

    private readonly Queue<Action> _uiQueue = new(8);
    private HostAppearanceCoordinator _coordinator;
    private SimulatedWindow _winA;
    private SimulatedWindow _winB;
    private SimulatedWindow? _winC;
    private FakeStyleInvalidationTarget? _lastWinCTarget;
    private bool _simulateCpuRenderer;
    private bool _unknownRejected;
    private int _lastBatchInvalidationDelta;
    private int _lastBatchFrameDelta;
    private bool _disposed;

    /// <summary>Creates the interactive <c>D9a</c> live appearance switching showcase.</summary>
    public LaneDShowcasePage()
    {
        _coordinator = CreateCoordinator();
        _winA = CreateSimulatedWindow("Window A", _simulateCpuRenderer);
        _winB = CreateSimulatedWindow("Window B", _simulateCpuRenderer);
    }

    /// <summary>True after the 6-step Window Experiment button ran and passed every invariant.</summary>
    public bool SixStepExperimentPassed { get; private set; }

    /// <summary>Number of invalidation callbacks observed on Window C after disposal (must stay <c>0</c>).</summary>
    public int WindowCDisposedCallbackCount { get; private set; }

    /// <summary>Invalidation count delta recorded by the last <c>Batch G+D+C</c> demo action.</summary>
    public int LastBatchInvalidationDelta => _lastBatchInvalidationDelta;

    /// <summary>Frame count delta recorded by the last <c>Batch G+D+C</c> demo action.</summary>
    public int LastBatchFrameDelta => _lastBatchFrameDelta;

    /// <summary>True once the self-contained <see cref="HostAppearanceCoordinator"/> has been disposed.</summary>
    public bool IsCoordinatorDisposed => _coordinator.IsDisposed;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Ravia.Style rootStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 8f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in rootStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        RenderHeader(ref b);
        RenderAppControls(ref b);
        RenderWindowControls(ref b);
        RenderWindowCards(ref b);
        RenderPlatformAppearanceSection(ref b);
        RenderStatusFooter(ref b);

        b.CloseCol();
    }

    private void RenderHeader(ref FrameBuilder b)
    {
        Ravia.Style row = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in row, stableKey: 10u);

        Ravia.Style title = Ravia.Style.Default with
        {
            FontSize = 15f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in title, "D9a Live Appearance Switching (HostAppearanceCoordinator, 6-Step Window Experiment, 0 B GC)"u8, stableKey: 11u);

        Ravia.Style actions = Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = 6f };
        _ = b.OpenRow(in actions, stableKey: 12u);
        RenderChip(ref b, "Run 6-Step"u8, SixStepExperimentPassed, RunSixStepKey, 450u);
        RenderChip(ref b, "Batch G+D+C"u8, _lastBatchInvalidationDelta == 1 && _lastBatchFrameDelta == 1, BatchCoalesceKey, 451u);
        RenderChip(ref b, _simulateCpuRenderer ? "Renderer: CPU"u8 : "Renderer: GPU"u8, _simulateCpuRenderer, ToggleCpuModeKey, 452u);
        RenderChip(ref b, "Reset"u8, active: false, ResetKey, 453u);
        b.CloseRow();

        b.CloseRow();
    }

    private void RenderAppControls(ref FrameBuilder b)
    {
        AppearanceSnapshot app = _coordinator.Current;
        Ravia.Style row = Ravia.Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 6f };
        _ = b.OpenRow(in row, stableKey: 20u);

        Ravia.Style lbl = Ravia.Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in lbl, "App:"u8, stableKey: 21u);

        RenderChip(ref b, "Default"u8, app.EffectiveSystemId == M16FakeStyleProviders.DefaultId, AppSystemKeyBase + 0u, 150u);
        RenderChip(ref b, "Glass"u8, app.EffectiveSystemId == M16FakeStyleProviders.GlassId, AppSystemKeyBase + 1u, 151u);
        RenderChip(ref b, "Compact"u8, app.EffectiveSystemId == M16FakeStyleProviders.CompactId, AppSystemKeyBase + 2u, 152u);
        RenderChip(ref b, "System"u8, app.RequestedColorScheme == ColorScheme.System, AppSchemeKeyBase + 0u, 160u);
        RenderChip(ref b, "Light"u8, app.RequestedColorScheme == ColorScheme.Light, AppSchemeKeyBase + 1u, 161u);
        RenderChip(ref b, "Dark"u8, app.RequestedColorScheme == ColorScheme.Dark, AppSchemeKeyBase + 2u, 162u);
        RenderChip(ref b, _coordinator.OsColorScheme == SystemColorScheme.Dark ? "OS: Dark"u8 : "OS: Light"u8, _coordinator.OsColorScheme == SystemColorScheme.Dark, OsSchemeToggleKey, 170u);
        RenderChip(ref b, "Unknown ID"u8, _unknownRejected, UnknownIdKey, 171u);

        b.CloseRow();
    }

    private void RenderWindowControls(ref FrameBuilder b)
    {
        AppearanceSnapshot snapB = _winB.Handle.Current;
        Ravia.Style row = Ravia.Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 6f };
        _ = b.OpenRow(in row, stableKey: 30u);

        Ravia.Style lbl = Ravia.Style.Default with { FontSize = 13f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in lbl, "Win B / C:"u8, stableKey: 31u);

        RenderChip(ref b, "B: Pin Glass (=)"u8, !snapB.InheritsSystem && snapB.EffectiveSystemId == M16FakeStyleProviders.GlassId, WinBPinGlassKey, 250u);
        RenderChip(ref b, "B: Pin Dark"u8, !snapB.InheritsColorScheme && snapB.EffectiveColorScheme == SystemColorScheme.Dark, WinBPinDarkKey, 251u);
        RenderChip(ref b, "B: Clear Sys"u8, snapB.InheritsSystem, WinBClearSystemKey, 252u);
        RenderChip(ref b, "B: Clear Scheme"u8, snapB.InheritsColorScheme, WinBClearSchemeKey, 253u);
        RenderChip(ref b, "Open Late C"u8, _winC is not null && !_winC.Handle.IsDisposed, OpenLateCKey, 350u);
        RenderChip(ref b, "Queue + Close C"u8, _winC is null && _lastWinCTarget is not null, QueueCloseCKey, 351u);

        b.CloseRow();
    }

    private void RenderWindowCards(ref FrameBuilder b)
    {
        Ravia.Style row = Ravia.Style.Default with { Direction = FlexDirection.Row, GapColumn = 10f, Width = Dimension.Percent(100f) };
        _ = b.OpenRow(in row, stableKey: 40u);

        RenderWindowCard(ref b, "Window A (Inherits)"u8, _winA, cardKey: 50u);
        RenderWindowCard(ref b, "Window B (Overrideable)"u8, _winB, cardKey: 60u);
        RenderWindowCCard(ref b, cardKey: 70u);

        b.CloseRow();
    }

    private static void RenderWindowCard(ref FrameBuilder b, ReadOnlySpan<byte> titleUtf8, SimulatedWindow win, uint cardKey)
    {
        AppearanceSnapshot snap = win.Handle.Current;
        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            GapRow = 4f,
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: cardKey);

        Ravia.Style head = Ravia.Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        Ravia.Style body = Ravia.Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in head, titleUtf8, stableKey: cardKey + 1u);
        _ = b.Text(in body, $"System: {FormatSystemName(snap.EffectiveSystemId)} ({(snap.InheritsSystem ? "inh" : "pin")})", stableKey: cardKey + 2u);
        _ = b.Text(in body, $"Scheme: {FormatScheme(snap.RequestedColorScheme)} -> {FormatEffective(snap.EffectiveColorScheme)} ({(snap.InheritsColorScheme ? "inh" : "pin")})", stableKey: cardKey + 3u);
        _ = b.Text(in body, $"Version: v{snap.StyleVersion} | Inv: {win.Target.CallCount} | Last: 0x{(uint)win.Target.LastImpact:X}", stableKey: cardKey + 4u);
        _ = b.Text(in body, $"Full: {win.Controller.FullRenderCount} | CachedRedraw: {win.Controller.CachedRedrawCount}", stableKey: cardKey + 5u);

        b.CloseCol();
    }

    private void RenderWindowCCard(ref FrameBuilder b, uint cardKey)
    {
        if (_winC is not null && !_winC.Handle.IsDisposed)
        {
            RenderWindowCard(ref b, "Window C (Late-Opened)"u8, _winC, cardKey);
            return;
        }

        Ravia.Style card = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            GapRow = 4f,
            Padding = Edges.All(10f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        };
        _ = b.OpenCol(in card, stableKey: cardKey);

        Ravia.Style head = Ravia.Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        Ravia.Style body = Ravia.Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in head, "Window C (Late / Disposed)"u8, stableKey: cardKey + 1u);
        if (_lastWinCTarget is null)
        {
            _ = b.Text(in body, "Not opened yet. Click 'Open Late C' or 'Run 6-Step'."u8, stableKey: cardKey + 2u);
        }
        else
        {
            _ = b.Text(in body, $"Disposed cleanly | Callbacks after close: {WindowCDisposedCallbackCount}", stableKey: cardKey + 2u);
            _ = b.Text(in body, $"Total C invalidations: {_lastWinCTarget.CallCount} (live windows: {_coordinator.ActiveWindowCount})", stableKey: cardKey + 3u);
        }

        b.CloseCol();
    }

    private void RenderStatusFooter(ref FrameBuilder b)
    {
        Ravia.Style foot = Ravia.Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(
            in foot,
            $"6-Step: {(SixStepExperimentPassed ? "PASS" : "idle")} | Batch delta: inv={_lastBatchInvalidationDelta}, frames={_lastBatchFrameDelta} | Unknown rejected: {(_unknownRejected ? "yes" : "no")} | Active windows: {_coordinator.ActiveWindowCount}",
            stableKey: 80u);
    }

    private static void RenderChip(
        ref FrameBuilder b,
        ReadOnlySpan<byte> labelUtf8,
        bool active,
        uint buttonKey,
        uint textKey,
        bool focusable = true,
        bool preserveFocus = false)
    {
        Ravia.Style btn = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = Edges.Symmetric(4f, 8f),
            BorderRadius = Corners.All(6f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(active ? ThemeColorId.Accent : ThemeColorId.Surface),
        };
        InteractionFlags interaction = focusable
            ? InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable
            : InteractionFlags.Clickable | InteractionFlags.Hoverable;
        uint btnIdx = b.OpenButton(
            in btn,
            componentId: b.OwnerId.Value,
            stableKey: buttonKey,
            interaction: interaction,
            eventSlotId: ElementNode.SimpleEventSlot);
        if (preserveFocus)
        {
            b.MarkPreserveFocus(btnIdx);
        }

        Ravia.Style txt = Ravia.Style.Default with { FontSize = 12.5f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in txt, labelUtf8, stableKey: textKey);
        b.CloseButton();
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (_disposed)
        {
            return;
        }

        if (HandlePlatformAppearanceEvent(in e))
        {
            StateHasChanged();
            return;
        }

        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        switch (e.StableKey)
        {
            case AppSystemKeyBase + 0u:
                _ = _coordinator.SetDesignSystem(M16FakeStyleProviders.DefaultId);
                FlushAndStepAll();
                break;
            case AppSystemKeyBase + 1u:
                _ = _coordinator.SetDesignSystem(M16FakeStyleProviders.GlassId);
                FlushAndStepAll();
                break;
            case AppSystemKeyBase + 2u:
                _ = _coordinator.SetDesignSystem(M16FakeStyleProviders.CompactId);
                FlushAndStepAll();
                break;
            case AppSchemeKeyBase + 0u:
                _ = _coordinator.SetColorScheme(ColorScheme.System);
                FlushAndStepAll();
                break;
            case AppSchemeKeyBase + 1u:
                _ = _coordinator.SetColorScheme(ColorScheme.Light);
                FlushAndStepAll();
                break;
            case AppSchemeKeyBase + 2u:
                _ = _coordinator.SetColorScheme(ColorScheme.Dark);
                FlushAndStepAll();
                break;
            case OsSchemeToggleKey:
                _coordinator.SetOsColorScheme(
                    _coordinator.OsColorScheme == SystemColorScheme.Dark
                        ? SystemColorScheme.Light
                        : SystemColorScheme.Dark);
                FlushAndStepAll();
                break;
            case UnknownIdKey:
                _unknownRejected = !_coordinator.SetDesignSystem(DesignSystemId.FromName("UnknownSystem"));
                break;
            case WinBPinGlassKey:
                _ = _winB.Handle.SetDesignSystem(M16FakeStyleProviders.GlassId);
                FlushAndStepAll();
                break;
            case WinBPinDarkKey:
                _ = _winB.Handle.SetColorScheme(ColorScheme.Dark);
                FlushAndStepAll();
                break;
            case WinBClearSystemKey:
                _ = _winB.Handle.ClearDesignSystemOverride();
                FlushAndStepAll();
                break;
            case WinBClearSchemeKey:
                _ = _winB.Handle.ClearColorSchemeOverride();
                FlushAndStepAll();
                break;
            case OpenLateCKey:
                if (_winC is null || _winC.Handle.IsDisposed)
                {
                    _winC = CreateSimulatedWindow("Window C", _simulateCpuRenderer);
                    _lastWinCTarget = _winC.Target;
                    WindowCDisposedCallbackCount = 0;
                }

                break;
            case QueueCloseCKey:
                RunQueueAndCloseC();
                break;
            case ToggleCpuModeKey:
                _simulateCpuRenderer = !_simulateCpuRenderer;
                ResetSandbox();
                break;
            case BatchCoalesceKey:
                RunBatchCoalesceDemo();
                break;
            case RunSixStepKey:
                RunSixStepExperiment();
                break;
            case ResetKey:
                ResetSandbox();
                break;
            default:
                return;
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeSandbox();
    }

    private void RunSixStepExperiment()
    {
        ResetSandbox();

        // Step 1: A & B start Glass / Light inheriting defaults (0 invalidations).
        bool ok =
            _winA.Handle.Current.EffectiveSystemId == M16FakeStyleProviders.GlassId &&
            _winA.Handle.Current.EffectiveColorScheme == SystemColorScheme.Light &&
            _winA.Handle.Current.InheritsSystem &&
            _winB.Handle.Current.InheritsSystem &&
            _winA.Target.CallCount == 0 &&
            _winB.Target.CallCount == 0;

        // Step 2: Pin B to Glass (equal-value -> 0 frames/invalidations) + Dark (PaletteOnly in B only).
        int bFramesBeforePin = _winB.Controller.TotalPresentedFrames;
        ok &= _winB.Handle.SetDesignSystem(M16FakeStyleProviders.GlassId);
        ok &= !_winB.Handle.Current.InheritsSystem && _winB.Target.CallCount == 0 && _winB.Controller.TotalPresentedFrames == bFramesBeforePin;

        ok &= _winB.Handle.SetColorScheme(ColorScheme.Dark);
        FlushAndStepAll();
        ok &= _winA.Target.CallCount == 0 && _winB.Target.CallCount == 1 && _winB.Target.LastImpact == StyleImpact.PaletteOnly;
        if (!_simulateCpuRenderer)
        {
            ok &= _winB.Controller.CachedRedrawCount == 1 && _winB.Controller.FullRenderCount == 1;
        }

        // Step 3: App selects Compact -> remeasure A only; B keeps Glass / Dark.
        ok &= _coordinator.SetDesignSystem(M16FakeStyleProviders.CompactId);
        FlushAndStepAll();
        ok &= _winA.Handle.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId &&
              _winB.Handle.Current.EffectiveSystemId == M16FakeStyleProviders.GlassId &&
              _winB.Handle.Current.EffectiveColorScheme == SystemColorScheme.Dark &&
              _winB.Target.CallCount == 1;

        // Step 4: Open late Window C -> inherits Compact / Light immediately.
        _winC = CreateSimulatedWindow("Window C", _simulateCpuRenderer);
        _lastWinCTarget = _winC.Target;
        ok &= _winC.Handle.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId &&
              _winC.Handle.Current.EffectiveColorScheme == SystemColorScheme.Light &&
              _winC.Target.CallCount == 0;

        // Step 5: Clear B's system override -> B adopts Compact while keeping Dark.
        ok &= _winB.Handle.ClearDesignSystemOverride();
        FlushAndStepAll();
        ok &= _winB.Handle.Current.InheritsSystem &&
              !_winB.Handle.Current.InheritsColorScheme &&
              _winB.Handle.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId &&
              _winB.Handle.Current.EffectiveColorScheme == SystemColorScheme.Dark;

        // Step 6: Queue OS scheme change and close C before flush -> 0 callbacks on disposed C; A & B live.
        RunQueueAndCloseC();
        ok &= WindowCDisposedCallbackCount == 0 &&
              _winA.Handle.Current.EffectiveColorScheme == SystemColorScheme.Dark &&
              _winB.Handle.Current.EffectiveColorScheme == SystemColorScheme.Dark &&
              _coordinator.ActiveWindowCount == 2;

        SixStepExperimentPassed = ok;
    }

    private void RunBatchCoalesceDemo()
    {
        AppearanceSnapshot current = _winA.Handle.Current;
        bool alreadyCompactDark =
            current.EffectiveSystemId == M16FakeStyleProviders.CompactId &&
            current.EffectiveColorScheme == SystemColorScheme.Dark;

        int invBefore = _winA.Target.CallCount;
        int framesBefore = _winA.Controller.TotalPresentedFrames;
        if (alreadyCompactDark)
        {
            _ = _winA.Handle.SetDesignSystem(M16FakeStyleProviders.GlassId);
            _ = _winA.Handle.SetColorScheme(ColorScheme.Light);
            _ = _winA.Handle.SetDesignSystem(M16FakeStyleProviders.DefaultId);
        }
        else
        {
            _ = _winA.Handle.SetDesignSystem(M16FakeStyleProviders.GlassId);
            _ = _winA.Handle.SetColorScheme(ColorScheme.Dark);
            _ = _winA.Handle.SetDesignSystem(M16FakeStyleProviders.CompactId);
        }

        FlushAndStepAll();
        _lastBatchInvalidationDelta = _winA.Target.CallCount - invBefore;
        _lastBatchFrameDelta = _winA.Controller.TotalPresentedFrames - framesBefore;
    }

    private void RunQueueAndCloseC()
    {
        if (_winC is null || _winC.Handle.IsDisposed)
        {
            _winC = CreateSimulatedWindow("Window C", _simulateCpuRenderer);
            _lastWinCTarget = _winC.Target;
        }

        FakeStyleInvalidationTarget cTarget = _winC.Target;
        int beforeClose = cTarget.CallCount;
        _coordinator.SetOsColorScheme(
            _coordinator.OsColorScheme == SystemColorScheme.Dark
                ? SystemColorScheme.Light
                : SystemColorScheme.Dark);
        _winC.Dispose();
        _winC = null;
        FlushAndStepAll();
        WindowCDisposedCallbackCount = cTarget.CallCount - beforeClose;
    }

    private void FlushAndStepAll()
    {
        while (_uiQueue.Count > 0)
        {
            _uiQueue.Dequeue()();
        }

        _ = _winA.Controller.StepIfDirty();
        _ = _winB.Controller.StepIfDirty();
        if (_winC is not null && !_winC.Handle.IsDisposed)
        {
            _ = _winC.Controller.StepIfDirty();
        }
    }

    private void ResetSandbox()
    {
        DisposeSandbox();
        _uiQueue.Clear();
        _lastWinCTarget = null;
        WindowCDisposedCallbackCount = 0;
        _unknownRejected = false;
        _lastBatchInvalidationDelta = 0;
        _lastBatchFrameDelta = 0;
        SixStepExperimentPassed = false;
        ResetPlatformAppearanceState();
        _coordinator = CreateCoordinator();
        _winA = CreateSimulatedWindow("Window A", _simulateCpuRenderer);
        _winB = CreateSimulatedWindow("Window B", _simulateCpuRenderer);
    }

    private void DisposeSandbox()
    {
        _winC?.Dispose();
        _winC = null;
        _winB.Dispose();
        _winA.Dispose();
        _coordinator.Dispose();
    }

    private HostAppearanceCoordinator CreateCoordinator() =>
        new(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                _uiQueue.Enqueue(action);
                return true;
            },
            isUiThread: static () => true,
            coalesceNotifications: true);

    private SimulatedWindow CreateSimulatedWindow(string title, bool isCpu)
    {
        _ = title;
        var root = new SimulatedWindowRoot();
        var scene = new ComponentScene<SimulatedWindowRoot>(root, initialPalette: ThemePalettes.Light);
        var arena = new FrameArena();
        var renderer = new ShowcaseMockFrameRenderer(isCpu);
        var controller = new FrameLoopController(scene, arena, renderer, WindowMetrics);
        var target = new FakeStyleInvalidationTarget();
        IWindowAppearanceHandle handle = _coordinator.AttachWindow(controller, target);
        _ = controller.StepIfDirty();
        return new SimulatedWindow(arena, controller, target, handle);
    }

    private static string FormatSystemName(DesignSystemId id)
    {
        if (id == M16FakeStyleProviders.GlassId)
        {
            return "Glass";
        }

        if (id == M16FakeStyleProviders.CompactId)
        {
            return "Compact";
        }

        return id == M16FakeStyleProviders.DefaultId ? "Default" : "None";
    }

    private static string FormatScheme(ColorScheme scheme) => scheme switch
    {
        ColorScheme.Light => "Light",
        ColorScheme.Dark => "Dark",
        _ => "System",
    };

    private static string FormatEffective(SystemColorScheme scheme) =>
        scheme == SystemColorScheme.Dark ? "Dark" : "Light";

    private sealed class SimulatedWindow(
        FrameArena arena,
        FrameLoopController controller,
        FakeStyleInvalidationTarget target,
        IWindowAppearanceHandle handle) : IDisposable
    {
        public FrameArena Arena { get; } = arena;
        public FrameLoopController Controller { get; } = controller;
        public FakeStyleInvalidationTarget Target { get; } = target;
        public IWindowAppearanceHandle Handle { get; } = handle;

        public void Dispose()
        {
            Handle.Dispose();
            Arena.Dispose();
        }
    }

    private sealed class SimulatedWindowRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(180f) }, componentId: Id.Value, stableKey: 1u);
            _ = b.Text(Ravia.Style.Default, "Sim"u8, stableKey: 2u);
            b.CloseCol();
        }
    }

    private sealed class ShowcaseMockFrameRenderer(bool isBuiltInCpu) : IFrameRenderer
    {
        private ThemePalette _palette;

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 0, 0);
        public RaviaRenderStats RedrawCached()
        {
            _ = _palette;
            return new RaviaRenderStats(1, 1, 0, 0);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            if (isBuiltInCpu)
            {
                stats = default;
                return false;
            }

            stats = RedrawCached();
            return true;
        }
    }
}
