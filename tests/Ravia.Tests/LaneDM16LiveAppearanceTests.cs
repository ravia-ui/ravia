using System.Diagnostics.CodeAnalysis;
using Acme.Controls;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M16.LaneD;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Full-host <c>D9a</c> (<c>M16d.1</c>) live appearance switching verification covering
/// <see cref="FrameLoopController"/> cached palette-only redraw vs layout rebuild (<c>MF5</c>),
/// focus/text-selection/scroll/capture/identity preservation &amp; hidden window behavior (<c>MF6</c>),
/// <see cref="DesktopWindowCoordinator"/> multi-window isolation, 28-property <c>WindowScopedBridge</c>
/// forwarding, <c>ReplaceBridgeService&lt;IAppearanceService&gt;</c> precedence, pre-built secondary scene,
/// partial-ctor throw cleanup, <c>SmokeCheck</c> wiring (<c>MF7</c>), <see cref="LaneDShowcasePage"/>
/// interactivity, <c>0 B</c> steady-state GC, and <c>&lt;= 1,000</c> LOC modularity (<c>MF8</c>).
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
    public async Task MF7_DesktopCoordinatorMultiWindowBridgeForwardingOverridePrecedenceAndSmokeCheck()
    {
        // 1. Multi-window DesktopWindowCoordinator with RaviaAppBuilder.UseAppearance(...):
        //    verifies per-window IAppearanceService via [Inject], Bridge.TryGetService, [CascadingParameter],
        //    RaviaWindowAppearanceExtensions.TryGetAppearance, 28-property WindowScopedBridge forwarding,
        //    late secondary window (both component and pre-built ComponentScene), OS scheme fan-out, and disposal.
        var customPrefs = new InMemoryPreferences();
        customPrefs.SetString("lane-d", "ok");

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("D9a Multi-Window")
            .UseAppearance(
                M16FakeStyleProviders.All,
                initialSystem: M16FakeStyleProviders.GlassId,
                initialColorScheme: ColorScheme.System)
            .RegisterBridgeService<IPreferences>(customPrefs, ownsLifetime: false)
            .UseRoot(sp => new MultiWindowProbeRoot(sp.GetService(typeof(IAppearanceService)) as IAppearanceService));

        RaviaAppConfiguration config = builder.BuildConfiguration();
        var driver = new FakeDesktopAppearanceDriver(initialOsScheme: SystemColorScheme.Light);

        MultiWindowProbeRoot? rootA = null;
        MultiWindowProbeRoot? rootB = null;
        MultiWindowProbeRoot? rootC = null;
        ComponentScene<MultiWindowProbeRoot>? prebuiltSceneC = null;
        IWindowAppearanceHandle? handleA = null;
        IWindowAppearanceHandle? handleB = null;
        IWindowAppearanceHandle? handleC = null;
        HostAppearanceCoordinator? appCoord = null;
        int idleTimeoutsObserved = 0;

        driver.OnPumpTurn = (turn, lastTimeout) =>
        {
            if (lastTimeout is null)
            {
                idleTimeoutsObserved++;
            }

            if (turn == 1)
            {
                IRaviaWindow main = driver.Coordinator!.MainWindow!;
                Assert.True(main.TryGetAppearance(out handleA));
                rootA = driver.PrimaryRoot;
                Assert.NotNull(rootA);
                Assert.Same(handleA, rootA!.InjectedAppearance);
                Assert.Same(handleA, rootA.CascadedAppearance);
                Assert.True(rootA.ProbeBridge.TryGetService<IAppearanceService>(out IAppearanceService? bridgeAppA));
                Assert.Same(handleA, bridgeAppA);
                Assert.True(rootA.ProbeBridge.TryGetService<HostAppearanceCoordinator>(out appCoord));
                Assert.NotNull(appCoord);

                // Verify defaulted IRaviaBridge properties are forwarded through WindowScopedBridge (not Unsupported*!).
                Assert.Same(driver.Coordinator, rootA.ProbeBridge.Windows);
                Assert.Same(customPrefs, rootA.ProbeBridge.Preferences);
                Assert.Equal("ok", rootA.ProbeBridge.Preferences.GetString("lane-d", string.Empty));

                // Open Window B via IWindowManager (synchronous on UI thread).
                ValueTask<IRaviaWindow?> openB = driver.Coordinator.OpenWindowAsync(
                    new WindowCreateOptions("Window B"),
                    () =>
                    {
                        rootB = new MultiWindowProbeRoot(null);
                        return rootB;
                    });
                Assert.True(openB.IsCompletedSuccessfully);
                IRaviaWindow? winB = openB.Result;
                Assert.NotNull(winB);
                Assert.True(winB!.TryGetAppearance(out handleB));
                Assert.NotSame(handleA, handleB);
                Assert.Equal(M16FakeStyleProviders.GlassId, handleB!.Current.EffectiveSystemId);
                Assert.Equal(SystemColorScheme.Light, handleB.Current.EffectiveColorScheme);

                // Pin B to Glass (equal) & Dark, then switch app default to Compact.
                Assert.True(handleB.SetDesignSystem(M16FakeStyleProviders.GlassId));
                Assert.False(handleB.Current.InheritsSystem);
                Assert.True(handleB.SetColorScheme(ColorScheme.Dark));
                Assert.True(appCoord!.SetDesignSystem(M16FakeStyleProviders.CompactId));

                // Open pre-built ComponentScene Window C -> must inherit Compact / Light immediately!
                rootC = new MultiWindowProbeRoot(null);
                prebuiltSceneC = new ComponentScene<MultiWindowProbeRoot>(rootC);
                ValueTask<IRaviaWindow?> openC = driver.Coordinator.OpenWindowAsync(
                    new WindowCreateOptions("Window C"),
                    () => prebuiltSceneC);
                Assert.True(openC.IsCompletedSuccessfully);
                IRaviaWindow? winC = openC.Result;
                Assert.NotNull(winC);
                Assert.True(winC!.TryGetAppearance(out handleC));
                Assert.Equal(M16FakeStyleProviders.CompactId, handleC!.Current.EffectiveSystemId);
                Assert.Equal(SystemColorScheme.Light, handleC.Current.EffectiveColorScheme);
                Assert.Same(M16FakeStyleProviders.Compact, prebuiltSceneC.Host.ActiveStyleProvider);
            }
            else if (turn == 2)
            {
                // Verify coalesced turn 1 updates landed cleanly per window.
                Assert.Equal(M16FakeStyleProviders.CompactId, handleA!.Current.EffectiveSystemId);
                Assert.Equal(SystemColorScheme.Light, handleA.Current.EffectiveColorScheme);
                Assert.Equal(M16FakeStyleProviders.GlassId, handleB!.Current.EffectiveSystemId);
                Assert.Equal(SystemColorScheme.Dark, handleB.Current.EffectiveColorScheme);
                Assert.Same(handleB, rootB!.CascadedAppearance);
                Assert.Same(handleC, rootC!.CascadedAppearance);

                // Queue OS Dark flip and close Window C before flush.
                driver.Backends[1].RaiseAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
                ValueTask<bool> closeC = driver.Coordinator!.Windows[2].CloseAsync(force: true);
                Assert.True(closeC.IsCompletedSuccessfully && closeC.Result);
            }
            else if (turn == 4)
            {
                Assert.True(handleC!.IsDisposed);
                // Step 6 proof on live DesktopWindowCoordinator: closed Window C received 0 style invalidations!
                Assert.Equal(StyleImpact.None, prebuiltSceneC!.Host.LastStyleImpact);
                Assert.Equal(0u, prebuiltSceneC.Host.StyleVersion);
                Assert.Equal(SystemColorScheme.Dark, handleA!.Current.EffectiveColorScheme);
                Assert.Equal(SystemColorScheme.Dark, handleB!.Current.EffectiveColorScheme);
            }
            else if (turn >= 6)
            {
                // Clean shutdown once idle sleep has been observed.
                driver.Coordinator!.RequestGuardedQuitFromUser();
            }
        };

        int exitCode = driver.Run(config);
        Assert.Equal(0, exitCode);
        Assert.True(idleTimeoutsObserved >= 1, "Expected 0.0% idle CPU indefinite sleep timeout when clean.");
        Assert.True(handleA!.IsDisposed);
        Assert.True(handleB!.IsDisposed);
        Assert.True(appCoord!.IsDisposed);

        // 2. ReplaceBridgeService<IAppearanceService> override wins across [Inject], Bridge.TryGetService, and [CascadingParameter].
        var fakeOverride = new StubOverrideAppearanceService();
        RaviaAppBuilder overrideBuilder = RaviaAppBuilder.Create()
            .UseWindowTitle("D9a Override Precedence")
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .ReplaceBridgeService<IAppearanceService>(fakeOverride, ownsLifetime: false)
            .UseRoot(sp => new MultiWindowProbeRoot(sp.GetService(typeof(IAppearanceService)) as IAppearanceService));

        var overrideDriver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        overrideDriver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                MultiWindowProbeRoot root = overrideDriver.PrimaryRoot!;
                Assert.Same(fakeOverride, root.InjectedAppearance);
                Assert.Same(fakeOverride, root.CascadedAppearance);
                Assert.True(root.ProbeBridge.TryGetService<IAppearanceService>(out IAppearanceService? fromBridge));
                Assert.Same(fakeOverride, fromBridge);
                Assert.Same(fakeOverride, ((IServiceProvider)root.ProbeBridge).GetService(typeof(IAppearanceService)));
                overrideDriver.Coordinator!.RequestGuardedQuitFromUser();
            }
        };
        Assert.Equal(0, overrideDriver.Run(overrideBuilder.BuildConfiguration()));

        // 3. Partial-construction throw (root ctor throws) disposes the newly registered WindowAppearanceHandle (zero leak).
        var throwDriver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        RaviaAppConfiguration throwConfig = RaviaAppBuilder.Create()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .UseRoot<RaviaComponent>(_ => throw new InvalidOperationException("Intentional root ctor failure."))
            .BuildConfiguration();
        Assert.Throws<InvalidOperationException>(() => throwDriver.Run(throwConfig));
        Assert.Equal(0, throwDriver.LastCoordinatorActiveWindowCount);

        // 4. Deferred root ctor calling SetColorScheme(Dark) applies cleanly to Frame 1 (no NRE, no lost mutation).
        var ctorMutDriver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        IWindowAppearanceHandle? ctorHandle = null;
        ctorMutDriver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                Assert.True(ctorMutDriver.Coordinator!.MainWindow!.TryGetAppearance(out ctorHandle));
                Assert.Equal(SystemColorScheme.Dark, ctorHandle!.Current.EffectiveColorScheme);
                Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), ctorMutDriver.Coordinator.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
                ctorMutDriver.Coordinator.RequestGuardedQuitFromUser();
            }
        };
        RaviaAppConfiguration ctorMutConfig = RaviaAppBuilder.Create()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .UseRoot(sp =>
            {
                var appearance = (IAppearanceService)sp.GetService(typeof(IAppearanceService))!;
                Assert.True(appearance.SetColorScheme(ColorScheme.Dark));
                return new MultiWindowProbeRoot(appearance);
            })
            .BuildConfiguration();
        Assert.Equal(0, ctorMutDriver.Run(ctorMutConfig));

        // 5. Smoke-check single-window wiring helper exposes IAppearanceService before MountDeferredRootIfPending & cleans up on Dispose.
        RaviaAppConfiguration smokeConfig = RaviaAppBuilder.Create()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.CompactId, ColorScheme.Light)
            .UseRoot(sp => new MultiWindowProbeRoot(sp.GetService(typeof(IAppearanceService)) as IAppearanceService))
            .BuildConfiguration();
        var smokeBridge = new RaviaBridgeServices();
        ComponentScene<RaviaComponent> smokeScene = ComponentSceneFactory.CreateDeferred(smokeConfig);
        using (var smokeWiring = AppearanceHostWiring.AttachForSingleWindow(
            smokeConfig,
            smokeBridge,
            smokeScene,
            SystemColorScheme.Light,
            postToUiThread: null,
            isUiThread: null))
        {
            ComponentSceneFactory.MountDeferredRootIfPending(smokeScene);
            using var smokeArena = new FrameArena();
            var smokeRenderer = new TrackingFrameRenderer(isBuiltInCpu: false);
            var smokeController = new FrameLoopController(smokeScene, smokeArena, smokeRenderer, ViewportMetrics.FromLogical(640f, 480f, 1f));
            smokeWiring.BindController(smokeController);
            Assert.Equal(FrameStepKind.FullRender, smokeController.StepIfDirty().Kind);
            var mountedRoot = (MultiWindowProbeRoot)smokeScene.Root;
            Assert.NotNull(mountedRoot.InjectedAppearance);
            Assert.Equal(M16FakeStyleProviders.CompactId, mountedRoot.InjectedAppearance!.Current.EffectiveSystemId);
            Assert.Same(M16FakeStyleProviders.Compact, smokeScene.Host.ActiveStyleProvider);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), smokeController.ActivePalette.GetColor(ThemeColorId.AppBackground));
        }

        // Non-desktop IRaviaWindow returns false cleanly for TryGetAppearance.
        IRaviaWindow inMem = (await new InMemoryWindowManager()
            .OpenWindowAsync(new WindowCreateOptions("InMem"), static () => new object()))!;
        Assert.False(inMem.TryGetAppearance(out IWindowAppearanceHandle? noneHandle));
        Assert.Null(noneHandle);

        // 6. Exhaustive 28-property WindowScopedBridge forwarding + GetService(typeof(IRaviaBridge)) == scoped + null-arg guards.
        var sharedForScopeTest = new RaviaBridgeServices();
        sharedForScopeTest.RegisterOrUpdateDefault<IPreferences>(customPrefs, ownsLifetime: false);
        using var scopeCoord = new HostAppearanceCoordinator(M16FakeStyleProviders.All);
        using IWindowAppearanceHandle scopeWin = scopeCoord.AttachWindow(new FakeStyleInvalidationTarget());
        var scoped = new WindowScopedBridge(sharedForScopeTest, scopeWin);
        Assert.Same(sharedForScopeTest.Clipboard, scoped.Clipboard);
        Assert.Same(sharedForScopeTest.FileDialog, scoped.FileDialog);
        Assert.Same(sharedForScopeTest.SecureStore, scoped.SecureStore);
        Assert.Same(sharedForScopeTest.Share, scoped.Share);
        Assert.Same(sharedForScopeTest.Notifications, scoped.Notifications);
        Assert.Same(sharedForScopeTest.MenuBar, scoped.MenuBar);
        Assert.Same(sharedForScopeTest.TrayIcon, scoped.TrayIcon);
        Assert.Same(sharedForScopeTest.Haptics, scoped.Haptics);
        Assert.Same(sharedForScopeTest.AppDirectories, scoped.AppDirectories);
        Assert.Same(sharedForScopeTest.WebAuthenticator, scoped.WebAuthenticator);
        Assert.Same(sharedForScopeTest.DeepLinks, scoped.DeepLinks);
        Assert.Same(sharedForScopeTest.MediaPicker, scoped.MediaPicker);
        Assert.Same(sharedForScopeTest.Print, scoped.Print);
        Assert.Same(sharedForScopeTest.Launcher, scoped.Launcher);
        Assert.Same(sharedForScopeTest.Preferences, scoped.Preferences);
        Assert.Same(sharedForScopeTest.Connectivity, scoped.Connectivity);
        Assert.Same(sharedForScopeTest.AppInfo, scoped.AppInfo);
        Assert.Same(sharedForScopeTest.DeviceInfo, scoped.DeviceInfo);
        Assert.Same(sharedForScopeTest.Permissions, scoped.Permissions);
        Assert.Same(sharedForScopeTest.Geolocation, scoped.Geolocation);
        Assert.Same(sharedForScopeTest.Sensors, scoped.Sensors);
        Assert.Same(sharedForScopeTest.Wakelock, scoped.Wakelock);
        Assert.Same(sharedForScopeTest.Biometrics, scoped.Biometrics);
        Assert.Same(sharedForScopeTest.Windows, scoped.Windows);
        Assert.Same(sharedForScopeTest.AccessibilityAnnouncer, scoped.AccessibilityAnnouncer);
        Assert.Same(sharedForScopeTest.Restoration, scoped.Restoration);
        Assert.Same(sharedForScopeTest.BackgroundTasks, scoped.BackgroundTasks);
        Assert.Same(sharedForScopeTest.CrashReporter, scoped.CrashReporter);
        Assert.Same(scoped, ((IServiceProvider)scoped).GetService(typeof(IRaviaBridge)));
        Assert.Throws<ArgumentNullException>(() => ((IServiceProvider)scoped).GetService(null!));
        Assert.Throws<ArgumentNullException>(() => scoped.TryGetOverride(null!, out object? unusedOverride));

        // 7. Unconfigured/legacy desktop hosts (appConfig == null and UseTheme(followMode: System) without UseAppearance)
        //    keep 100% original ComponentScene OS follow & custom KeyCode.T palette behavior (MF1).
        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(ThemeColorId.AppBackground, new ThemeColorRgba(0.95f, 0.94f, 0.90f, 1f));
        ThemePalette customDark = ThemePalettes.Dark;
        customDark.SetColor(ThemeColorId.AppBackground, new ThemeColorRgba(0.05f, 0.06f, 0.10f, 1f));
        var legacyScene = new ComponentScene<MultiWindowProbeRoot>(
            new MultiWindowProbeRoot(null),
            initialPalette: customLight,
            enableThemeToggleKey: true,
            lightPalette: customLight,
            darkPalette: customDark,
            initialDarkTheme: false,
            themeFollowMode: ThemeFollowMode.System);
        var legacyDriver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        legacyDriver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                Assert.Null(legacyDriver.Coordinator!.AppearanceCoordinator);
                Assert.Equal(customLight.GetColor(ThemeColorId.AppBackground), legacyDriver.Coordinator.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
                legacyDriver.Backends[0].RaiseAccessibilityPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
            }
            else if (turn == 2)
            {
                Assert.Equal(customDark.GetColor(ThemeColorId.AppBackground), legacyDriver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
                Assert.True(legacyDriver.Coordinator.MainSession.Controller.HandleKeyDown(KeyCode.T));
            }
            else if (turn == 3)
            {
                Assert.Equal(customLight.GetColor(ThemeColorId.AppBackground), legacyDriver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
                legacyDriver.Coordinator.RequestGuardedQuitFromUser();
            }
        };
        Assert.Equal(0, legacyDriver.RunLegacyScene(new WindowOptions("Legacy Scene"), legacyScene));

        // 8. UseColorScheme alone (0 providers) enables palette-only CachedThemeRedraw without design systems,
        //    and mid-frame UI-thread mutation inside Render() stays tear-free until next flush.
        RaviaAppConfiguration schemeOnlyCfg = RaviaAppBuilder.Create().UseColorScheme(ColorScheme.Light).BuildConfiguration();
        using var schemeOnlyCoord = HostAppearanceCoordinator.FromConfiguration(schemeOnlyCfg, SystemColorScheme.Light);
        var midFrameRoot = new MidFrameMutatingRoot();
        var midFrameScene = new ComponentScene<MidFrameMutatingRoot>(midFrameRoot, initialPalette: ThemePalettes.Light);
        using var midArena = new FrameArena();
        var midRenderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        var midController = new FrameLoopController(midFrameScene, midArena, midRenderer, ViewportMetrics.FromLogical(400f, 300f, 1f));
        using IWindowAppearanceHandle midWin = schemeOnlyCoord.AttachWindow(midController);
        midFrameRoot.HandleToMutate = midWin;
        Assert.False(midWin.SetDesignSystem(M16FakeStyleProviders.GlassId)); // 0 providers -> false
        Assert.Equal(FrameStepKind.FullRender, midController.StepIfDirty().Kind);
        // Render() mutated SetColorScheme(Dark) mid-frame: snapshot observed inside Render() remained Light (tear-free)!
        Assert.Equal(SystemColorScheme.Light, midFrameRoot.SnapshotObservedAfterMidFrameCall.EffectiveColorScheme);
        Assert.True(midController.IsDirty);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, midController.StepIfDirty().Kind);
        Assert.Equal(SystemColorScheme.Dark, midWin.Current.EffectiveColorScheme);
    }

    [Fact]
    public void MF8_LaneDShowcasePageInteractiveExperimentZeroGcAndModularityLocGate()
    {
        // 1. Exercise LaneDShowcasePage interactively and assert 0 B steady-state GC.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var page = new LaneDShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        void RenderOneFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.True(fb.NodeCount > 0u);
            Assert.False(fb.Truncated);
        }

        RenderOneFrame();

        // Trigger the built-in 6-step Window Experiment button, batched switch, unknown ID, and reset.
        var runExpClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.RunSixStepKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in runExpClick);
        RenderOneFrame();
        Assert.True(page.SixStepExperimentPassed);
        Assert.Equal(0, page.WindowCDisposedCallbackCount);

        var batchClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.BatchCoalesceKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in batchClick);
        RenderOneFrame();
        Assert.Equal(1, page.LastBatchInvalidationDelta);
        Assert.Equal(1, page.LastBatchFrameDelta);

        var resetClick = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.ResetKey);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in resetClick);
        RenderOneFrame();

        // Warm up steady-state render, then assert 0 B GC across 64 frames.
        for (int w = 0; w < 8; w++)
        {
            host.MarkComponentDirty(rootId);
            RenderOneFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOneFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);

        // Unmount disposes self-contained coordinator and handles cleanly.
        host.Clear();
        Assert.True(page.IsCoordinatorDisposed);

        // 1b. Dedicated FrameLoopController steady-state 0 B GC gate across repeated switches, CachedThemeRedraw,
        //     FullRender, no-ops, unknown-ID calls, and IsDirty polling (MF8).
        using var hotCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);
        var hotScene = new ComponentScene<MultiWindowProbeRoot>(new MultiWindowProbeRoot(null), initialPalette: ThemePalettes.Light);
        using var hotArena = new FrameArena();
        var hotRenderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        var hotController = new FrameLoopController(hotScene, hotArena, hotRenderer, ViewportMetrics.FromLogical(640f, 480f, 1f));
        using IWindowAppearanceHandle hotWin = hotCoord.AttachWindow(hotController);
        DesignSystemId unknownHot = DesignSystemId.FromName("UnknownHot");
        Assert.Equal(FrameStepKind.FullRender, hotController.StepIfDirty().Kind);

        for (int w = 0; w < 8; w++)
        {
            RunFrameLoopAppearanceCycle(hotController, hotWin, unknownHot);
        }

        long loopBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            RunFrameLoopAppearanceCycle(hotController, hotWin, unknownHot);
        }

        long loopAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, loopAfter - loopBefore);

        // 2. Modular file size gate: every touched/added non-test source file <= 1,000 LOC.
        string repoRoot = FindRepoRoot();
        string[] nonTestFiles =
        [
            "src/Ravia/App/RaviaAppBuilder.cs",
            "src/Ravia/App/RaviaAppBuilder.Appearance.cs",
            "src/Ravia/App/IRaviaPlugin.cs",
            "src/Ravia.Host/HostAppearanceCoordinator.cs",
            "src/Ravia.Host/HostAppearanceCoordinator.Flush.cs",
            "src/Ravia.Host/WindowAppearanceHandle.cs",
            "src/Ravia.Host/IRaviaScene.cs",
            "src/Ravia.Host/ComponentScene.cs",
            "src/Ravia.Host/ComponentScene.Appearance.cs",
            "src/Ravia.Host/FrameLoopController.cs",
            "src/Ravia.Host/FrameLoopController.Appearance.cs",
            "src/Ravia.Host/DesktopWindowSession.cs",
            "src/Ravia.Host/DesktopWindowSession.Appearance.cs",
            "src/Ravia.Host/DesktopWindowCoordinator.cs",
            "src/Ravia.Host/DesktopWindowCoordinator.Startup.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Provider.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Software.cs",
            "samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs",
        ];

        foreach (string rel in nonTestFiles)
        {
            string path = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), $"Expected non-test file '{rel}' to exist.");
            int loc = File.ReadLines(path).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC limit).");
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx.");
    }

    private sealed class StatefulAppearanceTestRoot : RaviaComponent
    {
        public const uint InputKey = 10u;
        public const uint CaptureKey = 20u;
        public const uint ScrollKey = 30u;

        public int UnmountCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f) }, componentId: Id.Value, stableKey: 1u);

            Ravia.Style inputStyle = Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f) };
            _ = b.TextInput(in inputStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: InputKey);

            Ravia.Style capStyle = Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(40f) };
            _ = b.OpenBox(
                in capStyle,
                componentId: Id.Value,
                stableKey: CaptureKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.PointerCapture,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.CloseBox();

            Ravia.Style scrollStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(100f),
                Overflow = OverflowMode.Scroll,
            };
            _ = b.OpenScrollView(in scrollStyle, componentId: Id.Value, stableKey: ScrollKey);
            _ = b.OpenBox(Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(400f) }, stableKey: 31u);
            b.CloseBox();
            b.CloseScrollView();

            b.CloseCol();
        }

        public override void OnUnmount() => UnmountCount++;
    }

    private static void RunFrameLoopAppearanceCycle(
        FrameLoopController controller,
        IWindowAppearanceHandle win,
        DesignSystemId unknownId)
    {
        _ = win.SetDesignSystem(unknownId);
        _ = controller.IsDirty;
        _ = win.SetColorScheme(ColorScheme.Dark);
        _ = controller.IsDirty;
        FrameStepResult cached = controller.StepIfDirty();
        if (cached.Kind != FrameStepKind.CachedThemeRedraw)
        {
            throw new InvalidOperationException($"Expected CachedThemeRedraw, got {cached.Kind}.");
        }

        _ = win.SetColorScheme(ColorScheme.Dark);
        if (controller.IsDirty)
        {
            throw new InvalidOperationException("Same-value SetColorScheme must not mark controller dirty.");
        }

        _ = win.SetDesignSystem(M16FakeStyleProviders.CompactId);
        FrameStepResult full1 = controller.StepIfDirty();
        if (full1.Kind != FrameStepKind.FullRender)
        {
            throw new InvalidOperationException($"Expected FullRender, got {full1.Kind}.");
        }

        _ = win.SetColorScheme(ColorScheme.Light);
        _ = controller.StepIfDirty();
        _ = win.SetDesignSystem(M16FakeStyleProviders.GlassId);
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();
    }

    private sealed class MidFrameMutatingRoot : RaviaComponent
    {
        private bool _mutatedOnce;
        public IWindowAppearanceHandle? HandleToMutate { get; set; }
        public AppearanceSnapshot SnapshotObservedAfterMidFrameCall { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            if (!_mutatedOnce && HandleToMutate is not null)
            {
                _mutatedOnce = true;
                _ = HandleToMutate.SetColorScheme(ColorScheme.Dark);
                SnapshotObservedAfterMidFrameCall = HandleToMutate.Current;
            }

            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) }, componentId: Id.Value, stableKey: 1u);
            b.CloseCol();
        }
    }

    private sealed class MultiWindowProbeRoot(IAppearanceService? injected) : RaviaComponent
    {
        public IAppearanceService? InjectedAppearance { get; } = injected;
        public IAppearanceService? CascadedAppearance { get; private set; }
        public IRaviaBridge ProbeBridge => Bridge;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.TryReadCascadingValue(null, out IAppearanceService? cascaded);
            CascadedAppearance = cascaded;
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, componentId: Id.Value, stableKey: 1u);
            _ = b.Text(Ravia.Style.Default, "Probe"u8, stableKey: 2u);
            b.CloseCol();
        }
    }

    private sealed class StubOverrideAppearanceService : IAppearanceService
    {
        public AppearanceSnapshot Current => new(
            M16FakeStyleProviders.DefaultId,
            ColorScheme.Light,
            SystemColorScheme.Light,
            InheritsSystem: false,
            InheritsColorScheme: false,
            StyleVersion: 99u);

        public IStyleProvider? ActiveProvider => M16FakeStyleProviders.Default;
        public bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider)
        {
            provider = systemId == M16FakeStyleProviders.DefaultId ? M16FakeStyleProviders.Default : null;
            return provider is not null;
        }

        public bool SetDesignSystem(DesignSystemId systemId) => false;
        public bool SetColorScheme(ColorScheme scheme) => false;
        public bool ClearDesignSystemOverride() => false;
        public bool ClearColorSchemeOverride() => false;
    }

    private sealed class TrackingFrameRenderer(bool isBuiltInCpu) : IFrameRenderer
    {
        private ThemePalette _palette;

        public int RenderCount { get; private set; }
        public int CachedRedrawCount { get; private set; }
        public RaviaRendererInfo RendererInfo { get; } = isBuiltInCpu
            ? new RaviaRendererInfo(
                RequestedMode: RaviaRendererMode.SoftwareOnly,
                ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
                ActiveCapabilities: RenderCapabilities.None,
                SoftwareCompiled: true,
                WgpuInitialized: false,
                AdapterName: "cpu")
            : RaviaRendererInfo.DefaultHardware;

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            WriteLayoutBoxes(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            WriteLayoutBoxes(arena);
            return true;
        }

        private static unsafe void WriteLayoutBoxes(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                ref readonly ElementNode node = ref arena.ActiveNodes[(int)i];
                if (i == 0)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 400f, 400f, 400f, 400f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.InputKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.CaptureKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 60f, 200f, 40f, 200f, 40f);
                }
                else if (node.StableKey == StatefulAppearanceTestRoot.ScrollKey)
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 120f, 200f, 100f, 200f, 400f);
                }
                else if (node.StableKey == 31u || (i > 0 && arena.ActiveNodes[(int)i - 1].StableKey == StatefulAppearanceTestRoot.ScrollKey))
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 120f, 200f, 400f, 200f, 400f);
                }
                else
                {
                    packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 200f, 40f, 200f, 40f);
                }
            }
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            cachedFrameGeneration = RenderCount + 1;
            return RenderFrame(arena);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return RenderFrame(arena, out cachedFrameGeneration);
        }

        public RaviaRenderStats RedrawCached()
        {
            CachedRedrawCount++;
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

    private sealed class FakeDesktopAppearanceDriver(SystemColorScheme initialOsScheme)
    {
        private readonly FakeEventPump _pump = new();
        private readonly List<FakeWindowBackend> _backends = new();
        private int _turn;

        private ComponentScene<RaviaComponent>? _primaryScene;

        public DesktopWindowCoordinator? Coordinator { get; private set; }
        public MultiWindowProbeRoot? PrimaryRoot => _primaryScene is { Host.RootId.IsValid: true } ? _primaryScene.Root as MultiWindowProbeRoot : null;
        public IReadOnlyList<FakeWindowBackend> Backends => _backends;
        public int LastCoordinatorActiveWindowCount { get; private set; }
        public Action<int, double?>? OnPumpTurn { get; set; }

        public int Run(RaviaAppConfiguration config)
        {
            _pump.OnWait = timeout =>
            {
                _turn++;
                OnPumpTurn?.Invoke(_turn, timeout);
            };

            WindowOptions opts = config.ToWindowOptions();
            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = _pump,
                CreateBackend = (w, _, _) =>
                {
                    var b = new FakeWindowBackend(w, initialOsScheme);
                    _backends.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeProbe(),
                GetDefaultFailureReporter = _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = () => true,
            };

            using var coordinator = new DesktopWindowCoordinator(opts, config, hooks);
            Coordinator = coordinator;
            IRaviaScene scene = config.TryGetHostExtension<IRaviaScene>(out IRaviaScene? explicitScene)
                ? explicitScene
                : ComponentSceneFactory.CreateDeferred(config);
            _primaryScene = scene as ComponentScene<RaviaComponent>;
            try
            {
                return coordinator.RunPrimary(scene);
            }
            finally
            {
                LastCoordinatorActiveWindowCount = coordinator.AppearanceCoordinator?.ActiveWindowCount ?? 0;
            }
        }

        public int RunLegacyScene(WindowOptions opts, IRaviaScene scene)
        {
            _pump.OnWait = timeout =>
            {
                _turn++;
                OnPumpTurn?.Invoke(_turn, timeout);
            };

            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = _pump,
                CreateBackend = (w, _, _) =>
                {
                    var b = new FakeWindowBackend(w, initialOsScheme);
                    _backends.Add(b);
                    return b;
                },
                CreateStartupProbe = (_, _, _) => new FakeProbe(),
                GetDefaultFailureReporter = _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = () => true,
            };

            using var coordinator = new DesktopWindowCoordinator(opts, appConfig: null, hooks);
            Coordinator = coordinator;
            return coordinator.RunPrimary(scene);
        }

        private sealed class FakeEventPump : IDesktopEventPump
        {
            private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
            public Action<double?>? OnWait { get; set; }
            public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
            public void Wake() { }
            public void ClearWakeupLatch() { }
            public void WaitAndPumpEvents(double? timeoutSeconds) => OnWait?.Invoke(timeoutSeconds);
        }

        private sealed class FakeProbe : IDesktopRendererStartupProbe
        {
            public bool IsSoftwareCompiled => true;
            public int MaxHardwareAttempts => 1;

            public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, adapterName: "FakeGpu", isFallbackAdapter: false);

            public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
                new(false, RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, Detail: "unused");

            public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);

            public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);

            public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
                new FakeSession(selection.RendererInfo);

            public void Dispose() { }
        }

        private sealed class FakeSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
        {
            public bool IsBuiltInCpu => false;
            public IFrameRenderer FrameRenderer { get; } = new TrackingFrameRenderer(isBuiltInCpu: false);
            public RaviaGpuSurface? GpuSurface => null;
            public CpuFrameRenderer? CpuRenderer => null;
            public RaviaRendererInfo RendererInfo => info;
            public void Dispose() { }
        }

        internal sealed class FakeWindowBackend(WindowOptions options, SystemColorScheme osScheme) : INativeWindowBackend
        {
            private Action<AccessibilityPreferences>? _a11yCallback;
            private AccessibilityPreferences _prefs = new(systemColorScheme: osScheme);

            public nint NativeSurfaceHandle => 0;
            public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.CoreAnimationLayer;
            public ViewportMetrics CurrentMetrics { get; } = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
            public bool ShouldClose { get; private set; }
            public AccessibilityPreferences CurrentAccessibilityPreferences => _prefs;

            public void RaiseAccessibilityPreferences(AccessibilityPreferences prefs)
            {
                _prefs = prefs;
                _a11yCallback?.Invoke(prefs);
            }

            public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged) => _a11yCallback = onChanged;
            public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
            public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
            public void SetTitle(string title) { }
            public void BeginClosing() => ShouldClose = true;
            public void RequestClose() => ShouldClose = true;
            public AutoreleasePoolScope EnterAutoreleasePool() => default;
            public bool PumpEvents() => !ShouldClose;
            public void WaitAndPumpEvents(double? timeoutSeconds) { }
            public void PostWakeup() { }
            public void Dispose() => ShouldClose = true;
        }
    }

    [Fact]
    public void D9a_ReviewR2_InitialPalettePreservedWithStyleProviderAndPrebuiltSecondaryScene()
    {
        ThemePalette brandPalette = ThemePalettes.Light;
        brandPalette.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x123456FFu));
        ThemePalette secondaryBrandPalette = ThemePalettes.Dark;
        secondaryBrandPalette.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x654321FFu));

        // 1. Custom InitialPalette + UseStyleProviders(Glass) MUST preserve brand background on Frame 1!
        var config = RaviaAppBuilder.Create()
            .UseRoot<StatefulAppearanceTestRoot>()
            .UseTheme(initialPalette: brandPalette)
            .UseStyleProviders(M16FakeStyleProviders.Glass)
            .BuildConfiguration();

        var driver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        ThemeColorRgba primaryFrame1Bg = default;
        ThemeColorRgba secondaryFrame1Bg = default;
        driver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                primaryFrame1Bg = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);

                var prebuiltScene = new ComponentScene<StatefulAppearanceTestRoot>(
                    new StatefulAppearanceTestRoot(),
                    initialPalette: secondaryBrandPalette);
                ValueTask<IRaviaWindow?> openSec = driver.Coordinator.OpenWindowAsync(
                    new WindowCreateOptions("Secondary"),
                    () => prebuiltScene);
                Assert.True(openSec.IsCompletedSuccessfully && openSec.Result is not null);
                secondaryFrame1Bg = driver.Coordinator.Sessions[1].Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                ValueTask<bool> closeSec = openSec.Result!.CloseAsync(force: true);
                Assert.True(closeSec.IsCompletedSuccessfully && closeSec.Result);
            }
            else if (turn == 2)
            {
                driver.Coordinator!.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, driver.Run(config));
        Assert.Equal(brandPalette.GetColor(ThemeColorId.AppBackground), primaryFrame1Bg);
        Assert.Equal(secondaryBrandPalette.GetColor(ThemeColorId.AppBackground), secondaryFrame1Bg);
    }

    [Fact]
    public void D9a_ReviewR11_EmbeddedRuntimeAndTestHostWireAppearancePaletteProviderAndService()
    {
        // 1. RaviaEmbeddedRuntime with UseAppearance + ColorScheme.Light + Glass/Compact providers.
        var embeddedConfig = RaviaAppBuilder.Create()
            .UseRoot<StatefulAppearanceTestRoot>()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();
        var renderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f);
        using (var embedded = new RaviaEmbeddedRuntime(
            embeddedConfig,
            new SimpleMainThreadHostContext(),
            initialRenderer: renderer,
            initialMetrics: metrics))
        {
            Assert.NotNull(embedded.Appearance);
            Assert.Same(M16FakeStyleProviders.Glass, embedded.Appearance!.ActiveProvider);
            Assert.Equal(SystemColorScheme.Light, embedded.Appearance.Current.EffectiveColorScheme);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), embedded.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
            Assert.True(embedded.Bridge.TryGetService<IAppearanceService>(out IAppearanceService? bridgeService));
            Assert.Same(M16FakeStyleProviders.Glass, bridgeService!.ActiveProvider);
            var embeddedScene = (ComponentScene<RaviaComponent>)embedded.Scene;
            Assert.True(embeddedScene.Host.Bridge!.TryGetService<IAppearanceService>(out IAppearanceService? sceneService));
            Assert.Same(embedded.Appearance, sceneService);
            Assert.Equal(FrameStepKind.FullRender, embedded.Controller.StepIfDirty().Kind);
            Assert.Same(M16FakeStyleProviders.Glass, embeddedScene.Host.ActiveStyleProvider);
        }

        // 2. RaviaTestHost.Create(builder) with UseAppearance + ColorScheme.Light + Glass/Compact providers.
        RaviaAppBuilder testBuilder = RaviaAppBuilder.Create()
            .UseRoot<StatefulAppearanceTestRoot>()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light);
        using (RaviaTestHost testHost = RaviaTestHost.Create(testBuilder))
        {
            Assert.NotNull(testHost.Appearance);
            Assert.Same(M16FakeStyleProviders.Glass, testHost.Appearance!.ActiveProvider);
            Assert.Equal(SystemColorScheme.Light, testHost.Appearance.Current.EffectiveColorScheme);
            Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
            Assert.True(testHost.Bridge.TryGetService<IAppearanceService>(out IAppearanceService? testBridgeService));
            Assert.Same(M16FakeStyleProviders.Glass, testBridgeService!.ActiveProvider);
            Assert.Same(M16FakeStyleProviders.Glass, testHost.ComponentHost.ActiveStyleProvider);

            Assert.True(testHost.Appearance.SetColorScheme(ColorScheme.Dark));
            _ = testHost.Pump();
            Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
        }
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

    [Fact]
    public void D9a_ReviewRound2_R1_PrimaryUseScenePreservesCustomPaletteWithStyleProvider()
    {
        ThemePalette customPalette = ThemePalettes.Light;
        customPalette.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x224466FFu));
        var prebuiltPrimary = new ComponentScene<StatefulAppearanceTestRoot>(
            new StatefulAppearanceTestRoot(),
            initialPalette: customPalette);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseScene(prebuiltPrimary)
            .UseStyleProviders(M16FakeStyleProviders.Glass)
            .BuildConfiguration();

        var driver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        ThemeColorRgba observedBg = default;
        IStyleProvider? observedProvider = null;
        driver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                observedBg = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                observedProvider = prebuiltPrimary.Host.ActiveStyleProvider;
                driver.Coordinator.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, driver.Run(config));
        Assert.Equal(customPalette.GetColor(ThemeColorId.AppBackground), observedBg);
        Assert.Same(M16FakeStyleProviders.Glass, observedProvider);
    }

    [Fact]
    public async Task D9a_ReviewRound2_R2_R3_TestHostCrossThreadPumpAndSetThemeAsyncSyncAppearance()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseRoot<StatefulAppearanceTestRoot>()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light);

        using RaviaTestHost testHost = RaviaTestHost.Create(builder);
        Assert.NotNull(testHost.Appearance);
        Assert.Equal(SystemColorScheme.Light, testHost.Appearance!.Current.EffectiveColorScheme);

        // R2: Mutate color scheme and pump from a DIFFERENT thread than the creating thread.
        Exception? workerException = null;
        var worker = new Thread(() =>
        {
            try
            {
                Assert.True(testHost.Appearance.SetColorScheme(ColorScheme.Dark));
                for (int i = 0; i < 5; i++)
                {
                    _ = testHost.Pump();
                }
            }
            catch (Exception ex)
            {
                workerException = ex;
            }
        });
        worker.Start();
        worker.Join();
        Assert.Null(workerException);

        Assert.Equal(SystemColorScheme.Dark, testHost.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(
            ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground),
            testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));

        // R3: SetThemeAsync keeps Appearance.Current and ActivePalette in sync in both directions.
        await testHost.SetThemeAsync(RaviaThemeMode.Light);
        Assert.Equal(SystemColorScheme.Light, testHost.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(
            ThemePalettes.Light.GetColor(ThemeColorId.AppBackground),
            testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));

        await testHost.SetThemeAsync(RaviaThemeMode.Dark);
        Assert.Equal(SystemColorScheme.Dark, testHost.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(
            ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground),
            testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));

        // R7: Direct SetTheme(Light) while appearance is already Dark, followed by SetThemeAsync(Dark), restores Dark palette!
        _ = testHost.SetTheme(ThemePalettes.Light);
        Assert.Equal(
            ThemePalettes.Light.GetColor(ThemeColorId.AppBackground),
            testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
        await testHost.SetThemeAsync(RaviaThemeMode.Dark);
        Assert.Equal(SystemColorScheme.Dark, testHost.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(
            ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground),
            testHost.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
    }

    [Fact]
    public void D9a_ReviewRound3_R6_UseSceneWithoutPaletteHonorsRequestedColorScheme()
    {
        ThemeColorRgba lightBg = ThemePalettes.Light.GetColor(ThemeColorId.AppBackground);
        ThemeColorRgba darkBg = ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground);

        // 1. Primary UseScene (no palette passed) honors Light, Dark, and System (on Light OS).
        (ColorScheme Requested, SystemColorScheme ExpectedScheme, ThemeColorRgba ExpectedBg)[] primaryCases =
        [
            (ColorScheme.Light, SystemColorScheme.Light, lightBg),
            (ColorScheme.Dark, SystemColorScheme.Dark, darkBg),
            (ColorScheme.System, SystemColorScheme.Light, lightBg),
        ];

        for (int i = 0; i < primaryCases.Length; i++)
        {
            (ColorScheme req, SystemColorScheme expScheme, ThemeColorRgba expBg) = primaryCases[i];
            var sceneWithoutPalette = new ComponentScene<StatefulAppearanceTestRoot>(new StatefulAppearanceTestRoot());
            RaviaAppConfiguration config = RaviaAppBuilder.Create()
                .UseScene(sceneWithoutPalette)
                .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, req)
                .BuildConfiguration();

            var driver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
            ThemeColorRgba primaryBg = default;
            SystemColorScheme primaryScheme = default;
            ThemeColorRgba secondaryBg = default;
            SystemColorScheme secondaryScheme = default;
            bool checkSecondary = req == ColorScheme.Light;

            driver.OnPumpTurn = (turn, _) =>
            {
                if (turn == 1)
                {
                    DesktopWindowSession main = driver.Coordinator!.MainSession!;
                    primaryBg = main.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    primaryScheme = main.AppearanceHandle!.Current.EffectiveColorScheme;

                    if (checkSecondary)
                    {
                        var secScene = new ComponentScene<StatefulAppearanceTestRoot>(new StatefulAppearanceTestRoot());
                        ValueTask<IRaviaWindow?> openSec = driver.Coordinator.OpenWindowAsync(
                            new WindowCreateOptions("NoPaletteSecondary"),
                            () => secScene);
                        Assert.True(openSec.IsCompletedSuccessfully && openSec.Result is not null);
                        DesktopWindowSession secSession = driver.Coordinator.Sessions[1];
                        secondaryBg = secSession.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                        secondaryScheme = secSession.AppearanceHandle!.Current.EffectiveColorScheme;
                        ValueTask<bool> closeSec = openSec.Result!.CloseAsync(force: true);
                        Assert.True(closeSec.IsCompletedSuccessfully && closeSec.Result);
                    }

                    driver.Coordinator.RequestGuardedQuitFromUser();
                }
            };

            Assert.Equal(0, driver.Run(config));
            Assert.Equal(expScheme, primaryScheme);
            Assert.Equal(expBg, primaryBg);
            if (checkSecondary)
            {
                Assert.Equal(SystemColorScheme.Light, secondaryScheme);
                Assert.Equal(lightBg, secondaryBg);
            }
        }

        // 2. Embedded runtime with UseScene (no palette passed) + ColorScheme.Light renders Light palette!
        var embeddedScene = new ComponentScene<StatefulAppearanceTestRoot>(new StatefulAppearanceTestRoot());
        RaviaAppConfiguration embeddedConfig = RaviaAppBuilder.Create()
            .UseScene(embeddedScene)
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();
        var renderer = new TrackingFrameRenderer(isBuiltInCpu: false);
        using var embedded = new RaviaEmbeddedRuntime(
            embeddedConfig,
            new SimpleMainThreadHostContext(),
            initialRenderer: renderer,
            initialMetrics: ViewportMetrics.FromLogical(800f, 600f, 1f));
        Assert.NotNull(embedded.Appearance);
        Assert.Equal(SystemColorScheme.Light, embedded.Appearance!.Current.EffectiveColorScheme);
        Assert.Equal(lightBg, embedded.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
    }

    [Fact]
    public void D9a_ReviewRound4_R6_SceneLightDarkAndInitialPalettesMatchSchemeAtStartupAndLiveSwitches()
    {
        ThemePalette brandLight = ThemePalettes.Light;
        brandLight.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xEEF2AAFFu));
        ThemePalette brandDark = ThemePalettes.Dark;
        brandDark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x112233FFu));
        ThemePalette secBrandLight = ThemePalettes.Light;
        secBrandLight.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xDDEEFFAAu));
        ThemePalette secBrandDark = ThemePalettes.Dark;
        secBrandDark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x331122FFu));

        ThemeColorRgba brandLightBg = brandLight.GetColor(ThemeColorId.AppBackground);
        ThemeColorRgba brandDarkBg = brandDark.GetColor(ThemeColorId.AppBackground);
        ThemeColorRgba secLightBg = secBrandLight.GetColor(ThemeColorId.AppBackground);
        ThemeColorRgba secDarkBg = secBrandDark.GetColor(ThemeColorId.AppBackground);

        // 1. Startup in Light, Dark, and System (on Light OS) for Primary, Secondary, and Embedded with distinct brand light/dark palettes.
        (ColorScheme Requested, SystemColorScheme ExpectedScheme, ThemeColorRgba PrimaryBg, ThemeColorRgba SecondaryBg)[] cases =
        [
            (ColorScheme.Light, SystemColorScheme.Light, brandLightBg, secLightBg),
            (ColorScheme.Dark, SystemColorScheme.Dark, brandDarkBg, secDarkBg),
            (ColorScheme.System, SystemColorScheme.Light, brandLightBg, secLightBg),
        ];

        for (int i = 0; i < cases.Length; i++)
        {
            (ColorScheme req, SystemColorScheme expScheme, ThemeColorRgba expPrimaryBg, ThemeColorRgba expSecBg) = cases[i];

            // Primary + Secondary desktop windows
            var primaryScene = new ComponentScene<StatefulAppearanceTestRoot>(
                new StatefulAppearanceTestRoot(),
                lightPalette: brandLight,
                darkPalette: brandDark);
            RaviaAppConfiguration config = RaviaAppBuilder.Create()
                .UseScene(primaryScene)
                .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, req)
                .BuildConfiguration();

            var driver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
            ThemeColorRgba obsPrimaryStart = default;
            ThemeColorRgba obsSecStart = default;
            ThemeColorRgba obsPrimaryAfterDark = default;
            ThemeColorRgba obsSecAfterDark = default;
            ThemeColorRgba obsPrimaryBackLight = default;
            ThemeColorRgba obsSecBackLight = default;
            bool runLiveSwitchCycle = req == ColorScheme.Light;
            IRaviaWindow? secWin = null;

            driver.OnPumpTurn = (turn, _) =>
            {
                if (turn == 1)
                {
                    DesktopWindowSession main = driver.Coordinator!.MainSession!;
                    obsPrimaryStart = main.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    Assert.Equal(expScheme, main.AppearanceHandle!.Current.EffectiveColorScheme);

                    var secScene = new ComponentScene<StatefulAppearanceTestRoot>(
                        new StatefulAppearanceTestRoot(),
                        lightPalette: secBrandLight,
                        darkPalette: secBrandDark);
                    ValueTask<IRaviaWindow?> openSec = driver.Coordinator.OpenWindowAsync(
                        new WindowCreateOptions("BrandSecondary"),
                        () => secScene);
                    Assert.True(openSec.IsCompletedSuccessfully && openSec.Result is not null);
                    secWin = openSec.Result;
                    DesktopWindowSession sec = driver.Coordinator.Sessions[1];
                    obsSecStart = sec.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    Assert.Equal(expScheme, sec.AppearanceHandle!.Current.EffectiveColorScheme);

                    if (runLiveSwitchCycle)
                    {
                        Assert.True(driver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Dark));
                    }
                    else
                    {
                        ValueTask<bool> closeSec = secWin!.CloseAsync(force: true);
                        Assert.True(closeSec.IsCompletedSuccessfully && closeSec.Result);
                        driver.Coordinator.RequestGuardedQuitFromUser();
                    }
                }
                else if (runLiveSwitchCycle && turn == 2)
                {
                    obsPrimaryAfterDark = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    obsSecAfterDark = driver.Coordinator.Sessions[1].Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    Assert.True(driver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Light));
                }
                else if (runLiveSwitchCycle && turn == 3)
                {
                    obsPrimaryBackLight = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    obsSecBackLight = driver.Coordinator.Sessions[1].Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                    ValueTask<bool> closeSec = secWin!.CloseAsync(force: true);
                    Assert.True(closeSec.IsCompletedSuccessfully && closeSec.Result);
                    driver.Coordinator.RequestGuardedQuitFromUser();
                }
            };

            Assert.Equal(0, driver.Run(config));
            Assert.Equal(expPrimaryBg, obsPrimaryStart);
            Assert.Equal(expSecBg, obsSecStart);
            if (runLiveSwitchCycle)
            {
                Assert.Equal(brandDarkBg, obsPrimaryAfterDark);
                Assert.Equal(secDarkBg, obsSecAfterDark);
                Assert.Equal(brandLightBg, obsPrimaryBackLight);
                Assert.Equal(secLightBg, obsSecBackLight);
            }

            // Embedded runtime with distinct brand light/dark palettes
            var embScene = new ComponentScene<StatefulAppearanceTestRoot>(
                new StatefulAppearanceTestRoot(),
                lightPalette: brandLight,
                darkPalette: brandDark);
            RaviaAppConfiguration embConfig = RaviaAppBuilder.Create()
                .UseScene(embScene)
                .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, req)
                .BuildConfiguration();
            using var emb = new RaviaEmbeddedRuntime(
                embConfig,
                new SimpleMainThreadHostContext(),
                initialRenderer: new TrackingFrameRenderer(isBuiltInCpu: false),
                initialMetrics: ViewportMetrics.FromLogical(800f, 600f, 1f));
            Assert.Equal(expScheme, emb.Appearance!.Current.EffectiveColorScheme);
            Assert.Equal(expPrimaryBg, emb.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground));
        }

        // 2. Scene with ONLY initialPalette keeps it at startup, uses app palette when switching away, and restores it on return!
        ThemePalette initialOnlyBrand = ThemePalettes.Light;
        initialOnlyBrand.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xABCDEF99u));
        ThemeColorRgba initialOnlyBg = initialOnlyBrand.GetColor(ThemeColorId.AppBackground);

        var initOnlyScene = new ComponentScene<StatefulAppearanceTestRoot>(
            new StatefulAppearanceTestRoot(),
            initialPalette: initialOnlyBrand);
        RaviaAppConfiguration initOnlyConfig = RaviaAppBuilder.Create()
            .UseScene(initOnlyScene)
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();

        var initDriver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        ThemeColorRgba startBg = default;
        ThemeColorRgba darkBg = default;
        ThemeColorRgba returnedBg = default;
        initDriver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                startBg = initDriver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                Assert.True(initDriver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Dark));
            }
            else if (turn == 2)
            {
                darkBg = initDriver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                Assert.True(initDriver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Light));
            }
            else if (turn == 3)
            {
                returnedBg = initDriver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                initDriver.Coordinator.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, initDriver.Run(initOnlyConfig));
        Assert.Equal(initialOnlyBg, startBg);
        Assert.Equal(ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground), darkBg);
        Assert.Equal(initialOnlyBg, returnedBg);
    }

    [Fact]
    public void D9a_ReviewRound5_R8_SecondaryWindowsOpenedAfterSchemeChangeUseActiveSchemePalette()
    {
        ThemePalette brandLight = ThemePalettes.Light;
        brandLight.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xE8F4CCFFu));
        ThemeColorRgba brandLightBg = brandLight.GetColor(ThemeColorId.AppBackground);
        ThemeColorRgba stockDarkBg = ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<StatefulAppearanceTestRoot>()
            .UseTheme(initialPalette: brandLight)
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();

        var driver = new FakeDesktopAppearanceDriver(SystemColorScheme.Light);
        ThemeColorRgba mainLightBg = default;
        ThemeColorRgba mainDarkBg = default;
        ThemeColorRgba genericSecDarkBg = default;
        SystemColorScheme genericSecDarkScheme = default;
        ThemeColorRgba factorySecDarkBg = default;
        SystemColorScheme factorySecDarkScheme = default;
        ThemeColorRgba genericSecBackLightBg = default;
        ThemeColorRgba factorySecBackLightBg = default;
        IRaviaWindow? genericSecWin = null;
        IRaviaWindow? factorySecWin = null;

        driver.OnPumpTurn = (turn, _) =>
        {
            if (turn == 1)
            {
                mainLightBg = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                Assert.True(driver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Dark));
            }
            else if (turn == 2)
            {
                mainDarkBg = driver.Coordinator!.MainSession!.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);

                // Open via OpenWindowAsync<TRoot>(options) while app is Dark.
                ValueTask<IRaviaWindow?> openGeneric = driver.Coordinator.OpenWindowAsync<StatefulAppearanceTestRoot>(
                    new WindowCreateOptions("GenericAfterDark"));
                Assert.True(openGeneric.IsCompletedSuccessfully && openGeneric.Result is not null);
                genericSecWin = openGeneric.Result;
                DesktopWindowSession genericSession = driver.Coordinator.Sessions[1];
                genericSecDarkBg = genericSession.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                genericSecDarkScheme = genericSession.AppearanceHandle!.Current.EffectiveColorScheme;

                // Open via OpenWindowAsync(options, () => new RaviaComponent()) while app is Dark.
                ValueTask<IRaviaWindow?> openFactory = driver.Coordinator.OpenWindowAsync(
                    new WindowCreateOptions("FactoryAfterDark"),
                    static () => new StatefulAppearanceTestRoot());
                Assert.True(openFactory.IsCompletedSuccessfully && openFactory.Result is not null);
                factorySecWin = openFactory.Result;
                DesktopWindowSession factorySession = driver.Coordinator.Sessions[2];
                factorySecDarkBg = factorySession.Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                factorySecDarkScheme = factorySession.AppearanceHandle!.Current.EffectiveColorScheme;

                // Also verify switching back to Light gives brandLight on both secondary windows!
                Assert.True(driver.Coordinator.AppearanceCoordinator!.SetColorScheme(ColorScheme.Light));
            }
            else if (turn == 3)
            {
                genericSecBackLightBg = driver.Coordinator!.Sessions[1].Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                factorySecBackLightBg = driver.Coordinator.Sessions[2].Controller.ActivePalette.GetColor(ThemeColorId.AppBackground);
                ValueTask<bool> closeFactory = factorySecWin!.CloseAsync(force: true);
                ValueTask<bool> closeGeneric = genericSecWin!.CloseAsync(force: true);
                Assert.True(closeFactory.IsCompletedSuccessfully && closeFactory.Result);
                Assert.True(closeGeneric.IsCompletedSuccessfully && closeGeneric.Result);
                driver.Coordinator.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, driver.Run(config));
        Assert.Equal(brandLightBg, mainLightBg);
        Assert.Equal(stockDarkBg, mainDarkBg);
        Assert.Equal(SystemColorScheme.Dark, genericSecDarkScheme);
        Assert.Equal(mainDarkBg, genericSecDarkBg);
        Assert.Equal(SystemColorScheme.Dark, factorySecDarkScheme);
        Assert.Equal(mainDarkBg, factorySecDarkBg);
        Assert.Equal(brandLightBg, genericSecBackLightBg);
        Assert.Equal(brandLightBg, factorySecBackLightBg);
    }

    private sealed class MidRenderFlushProbeComponent(Action onRender) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            onRender();
            _ = b.Box(Style.Default, b.OwnerId.Value, 1u);
        }
    }

    private sealed class SimpleMainThreadHostContext : IBridgeHostContext
    {
        private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "R11EmbeddedTest";
        public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800f; height = 600f; }
    }
}
