using Acme.Controls;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.RichText;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Full-host <c>D9b</c> (<c>M16d.2</c>) platform appearance blocking verification covering
/// Must-Fail gates <c>MF1</c>–<c>MF6</c> and review regressions.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDM16PlatformAppearanceTests
{
    [Fact]
    public void MF1_FocusedInputTextAreaAndRichTextEditorMobileOverlayAppearanceSwitches()
    {
        ThemePalette lightPalette = ThemePalettes.Light;
        lightPalette.SetColor(ThemeColorId.TextMuted, ThemeColorRgba.FromHexRgba(0x64748BFFu));
        ThemePalette darkPalette = ThemePalettes.Dark;
        darkPalette.SetColor(ThemeColorId.TextMuted, ThemeColorRgba.FromHexRgba(0x94A3B8FFu));

        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            lightPalette: lightPalette,
            darkPalette: darkPalette,
            coalesceNotifications: true);

        var root = new MobileOverlayAppearanceRoot();
        var scene = new ComponentScene<MobileOverlayAppearanceRoot>(root, lightPalette);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutAndCachedRenderer(gpu);
        ViewportMetrics metrics = ViewportMetrics.FromLogical(420f, 640f, 2f, initialModality: InputModality.Touch);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);
        using IWindowAppearanceHandle win = coordinator.AttachWindow(controller);
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var overlayCoordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, overlayCoordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(overlayHost.IsOverlayAllocated);

        // --- 1. Single-line <TextInput>: PaletteOnly Light -> Dark (CachedThemeRedraw, 0 relayouts) + Glass -> Compact ---
        LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, MobileOverlayAppearanceRoot.InputKey);
        Tap(recognizer, inputBox.X + 20f, inputBox.Y + 14f, pointerId: 1, tDown: 1.00);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(1, overlayHost.AllocationCount);
        Assert.Equal(1, overlayHost.TextPushCount);
        Assert.False(overlayHost.CurrentSpec.IsMultiline);
        Assert.False(overlayHost.CurrentIsImeProxy);
        Assert.True(overlayCoordinator.HandleNativeTextChanged("Hello"u8, 1, 3));
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, overlayHost.TextPushCount);

        NativeTextInputOverlaySpec inputLightSpec = overlayHost.CurrentSpec;
        Assert.Equal(IosKeyboardAppearanceKind.Light, MobileAutofillMapping.ResolveKeyboardAppearance(inputLightSpec.TextColor));

        int fullBeforeDark = controller.FullRenderCount;
        int cachedBeforeDark = controller.CachedRedrawCount;
        int eventsBeforeSwitch = root.InputCommitEventCount;

        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.Equal(fullBeforeDark, controller.FullRenderCount);
        Assert.Equal(cachedBeforeDark + 1, controller.CachedRedrawCount);
        Assert.Equal(1, overlayHost.TextPushCount);
        Assert.Equal(eventsBeforeSwitch, root.InputCommitEventCount);
        Assert.Equal(MobileOverlayAppearanceRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.NotEqual(inputLightSpec.TextColor, overlayHost.CurrentSpec.TextColor);
        Assert.NotEqual(inputLightSpec.PlaceholderColor, overlayHost.CurrentSpec.PlaceholderColor);
        Assert.Equal(IosKeyboardAppearanceKind.Dark, MobileAutofillMapping.ResolveKeyboardAppearance(overlayHost.CurrentSpec.TextColor));

        // Android skips LayoutParams reallocation when pixel bounds are unchanged on palette-only swap.
        Assert.False(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(
            hasLayoutOnce: true,
            (int)MathF.Round(inputLightSpec.X * 2f),
            (int)MathF.Round(inputLightSpec.Y * 2f),
            (int)MathF.Round(inputLightSpec.Width * 2f),
            (int)MathF.Round(inputLightSpec.Height * 2f),
            (int)MathF.Round(overlayHost.CurrentSpec.X * 2f),
            (int)MathF.Round(overlayHost.CurrentSpec.Y * 2f),
            (int)MathF.Round(overlayHost.CurrentSpec.Width * 2f),
            (int)MathF.Round(overlayHost.CurrentSpec.Height * 2f)));

        // iOS defers ReloadInputViews while MarkedTextRange != null and flushes once composition ends even if traitsChanged == false.
        IosReloadInputViewsDecision duringComp = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
            isFirstResponder: true,
            traitsChanged: true,
            nonAppearanceTraitChanged: false,
            hasMarkedText: true,
            previouslyDeferred: false);
        Assert.False(duringComp.ReloadNow);
        Assert.True(duringComp.DeferUntilCompositionEnds);
        IosReloadInputViewsDecision afterComp = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
            isFirstResponder: true,
            traitsChanged: false,
            nonAppearanceTraitChanged: false,
            hasMarkedText: false,
            previouslyDeferred: duringComp.DeferUntilCompositionEnds);
        Assert.True(afterComp.ReloadNow);
        Assert.False(afterComp.DeferUntilCompositionEnds);

        // Glass -> Compact (FullRender): updates bounds, FontSize, FontWeight; 0 synthetic commits; preserves focus & selection.
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, overlayHost.TextPushCount);
        Assert.Equal(eventsBeforeSwitch, root.InputCommitEventCount);
        Assert.Equal(MobileOverlayAppearanceRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.Equal(12f, overlayHost.CurrentSpec.FontSize);
        Assert.Equal((ushort)600, overlayHost.CurrentSpec.FontWeight);
        Assert.NotEqual(inputLightSpec.Height, overlayHost.CurrentSpec.Height);
        Assert.True(controller.TryGetImeSelectionUtf16(out int selStart, out int selLen));
        Assert.Equal(1, selStart);
        Assert.Equal(3, selLen);

        // --- 2. Multi-line <TextArea>: Light <-> Dark + Compact -> Glass ---
        LayoutBox areaBox = FindNodeBox(arena, scene.RootId.Value, MobileOverlayAppearanceRoot.AreaKey);
        Tap(recognizer, areaBox.X + 20f, areaBox.Y + 20f, pointerId: 2, tDown: 2.00);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.CurrentSpec.IsMultiline);
        Assert.False(overlayHost.CurrentIsImeProxy);
        int areaInitialPushes = overlayHost.TextPushCount;
        int areaEventsBefore = root.InputCommitEventCount;

        Assert.True(win.SetColorScheme(ColorScheme.Light));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.Equal(areaInitialPushes, overlayHost.TextPushCount);
        Assert.Equal(areaEventsBefore, root.InputCommitEventCount);
        Assert.Equal(IosKeyboardAppearanceKind.Light, MobileAutofillMapping.ResolveKeyboardAppearance(overlayHost.CurrentSpec.TextColor));

        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(areaInitialPushes, overlayHost.TextPushCount);
        Assert.Equal(areaEventsBefore, root.InputCommitEventCount);
        Assert.Equal(MobileOverlayAppearanceRoot.AreaKey, scene.Interaction.FocusedStableKey);

        // --- 3. <RichTextEditor> IME proxy: Light -> Dark + Glass -> Compact ---
        LayoutBox richBody = FindNodeBox(arena, root.EditorId.Value, RichTextEditor.EditorBodyKey);
        Tap(recognizer, richBody.X + 24f, richBody.Y + 12f, pointerId: 3, tDown: 3.00);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(overlayHost.IsVisible);
        Assert.True(overlayHost.CurrentIsImeProxy);
        int richInitialPushes = overlayHost.TextPushCount;
        string richTextBefore = root.Document.GetBlock(0).GetPlainText();

        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.Equal(richInitialPushes, overlayHost.TextPushCount);
        Assert.Equal(richTextBefore, root.Document.GetBlock(0).GetPlainText());
        Assert.True(overlayHost.CurrentIsImeProxy);
        Assert.Equal(IosKeyboardAppearanceKind.Dark, MobileAutofillMapping.ResolveKeyboardAppearance(overlayHost.CurrentSpec.TextColor));

        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(richInitialPushes, overlayHost.TextPushCount);
        Assert.Equal(richTextBefore, root.Document.GetBlock(0).GetPlainText());
        Assert.True(overlayHost.CurrentIsImeProxy);
        Assert.Equal(1, overlayHost.AllocationCount);
    }

    [Fact]
    public void MF2_FocusedDesktopImeMarkedTextAndCaretRectPreservedAcrossAppearanceSwitches()
    {
        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var root = new DesktopImeAppearanceRoot();
        var scene = new ComponentScene<DesktopImeAppearanceRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutAndCachedRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 360f, 1f));
        using IWindowAppearanceHandle win = coordinator.AttachWindow(controller);

        int discardImeCalls = 0;
        controller.SetDiscardImeHandler(() => discardImeCalls++);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Focus TextInput, type base text "hi ", then set uncommitted CJK marked text "日本".
        LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, DesktopImeAppearanceRoot.InputKey);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 16f, inputBox.Y + 14f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 16f, inputBox.Y + 14f, PointerButton.Primary));
        Assert.True(controller.HandleTextInput("hi "u8));
        Assert.True(controller.HandleImeSetMarkedText("日本"u8, 2, 0, -1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocBefore, out int markedLenBefore));
        Assert.Equal(3, markedLocBefore);
        Assert.Equal(2, markedLenBefore);
        Assert.True(controller.TryGetImeCaretRect(out float caretXBefore, out float caretYBefore, out _, out float caretHBefore));
        int eventsBefore = root.InputCommitEventCount;
        discardImeCalls = 0;

        // 1. PaletteOnly Light -> Dark: preserves focus, selection, marked text, 0 synthetic commits, 0 DiscardImeMarkedText.
        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.Equal(0, discardImeCalls);
        Assert.Equal(eventsBefore, root.InputCommitEventCount);
        Assert.Equal(DesktopImeAppearanceRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocDark, out int markedLenDark));
        Assert.Equal(3, markedLocDark);
        Assert.Equal(2, markedLenDark);
        Assert.Equal("hi 日本", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, DesktopImeAppearanceRoot.InputKey));

        // 2. DesignSystem Glass -> Compact (moves input + changes height/font): marked text preserved, caret rect updates, 0 commits/discards!
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(0, discardImeCalls);
        Assert.Equal(eventsBefore, root.InputCommitEventCount);
        Assert.Equal(DesktopImeAppearanceRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLocCompact, out int markedLenCompact));
        Assert.Equal(3, markedLocCompact);
        Assert.Equal(2, markedLenCompact);
        Assert.Equal("hi 日本", scene.Host.TextInputStates.GetTextString(scene.RootId.Value, DesktopImeAppearanceRoot.InputKey));
        Assert.True(controller.TryGetImeCaretRect(out float caretXAfter, out float caretYAfter, out _, out float caretHAfter));
        Assert.True(
            MathF.Abs(caretYAfter - caretYBefore) > 1f || MathF.Abs(caretHAfter - caretHBefore) > 0.5f || MathF.Abs(caretXAfter - caretXBefore) > 1f,
            $"Expected IME caret rect to update under Compact layout (before=({caretXBefore},{caretYBefore},h={caretHBefore}), after=({caretXAfter},{caretYAfter},h={caretHAfter})).");
    }

    [Fact]
    public void MF3_ActivePointerCaptureAcrossPalettePaintGeometrySwitchesAndHideUnmountReconciliation()
    {
        var glassV1 = new PaintMutableGlassProvider(version: 1u, borderWidth: 1f);
        var glassV2Paint = new PaintMutableGlassProvider(version: 2u, borderWidth: 1f, accentAlpha: 0xCC);
        using var coordinator = new HostAppearanceCoordinator(
            [M16FakeStyleProviders.Default, glassV1, M16FakeStyleProviders.Compact],
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var root = new PointerCaptureAppearanceRoot();
        var scene = new ComponentScene<PointerCaptureAppearanceRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutAndCachedRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 400f, 1f));
        using IWindowAppearanceHandle win = coordinator.AttachWindow(controller);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Press down on capture target under Glass (located at top=20, left=20, 160x44) and settle pressed-state render.
        LayoutBox glassBox = FindNodeBox(arena, scene.RootId.Value, PointerCaptureAppearanceRoot.TargetKey);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
        Assert.True(scene.InteractionController.HasPointerCapture);
        Assert.Equal(PointerCaptureAppearanceRoot.TargetKey, scene.Interaction.PressedStableKey);
        _ = controller.StepIfDirty();

        // 1. Palette-only switch (Light -> Dark, CachedThemeRedraw) preserves capture and delivers PointerMove.
        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controller.StepIfDirty().Kind);
        Assert.True(scene.InteractionController.HasPointerCapture);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, glassBox.X + 40f, glassBox.Y + 18f, PointerButton.Primary));
        Assert.Equal(1, root.MoveCount);

        // 2. Paint-only reload preserves capture and continues PointerMove delivery.
        Assert.True(coordinator.TryReloadProvider(glassV2Paint));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.InteractionController.HasPointerCapture);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, glassBox.X + 50f, glassBox.Y + 18f, PointerButton.Primary));
        Assert.Equal(2, root.MoveCount);

        // 3a. Geometry-changing switch Glass -> Compact moves target down to Y~140: capture stays live; PointerUp INSIDE new bounds fires Click!
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.InteractionController.HasPointerCapture);
        LayoutBox compactBox = FindNodeBox(arena, scene.RootId.Value, PointerCaptureAppearanceRoot.TargetKey);
        Assert.True(compactBox.Y > glassBox.Y + 60f);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, compactBox.X + 20f, compactBox.Y + 16f, PointerButton.Primary));
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(1, root.ClickCount);
        Assert.Equal(1, root.UpCount);

        // 3b. Re-capture under Glass, switch to Compact, PointerUp OUTSIDE new bounds (at old Glass coords) -> releases cleanly with 0 Click!
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
        Assert.True(scene.InteractionController.HasPointerCapture);

        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.InteractionController.HasPointerCapture);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(1, root.ClickCount); // 0 bogus Click!
        Assert.Equal(2, root.UpCount);

        // 4. Hiding/unmounting captured target reconciles cleanly via ReconcileAfterRender: HasPointerCapture == false, PressedComponentId == 0, subsequent PointerUp fires 0 Click!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, compactBox.X + 20f, compactBox.Y + 16f, PointerButton.Primary));
        Assert.True(scene.InteractionController.HasPointerCapture);
        root.HideTarget = true;
        Assert.True(win.SetDesignSystem(M16FakeStyleProviders.GlassId));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(0u, scene.Interaction.PressedComponentId);

        int clicksBeforeVanishedUp = root.ClickCount;
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, compactBox.X + 20f, compactBox.Y + 16f, PointerButton.Primary));
        Assert.Equal(clicksBeforeVanishedUp, root.ClickCount);

        // 5. HandlePointerCancel and HandleWindowResignKey clear active capture cleanly.
        root.HideTarget = false;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
        Assert.True(scene.InteractionController.HasPointerCapture);
        _ = controller.HandlePointerCancel();
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(0u, scene.Interaction.PressedComponentId);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, glassBox.X + 20f, glassBox.Y + 16f, PointerButton.Primary));
        Assert.True(scene.InteractionController.HasPointerCapture);
        controller.HandleWindowResignKey();
        Assert.False(scene.InteractionController.HasPointerCapture);
        Assert.Equal(0u, scene.Interaction.PressedComponentId);
    }

    [Fact]
    public void MF4_TwoLiveDesktopWindowsOsSchemeOrderingAndAccessibilityFanOut()
    {
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseWindowTitle("MF4 Two Windows")
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.System)
            .UseRoot<TwoWindowProbeRoot>()
            .BuildConfiguration();

        var driver = new TwoWindowDesktopDriver(SystemColorScheme.Light);
        DesktopWindowSession? sessionA = null;
        DesktopWindowSession? sessionB = null;
        TwoWindowProbeRoot? rootA = null;
        TwoWindowProbeRoot? rootB = null;
        int bFramesBeforeOsDark = 0;
        int bFramesAfterOsDark = 0;
        int aCachedAfterOsDark = 0;
        int bFramesBeforeOsLight = 0;
        int bFramesAfterOsLight = 0;
        int aCachedAfterOsLight = 0;
        int aFramesSettled = 0;
        int bFramesSettled = 0;
        int aFramesAfterIdle = 0;
        int bFramesAfterIdle = 0;
        int aUnmountsWhileLive = -1;
        int bUnmountsWhileLive = -1;

        driver.OnPumpTurn = turn =>
        {
            DesktopWindowCoordinator coord = driver.Coordinator!;
            if (turn == 1)
            {
                sessionA = coord.MainSession!;
                rootA = driver.CreatedRoots[0];
                ValueTask<IRaviaWindow?> openB = coord.OpenWindowAsync(
                    new WindowCreateOptions("Window B"),
                    () =>
                    {
                        var r = new TwoWindowProbeRoot();
                        driver.CreatedRoots.Add(r);
                        return r;
                    });
                Assert.True(openB.IsCompletedSuccessfully && openB.Result is not null);
                sessionB = coord.Sessions[1];
                rootB = driver.CreatedRoots[1];

                Assert.True(sessionB.AppearanceHandle!.SetDesignSystem(M16FakeStyleProviders.GlassId));
                Assert.True(sessionB.AppearanceHandle.SetColorScheme(ColorScheme.Dark));
            }
            else if (turn == 2)
            {
                // Order 1: Window B (pinned Dark) receives OS Dark BEFORE Window A.
                bFramesBeforeOsDark = sessionB!.Controller.TotalPresentedFrames;
                var osDark = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(osDark);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(osDark);
            }
            else if (turn == 3)
            {
                bFramesAfterOsDark = sessionB!.Controller.TotalPresentedFrames;
                aCachedAfterOsDark = sessionA!.Controller.CachedRedrawCount;

                // Order 2: Window A receives OS Light BEFORE Window B.
                bFramesBeforeOsLight = sessionB.Controller.TotalPresentedFrames;
                var osLight = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(osLight);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(osLight);
            }
            else if (turn == 4)
            {
                bFramesAfterOsLight = sessionB!.Controller.TotalPresentedFrames;
                aCachedAfterOsLight = sessionA!.Controller.CachedRedrawCount;

                // OS High Contrast + Reduced Transparency fan out to BOTH windows.
                var hcRt = new AccessibilityPreferences(
                    prefersReducedTransparency: true,
                    prefersHighContrast: true,
                    systemColorScheme: SystemColorScheme.Light);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(hcRt);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(hcRt);
            }
            else if (turn == 5)
            {
                aFramesSettled = sessionA!.Controller.TotalPresentedFrames;
                bFramesSettled = sessionB!.Controller.TotalPresentedFrames;
                Assert.True(sessionA.Controller.AccessibilityPreferences.PrefersHighContrast);
                Assert.True(sessionA.Controller.AccessibilityPreferences.PrefersReducedTransparency);
                Assert.True(sessionB.Controller.AccessibilityPreferences.PrefersHighContrast);
                Assert.True(sessionB.Controller.AccessibilityPreferences.PrefersReducedTransparency);
            }
            else if (turn == 6)
            {
                // One extra idle turn -> 0 frames presented on both windows and 0 remounts while live.
                aFramesAfterIdle = sessionA!.Controller.TotalPresentedFrames;
                bFramesAfterIdle = sessionB!.Controller.TotalPresentedFrames;
                aUnmountsWhileLive = rootA!.UnmountCount;
                bUnmountsWhileLive = rootB!.UnmountCount;
                coord.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, driver.Run(config));
        Assert.Equal(0, aUnmountsWhileLive);
        Assert.Equal(0, bUnmountsWhileLive);
        Assert.Equal(bFramesBeforeOsDark, bFramesAfterOsDark);
        Assert.True(aCachedAfterOsDark >= 1);
        Assert.Equal(bFramesBeforeOsLight, bFramesAfterOsLight);
        Assert.True(aCachedAfterOsLight >= aCachedAfterOsDark + 1);
        Assert.Equal(aFramesSettled, aFramesAfterIdle);
        Assert.Equal(bFramesSettled, bFramesAfterIdle);
    }

    [Fact]
    public void MF5_HeadlessBuiltInCpuAndHighContrastReducedTransparencyOpaqueFallback()
    {
        const uint width = 160u;
        const uint height = 96u;
        using var gpuContext = new RaviaGpuContext();
        var options = new RaviaSoftwareRendererOptions
        {
            Width = width,
            Height = height,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            MaxImageCacheBytes = 4UL * 1024 * 1024,
        };
        using var softwareRenderer = new RaviaSoftwareRenderer(in options);
        using var presenter = new CaptureCpuBitmapPresenter();
        using var cpuRenderer = new CpuFrameRenderer(
            gpuContext,
            softwareRenderer,
            presenter,
            RaviaRendererMode.SoftwareOnly,
            initialDpiScale: 1f);

        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, cpuRenderer.RendererInfo.ActiveBackend);
        Assert.Equal(RenderCapabilities.None, cpuRenderer.RendererInfo.ActiveCapabilities);
        Assert.False(cpuRenderer.RendererInfo.WgpuInitialized);
        Assert.False(cpuRenderer.SetTransparentSwapchain(true));

        using var coordinator = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.Light,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var root = new OpaqueGlassFallbackRoot();
        var scene = new ComponentScene<OpaqueGlassFallbackRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        var controller = new FrameLoopController(scene, arena, cpuRenderer, ViewportMetrics.FromLogical(width, height, 1f));
        using IWindowAppearanceHandle win = coordinator.AttachWindow(controller);

        // Apply High Contrast + Reduced Transparency before Frame 1.
        var hcRtLight = new AccessibilityPreferences(
            prefersReducedTransparency: true,
            prefersHighContrast: true,
            systemColorScheme: SystemColorScheme.Light);
        _ = controller.UpdateAccessibilityPreferences(in hcRtLight, renderIfDirty: false);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, controller.FullRenderCount);
        Assert.Equal(0, controller.CachedRedrawCount);

        // Verify FramePacketFlags carry HighContrast | ReducedTransparency.
        FramePacket lightPacket = arena.BuildPacket();
        Assert.True((lightPacket.FrameFlags & FramePacketFlags.HighContrast) != 0);
        Assert.True((lightPacket.FrameFlags & FramePacketFlags.ReducedTransparency) != 0);

        // Capture real RGBA8 pixels from RaviaSoftwareRenderer: every pixel must have alpha == 255 (0 transparent holes).
        byte[] lightPixels = new byte[softwareRenderer.RequiredRgba8ByteLength];
        Assert.Equal(RaviaStatus.Ok, softwareRenderer.CopyRgba8Straight(lightPixels, out uint pw, out uint ph));
        Assert.Equal(width, pw);
        Assert.Equal(height, ph);
        AssertAllPixelsOpaque(lightPixels);

        // Verify FxFallbackPolicy resolves alpha == 255 on degraded translucent Glass fills.
        ThemePalette lightPalette = ThemePalettes.Light;
        ColorToken degradedLightFill = FxFallbackPolicy.ResolveFallbackFill(
            ColorToken.Transparent,
            ColorToken.FromHexRgba(0xFFFFFF20u),
            ColorToken.FromTheme(ThemeColorId.Surface),
            in lightPalette);
        Assert.True(FxFallbackPolicy.IsOpaque(degradedLightFill, in lightPalette));

        // Switch Light -> Dark on BuiltInCpu: SW2 takes FullRender (0 CachedRedraws, 0 remounts) and pixels stay alpha == 255!
        Assert.True(win.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(2, controller.FullRenderCount);
        Assert.Equal(0, controller.CachedRedrawCount);
        Assert.Equal(0, root.UnmountCount);

        byte[] darkPixels = new byte[softwareRenderer.RequiredRgba8ByteLength];
        Assert.Equal(RaviaStatus.Ok, softwareRenderer.CopyRgba8Straight(darkPixels, out _, out _));
        AssertAllPixelsOpaque(darkPixels);

        // Confirm Light and Dark framebuffers visibly differ and foreground/background luminance contrast is preserved.
        Assert.False(lightPixels.AsSpan().SequenceEqual(darkPixels));
        AssertDistinctPixelColorsExist(lightPixels);
        AssertDistinctPixelColorsExist(darkPixels);
    }

    [Fact]
    public void MF6_TryReloadProviderLiveRetentionStyleImpactNoneAndSubsequentOsSchemeSwitch()
    {
        IStyleProvider glassV1 = CreateImmutableGlass(version: 1u, darkBgHex: 0x0D1321FFu, widthPx: 140f);
        IStyleProvider glassV2Layout = CreateImmutableGlass(version: 2u, darkBgHex: 0x1D2D44FFu, widthPx: 180f);
        IStyleProvider glassV3NoImpact = CreateImmutableGlass(version: 3u, darkBgHex: 0x1D2D44FFu, widthPx: 180f);
        var invalidZero = new ReloadableGlassProvider(version: 0u, darkBgHex: 0x000000FFu, widthPx: 90f);
        IStyleProvider staleV2 = CreateImmutableGlass(version: 2u, darkBgHex: 0x000000FFu, widthPx: 90f);

        using var coordinator = new HostAppearanceCoordinator(
            [M16FakeStyleProviders.Default, glassV1, M16FakeStyleProviders.Compact],
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            coalesceNotifications: true);

        var rootA = new DesktopImeAppearanceRoot();
        var rootB = new DesktopImeAppearanceRoot();
        var sceneA = new ComponentScene<DesktopImeAppearanceRoot>(rootA, ThemePalettes.Light);
        var sceneB = new ComponentScene<DesktopImeAppearanceRoot>(rootB, ThemePalettes.Light);
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controllerA = new FrameLoopController(sceneA, arenaA, new GpuLayoutAndCachedRenderer(gpu), ViewportMetrics.FromLogical(480f, 300f, 1f));
        var controllerB = new FrameLoopController(sceneB, arenaB, new GpuLayoutAndCachedRenderer(gpu), ViewportMetrics.FromLogical(480f, 300f, 1f));
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(controllerA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(controllerB);

        Assert.True(winB.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);

        // Focus input in Window A before reloading Glass v1 -> v2.
        LayoutBox inputBoxA = FindNodeBox(arenaA, sceneA.RootId.Value, DesktopImeAppearanceRoot.InputKey);
        _ = controllerA.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBoxA.X + 12f, inputBoxA.Y + 12f, PointerButton.Primary));
        _ = controllerA.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBoxA.X + 12f, inputBoxA.Y + 12f, PointerButton.Primary));
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);

        int bFramesBefore = controllerB.TotalPresentedFrames;
        Assert.True(coordinator.TryReloadProvider(glassV2Layout));
        Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);
        Assert.Equal(bFramesBefore, controllerB.TotalPresentedFrames);
        Assert.Same(glassV2Layout, sceneA.Host.ActiveStyleProvider);
        Assert.Equal(DesktopImeAppearanceRoot.InputKey, sceneA.Interaction.FocusedStableKey);

        // StyleImpact.None reload (v3, identical rules & palettes): ActiveStyleProvider updates to v3 with 0 frames!
        int aFramesBeforeV3 = controllerA.TotalPresentedFrames;
        Assert.True(coordinator.TryReloadProvider(glassV3NoImpact));
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);
        Assert.Equal(aFramesBeforeV3, controllerA.TotalPresentedFrames);
        Assert.Same(glassV3NoImpact, sceneA.Host.ActiveStyleProvider);
        Assert.Same(glassV3NoImpact, winA.ActiveProvider);

        // Invalid & stale reloads return false, 0 frames, last-good v3 retained through OS Dark switch (CachedThemeRedraw)!
        Assert.False(coordinator.TryReloadProvider(null));
        Assert.False(coordinator.TryReloadProvider(invalidZero));
        Assert.False(coordinator.TryReloadProvider(staleV2));
        Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);
        Assert.Same(glassV3NoImpact, sceneA.Host.ActiveStyleProvider);

        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
        Assert.Same(glassV3NoImpact, sceneA.Host.ActiveStyleProvider);
        Assert.Equal(
            glassV3NoImpact.DarkPaletteOverride!.Value.GetColor(ThemeColorId.AppBackground),
            controllerA.ActivePalette.GetColor(ThemeColorId.AppBackground));
    }

    [Fact]
    public void H2_RollbackWithRealGpuAndArena_DisposesGpuCoordinatorPluginsBridgeAndCtsWhenSceneDetachThrows()
    {
        HostAppearanceCoordinator? capturedCoordinator = null;
        IExternalTextureHost? capturedExternalTextures = null;
        CancellationToken capturedShutdownToken = default;
        int pluginDisposed = 0;
        var earlierPeerService = new TrackingPeerRollbackDisposable();
        var ownedService = new ThrowingRollbackDisposable();
        var gpu = new RaviaGpuContext();

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseScene(new ThrowingGpuRollbackScene())
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .ConfigureBridge((bridge, _) =>
            {
                bridge.RegisterService(earlierPeerService, ownsLifetime: true);
                bridge.RegisterService(ownedService, ownsLifetime: true);
            })
            .UsePlugin(new RollbackProbePlugin(
                onRegister: ctx =>
                {
                    if (ctx.Bridge.TryGetService<HostAppearanceCoordinator>(out HostAppearanceCoordinator? c))
                    {
                        capturedCoordinator = c;
                    }
                },
                onDispose: () => pluginDisposed++))
            .BuildConfiguration();

        InvalidOperationException ctorEx = Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(
                config,
                new HeadlessGpuHostContext(),
                gpuContext: gpu,
                onHostInfrastructureReady: (ext, ct) =>
                {
                    capturedExternalTextures = ext;
                    capturedShutdownToken = ct;
                }));

        Assert.Contains("Simulated AttachAppearanceService failure", ctorEx.Message, StringComparison.Ordinal);
        Assert.NotNull(capturedCoordinator);
        Assert.True(capturedCoordinator!.IsDisposed);
        Assert.Equal(1, pluginDisposed);
        Assert.Equal(1, earlierPeerService.DisposeCount);
        Assert.Equal(1, ownedService.DisposeCount);
        Assert.True(capturedShutdownToken.IsCancellationRequested);
        Assert.NotNull(capturedExternalTextures);
        Assert.Throws<ObjectDisposedException>(() => capturedExternalTextures!.RegisterTexture());
        using var probeArena = new FrameArena();
        Assert.Throws<ObjectDisposedException>(() => gpu.ComputeLayout(probeArena));
    }

    [Fact]
    public void H11_MemoizedCleanChildCopiesPreserveFocusBitAcrossShiftedNodeIndex()
    {
        using var gpu = new RaviaGpuContext();
        var root = new MemoizedPreserveFocusRoot();
        var scene = new ComponentScene<MemoizedPreserveFocusRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        var controller = new FrameLoopController(
            scene,
            arena,
            new GpuLayoutAndCachedRenderer(gpu),
            ViewportMetrics.FromLogical(420f, 400f, 1f, initialModality: InputModality.Touch));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var overlayCoord = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, overlayCoord);

        // Frame 1: initial render of root + clean child containing a MarkPreserveFocus button.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.NotNull(root.Child);
        Assert.Equal(1, root.Child!.RenderCount);
        uint initialBtnIdx = FindNodeIndex(arena, root.ChildId.Value, MemoizedPreserveFocusChild.PreserveBtnKey);
        Assert.True(arena.IsPreserveFocus(initialBtnIdx));

        // Focus <TextInput>, enter dirty text + uncommitted IME preedit.
        LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, MemoizedPreserveFocusRoot.InputKey);
        Tap(recognizer, inputBox.X + 14f, inputBox.Y + 14f, pointerId: 1, tDown: 1.0);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(MemoizedPreserveFocusRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleTextInput("Draft"u8));
        Assert.True(controller.HandleImeSetMarkedText("仮"u8, 1, 0, -1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(1, root.Child.RenderCount);

        // Mutate ONLY unrelated sibling count in root so clean child's node index shifts via memoization copy.
        root.ExtraSiblingCount = 3;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.Equal(1, root.Child.RenderCount);
        Assert.True(scene.Host.LastFrameMemoHitCount >= 1, "Expected memoized copy for clean child.");
        uint shiftedBtnIdx = FindNodeIndex(arena, root.ChildId.Value, MemoizedPreserveFocusChild.PreserveBtnKey);
        Assert.True(shiftedBtnIdx > initialBtnIdx, $"Expected shifted node index > {initialBtnIdx}, got {shiftedBtnIdx}.");
        Assert.True(arena.IsPreserveFocus(shiftedBtnIdx));
        Assert.False(arena.IsPreserveFocus(initialBtnIdx));

        // Shift a second time across the opposite ping-pong half while child stays clean (still 0 extra Render calls!).
        root.ExtraSiblingCount = 5;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        Assert.Equal(1, root.Child.RenderCount);
        Assert.True(scene.Host.LastFrameMemoHitCount >= 1, "Expected memoized copy on opposite ping-pong half.");
        uint secondShiftedBtnIdx = FindNodeIndex(arena, root.ChildId.Value, MemoizedPreserveFocusChild.PreserveBtnKey);
        Assert.True(secondShiftedBtnIdx > shiftedBtnIdx && secondShiftedBtnIdx > initialBtnIdx);
        Assert.True(arena.IsPreserveFocus(secondShiftedBtnIdx));
        Assert.False(arena.IsPreserveFocus(shiftedBtnIdx));

        // Tap the shifted memoized button via gesture recognizer -> Click fires, focus & preedit preserved, 0 Change!
        LayoutBox secondShiftedBox = arena.ActiveLayoutBoxes[(int)secondShiftedBtnIdx];
        Tap(recognizer, secondShiftedBox.X + 12f, secondShiftedBox.Y + 12f, pointerId: 2, tDown: 2.0);
        _ = controller.StepIfDirty();

        Assert.Equal(1, root.Child.ClickCount);
        Assert.Equal(MemoizedPreserveFocusRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(controller.TryGetImeMarkedRangeUtf16(out int markedLoc, out int markedLen));
        Assert.Equal(5, markedLoc);
        Assert.Equal(1, markedLen);
        Assert.Equal(0, root.InputChangeCount);
    }

    [Fact]
    public void H12_FreshFrameArenaMarkPreserveFocusAllocatesZeroBytesOnFirstMarkAndGrowth()
    {
        // Warm JIT on a separate arena so measurements isolate FrameArena bitset allocations strictly.
        using (var warmupArena = new FrameArena())
        {
            FrameBuilder wb = warmupArena.BeginFrame(400f, 300f, 1f);
            uint wRoot = wb.OpenCol(Ravia.Style.Default, 1u, 1u);
            wb.MarkPreserveFocus(wRoot);
            wb.CloseCol();
            Assert.True(warmupArena.IsPreserveFocus(wRoot));
        }

        // Fresh FrameArena: 0 B allocated on VERY FIRST mark AND across growth past 8, 16, and 64 distinct nodes!
        using var freshArena = new FrameArena();
        FrameBuilder b = freshArena.BeginFrame(400f, 300f, 1f);
        _ = b.OpenCol(Ravia.Style.Default, 1u, 1u);

        Span<uint> nodeIndices = stackalloc uint[72];
        for (int i = 0; i < nodeIndices.Length; i++)
        {
            nodeIndices[i] = b.Box(Ravia.Style.Default, 1u, (uint)(100 + i));
        }

        uint unmarkedIdx = b.Box(Ravia.Style.Default, 1u, 999u);
        b.CloseCol();

        long beforeFirstMark = GC.GetAllocatedBytesForCurrentThread();
        b.MarkPreserveFocus(nodeIndices[0]);
        long firstMarkDelta = GC.GetAllocatedBytesForCurrentThread() - beforeFirstMark;
        Assert.Equal(0L, firstMarkDelta);

        long beforeGrowth = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i < nodeIndices.Length; i++)
        {
            b.MarkPreserveFocus(nodeIndices[i]);
        }

        for (int i = 0; i < nodeIndices.Length; i++)
        {
            if (!freshArena.IsPreserveFocus(nodeIndices[i]))
            {
                Assert.Fail($"Expected node index {nodeIndices[i]} to be marked preserve-focus.");
            }
        }

        long growthDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGrowth;
        Assert.Equal(0L, growthDelta);
        Assert.False(freshArena.IsPreserveFocus(unmarkedIdx));
    }

    [Fact]
    public void M34_ErrorBoundaryRollbackClearsPreserveFocusBitBeforeFallbackReusesNodeIndex()
    {
        using var gpu = new RaviaGpuContext();
        var root = new ErrorBoundaryRollbackPreserveFocusRoot();
        var scene = new ComponentScene<ErrorBoundaryRollbackPreserveFocusRoot>(root, ThemePalettes.Light);
        using var arena = new FrameArena();
        var controller = new FrameLoopController(
            scene,
            arena,
            new GpuLayoutAndCachedRenderer(gpu),
            ViewportMetrics.FromLogical(420f, 400f, 1f, initialModality: InputModality.Touch));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var overlayCoord = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, overlayCoord);

        // Frame 1 (healthy): render TextInput + healthy ErrorBoundary, then focus & dirty TextInput first.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        LayoutBox inputBox = FindNodeBox(arena, scene.RootId.Value, ErrorBoundaryRollbackPreserveFocusRoot.InputKey);
        Tap(recognizer, inputBox.X + 14f, inputBox.Y + 14f, pointerId: 1, tDown: 1.0);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(ErrorBoundaryRollbackPreserveFocusRoot.InputKey, scene.Interaction.FocusedStableKey);
        Assert.True(controller.HandleTextInput("Dirty"u8));
        Assert.True(controller.HandleImeSetMarkedText("仮"u8, 1, 0, -1, 0));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(0, root.InputChangeCount);

        // Next frame (faulting): child marks a node with MarkPreserveFocus and throws; rollback clears the bit
        // and ErrorContent reuses that EXACT node index in the SAME frame (zero intervening BeginFrame)!
        root.ThrowNow = true;
        root.ForceDirty();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.NotEqual(ElementNode.NoneIndex, root.ThrowingMarkedNodeIndex);
        Assert.Equal(root.ThrowingMarkedNodeIndex, root.FallbackBoxNodeIndex);
        Assert.False(arena.IsPreserveFocus(root.FallbackBoxNodeIndex));

        // Immediately tap the fallback ordinary clickable non-focusable <Box> reusing the crashed node index ->
        // MUST blur dirty TextInput and flush UiEventKind.Change!
        LayoutBox fallbackBox = FindNodeBox(arena, scene.RootId.Value, ErrorBoundaryRollbackPreserveFocusRoot.FallbackBoxKey);
        Tap(recognizer, fallbackBox.X + 14f, fallbackBox.Y + 14f, pointerId: 2, tDown: 2.0);
        _ = controller.StepIfDirty();

        Assert.Equal(1, root.FallbackClickCount);
        Assert.Equal(0u, scene.Interaction.FocusedStableKey);
        Assert.Equal(1, root.InputChangeCount);
    }

    private sealed class MemoizedPreserveFocusChild : RaviaComponent
    {
        public const uint PreserveBtnKey = 910u;

        public int RenderCount { get; private set; }
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Ravia.Style btnStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(32f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint idx = b.OpenBox(
                in btnStyle,
                componentId: Id.Value,
                stableKey: PreserveBtnKey,
                interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable,
                eventSlotId: ElementNode.SimpleEventSlot);
            b.MarkPreserveFocus(idx);
            b.CloseBox();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == PreserveBtnKey && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }

    private sealed class MemoizedPreserveFocusRoot : RaviaComponent
    {
        public const uint InputKey = 920u;
        public const uint SiblingExtraBaseKey = 930u;
        public const uint CleanChildSlotKey = 940u;

        public int ExtraSiblingCount { get; set; }
        public int InputChangeCount { get; private set; }
        public MemoizedPreserveFocusChild? Child { get; private set; }
        public ComponentId ChildId { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    GapRow = 8f,
                    Padding = Edges.All(12f),
                    Width = Dimension.Px(420f),
                    Height = Dimension.Px(400f),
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

            Ravia.Style spacerStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(20f),
            };
            for (int i = 0; i < ExtraSiblingCount; i++)
            {
                _ = b.Box(in spacerStyle, Id.Value, SiblingExtraBaseKey + (uint)i);
            }

            if (!b.TryGetChild(Id, CleanChildSlotKey, 0u, out MemoizedPreserveFocusChild? child, out ComponentId childId))
            {
                child = new MemoizedPreserveFocusChild();
                childId = b.MountChild(Id, CleanChildSlotKey, 0u, child);
            }

            Child = child;
            ChildId = childId;
            b.RenderChild(child, childId, paramsChanged: false, forceRender: false);

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == InputKey && e.Kind == UiEventKind.Change)
            {
                InputChangeCount++;
            }
        }
    }

    private sealed class ErrorBoundaryRollbackPreserveFocusRoot : RaviaComponent
    {
        public const uint InputKey = 950u;
        public const uint ThrowingBoxKey = 951u;
        public const uint FallbackBoxKey = 952u;
        public const uint BoundarySlotKey = 953u;

        public bool ThrowNow { get; set; }
        public uint ThrowingMarkedNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint FallbackBoxNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public int InputChangeCount { get; private set; }
        public int FallbackClickCount { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = Id;
            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    GapRow = 8f,
                    Padding = Edges.All(12f),
                    Width = Dimension.Px(420f),
                    Height = Dimension.Px(400f),
                },
                selfId.Value,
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
                componentId: selfId.Value,
                stableKey: InputKey,
                eventSlotId: ElementNode.SimpleEventSlot);

            if (!b.TryGetChild(selfId, BoundarySlotKey, 0u, out ErrorBoundary? boundary, out ComponentId boundaryId))
            {
                boundary = new ErrorBoundary();
                boundaryId = b.MountChild(selfId, BoundarySlotKey, 0u, boundary);
            }

            boundary.ChildContent = new RenderFragment(
                this,
                selfId,
                static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey) =>
                {
                    _ = scopeKey;
                    var self = (ErrorBoundaryRollbackPreserveFocusRoot)ownerObj;
                    Ravia.Style boxStyle = Ravia.Style.Default with
                    {
                        Width = Dimension.Px(180f),
                        Height = Dimension.Px(32f),
                        Background = ColorToken.FromTheme(ThemeColorId.Surface),
                    };
                    uint markedIdx = fb.OpenBox(
                        in boxStyle,
                        componentId: authorId.Value,
                        stableKey: ThrowingBoxKey,
                        interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable,
                        eventSlotId: ElementNode.SimpleEventSlot);
                    if (self.ThrowNow)
                    {
                        fb.MarkPreserveFocus(markedIdx);
                        self.ThrowingMarkedNodeIndex = markedIdx;
                    }

                    fb.CloseBox();
                    if (self.ThrowNow)
                    {
                        throw new InvalidOperationException("Simulated child crash after MarkPreserveFocus.");
                    }
                },
                scopeKey: 1u);

            boundary.ErrorContent = new RenderFragment<Exception>(
                this,
                selfId,
                static (object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in Exception ex) =>
                {
                    _ = scopeKey;
                    _ = ex;
                    var self = (ErrorBoundaryRollbackPreserveFocusRoot)ownerObj;
                    Ravia.Style fallbackStyle = Ravia.Style.Default with
                    {
                        Width = Dimension.Px(180f),
                        Height = Dimension.Px(32f),
                        Background = ColorToken.FromTheme(ThemeColorId.Surface),
                    };
                    uint fallbackIdx = fb.OpenBox(
                        in fallbackStyle,
                        componentId: authorId.Value,
                        stableKey: FallbackBoxKey,
                        interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable,
                        eventSlotId: ElementNode.SimpleEventSlot);
                    self.FallbackBoxNodeIndex = fallbackIdx;
                    fb.CloseBox();
                },
                scopeKey: 2u);

            b.RenderChild(boundary, boundaryId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == InputKey && e.Kind == UiEventKind.Change)
            {
                InputChangeCount++;
            }
            else if (e.StableKey == FallbackBoxKey && e.Kind == UiEventKind.Click)
            {
                FallbackClickCount++;
            }
        }
    }

    private sealed class TrackingPeerRollbackDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class ThrowingRollbackDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose()
        {
            DisposeCount++;
            throw new InvalidOperationException("Simulated owned bridge service disposal failure.");
        }
    }

    private sealed class RollbackProbePlugin(Action<RaviaPluginContext> onRegister, Action onDispose) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context) => onRegister(context);
        public void Dispose() => onDispose();
    }

    private sealed class ThrowingGpuRollbackScene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Light;
        public void AttachBridge(IRaviaBridge? bridge)
        {
            if (bridge is null)
            {
                throw new InvalidOperationException("Simulated AttachBridge detach failure.");
            }
        }
        public void AttachAppearanceService(IWindowAppearanceHandle? appearance) => throw new InvalidOperationException("Simulated AttachAppearanceService failure.");
        public void Render(ref FrameBuilder b, ViewportMetrics metrics) { }
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
    }

    private sealed class HeadlessGpuHostContext : IBridgeHostContext
    {
        private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "H2GpuRollbackTest";
        public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 320f; height = 240f; }
    }

    private static ImmutableStyleProvider CreateImmutableGlass(uint version, uint darkBgHex, float widthPx)
    {
        ThemePalette dark = ThemePalettes.Dark;
        dark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(darkBgHex));
        StyleOverride patch = StyleOverride.Empty.WithWidth(Dimension.Px(widthPx));
        var rule = new StyleRuleEntry(
            new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget),
            in patch);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            version,
            rules: [rule],
            lightPaletteOverride: ThemePalettes.Light,
            darkPaletteOverride: dark);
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

    private static void AssertAllPixelsOpaque(ReadOnlySpan<byte> rgba8)
    {
        Assert.True(rgba8.Length >= 4 && (rgba8.Length & 3) == 0);
        for (int i = 3; i < rgba8.Length; i += 4)
        {
            Assert.Equal((byte)255, rgba8[i]);
        }
    }

    private static void AssertDistinctPixelColorsExist(ReadOnlySpan<byte> rgba8)
    {
        uint first = BitConverter.ToUInt32(rgba8[..4]);
        for (int i = 4; i < rgba8.Length; i += 4)
        {
            if (BitConverter.ToUInt32(rgba8.Slice(i, 4)) != first)
            {
                return;
            }
        }

        Assert.Fail("Expected rendered BuiltInCpu framebuffer to contain legible contrasting foreground pixels.");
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

    private sealed class MobileOverlayAppearanceRoot : RaviaComponent
    {
        public const uint InputKey = 10u;
        public const uint AreaKey = 20u;
        public const uint RichChildKey = 30u;

        public RichDocument Document { get; } = RichDocument.FromMarkdown("**Hello** Ravia");
        public ComponentId EditorId { get; private set; }
        public int InputCommitEventCount { get; private set; }

        public void ForceDirty() => StateHasChanged();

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

            EditorId = editorId;
            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind is UiEventKind.Input or UiEventKind.Change or UiEventKind.Submit)
            {
                InputCommitEventCount++;
            }
        }
    }

    private sealed class DesktopImeAppearanceRoot : RaviaComponent
    {
        public const uint InputKey = 10u;
        public int InputCommitEventCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            bool compact = b.TryReadCascadingValue(null, out IAppearanceService? app) &&
                           app?.Current.EffectiveSystemId == M16FakeStyleProviders.CompactId;

            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Padding = new Edges(compact ? 48f : 12f, 12f, 12f, compact ? 36f : 12f),
                    Width = Dimension.Px(480f),
                    Height = Dimension.Px(300f),
                },
                Id.Value,
                1u);

            Ravia.Style inputStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(compact ? 220f : 300f),
                Height = Dimension.Px(compact ? 28f : 44f),
                FontSize = compact ? 12f : 16f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(in inputStyle, value: null, hasControlledValue: false, componentId: Id.Value, stableKey: InputKey);

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind is UiEventKind.Input or UiEventKind.Change or UiEventKind.Submit)
            {
                InputCommitEventCount++;
            }
        }
    }

    private sealed class PointerCaptureAppearanceRoot : RaviaComponent
    {
        public const uint TargetKey = 40u;
        public bool HideTarget { get; set; }
        public int MoveCount { get; private set; }
        public int UpCount { get; private set; }
        public int ClickCount { get; private set; }

        public void ForceDirty() => StateHasChanged();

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

            if (!HideTarget)
            {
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
            }

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey != TargetKey)
            {
                return;
            }

            switch (e.Kind)
            {
                case UiEventKind.PointerMove:
                    MoveCount++;
                    break;
                case UiEventKind.PointerUp:
                    UpCount++;
                    break;
                case UiEventKind.Click:
                    ClickCount++;
                    break;
            }
        }
    }

    private sealed class OpaqueGlassFallbackRoot : RaviaComponent
    {
        public int UnmountCount { get; private set; }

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

        public override void OnUnmount() => UnmountCount++;
    }

    private sealed class TwoWindowProbeRoot : RaviaComponent
    {
        public int UnmountCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(320f), Height = Dimension.Px(200f) }, Id.Value, 1u);
            _ = b.Text(Ravia.Style.Default, "TwoWindow"u8, stableKey: 2u);
            b.CloseCol();
        }

        public override void OnUnmount() => UnmountCount++;
    }

    private sealed class PaintMutableGlassProvider(uint version, float borderWidth, byte accentAlpha = 0xFF) : IStyleProvider
    {
        private readonly StyleOverride _patch = StyleOverride.Empty
            .WithBorderWidth(borderWidth)
            .WithBorderColor(ColorToken.FromHexRgba(0x3B82F600u | accentAlpha));

        public DesignSystemId Id => M16FakeStyleProviders.GlassId;
        public string Name => "Glass";
        public uint Version => version;
        public bool HasTarget(StyleTargetId target) => target == M16FakeStyleProviders.ButtonTarget;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Target == M16FakeStyleProviders.ButtonTarget && key.State == StyleConditionBucket.Base)
            {
                target = StyleOverride.Merge(in target, in _patch);
                impact |= StyleImpact.Paint;
                return true;
            }

            return false;
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private sealed class ReloadableGlassProvider : IStyleProvider
    {
        private readonly StyleOverride _patch;
        private readonly ThemePalette _darkPalette;

        public ReloadableGlassProvider(uint version, uint darkBgHex, float widthPx)
        {
            Version = version;
            _patch = StyleOverride.Empty.WithWidth(Dimension.Px(widthPx));
            ThemePalette dark = ThemePalettes.Dark;
            dark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(darkBgHex));
            _darkPalette = dark;
        }

        public DesignSystemId Id => M16FakeStyleProviders.GlassId;
        public string Name => "Glass";
        public uint Version { get; }
        public ThemePalette? LightPaletteOverride => ThemePalettes.Light;
        public ThemePalette? DarkPaletteOverride => _darkPalette;
        public bool HasTarget(StyleTargetId target) => target == M16FakeStyleProviders.ButtonTarget;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Target == M16FakeStyleProviders.ButtonTarget && key.State == StyleConditionBucket.Base)
            {
                target = StyleOverride.Merge(in target, in _patch);
                impact |= StyleImpact.Layout;
                return true;
            }

            return false;
        }

        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) => false;
    }

    private sealed class CaptureCpuBitmapPresenter : ICpuBitmapPresenter
    {
        public int PresentCount { get; private set; }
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
            PresentCount++;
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

    private sealed class TwoWindowDesktopDriver(SystemColorScheme initialOsScheme)
    {
        private readonly FakeEventPump _pump = new();
        private readonly List<FakeWindowBackend> _backends = new();
        private int _turn;

        public DesktopWindowCoordinator? Coordinator { get; private set; }
        public IReadOnlyList<FakeWindowBackend> Backends => _backends;
        public List<TwoWindowProbeRoot> CreatedRoots { get; } = new();
        public Action<int>? OnPumpTurn { get; set; }

        public int Run(RaviaAppConfiguration config)
        {
            _pump.OnWait = timeout =>
            {
                if (timeout is not null)
                {
                    return;
                }

                _turn++;
                OnPumpTurn?.Invoke(_turn);
            };

            RaviaAppConfiguration wrappedConfig = RaviaAppBuilder.Create()
                .UseWindowTitle(config.Title)
                .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.System)
                .UseRoot(_ =>
                {
                    var root = new TwoWindowProbeRoot();
                    CreatedRoots.Add(root);
                    return root;
                })
                .BuildConfiguration();

            WindowOptions opts = wrappedConfig.ToWindowOptions();
            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = _pump,
                CreateBackend = (w, _, _) =>
                {
                    var backend = new FakeWindowBackend(w, initialOsScheme);
                    _backends.Add(backend);
                    return backend;
                },
                CreateStartupProbe = (_, _, _) => new FakeProbe(),
                GetDefaultFailureReporter = _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = () => true,
            };

            using var coordinator = new DesktopWindowCoordinator(opts, wrappedConfig, hooks);
            Coordinator = coordinator;
            IRaviaScene scene = ComponentSceneFactory.CreateDeferred(wrappedConfig);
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
                new FakeRendererSession(selection.RendererInfo);

            public void Dispose() { }
        }

        internal sealed class FakeWindowBackend(WindowOptions options, SystemColorScheme initialOsScheme) : INativeWindowBackend
        {
            private Action<AccessibilityPreferences>? _onA11y;
            private AccessibilityPreferences _prefs = new(systemColorScheme: initialOsScheme);

            public nint NativeSurfaceHandle => 0;
            public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.CoreAnimationLayer;
            public ViewportMetrics CurrentMetrics { get; } = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
            public AccessibilityPreferences CurrentAccessibilityPreferences => _prefs;
            public bool ShouldClose { get; private set; }

            public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
            public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
            public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged) => _onA11y = onChanged;
            public void RaiseAccessibilityPreferencesChanged(AccessibilityPreferences next)
            {
                _prefs = next;
                _onA11y?.Invoke(next);
            }

            public void PostWakeup() { }
            public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
            public void RequestClose() => ShouldClose = true;
            public AutoreleasePoolScope EnterAutoreleasePool() => default;
            public void Dispose() => ShouldClose = true;
        }

        private sealed class FakeRendererSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
        {
            public bool IsBuiltInCpu => false;
            public IFrameRenderer FrameRenderer { get; } = new CachedMockRenderer();
            public RaviaGpuSurface? GpuSurface => null;
            public CpuFrameRenderer? CpuRenderer => null;
            public RaviaRendererInfo RendererInfo => info;
            public void Dispose() { }
        }

        private sealed class CachedMockRenderer : IFrameRenderer
        {
            public void Resize(uint physicalWidth, uint physicalHeight) { }
            public void SetTheme(in ThemePalette palette) { }
            public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 0, 0);
            public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);
            public bool TryRedrawCached(out RaviaRenderStats stats)
            {
                stats = RedrawCached();
                return true;
            }
        }
    }
}
