using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Targeted Wave 2B edge-case and fallback-contract tests across M7c/M8c.1 bridges,
/// <see cref="AccessibilityMetadataTable"/> v2 table lifecycle, <see cref="MacOsBridgeBuilderExtensions"/>,
/// and default host/scene interface contracts.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave2BEdgeCaseCoverageTests
{
    [Fact]
    public void MacOsBridgeBuilderExtensions_ApplyToHost_RegistersAll11CapabilitiesOnMacOs()
    {
        var builder = RaviaAppBuilder.Create()
            .UseMacOsLauncher()
            .UseMacOsPreferences()
            .UseMacOsConnectivity()
            .UseMacOsAppInfo()
            .UseMacOsDeviceInfo()
            .UseMacOsPermissions()
            .UseMacOsGeolocation()
            .UseMacOsSensors()
            .UseMacOsWakelock()
            .UseMacOsBiometrics()
            .UseMacOsAccessibilityAnnouncer()
            .UseRoot<MinimalBoxComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        using var services = new RaviaBridgeServices();
        var hostContext = new MinimalBridgeHostContext();
        using var externalTextures = new ExternalTextureHost(static action =>
        {
            action();
            return true;
        });
        var disposables = new List<IDisposable>();

        _ = config.ApplyToHost(hostContext, services, externalTextures, disposables);

        if (OperatingSystem.IsMacOS())
        {
            Assert.True(services.TryGetService<ILauncher>(out ILauncher? sLauncher));
            Assert.True(services.TryGetService<IPreferences>(out IPreferences? sPrefs));
            Assert.True(services.TryGetService<IConnectivity>(out IConnectivity? sConn));
            Assert.True(services.TryGetService<IAppInfo>(out IAppInfo? sAppInfo));
            Assert.True(services.TryGetService<IDeviceInfo>(out IDeviceInfo? sDevInfo));
            Assert.True(services.TryGetService<IPermissions>(out IPermissions? sPerms));
            Assert.True(services.TryGetService<IGeolocation>(out IGeolocation? sGeo));
            Assert.True(services.TryGetService<ISensors>(out ISensors? sSensors));
            Assert.True(services.TryGetService<IWakelock>(out IWakelock? sWake));
            Assert.True(services.TryGetService<IBiometrics>(out IBiometrics? sBio));
            Assert.True(services.TryGetService<IAccessibilityAnnouncer>(out IAccessibilityAnnouncer? sAnn));
            Assert.NotNull(sLauncher);
            Assert.NotNull(sPrefs);
            Assert.NotNull(sConn);
            Assert.NotNull(sAppInfo);
            Assert.NotNull(sDevInfo);
            Assert.NotNull(sPerms);
            Assert.NotNull(sGeo);
            Assert.NotNull(sSensors);
            Assert.NotNull(sWake);
            Assert.NotNull(sBio);
            Assert.NotNull(sAnn);
        }

        for (int i = 0; i < disposables.Count; i++)
        {
            disposables[i].Dispose();
        }
    }

    [Fact]
    public void NativeWindowBackend_AndRaviaScene_DefaultInterfaceMethods_AreSafeNoOps()
    {
        using var backendImpl = new MinimalWindowBackend();
        INativeWindowBackend backend = backendImpl;

        Assert.Null(backend.NativeHostBackend);
        backend.SetInteractiveCallbacks(null, static (_, _) => true, null, null, null);
        backend.SetImeTarget(null);
        backend.DiscardImeMarkedText();
        backend.SetAccessibilityTarget(null);
        backend.NotifyAccessibilityChanged(AccessibilityNotificationKind.LayoutChanged);
        bool ran = false;
        backend.PostMainThreadAction(() => ran = true);
        Assert.True(ran);
        backend.SetLifecycleCallbacks(null, null);
        backend.SetCursor(CursorStyle.Pointer);
        backend.SetExtendedInputCallbacks(null, null, null, null, null);
        Assert.Equal(AccessibilityPreferences.Default, backend.CurrentAccessibilityPreferences);
        backend.SetAccessibilityPreferencesCallback(null);
        backend.SetFileDropCallback(null);
        Assert.Equal(0f, backend.TitleBarInsetHeight);
        Assert.Equal(WindowState.Normal, backend.WindowState);
        Assert.Equal(new WindowBounds(0f, 0f, 800f, 600f), backend.LogicalBounds);
        backend.SetTitle("T");
        backend.SetPosition(1f, 2f);
        backend.SetConstraints(default);
        backend.Minimize();
        backend.Maximize();
        backend.Restore();
        backend.SetFullscreen(true);
        backend.Focus();
        backend.BeginDrag();

        using var arena = new FrameArena();
        IRaviaScene scene = new MinimalScene();
        SceneInvalidation inv = default;

        Assert.True(scene.EnableThemeToggleKey);
        Assert.False(scene.HasPendingUpdates);
        Assert.False(scene.HasActiveAnimations);
        Assert.False(scene.HasActiveColorAnimations);
        scene.OnThemePaletteSwapped();
        scene.UnmountScene();
        Assert.False(scene.HasGpuViewports);
        Assert.False(scene.HasPendingViewportRedraws);
        Assert.False(scene.HasActiveViewportAnimations);
        Assert.False(scene.HasVideos);
        Assert.False(scene.HasPendingVideoRedraws);
        Assert.False(scene.HasVideosNeedingPrepare);
        Assert.False(scene.HasActiveVideoPlayback);
        Assert.False(scene.HasNativeHosts);
        Assert.False(scene.HasVisibleNativeHosts);
        Assert.False(scene.HasRawPointerMoveCapture);
        Assert.False(scene.HasPendingEdgePan);
        Assert.False(scene.HasActiveEdgePan);
        Assert.False(scene.HasPendingHorizontalPan);
        Assert.False(scene.HasActiveHorizontalPan);
        Assert.False(scene.HasPendingEagerPan);
        Assert.False(scene.HasActivePan);
        Assert.False(scene.HasPendingDrag);
        Assert.False(scene.HasActiveDrag);
        Assert.Equal(-1f, scene.NextGestureTimerDelaySeconds);
        Assert.False(scene.CanHandleBack(arena));
        Assert.False(scene.OnBack(arena, ref inv));
        Assert.Equal(0, scene.PendingImageDecodeCount);
        Assert.False(scene.NeedsInitialLayoutSettle(arena));
        Assert.False(scene.HasPendingPostLayoutSettle);
        Assert.False(scene.HasLayoutSettleWaiters);
        Assert.False(scene.HasAnyFlipLayoutTargets);
        Assert.False(scene.HasCurrentFrameFlipLayoutTargets);
        scene.ApplyPostLayoutFlip(arena);
        scene.ApplyPostLayoutHero(arena);
        scene.RestorePostLayoutHero(arena);
        scene.OnAccessibilityPreferencesChanged(AccessibilityPreferences.Default, ref inv);
        scene.ConfigureFocusRingMode(default);
        scene.SetUseNativeTextInputOverlayForCapture(false, ref inv);
        Assert.False(scene.OnKeyDown(KeyCode.Enter, KeyModifiers.None, ref inv, arena));
        Assert.False(scene.OnKeyDown(KeyCode.Enter, KeyModifiers.None, ref inv, arena, isRepeat: true));
        Assert.False(scene.OnKeyUp(KeyCode.Enter, KeyModifiers.None, ref inv, arena));
        Assert.False(scene.OnModifiersChanged(KeyModifiers.None, ref inv));
        Assert.False(scene.HasMatchingShortcut(KeyCode.Enter, KeyModifiers.None, false, arena));
        Assert.False(scene.OnPinchEvent(default, arena, ref inv));
        Assert.False(scene.TickGestureTimers(arena, 0.016f, ref inv));
        Assert.Equal(CursorStyle.Default, scene.ResolveCursor(arena, 0f, 0f));
        Assert.False(scene.OnTextInput("a"u8, arena, ref inv));
        Assert.False(scene.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(scene.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(scene.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(scene.TryCopyImeSubstringUtf8(0, 1, Span<byte>.Empty, out _, out _, out _));
        Assert.False(scene.OnImeSetMarkedText("a"u8, 0, 0, 0, 0, ref inv));
        Assert.False(scene.OnImeCommitText("a"u8, 0, 0, ref inv));
        Assert.False(scene.OnImeUnmarkText(ref inv));
        scene.SetDiscardImeHandler(null);
        scene.AttachPlatformServices(null, null);
        scene.AttachPlatformServices(null, null, null);
        scene.AttachBridge(null);
        scene.AttachViewportManager(null);
        Assert.False(scene.TickGpuViewports(0.016f));
        scene.PrepareGpuViewports(arena);
        scene.RestoreViewportDirtyAfterFailedRedraw();
        scene.PurgeGpuViewports(false);
        scene.NotifyGpuDeviceLost();
        scene.AttachVideoManager(null);
        scene.AttachNativeHostManager(null);
        Assert.False(scene.TickVideos(0.016f));
        scene.PrepareVideos(arena);
        scene.RestoreVideoDirtyAfterFailedRedraw();
        scene.PurgeVideos(false);
        scene.NotifyVideoDeviceLost();
        Assert.False(scene.SyncNativeHosts(arena));
        scene.HideNativeHosts();
        Assert.Equal(1, scene.BuildAccessibilityTree(arena, 1u).Nodes.Length);
        scene.GetFocusedAccessibilityTarget(out uint fComp, out uint fKey);
        Assert.Equal(0u, fComp);
        Assert.Equal(0u, fKey);
        Assert.False(scene.OnAccessibilityPress(0u, 0u, 0, arena, ref inv));
        Assert.False(scene.OnAccessibilityAdjust(0u, 0u, 0, true, arena, ref inv));
        Assert.False(scene.OnAccessibilityFocus(0u, 0u, arena, ref inv));
        Assert.False(scene.OnAccessibilitySetValue(0u, 0u, "x", arena, ref inv));
        Assert.False(scene.OnAccessibilitySetSelectedTextRange(0u, 0u, 0, 0, arena, ref inv));
        Assert.False(scene.OnPointerEvent(default, arena, ref inv));
        scene.OnWindowResignKey(ref inv);
        Assert.False(scene.OnTouchFling(0f, 0f, 0f, 0f, arena, ref inv));
        Assert.False(scene.OnTouchDownStopScrollMomentum(0f, 0f, arena, ref inv));
        scene.OnLifecycleChanged(default, ref inv);
        scene.OnMemoryPressure(default, ref inv);
        scene.TrimImageCache(false);
        scene.SetUseNativeTextInputOverlay(false);
        scene.SetSuppressNativeOverlayActivation(false, ref inv);
        scene.SetActiveNativeOverlayTarget(0u, 0u, ref inv);
        scene.SetScrollPhysicsProfile(default);
        Assert.False(scene.TryGetNativeTextInputOverlaySpec(default, out _));
        Assert.False(scene.TryGetNativeTextInputOverlaySpec(default, out _, out _));
        Assert.False(scene.IsCustomMobileTextInputTarget(0u, 0u));
        Assert.False(scene.TryGetFocusedTextInputTextAndPlaceholder(out _, out _));
        Assert.False(scene.OnNativeOverlayEdit(0u, 0u, "x"u8, 0, 0, out _, ref inv));
        Assert.False(scene.OnNativeOverlaySelectionChanged(0u, 0u, 0, 0, ref inv));
        Assert.False(scene.OnNativeOverlayBlur(0u, 0u, ref inv));
        Assert.False(scene.OnNativeOverlaySubmit(0u, 0u, ref inv));
        Assert.False(scene.TickAnimations(0.016f, ref inv));
        scene.OnAfterRender(arena);
        scene.AttachWakeup(null);
        scene.DetachWakeup();
        Assert.False(scene.OnPredictiveBack(new PredictiveBackEvent(PredictiveBackPhase.Started, 0f, 0f, 0f, PredictiveBackEdge.Left), arena, ref inv));
        Assert.False(scene.HasInteractiveHitAt(arena, 0f, 0f));
    }

    [Fact]
    public void CustomScrollView_WithOffScreenVirtualizeGrid_InsideDisplayNone_SettlesToZeroIdleFrames()
    {
        using RaviaTestHost<DisplayNoneSliverHost> host = RaviaTestHost.Create(
            new DisplayNoneSliverHost(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f });
        _ = host.PumpAndSettle();
        Assert.True(host.Controller.TotalPresentedFrames <= 4, $"Expected hidden DisplayNone sliver host to settle quickly, rendered {host.Controller.TotalPresentedFrames} frames.");
        Assert.False(host.Controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, host.Controller.StepIfDirty().Kind);
    }

    [Fact]
    public async Task TimeSelector_ColonAndAmPm_AlignOnExactValueBoxCenterline_AndSupportManualDigitEntryZeroGc()
    {
        // 1. Verify exact vertical alignment (top, height, and centerline) of Hour, ":", Min, and AM/PM
        //    at both Pointer and Touch modalities + 0 VisualLinter issues.
        using RaviaTestHost<TimeSelectorManualHost> host = RaviaTestHost.Create(
            new TimeSelectorManualHost { Selected = new TimeOnly(14, 30), Use24Hour = false },
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 320f });
        _ = host.PumpAndSettle();

        foreach ((float w, float h, InputModality mod) in new[]
                 {
                     (600f, 320f, InputModality.Pointer),
                     (390f, 320f, InputModality.Touch),
                 })
        {
            await host.SetViewportAsync(w, h, modality: mod);
            _ = host.PumpAndSettle();

            UiElementRef? hourBox = await host.FindByAriaLabelAsync("Hour");
            UiElementRef? minBox = await host.FindByAriaLabelAsync("Minute");
            UiElementRef? colon = await host.FindByTextAsync(":");
            UiElementRef? period = await host.FindByAriaLabelAsync("Toggle AM or PM");

            Assert.NotNull(hourBox);
            Assert.NotNull(minBox);
            Assert.NotNull(colon);
            Assert.NotNull(period);

            float hourCenterY = hourBox.Bounds.Y + (hourBox.Bounds.Height * 0.5f);
            float minCenterY = minBox.Bounds.Y + (minBox.Bounds.Height * 0.5f);
            float colonCenterY = colon.Bounds.Y + (colon.Bounds.Height * 0.5f);
            float periodCenterY = period.Bounds.Y + (period.Bounds.Height * 0.5f);

            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - minBox.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - period.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Height - period.Bounds.Height), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - minCenterY), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - colonCenterY), 0f, 1.0f);
            Assert.InRange(MathF.Abs(hourCenterY - periodCenterY), 0f, 0.5f);

            VisualLintReport lint = host.RunVisualLint();
            Assert.False(lint.HasViolations, $"TimeSelector lint failed ({mod}):\n{lint.FormatSummary()}");
        }

        // 2. Double-click Hour -> enters manual edit mode ("__"), type '1' ("1_"), Backspace ("__"), type '1','1' -> 11:30 PM (23:30).
        await host.SetViewportAsync(600f, 320f, modality: InputModality.Pointer);
        _ = host.PumpAndSettle();

        UiElementRef? hourEl = await host.FindByAriaLabelAsync("Hour");
        UiElementRef? minEl = await host.FindByAriaLabelAsync("Minute");
        Assert.NotNull(hourEl);
        Assert.NotNull(minEl);
        float hx = hourEl.Bounds.X + (hourEl.Bounds.Width * 0.5f);
        float hy = hourEl.Bounds.Y + (hourEl.Bounds.Height * 0.5f);
        float mx = minEl.Bounds.X + (minEl.Bounds.Width * 0.5f);
        float my = minEl.Bounds.Y + (minEl.Bounds.Height * 0.5f);

        DoubleClickAt(host, hx, hy);
        Assert.True(host.Root.SelectorRef!.IsEditingManually);
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("1_"));

        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected); // 11:30 PM preserved

        // 'A' switches to AM (11:30 AM), 'P' switches back to PM (11:30 PM).
        _ = host.Controller.HandleKeyDown(KeyCode.A, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(11, 30), host.Root.Selected);
        _ = host.Controller.HandleKeyDown(KeyCode.P, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected);

        // Single-click Minute -> type '4','5' -> 23:45; type '7' -> immediate auto-commit 23:07.
        ClickAt(host, mx, my);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit4, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit5, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 45), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit7, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 7), host.Root.Selected);

        // 1-digit entry committed via Enter ('2' + Enter -> 23:02) and via Blur ('3' + click Hour -> 23:03).
        _ = host.Controller.HandleKeyDown(KeyCode.Digit2, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 2), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit3, KeyModifiers.None);
        _ = host.PumpAndSettle();
        ClickAt(host, hx, hy);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // Escape cancels pending manual entry without altering value.
        DoubleClickAt(host, hx, hy);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // 3. 24-hour mode + steady-state 0 B GC across manual double-click & digit entry.
        host.Root.Use24Hour = true;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        UiElementRef? hour24El = await host.FindByAriaLabelAsync("Hour");
        Assert.NotNull(hour24El);
        float h24x = hour24El.Bounds.X + (hour24El.Bounds.Width * 0.5f);
        float h24y = hour24El.Bounds.Y + (hour24El.Bounds.Height * 0.5f);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit8, KeyModifiers.None);
            _ = host.PumpAndSettle();
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit0, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit9, KeyModifiers.None);
            _ = host.PumpAndSettle();
        }, warmupIterations: 2, measuredIterations: 8, label: "TimeSelector_ManualEntryZeroGc");

        Assert.Equal(new TimeOnly(9, 3), host.Root.Selected);
    }

    private static void ClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.PumpAndSettle();
    }

    private static void DoubleClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.PumpAndSettle();
    }

    private sealed class TimeSelectorManualHost : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<TimeOnly> s_onChanged = static (o, v) =>
        {
            var self = (TimeSelectorManualHost)o;
            self.Selected = v;
            self.StateHasChanged();
        };

        public TimeOnly Selected { get; set; } = new(14, 30);
        public bool Use24Hour { get; set; }
        public TimeSelector? SelectorRef { get; private set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out TimeSelector? selector, out ComponentId selId))
            {
                selector = new TimeSelector();
                selId = b.MountChild(selfId, 1u, 0u, selector);
            }

            SelectorRef = selector;
            selector.Value = Selected;
            selector.Use24Hour = Use24Hour;
            selector.ValueChanged = new RaviaCallback<TimeOnly>(this, s_onChanged);
            b.RenderChild(selector, selId, paramsChanged: true, forceRender: false);
            b.CloseBox();
        }
    }

    private sealed class DisplayNoneSliverHost : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style hidden = Style.Default with { Flags = StyleFlags.DisplayNone };
            _ = b.OpenBox(in hidden);
            if (!b.TryGetChild(selfId, 1u, 0u, out LaneCW2SliverScrollTests.SliverShowcaseHost? inner, out ComponentId innerId))
            {
                inner = new LaneCW2SliverScrollTests.SliverShowcaseHost();
                innerId = b.MountChild(selfId, 1u, 0u, inner);
            }

            b.RenderChild(inner, innerId, paramsChanged: false, forceRender: false);
            b.CloseBox();
        }
    }

    private sealed class MinimalBoxComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }

    private sealed class MinimalBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Wave2B";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 800f;
            height = 600f;
        }
    }

    private sealed class MinimalWindowBackend : INativeWindowBackend
    {
        public nint NativeSurfaceHandle => 0;
        public RaviaSurfaceKind SurfaceKind => default;
        public ViewportMetrics CurrentMetrics => ViewportMetrics.FromLogical(800f, 600f, 1f);
        public bool ShouldClose => false;
        public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
        public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
        public void PostWakeup() { }
        public void WaitAndPumpEvents(double? timeoutSeconds) { }
        public void RequestClose() { }
        public AutoreleasePoolScope EnterAutoreleasePool() => new(0);
        public void Dispose() { }
    }

    private sealed class MinimalScene : IRaviaScene
    {
        public ThemePalette InitialPalette => default;
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
        public void Render(ref FrameBuilder b, ViewportMetrics viewport) { }
    }
}
