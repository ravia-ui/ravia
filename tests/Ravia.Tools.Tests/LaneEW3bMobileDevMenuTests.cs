using System.Net;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("LaneEW3bNonParallel")]
public sealed class LaneEW3bMobileDevMenuTests
{
    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback) { callback(); return true; }
    }

    private sealed class DevMenuTestApp : RaviaComponent
    {
        public int ButtonClicks { get; private set; }
        public int PinchCount { get; private set; }
        public bool LastPinchCancelled { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootNode = b.OpenCol(in root, self.Value, 1u);
            b.RegisterGestureTarget(self.Value, 1u, rootNode, 2, GestureCapabilities.Pinch);

            Style btn = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(12f, float.NaN, float.NaN, 12f),
                Width = Dimension.Px(120f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.OpenBox(in btn, self.Value, 2u, InteractionFlags.Clickable, eventSlotId: 1);
            Style txt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, "App Button"u8, self.Value, 3u);
            b.CloseBox();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ButtonClicks++;
                StateHasChanged();
            }
            else if (slotId == 2 && e.Kind is UiEventKind.PinchStart or UiEventKind.PinchUpdate or UiEventKind.PinchEnd)
            {
                PinchCount++;
                if (e.Kind == UiEventKind.PinchEnd)
                {
                    LastPinchCancelled = true;
                }
            }
        }
    }

    private static void TapPoint(FrameLoopController controller, float x, float y, InputModality modality = InputModality.Touch)
    {
        var down = new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, modality: modality);
        var up = new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, modality: modality);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
    }

    [Fact]
    public async Task SteadyStateZeroGc_PerfPillAndDevMenuAllTabs_AndCheckpointRollbackClean()
    {
        RaviaDiagnosticsNetworkStore.Default.Clear();
        using (var handler = new RaviaDiagnosticsHttpHandler(new StubOkHandler()))
        using (var http = new HttpClient(handler))
        {
            using HttpResponseMessage _ = await http.GetAsync("https://api.example.com/v1/demo?token=secret");
        }

        var app = new DevMenuTestApp();
        using RaviaTestHost<DevMenuTestApp> host = RaviaTestHost.Create(
            app,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("ZeroGcDevMenu", Port: 0));

        agent.RecordRuntimeError(new InvalidOperationException("Sample zero-GC runtime error"), "TestSource");

        // Open Dev Menu + Perf Pill via cross-OS Ctrl+Shift+D (Meta+Shift+D on Apple also supported).
        KeyModifiers devMenuMods = (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
            ? KeyModifiers.Meta | KeyModifiers.Shift
            : KeyModifiers.Control | KeyModifiers.Shift;
        Assert.True(host.Controller.HandleKeyDown(KeyCode.D, devMenuMods, isRepeat: false));
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);

        foreach (DevMenuTab tab in new[] { DevMenuTab.Controls, DevMenuTab.Errors, DevMenuTab.Network })
        {
            agent.DevMenuState.ActiveTab = tab;
            // Warm up frame + overlay + ProcessMetrics cache.
            for (int w = 0; w < 4; w++)
            {
                host.Controller.MarkDirty();
                _ = host.Controller.StepIfDirty();
            }

            ZeroGcAssert.AssertZeroAllocations(() =>
            {
                host.Controller.MarkDirty();
                _ = host.Controller.StepIfDirty();
            }, warmupIterations: 3, measuredIterations: 10);

            // ArenaOverlayCheckpoint rollback must leave zero sentinel nodes in the active arena!
            ReadOnlySpan<ElementNode> nodes = host.Controller.Arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                Assert.NotEqual(DiagnosticsOverlayIds.SentinelComponentId, nodes[i].ComponentId);
            }
        }
    }

    [Fact]
    public void SurfaceTimeoutCancelsDiagnosticsHoldAndPointerLatch()
    {
        using var arena = new FrameArena();
        SurfaceTimeoutRecoveryTestsSupport.Display display = new() { Delay = 1250 };
        var loop = display.Create(arena);
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            loop, new InlineSyncDispatcher(), new RaviaDiagnosticsHostOptions("HoldTimeout", Port: 0));
        var recognizer = new TouchScrollGestureRecognizer(loop);
        for (int id = 1; id <= 3; id++)
            recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, id, id * 10, 20, 1));
        Assert.True(loop.NextGestureTimerDelaySeconds > 0);
        agent.DevMenuState.AddHitRegion(0, 0, 10, 10, DevMenuAction.ToggleDevMenu);
        var down = new PointerInputEvent(PointerEventKind.Down, 5, 5, PointerButton.Primary);
        Assert.True(agent.DevMenuState.HandlePointerEvent(in down, true, false, out _, out _));

        loop.StepIfDirty();
        for (int id = 1; id <= 3; id++)
            Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, id, id * 10, 20, 2)));
        Assert.True(loop.RequestSurfaceProbe());
        display.Status = RaviaStatus.Ok;
        Assert.Equal(FrameStepKind.FullRender, loop.StepScheduledFrame(display.Ticket).Kind);
        Assert.False(loop.InputBlocked);
        Assert.Equal(-1f, loop.NextGestureTimerDelaySeconds);
        Assert.False(loop.TickGestureTimers(1f));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        var up = new PointerInputEvent(PointerEventKind.Up, 5, 5, PointerButton.Primary);
        Assert.False(agent.DevMenuState.HandlePointerEvent(in up, true, false, out _, out _));
    }

    [Fact]
    public void ThreeFingerLongPress_ViaTouchScrollGestureRecognizer_OpensDevMenu_AndResetsPinchAndPress()
    {
        var app = new DevMenuTestApp();
        using RaviaTestHost<DevMenuTestApp> host = RaviaTestHost.Create(
            app,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("ThreeFingerTest", Port: 0));
        var recognizer = new TouchScrollGestureRecognizer(host.Controller);

        // Idle: NextGestureTimerDelaySeconds == -1f (0% idle CPU).
        Assert.Equal(-1f, host.Controller.NextGestureTimerDelaySeconds);

        // 2 fingers only: must NOT arm 3-finger hold.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 1, x: 100f, y: 200f, timestampSeconds: 1.0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 2, x: 200f, y: 200f, timestampSeconds: 1.01));
        Assert.Equal(-1f, host.Controller.NextGestureTimerDelaySeconds);

        // Promote to 2-finger pinch.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 1, x: 90f, y: 200f, timestampSeconds: 1.02));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 2, x: 210f, y: 200f, timestampSeconds: 1.02));
        Assert.True(recognizer.IsPinching);

        // 3rd finger down -> arms 0.60 s hold timer!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 3, x: 150f, y: 260f, timestampSeconds: 1.05));
        Assert.InRange(host.Controller.NextGestureTimerDelaySeconds, 0.50f, 0.61f);
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);

        // Advance timer past 0.60 s -> opens Dev Menu AND calls TouchScrollGestureRecognizer.Reset()!
        bool fired = host.Controller.TickGestureTimers(0.62f);
        Assert.True(fired);
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);
        Assert.False(recognizer.IsPinching);
        Assert.False(recognizer.HasActivePointer);
        Assert.True(app.LastPinchCancelled);
        Assert.Equal(-1f, host.Controller.NextGestureTimerDelaySeconds);

        // Verify drift > 24 pt cancels 3-finger hold.
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 10, x: 100f, y: 200f, timestampSeconds: 2.0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 11, x: 160f, y: 200f, timestampSeconds: 2.0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 12, x: 220f, y: 200f, timestampSeconds: 2.0));
        Assert.True(host.Controller.NextGestureTimerDelaySeconds > 0f);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 10, x: 140f, y: 200f, timestampSeconds: 2.1)); // 40 pt > 24 pt
        Assert.Equal(-1f, host.Controller.NextGestureTimerDelaySeconds);
        Assert.False(host.Controller.TickGestureTimers(1.0f));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
    }

    [Fact]
    public void LatchedTaps_F12PreservesPerfPill_RtlAndTextScaleIsolation_AndCustomThemeBaselinePreserved()
    {
        var app = new DevMenuTestApp();
        using RaviaTestHost<DevMenuTestApp> host = RaviaTestHost.Create(
            app,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });

        // Set a distinct custom @theme baseline palette before attaching Dev Menu.
        ThemePalette customBaseline = ThemePalettes.Dark;
        ThemeColorRgba customAccent = ThemeColorRgba.FromHexRgba(0xFF00AAFF);
        customBaseline.SetColor(ThemeColorId.Accent, customAccent);
        host.Controller.SwapThemePalette(in customBaseline);
        _ = host.Controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("LatchedDevMenuTest", Port: 0));
        _ = host.Controller.StepIfDirty();

#if DEBUG
        // Touch modality defaults ShowPerfPill = true unless RAVIA_PERF_PILL=0.
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);
#endif

        // Pressing F12 while ShowPerfPill is visible MUST open Box-Model/Pick-Mode and preserve ShowPerfPill!
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None, isRepeat: false));
        Assert.True(agent.CurrentOverlayOptions.ShowBoxModel);
        Assert.True(agent.CurrentOverlayOptions.PickMode);
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);

        // Pressing F12 again dismisses inspector overlay while STILL preserving ShowPerfPill!
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None, isRepeat: false));
        Assert.False(agent.CurrentOverlayOptions.ShowBoxModel);
        Assert.False(agent.CurrentOverlayOptions.PickMode);
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);

        // Repeat Cmd+Shift+D MUST be consumed (true) without toggling Dev Menu; Alt+Cmd+Shift+D must be ignored (false).
        KeyModifiers chordMods = (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
            ? KeyModifiers.Meta | KeyModifiers.Shift
            : KeyModifiers.Control | KeyModifiers.Shift;
        Assert.True(host.Controller.HandleKeyDown(KeyCode.D, chordMods, isRepeat: true));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        Assert.False(host.Controller.HandleKeyDown(KeyCode.D, chordMods | KeyModifiers.Alt, isRepeat: false));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);

        // 1-tap Perf Pill opens Dev Menu (single toggle across Down + Up, never double-toggles).
        host.Controller.MarkDirty();
        _ = host.Controller.StepIfDirty();
        Assert.True(agent.DevMenuState.TryGetHitRegion(DevMenuAction.ToggleDevMenu, out DevMenuHitRegion pillRegion));
        TapPoint(host.Controller, pillRegion.X + (pillRegion.Width * 0.5f), pillRegion.Y + (pillRegion.Height * 0.5f));
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);
        _ = host.Controller.StepIfDirty();

        // Toggle Direction -> RTL, and Text Scale -> 1.25x -> 1.5x, verifying hit regions stay exact under RTL + 1.5x!
        Assert.True(agent.DevMenuState.TryGetHitRegion(DevMenuAction.ToggleDirection, out DevMenuHitRegion dirBtn));
        TapPoint(host.Controller, dirBtn.X + (dirBtn.Width * 0.5f), dirBtn.Y + (dirBtn.Height * 0.5f));
        _ = host.Controller.StepIfDirty();
        Assert.Equal(TextDirection.Rtl, host.Controller.Scene.DiagnosticsComponentHost!.DirectionOverride);

        Assert.True(agent.DevMenuState.TryGetHitRegion(DevMenuAction.CycleTextScale, out DevMenuHitRegion scaleBtn));
        TapPoint(host.Controller, scaleBtn.X + (scaleBtn.Width * 0.5f), scaleBtn.Y + (scaleBtn.Height * 0.5f));
        _ = host.Controller.StepIfDirty();
        Assert.Equal(1.25f, host.Controller.AccessibilityPreferences.OsTextScale, precision: 2);

        TapPoint(host.Controller, scaleBtn.X + (scaleBtn.Width * 0.5f), scaleBtn.Y + (scaleBtn.Height * 0.5f));
        _ = host.Controller.StepIfDirty();
        Assert.Equal(1.5f, host.Controller.AccessibilityPreferences.OsTextScale, precision: 2);

        // Even under RTL + 1.5x OsTextScale, CycleTheme button coordinates stay invariant and cycle all 5 presets back to custom @theme!
        Assert.True(agent.DevMenuState.TryGetHitRegion(DevMenuAction.CycleTheme, out DevMenuHitRegion themeBtn));
        for (int i = 0; i < 4; i++)
        {
            TapPoint(host.Controller, themeBtn.X + (themeBtn.Width * 0.5f), themeBtn.Y + (themeBtn.Height * 0.5f));
            _ = host.Controller.StepIfDirty();
        }

        Assert.True(host.Controller.AccessibilityPreferences.PrefersHighContrast);

        // 5th tap restores custom @theme baseline identically!
        TapPoint(host.Controller, themeBtn.X + (themeBtn.Width * 0.5f), themeBtn.Y + (themeBtn.Height * 0.5f));
        _ = host.Controller.StepIfDirty();
        Assert.Equal(customAccent, host.Controller.ActivePalette.GetColor(ThemeColorId.Accent));
        Assert.False(host.Controller.AccessibilityPreferences.PrefersHighContrast);

        // Outside-dismiss tap directly over underlying App Button (x=40, y=24) MUST close drawer WITHOUT clicking App Button!
        int clicksBefore = app.ButtonClicks;
        TapPoint(host.Controller, 40f, 24f);
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        Assert.Equal(clicksBefore, app.ButtonClicks);

        // Regression #6: PointerDown on Perf Pill followed by HandlePointerCancel() clears overlay latch
        // so subsequent Down/Up on the underlying App Button reaches the app cleanly!
        var downPill = new PointerInputEvent(PointerEventKind.Down, pillRegion.X + 10f, pillRegion.Y + 10f, PointerButton.Primary, modality: InputModality.Touch);
        Assert.True(host.Controller.HandlePointerEvent(in downPill));
        _ = host.Controller.HandlePointerCancel();
        TapPoint(host.Controller, 40f, 24f);
        Assert.Equal(clicksBefore + 1, app.ButtonClicks);
    }

    [Fact]
    public void ThreeFingerHold_InterleavedTouchMoveAndTickHold_DoesNotDoubleCountElapsedTime()
    {
        var app = new DevMenuTestApp();
        using RaviaTestHost<DevMenuTestApp> host = RaviaTestHost.Create(
            app,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("NoDoubleCount", Port: 0));
        var recognizer = new TouchScrollGestureRecognizer(host.Controller);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 100f, 200f, timestampSeconds: 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 160f, 200f, timestampSeconds: 1.00));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, 220f, 200f, timestampSeconds: 1.00));

        // Interleave TickHold(0.20) + TouchMove at t=1.20 + TickHold(0.15) + TouchMove at t=1.35:
        // Total true elapsed is 0.35 s (< 0.60 s); without advancing _lastTouchTimestamp in TickHold,
        // double-counting would reach 0.70 s and fire prematurely!
        Assert.False(host.Controller.TickGestureTimers(0.20f));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 102f, 200f, timestampSeconds: 1.20));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        Assert.False(host.Controller.TickGestureTimers(0.15f));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 162f, 200f, timestampSeconds: 1.35));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);

        // Advancing another 0.20 s brings total elapsed to 0.55 s (< 0.60 s) -> still must not fire.
        Assert.False(host.Controller.TickGestureTimers(0.20f));
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);

        // TouchMove at t=1.65 (+0.10 s beyond advanced timestamp 1.55) brings total to 0.65 s >= 0.60 s -> fires cleanly!
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 3, 222f, 200f, timestampSeconds: 1.65));
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);
    }

    [Fact]
    public async Task SetOverlayRpc_PreservesPerfPillAndDevMenuWhenOmitted_AndClearsWhenExplicitlyFalse()
    {
        var app = new DevMenuTestApp();
        using RaviaTestHost<DevMenuTestApp> host = RaviaTestHost.Create(
            app,
            new RaviaTestHostOptions { LogicalWidth = 420f, LogicalHeight = 640f, InputModality = InputModality.Touch });
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("SetOverlayPreserve", Port: 0));

        // Ensure both ShowPerfPill and ShowDevMenu are active.
        KeyModifiers chordMods = (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
            ? KeyModifiers.Meta | KeyModifiers.Shift
            : KeyModifiers.Control | KeyModifiers.Shift;
        _ = host.Controller.HandleKeyDown(KeyCode.D, chordMods, isRepeat: false);
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);

        // Simulate IDE attach sending diagnostics.setOverlay WITHOUT showPerfPill / showDevMenu fields!
        using var ws = new System.Net.WebSockets.ClientWebSocket();
        await ws.ConnectAsync(agent.BoundEndpoint, CancellationToken.None);
        byte[] reqBytes = System.Text.Encoding.UTF8.GetBytes(
            """{"jsonrpc":"2.0","id":1,"method":"diagnostics.setOverlay","params":{"showBoxModel":true,"showHud":true,"showSafeAreas":false,"showMemoizationFlash":false,"pickMode":false}}""");
        await ws.SendAsync(reqBytes, System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);
        byte[] recvBuf = new byte[4096];
        _ = await ws.ReceiveAsync(recvBuf, CancellationToken.None);

        Assert.True(agent.CurrentOverlayOptions.ShowBoxModel);
        Assert.True(agent.CurrentOverlayOptions.ShowPerfPill);
        Assert.True(agent.CurrentOverlayOptions.ShowDevMenu);

        // Explicit false via RaviaRemoteDriver.ClearOverlayAsync() MUST clear both!
        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        await driver.ClearOverlayAsync();
        Assert.False(agent.CurrentOverlayOptions.ShowPerfPill);
        Assert.False(agent.CurrentOverlayOptions.ShowDevMenu);
    }

    private sealed class StubOkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
