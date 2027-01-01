using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Targeted Wave 2B edge-case and fallback-contract tests across M7c/M8c.1 bridges,
/// <see cref="AccessibilityMetadataTable"/> v2 table lifecycle, <c>MacOsBridgeBuilderExtensions</c>,
/// and default host/scene interface contracts.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave2BEdgeCaseCoverageTests
{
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
