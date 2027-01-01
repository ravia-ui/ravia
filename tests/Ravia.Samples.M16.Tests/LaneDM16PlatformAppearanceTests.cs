using Acme.Controls;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.RichText;
using Ravia.Samples.M16.LaneD;
using Xunit;

namespace Ravia.Samples.M16.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDM16PlatformAppearanceTests
{
    [Fact]
    public void MF8_ZeroByteSteadyStateGcIdleCpuShowcaseAndModularLocGate()
    {
        using var gpu = new RaviaGpuContext();
        using (var coord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true))
        {
            var root = new MobileOverlayAppearanceRoot();
            var scene = new ComponentScene<MobileOverlayAppearanceRoot>(root, ThemePalettes.Light);
            using var arena = new FrameArena();
            var controller = new FrameLoopController(scene, arena, new GpuLayoutAndCachedRenderer(gpu), ViewportMetrics.FromLogical(420f, 640f, 2f, initialModality: InputModality.Touch));
            using IWindowAppearanceHandle win = coord.AttachWindow(controller);
            using var overlayHost = new InMemoryTextInputOverlayHost();
            using var overlayCoord = new NativeTextInputOverlayCoordinator(controller, overlayHost);
            var recognizer = new TouchScrollGestureRecognizer(controller, overlayCoord);

            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, MobileOverlayAppearanceRoot.InputKey);
            Tap(recognizer, inputBox.X + 20f, inputBox.Y + 14f, pointerId: 10, tDown: 1.0);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            for (int w = 0; w < 6; w++)
            {
                RunOverlaySwitchCycle(controller, win);
            }

            long beforeOverlay = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 32; i++)
            {
                RunOverlaySwitchCycle(controller, win);
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeOverlay);
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        }

        using (var capCoord = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true))
        {
            var capRoot = new PointerCaptureAppearanceRoot();
            var capScene = new ComponentScene<PointerCaptureAppearanceRoot>(capRoot, ThemePalettes.Light);
            using var capArena = new FrameArena();
            var capController = new FrameLoopController(capScene, capArena, new GpuLayoutAndCachedRenderer(gpu), ViewportMetrics.FromLogical(640f, 400f, 1f));
            using IWindowAppearanceHandle capWin = capCoord.AttachWindow(capController);

            Assert.Equal(FrameStepKind.FullRender, capController.StepIfDirty().Kind);
            LayoutBox glassBox = FindNodeBox(capArena, capScene.RootId.Value, PointerCaptureAppearanceRoot.TargetKey);
            _ = capController.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
            Assert.True(capScene.InteractionController.HasPointerCapture);
            _ = capController.StepIfDirty();

            var moveA = new PointerInputEvent(PointerEventKind.Move, glassBox.X + 32f, glassBox.Y + 18f, PointerButton.Primary);
            var moveB = new PointerInputEvent(PointerEventKind.Move, glassBox.X + 44f, glassBox.Y + 20f, PointerButton.Primary);

            for (int w = 0; w < 6; w++)
            {
                RunPointerCaptureSwitchCycle(capController, capWin, in moveA, in moveB);
            }

            int movesBefore = capRoot.MoveCount;
            long beforeCapture = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 32; i++)
            {
                RunPointerCaptureSwitchCycle(capController, capWin, in moveA, in moveB);
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeCapture);
            Assert.True(capScene.InteractionController.HasPointerCapture);
            Assert.Equal(movesBefore + 64, capRoot.MoveCount);
            Assert.Equal(FrameStepKind.Idle, capController.StepIfDirty().Kind);
        }

        {
            var opts = new RaviaSoftwareRendererOptions
            {
                Width = 96u,
                Height = 64u,
                PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
                MaxImageCacheBytes = 2UL * 1024 * 1024,
            };
            using var sw = new RaviaSoftwareRenderer(in opts);
            using var presenter = new CaptureCpuBitmapPresenter();
            using var cpuRenderer = new CpuFrameRenderer(gpu, sw, presenter, RaviaRendererMode.SoftwareOnly, 1f);
            using var cpuCoord = new HostAppearanceCoordinator(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light);
            var cpuRoot = new OpaqueGlassFallbackRoot();
            var cpuScene = new ComponentScene<OpaqueGlassFallbackRoot>(cpuRoot, ThemePalettes.Light);
            using var cpuArena = new FrameArena();
            var cpuController = new FrameLoopController(cpuScene, cpuArena, cpuRenderer, ViewportMetrics.FromLogical(96f, 64f, 1f));
            using IWindowAppearanceHandle cpuWin = cpuCoord.AttachWindow(cpuController);
            var hcRt = new AccessibilityPreferences(prefersReducedTransparency: true, prefersHighContrast: true, systemColorScheme: SystemColorScheme.Light);
            _ = cpuController.UpdateAccessibilityPreferences(in hcRt, renderIfDirty: false);
            Assert.Equal(FrameStepKind.FullRender, cpuController.StepIfDirty().Kind);

            for (int w = 0; w < 4; w++)
            {
                _ = cpuWin.SetColorScheme(ColorScheme.Dark);
                _ = cpuController.StepIfDirty();
                _ = cpuWin.SetColorScheme(ColorScheme.Light);
                _ = cpuController.StepIfDirty();
            }

            long beforeCpu = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 16; i++)
            {
                _ = cpuWin.SetColorScheme(ColorScheme.Dark);
                _ = cpuController.StepIfDirty();
                _ = cpuWin.SetColorScheme(ColorScheme.Light);
                _ = cpuController.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeCpu);
            Assert.Equal(FrameStepKind.Idle, cpuController.StepIfDirty().Kind);
        }

        {
            using var pageCoord = new HostAppearanceCoordinator(
                M16FakeStyleProviders.All,
                initialSystem: M16FakeStyleProviders.GlassId,
                initialColorScheme: ColorScheme.Light,
                initialOsScheme: SystemColorScheme.Light,
                coalesceNotifications: true);
            var page = new LaneDShowcasePage();
            var scene = new ComponentScene<LaneDShowcasePage>(page, ThemePalettes.Light);
            using var arena = new FrameArena();
            var controller = new FrameLoopController(
                scene,
                arena,
                new GpuLayoutAndCachedRenderer(gpu),
                ViewportMetrics.FromLogical(1024f, 720f, 1f, initialModality: InputModality.Touch));
            using IWindowAppearanceHandle pageWin = pageCoord.AttachWindow(controller);
            using var pageOverlayHost = new InMemoryTextInputOverlayHost();
            using var pageOverlayCoord = new NativeTextInputOverlayCoordinator(controller, pageOverlayHost);
            var pageRecognizer = new TouchScrollGestureRecognizer(controller, pageOverlayCoord);

            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            LayoutBox displayedInputBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.FocusedInputKey);
            Tap(pageRecognizer, displayedInputBox.X + 16f, displayedInputBox.Y + 14f, pointerId: 77, tDown: 1.00);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(LaneDShowcasePage.FocusedInputKey, scene.Interaction.FocusedStableKey);
            Assert.True(page.FocusedInputActive);
            Assert.True(pageOverlayHost.IsVisible);

            Assert.True(pageOverlayCoord.HandleNativeTextChanged("Hello"u8, 5, 0));
            Assert.True(page.InputEventCount > 0, "Expected FocusedInputKey eventSlotId to observe real TextInput events.");
            Assert.True(controller.HandleImeSetMarkedText("日本"u8, 2, 0, -1, 0));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocBefore, out int markedLenBefore));
            Assert.Equal(5, markedLocBefore);
            Assert.Equal(2, markedLenBefore);

            int inputEventsBeforeSwitch = page.InputEventCount;
            int overlayPushesBeforeSwitch = pageOverlayHost.TextPushCount;

            LayoutBox switchChipBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.SwitchWhileFocusedKey);
            Tap(pageRecognizer, switchChipBox.X + (switchChipBox.Width * 0.5f), switchChipBox.Y + (switchChipBox.Height * 0.5f), pointerId: 78, tDown: 2.00);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            Assert.True(page.SwitchProbeAppliedToHostWindow);
            Assert.Equal(1, page.HostSwitchCount);
            Assert.Equal(M16FakeStyleProviders.CompactId, pageWin.Current.EffectiveSystemId);
            Assert.Equal(SystemColorScheme.Dark, pageWin.Current.EffectiveColorScheme);
            Assert.Equal(LaneDShowcasePage.FocusedInputKey, scene.Interaction.FocusedStableKey);
            Assert.True(page.FocusedInputActive);
            Assert.True(page.FocusedInputPreservedAfterSwitch);
            Assert.Equal(inputEventsBeforeSwitch, page.InputEventCount);
            Assert.Equal(0, page.InputSyntheticCommitCount);
            Assert.Equal(overlayPushesBeforeSwitch, pageOverlayHost.TextPushCount);
            Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocAfter, out int markedLenAfter));
            Assert.Equal(5, markedLocAfter);
            Assert.Equal(2, markedLenAfter);

            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerDown, stableKey: LaneDShowcasePage.DragPadKey));
            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerMove, stableKey: LaneDShowcasePage.DragPadKey));
            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.PointerUp, stableKey: LaneDShowcasePage.DragPadKey));
            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.ToggleHighContrastKey));
            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.ToggleReducedTransparencyKey));
            scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.InvalidReloadProbeKey));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            Assert.Equal(0, page.InputSyntheticCommitCount);
            Assert.False(page.DragPadCaptured);
            Assert.Equal(1, page.DragPadMoveCount);
            Assert.True(page.SimulateHighContrast);
            Assert.True(page.SimulateReducedTransparency);
            Assert.True(page.InvalidReloadRejected);
            Assert.True(page.InvalidReloadRetainedLastGood);

            var reloadEvt = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.InvalidReloadProbeKey);
            double tapTime = 10.0;
            for (int w = 0; w < 6; w++)
            {
                LayoutBox warmChipBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.SwitchWhileFocusedKey);
                Tap(pageRecognizer, warmChipBox.X + (warmChipBox.Width * 0.5f), warmChipBox.Y + (warmChipBox.Height * 0.5f), pointerId: 100 + w, tDown: tapTime);
                tapTime += 0.2;
                scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in reloadEvt);
                _ = controller.StepIfDirty();
            }

            long beforeShowcase = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 32; i++)
            {
                LayoutBox liveChipBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.SwitchWhileFocusedKey);
                Tap(pageRecognizer, liveChipBox.X + (liveChipBox.Width * 0.5f), liveChipBox.Y + (liveChipBox.Height * 0.5f), pointerId: 200 + i, tDown: tapTime);
                tapTime += 0.2;
                scene.Host.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in reloadEvt);
                _ = controller.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeShowcase);
            Assert.Equal(LaneDShowcasePage.FocusedInputKey, scene.Interaction.FocusedStableKey);
            Assert.Equal(inputEventsBeforeSwitch, page.InputEventCount);
            Assert.Equal(0, page.InputSyntheticCommitCount);
            Assert.Equal(overlayPushesBeforeSwitch, pageOverlayHost.TextPushCount);
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

            Tap(pageRecognizer, 1000f, 700f, pointerId: 999, tDown: tapTime + 1.0);
            Assert.Equal(0u, scene.Interaction.FocusedStableKey);
            Assert.True(page.InputEventCount > inputEventsBeforeSwitch, "Expected blurring dirty FocusedInputKey on empty-space click to flush UiEventKind.Change.");

            scene.UnmountScene();
            Assert.True(page.IsCoordinatorDisposed);
        }

        string repoRoot = FindRepoRoot();
        string[] d9bNonTestFiles =
        [
            "src/Ravia.Host/HostAppearanceCoordinator.cs",
            "src/Ravia.Host/WindowAppearanceHandle.cs",
            "src/Ravia.Host/DesktopWindowSession.Appearance.cs",
            "src/Ravia.Host/Embedded/RaviaEmbeddedRuntime.cs",
            "src/Ravia.Host/Embedded/ScopedEmbeddedBridge.cs",
            "src/Ravia.Host/Mobile/MobileOverlayAppearancePolicy.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.Preferences.cs",
            "src/Ravia.Host.MacOS/RaviaView.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.Appearance.cs",
            "src/Ravia.Host.iOS/IosMetalView.cs",
            "src/Ravia.Host.iOS/IosTextInputOverlay.cs",
            "src/Ravia.Host.iOS/RaviaView.cs",
            "src/Ravia.Host.Android.Core/AndroidAccessibilityPreferencesReader.cs",
            "src/Ravia.Host.Android.Core/AndroidPowerSaveReceiver.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.Appearance.cs",
            "src/Ravia.Host.Android.Core/AndroidTextInputOverlay.cs",
            "src/Ravia.Host.Android.Core/RaviaView.cs",
            "samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.PlatformAppearance.cs",
        ];

        foreach (string rel in d9bNonTestFiles)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Expected D9b non-test file '{rel}' to exist.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= 1000, $"D9b non-test file '{rel}' has {loc} LOC (exceeds 1,000 LOC hard gate).");
        }
    }

    [Fact]
    public void M27_PreserveFocusIsExplicitOptIn_OrdinaryNonFocusableClickableBoxStillBlursDirtyInput()
    {
        using var gpu = new RaviaGpuContext();

        {
            using var pageCoord = new HostAppearanceCoordinator(
                M16FakeStyleProviders.All,
                initialSystem: M16FakeStyleProviders.GlassId,
                initialColorScheme: ColorScheme.Light,
                initialOsScheme: SystemColorScheme.Light,
                coalesceNotifications: true);
            var page = new LaneDShowcasePage();
            var scene = new ComponentScene<LaneDShowcasePage>(page, ThemePalettes.Light);
            using var arena = new FrameArena();
            var controller = new FrameLoopController(
                scene,
                arena,
                new GpuLayoutAndCachedRenderer(gpu),
                ViewportMetrics.FromLogical(1024f, 720f, 1f, initialModality: InputModality.Touch));
            using IWindowAppearanceHandle pageWin = pageCoord.AttachWindow(controller);
            using var overlayHost = new InMemoryTextInputOverlayHost();
            using var overlayCoord = new NativeTextInputOverlayCoordinator(controller, overlayHost);
            var recognizer = new TouchScrollGestureRecognizer(controller, overlayCoord);

            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.FocusedInputKey);
            Tap(recognizer, inputBox.X + 16f, inputBox.Y + 14f, pointerId: 1, tDown: 1.0);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(LaneDShowcasePage.FocusedInputKey, scene.Interaction.FocusedStableKey);

            Assert.True(controller.HandleTextInput("Hello"u8));
            Assert.True(controller.HandleImeSetMarkedText("日本"u8, 2, 0, -1, 0));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            int eventsBefore = page.InputEventCount;
            LayoutBox switchBox = FindNodeBox(arena, scene.RootId.Value, LaneDShowcasePage.SwitchWhileFocusedKey);
            Tap(recognizer, switchBox.X + (switchBox.Width * 0.5f), switchBox.Y + (switchBox.Height * 0.5f), pointerId: 2, tDown: 2.0);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            Assert.Equal(LaneDShowcasePage.FocusedInputKey, scene.Interaction.FocusedStableKey);
            Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLoc, out int markedLen));
            Assert.Equal(5, markedLoc);
            Assert.Equal(2, markedLen);
            Assert.Equal(eventsBefore, page.InputEventCount);
            Assert.Equal(0, page.InputSyntheticCommitCount);
            Assert.Equal(M16FakeStyleProviders.CompactId, pageWin.Current.EffectiveSystemId);

            scene.UnmountScene();
        }

        {
            var root = new PreserveFocusBoundaryRoot();
            var scene = new ComponentScene<PreserveFocusBoundaryRoot>(root, ThemePalettes.Light);
            using var arena = new FrameArena();
            var controller = new FrameLoopController(
                scene,
                arena,
                new GpuLayoutAndCachedRenderer(gpu),
                ViewportMetrics.FromLogical(640f, 320f, 1f));

            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, PreserveFocusBoundaryRoot.InputKey);
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 12f, inputBox.Y + 12f, PointerButton.Primary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 12f, inputBox.Y + 12f, PointerButton.Primary));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(PreserveFocusBoundaryRoot.InputKey, scene.Interaction.FocusedStableKey);

            Assert.True(controller.HandleTextInput("Draft"u8));
            Assert.True(controller.HandleImeSetMarkedText("仮"u8, 1, 0, -1, 0));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(0, root.ChangeEventCount);

            LayoutBox preserveBox = FindNodeBox(arena, scene.RootId.Value, PreserveFocusBoundaryRoot.PreserveBoxKey);
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, preserveBox.X + 12f, preserveBox.Y + 12f, PointerButton.Primary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, preserveBox.X + 12f, preserveBox.Y + 12f, PointerButton.Primary));
            _ = controller.StepIfDirty();

            Assert.Equal(1, root.PreserveBoxClickCount);
            Assert.Equal(PreserveFocusBoundaryRoot.InputKey, scene.Interaction.FocusedStableKey);
            Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocAfterPreserve, out int markedLenAfterPreserve));
            Assert.Equal(5, markedLocAfterPreserve);
            Assert.Equal(1, markedLenAfterPreserve);
            Assert.Equal(0, root.ChangeEventCount);

            LayoutBox ordinaryBox = FindNodeBox(arena, scene.RootId.Value, PreserveFocusBoundaryRoot.OrdinaryBoxKey);
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, ordinaryBox.X + 12f, ordinaryBox.Y + 12f, PointerButton.Primary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, ordinaryBox.X + 12f, ordinaryBox.Y + 12f, PointerButton.Primary));
            _ = controller.StepIfDirty();

            Assert.Equal(1, root.OrdinaryBoxClickCount);
            Assert.Equal(0u, scene.Interaction.FocusedStableKey);
            Assert.Equal(1, root.ChangeEventCount);

            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 12f, inputBox.Y + 12f, PointerButton.Primary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 12f, inputBox.Y + 12f, PointerButton.Primary));
            _ = controller.StepIfDirty();

            var downPreserve = new PointerInputEvent(PointerEventKind.Down, preserveBox.X + 12f, preserveBox.Y + 12f, PointerButton.Primary);
            var upPreserve = new PointerInputEvent(PointerEventKind.Up, preserveBox.X + 12f, preserveBox.Y + 12f, PointerButton.Primary);
            for (int w = 0; w < 4; w++)
            {
                _ = controller.HandlePointerEvent(in downPreserve);
                _ = controller.HandlePointerEvent(in upPreserve);
                _ = controller.StepIfDirty();
            }

            long beforeGc = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 16; i++)
            {
                _ = controller.HandlePointerEvent(in downPreserve);
                _ = controller.HandlePointerEvent(in upPreserve);
                _ = controller.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeGc);
            Assert.Equal(PreserveFocusBoundaryRoot.InputKey, scene.Interaction.FocusedStableKey);
        }
    }

    private sealed class PreserveFocusBoundaryRoot : RaviaComponent
    {
        public const uint InputKey = 900u;
        public const uint PreserveBoxKey = 901u;
        public const uint OrdinaryBoxKey = 902u;

        public int ChangeEventCount { get; private set; }
        public int PreserveBoxClickCount { get; private set; }
        public int OrdinaryBoxClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    GapRow = 8f,
                    Padding = Edges.All(12f),
                    Width = Dimension.Px(640f),
                    Height = Dimension.Px(320f),
                },
                Id.Value,
                1u);

            Ravia.Style inputStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(32f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(
                in inputStyle,
                value: null,
                hasControlledValue: false,
                componentId: Id.Value,
                stableKey: InputKey,
                eventSlotId: ElementNode.SimpleEventSlot);

            Ravia.Style chipStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(32f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint preserveIdx = b.OpenBox(
                in chipStyle,
                componentId: Id.Value,
                stableKey: PreserveBoxKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.MarkPreserveFocus(preserveIdx);
            b.CloseBox();

            _ = b.OpenBox(
                in chipStyle,
                componentId: Id.Value,
                stableKey: OrdinaryBoxKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.CloseBox();

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == InputKey && e.Kind == UiEventKind.Change)
            {
                ChangeEventCount++;
            }
            else if (e.StableKey == PreserveBoxKey && e.Kind == UiEventKind.Click)
            {
                PreserveBoxClickCount++;
                StateHasChanged();
            }
            else if (e.StableKey == OrdinaryBoxKey && e.Kind == UiEventKind.Click)
            {
                OrdinaryBoxClickCount++;
                StateHasChanged();
            }
        }
    }

    private static void RunPointerCaptureSwitchCycle(
        FrameLoopController controller,
        IWindowAppearanceHandle win,
        in PointerInputEvent moveA,
        in PointerInputEvent moveB)
    {
        _ = win.SetColorScheme(ColorScheme.Dark);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(in moveA);
        _ = win.SetDesignSystem(M16FakeStyleProviders.CompactId);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(in moveB);
        _ = win.SetColorScheme(ColorScheme.Light);
        _ = controller.StepIfDirty();
        _ = win.SetDesignSystem(M16FakeStyleProviders.GlassId);
        _ = controller.StepIfDirty();
    }

    private static void RunOverlaySwitchCycle(FrameLoopController controller, IWindowAppearanceHandle win)
    {
        _ = win.SetColorScheme(ColorScheme.Dark);
        _ = controller.StepIfDirty();
        _ = win.SetDesignSystem(M16FakeStyleProviders.CompactId);
        _ = controller.StepIfDirty();
        _ = win.SetColorScheme(ColorScheme.Light);
        _ = controller.StepIfDirty();
        _ = win.SetDesignSystem(M16FakeStyleProviders.GlassId);
        _ = controller.StepIfDirty();
    }

    private static void Tap(TouchScrollGestureRecognizer recognizer, float x, float y, int pointerId, double tDown)
    {
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId, x, y, tDown));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId, x, y, tDown + 0.02));
    }

    private static uint FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return (uint)i;
            }
        }

        throw new InvalidOperationException($"Could not locate node (componentId={componentId}, stableKey={stableKey}).");
    }

    private static LayoutBox FindNodeBox(FrameArena arena, uint componentId, uint stableKey) =>
        arena.ActiveLayoutBoxes[(int)FindNodeIndex(arena, componentId, stableKey)];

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

    private sealed class MobileOverlayAppearanceRoot : RaviaComponent
    {
        public const uint InputKey = 10u;
        public const uint AreaKey = 20u;
        public const uint RichChildKey = 30u;

        public RichDocument Document { get; } = RichDocument.FromMarkdown("**Hello** Ravia");

        public override void Render(scoped ref FrameBuilder b)
        {
            bool compact = b.TryReadCascadingValue(null, out IAppearanceService? app) &&
                           app?.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId;

            _ = b.OpenCol(Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 8f, Padding = Edges.All(8f), Width = Dimension.Px(420f), Height = Dimension.Px(640f) }, Id.Value, 1u);

            Ravia.Style inputStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(compact ? 260f : 320f),
                Height = Dimension.Px(compact ? 32f : 44f),
                FontSize = compact ? 12f : 15f,
                FontWeight = compact ? (ushort)600 : (ushort)400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(
                in inputStyle,
                value: "Hello",
                hasControlledValue: false,
                componentId: Id.Value,
                stableKey: InputKey,
                placeholderUtf8: "Subject"u8);

            Ravia.Style areaStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(compact ? 260f : 320f),
                Height = Dimension.Px(compact ? 72f : 96f),
                FontSize = compact ? 12f : 15f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextArea(
                in areaStyle,
                value: "Notes",
                hasControlledValue: false,
                componentId: Id.Value,
                stableKey: AreaKey,
                placeholderUtf8: "Write notes"u8);

            if (!b.TryGetChild(Id, RichChildKey, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor
                {
                    Document = Document,
                    ToolbarMode = RichTextToolbarMode.Minimal,
                    Style = StyleOverride.Empty
                        .WithWidth(Dimension.Px(320f))
                        .WithHeight(Dimension.Px(120f)),
                };
                editorId = b.MountChild(Id, RichChildKey, 0u, editor);
            }

            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);

            b.CloseCol();
        }
    }

    private sealed class PointerCaptureAppearanceRoot : RaviaComponent
    {
        public const uint TargetKey = 40u;
        public int MoveCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            bool compact = b.TryReadCascadingValue(null, out IAppearanceService? app) &&
                           app?.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId;

            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Padding = new Edges(compact ? 140f : 20f, 20f, 20f, 20f),
                    Width = Dimension.Px(640f),
                    Height = Dimension.Px(400f),
                },
                Id.Value,
                1u);

            Ravia.Style targetStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.OpenBox(
                in targetStyle,
                componentId: Id.Value,
                stableKey: TargetKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.PointerCapture | InteractionFlags.PointerMove,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.CloseBox();

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == TargetKey && e.Kind == UiEventKind.PointerMove)
            {
                MoveCount++;
            }
        }
    }

    private sealed class OpaqueGlassFallbackRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Ravia.Style root = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(8f),
                GapRow = 6f,
                Width = Dimension.Px(160f),
                Height = Dimension.Px(96f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root, Id.Value, 1u);

            Ravia.Style glassCard = Ravia.Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(44f),
                Padding = Edges.All(6f),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            _ = b.OpenSystemMaterial(
                in glassCard,
                WindowMaterial.Glass,
                fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: Id.Value,
                stableKey: 2u);
            Ravia.Style label = Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in label, "HC Glass"u8, stableKey: 3u);
            b.CloseSystemMaterial();

            Ravia.Style accentBar = Ravia.Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(18f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Box(in accentBar, Id.Value, 4u);

            b.CloseCol();
        }
    }

    private sealed class CaptureCpuBitmapPresenter : ICpuBitmapPresenter
    {
        public uint PresentedWidth { get; private set; }
        public uint PresentedHeight { get; private set; }
        public float DpiScale { get; private set; } = 1f;
        public RaviaCpuPixelFormat PreferredPixelFormat => RaviaCpuPixelFormat.Rgba8Premul;

        public void Resize(uint physicalWidth, uint physicalHeight, float dpiScale)
        {
            PresentedWidth = physicalWidth;
            PresentedHeight = physicalHeight;
            DpiScale = dpiScale;
        }

        public RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale)
        {
            PresentedWidth = pixels.Width;
            PresentedHeight = pixels.Height;
            DpiScale = dpiScale;
            return RaviaStatus.Ok;
        }

        public void Invalidate() { }
        public void Clear() { }
        public void Dispose() { }
    }

    private sealed class GpuLayoutAndCachedRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = RedrawCached();
            return true;
        }
    }
}
