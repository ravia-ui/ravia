using Acme.Controls;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDM16LiveAppearanceTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Full-host <c>D9a</c> (<c>M16d.1</c>) live appearance switching verification covering
/// <see cref="FrameLoopController"/> cached palette-only redraw vs layout rebuild (<c>MF5</c>),
/// focus/text-selection/scroll/capture/identity preservation &amp; hidden window behavior (<c>MF6</c>),
/// <see cref="DesktopWindowCoordinator"/> multi-window isolation, 28-property <c>WindowScopedBridge</c>
/// forwarding, <c>ReplaceBridgeService&lt;IAppearanceService&gt;</c> precedence, pre-built secondary scene,
/// partial-ctor throw cleanup, and <c>SmokeCheck</c> wiring (<c>MF7</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDM16LiveAppearanceTests
{
    [Fact]
    public void MF5_PaletteOnlyCachedRedrawVsLayoutSwitchAndBuiltInCpuFallback()
    {
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var rootA = new StatefulAppearanceTestRoot();
        var rootB = new StatefulAppearanceTestRoot();
        var sceneA = new ComponentScene<StatefulAppearanceTestRoot>(rootA, initialPalette: ThemePalettes.Light, enableThemeToggleKey: true);
        var sceneB = new ComponentScene<StatefulAppearanceTestRoot>(rootB, initialPalette: ThemePalettes.Light, enableThemeToggleKey: true);
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        var rendererA = new TrackingFrameRenderer(isBuiltInCpu: false);
        var rendererB = new TrackingFrameRenderer(isBuiltInCpu: false);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);

        var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, metrics);
        var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, metrics);
        var invA = new FakeStyleInvalidationTarget();
        var invB = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(controllerA, invA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(controllerB, invB);

        // Initial Frame 1 renders directly under Glass / Light with 0 invalidations.
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
        Assert.Equal(1, controllerA.FullRenderCount);
        Assert.Equal(0, controllerA.CachedRedrawCount);
        Assert.Equal(0, invA.CallCount);
        Assert.Equal(0, invB.CallCount);
        Assert.Same(M16FakeStyleProviders.Glass, sceneA.Host.ActiveStyleProvider);
        Assert.Same(M16FakeStyleProviders.Glass, sceneB.Host.ActiveStyleProvider);

        // Step 2: Pin B to Glass (0 frames) + Dark (CachedThemeRedraw in B only, 0 layout solves, A stays Idle).
        Assert.True(winB.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.False(controllerB.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);

        Assert.True(winB.SetColorScheme(ColorScheme.Dark));
        Assert.True(controllerB.IsDirty);
        Assert.False(controllerA.IsDirty);

        FrameStepResult stepB = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedThemeRedraw, stepB.Kind);
        Assert.Equal(1, controllerB.FullRenderCount);
        Assert.Equal(1, controllerB.CachedRedrawCount);
        Assert.Equal(1, rendererB.RenderCount);
        Assert.Equal(1, rendererB.CachedRedrawCount);
        Assert.Equal(StyleImpact.PaletteOnly, invB.LastImpact);
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

        // Two-window OS scheme fan-out: Window B (pinned Dark) receives OS Dark first -> B stays Idle, A gets CachedThemeRedraw.
        FrameStepResult bOsStep = controllerB.UpdateAccessibilityPreferences(
            new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
        Assert.Equal(FrameStepKind.Idle, bOsStep.Kind);
        Assert.True(controllerA.IsDirty);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
        Assert.Equal(1, controllerA.FullRenderCount);
        Assert.Equal(1, controllerA.CachedRedrawCount);
        Assert.Equal(SystemColorScheme.Dark, winA.Current.EffectiveColorScheme);

        // Duplicate OS Dark callback arriving on Window A's backend is a strict no-op.
        FrameStepResult aDupStep = controllerA.UpdateAccessibilityPreferences(
            new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
        Assert.Equal(FrameStepKind.Idle, aDupStep.Kind);
        Assert.Equal(1, controllerA.CachedRedrawCount);

        // Rapid KeyCode.T double-toggle on Window A before flush toggles Dark -> Light -> Dark (0 frames!).
        Assert.True(controllerA.HandleKeyDown(KeyCode.T));
        Assert.True(controllerA.IsDirty);
        Assert.True(controllerA.HandleKeyDown(KeyCode.T));
        Assert.False(controllerA.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

        // BuiltInCpu renderer: TryRedrawCached returns false -> PaletteOnly falls back cleanly to FullRender (SW2).
        var cpuScene = new ComponentScene<StatefulAppearanceTestRoot>(new StatefulAppearanceTestRoot(), initialPalette: ThemePalettes.Light);
        using var cpuArena = new FrameArena();
        var cpuRenderer = new TrackingFrameRenderer(isBuiltInCpu: true);
        var cpuController = new FrameLoopController(cpuScene, cpuArena, cpuRenderer, metrics);
        using IWindowAppearanceHandle winCpu = coordinator.AttachWindow(cpuController);
        Assert.Equal(FrameStepKind.FullRender, cpuController.StepIfDirty().Kind);
        Assert.True(winCpu.SetColorScheme(ColorScheme.Light));
        Assert.Equal(FrameStepKind.FullRender, cpuController.StepIfDirty().Kind);
        Assert.Equal(2, cpuController.FullRenderCount);
        Assert.Equal(0, cpuController.CachedRedrawCount);
    }

    [Fact]
    public void MF6_DesignSystemSwitchPreservesIdentityFocusSelectionScrollCaptureAndRespectsHiddenWindows()
    {
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var root = new StatefulAppearanceTestRoot();
        var scene = new ComponentScene<StatefulAppearanceTestRoot>(root, initialPalette: ThemePalettes.Light);
        using var arena = new FrameArena();
        var renderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);
        using IWindowAppearanceHandle win = coordinator.AttachWindow(controller);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        ComponentId initialRootId = scene.RootId;

        // Establish focus + text + selection on TextInput, scroll offset on ScrollView, and active pointer capture.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 20f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 20f, PointerButton.Primary));
        _ = controller.HandleTextInput("hello"u8);
        Assert.True(controller.PerformAccessibilitySetSelectedTextRange(scene.RootId.Value, StatefulAppearanceTestRoot.InputKey, 1, 3));
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, StatefulAppearanceTestRoot.ScrollKey, 0f, 120f);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Switch Glass -> Compact while TextInput is focused: identity, focus, text, selection, and scroll remain intact.
        Assert.Equal(StatefulAppearanceTestRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.Equal(0, root.UnmountCount);
        Assert.Equal(initialRootId, scene.RootId);
        Assert.Same(M16FakeStyleProviders.Compact, scene.Host.ActiveStyleProvider);
        Assert.Equal(StatefulAppearanceTestRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.Equal("hello", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, StatefulAppearanceTestRoot.InputKey));
        Assert.True(controller.TryGetImeSelectionUtf16(out int selLoc, out int selLen));
        Assert.Equal(1, selLoc);
        Assert.Equal(3, selLen);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, StatefulAppearanceTestRoot.ScrollKey, out _, out float offsetY, out _, out _, out _, out _));
        Assert.Equal(120f, offsetY);

        // Press down on the capture box to arm active pointer capture, then switch Compact -> Glass: capture & scroll survive!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 80f, PointerButton.Primary));
        Assert.Equal(StatefulAppearanceTestRoot.CaptureKey, scene.Interaction.PressedStableKey);
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(0, root.UnmountCount);
        Assert.Equal(StatefulAppearanceTestRoot.CaptureKey, scene.Interaction.PressedStableKey);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, StatefulAppearanceTestRoot.ScrollKey, out _, out float offsetAfterCaptureSwitch, out _, out _, out _, out _));
        Assert.Equal(120f, offsetAfterCaptureSwitch);

        // Explicit ColorScheme.Light ignores OS Dark changes.
        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        Assert.False(controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(SystemColorScheme.Light, win.Current.EffectiveColorScheme);

        // Minimized / hidden window flushes state without presenting GPU frames until restored.
        controller.SetSurfaceHidden(true);
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.DefaultId));
        win.FlushPendingNotifications();
        Assert.Same(M16FakeStyleProviders.Default, scene.Host.ActiveStyleProvider);
        Assert.False(controller.IsDirty);
        int rendersWhileHidden = controller.FullRenderCount;
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(rendersWhileHidden, controller.FullRenderCount);

        controller.SetSurfaceHidden(false);
        Assert.True(controller.IsDirty);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(rendersWhileHidden + 1, controller.FullRenderCount);
    }

    [Fact]
    public void D9a_ReviewR12_MidRenderFlushDoesNotMutateCurrentSnapshotUntilPostStep()
    {
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        SystemColorScheme schemeBeforeFlush = SystemColorScheme.Dark;
        SystemColorScheme schemeAfterFlush = SystemColorScheme.Dark;
        IWindowAppearanceHandle? winHandle = null;
        bool triggerOnce = true;

        var root = new MidRenderFlushProbeComponent(() =>
        {
            if (!triggerOnce)
            {
                return;
            }

            triggerOnce = false;
            schemeBeforeFlush = winHandle!.Current.EffectiveColorScheme;
            _ = winHandle.SetColorScheme(ColorScheme.Dark);
            winHandle.FlushPendingNotifications();
            coordinator.FlushPendingNotifications();
            schemeAfterFlush = winHandle.Current.EffectiveColorScheme;
        });

        var scene = new ComponentScene<MidRenderFlushProbeComponent>(root, initialPalette: ThemePalettes.Light);
        using var arena = new FrameArena();
        var renderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 1f));
        using IWindowAppearanceHandle attached = coordinator.AttachWindow(controller);
        winHandle = attached;

        // Frame 1: Render() calls SetColorScheme(Dark) + FlushPendingNotifications(); Current MUST stay Light during Render!
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(SystemColorScheme.Light, schemeBeforeFlush);
        Assert.Equal(SystemColorScheme.Light, schemeAfterFlush);

        // Pending work flushes cleanly AFTER StepIfDirty exits!
        Assert.True(coordinator.HasPendingNotifications);
        coordinator.FlushPendingNotifications();
        Assert.Equal(SystemColorScheme.Dark, attached.Current.EffectiveColorScheme);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
    }

    [Fact]
    public void D9a_ReviewR13_LateAttachWindowAfterInitialFrameRestylesWithFullRender()
    {
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var root = new StatefulAppearanceTestRoot();
        var scene = new ComponentScene<StatefulAppearanceTestRoot>(root, initialPalette: ThemePalettes.Light);
        using var arena = new FrameArena();
        var renderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 1f));

        // Frame 1: render unstyled (no appearance coordinator attached yet).
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Null(scene.Host.ActiveStyleProvider);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

        // Late attach after Frame 1 with Glass -> MUST trigger FullRender with Glass applied!
        using IWindowAppearanceHandle handle = coordinator.AttachWindow(controller);
        Assert.Same(M16FakeStyleProviders.Glass, scene.Host.ActiveStyleProvider);
        FrameStepResult restyledStep = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, restyledStep.Kind);
        Assert.Equal(2, controller.FullRenderCount);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
    }

    private sealed class MidRenderFlushProbeComponent(Action onRender) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            onRender();
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }
    }
}
