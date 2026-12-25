using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Zero-GC <see cref="IRaviaScene"/> decorator applying <see cref="RaviaGoldenFont"/> to emitted
/// <see cref="ElementKind.Text"/> and <see cref="ElementKind.RichText"/> nodes whose
/// <see cref="NodeExt.FontFamilyId"/> is <see cref="RaviaFontRegistry.InheritFamilyId"/> (<c>0</c>),
/// while preserving explicit custom fonts, <see cref="RaviaFontRegistry.DefaultSansFamilyId"/>
/// (<c>0xFFFF</c>) system overrides, and <see cref="ComponentHost"/> subtree memoization.
/// </summary>
internal sealed class TestFontOverrideScene(
    IRaviaScene inner,
    FrameArena arena,
    ushort goldenFamilyId) : IRaviaScene
{
    private readonly IRaviaScene _inner = inner;
    private readonly FrameArena _arena = arena;
    private readonly ushort _goldenFamilyId = goldenFamilyId;
    private readonly NodeExt _defaultGoldenExt = new() { FontFamilyId = goldenFamilyId };

    public ThemePalette InitialPalette => _inner.InitialPalette;
    public bool EnableThemeToggleKey => _inner.EnableThemeToggleKey;
    public bool HasPendingUpdates => _inner.HasPendingUpdates;
    public bool HasActiveAnimations => _inner.HasActiveAnimations;
    public bool HasActiveColorAnimations => _inner.HasActiveColorAnimations;
    public bool HasGpuViewports => _inner.HasGpuViewports;
    public bool HasPendingViewportRedraws => _inner.HasPendingViewportRedraws;
    public bool HasActiveViewportAnimations => _inner.HasActiveViewportAnimations;
    public bool HasVideos => _inner.HasVideos;
    public bool HasPendingVideoRedraws => _inner.HasPendingVideoRedraws;
    public bool HasVideosNeedingPrepare => _inner.HasVideosNeedingPrepare;
    public bool HasActiveVideoPlayback => _inner.HasActiveVideoPlayback;
    public bool HasNativeHosts => _inner.HasNativeHosts;
    public bool HasVisibleNativeHosts => _inner.HasVisibleNativeHosts;
    public bool HasRawPointerMoveCapture => _inner.HasRawPointerMoveCapture;
    public bool HasPendingEdgePan => _inner.HasPendingEdgePan;
    public bool HasActiveEdgePan => _inner.HasActiveEdgePan;
    public bool HasPendingHorizontalPan => _inner.HasPendingHorizontalPan;
    public bool HasActiveHorizontalPan => _inner.HasActiveHorizontalPan;
    public bool HasPendingEagerPan => _inner.HasPendingEagerPan;
    public bool HasActivePan => _inner.HasActivePan;
    public bool HasPendingDrag => _inner.HasPendingDrag;
    public bool HasActiveDrag => _inner.HasActiveDrag;
    public float NextGestureTimerDelaySeconds => _inner.NextGestureTimerDelaySeconds;
    public int PendingImageDecodeCount => _inner.PendingImageDecodeCount;
    public bool HasPendingPostLayoutSettle => _inner.HasPendingPostLayoutSettle;
    public bool HasLayoutSettleWaiters => _inner.HasLayoutSettleWaiters;
    public bool HasAnyFlipLayoutTargets => _inner.HasAnyFlipLayoutTargets;
    public bool HasCurrentFrameFlipLayoutTargets => _inner.HasCurrentFrameFlipLayoutTargets;
    public bool HasCurrentFrameHeroTargets => _inner.HasCurrentFrameHeroTargets;
    public bool HasAccessibilityPreferencesConsumer => _inner.HasAccessibilityPreferencesConsumer;
    public ThemeFollowMode ThemeFollowMode => _inner.ThemeFollowMode;
    public ComponentHost? DiagnosticsComponentHost => _inner.DiagnosticsComponentHost;
    public InteractionController? DiagnosticsInteractionController => _inner.DiagnosticsInteractionController;
    public bool HasSuppressedMobileGpuText => _inner.HasSuppressedMobileGpuText;
    public IStyleInvalidationTarget? StyleInvalidationTarget => _inner.StyleInvalidationTarget;

    public void AttachAppearanceService(IWindowAppearanceHandle? appearance) => _inner.AttachAppearanceService(appearance);
    public void ApplyStyleProvider(IStyleProvider? provider) => _inner.ApplyStyleProvider(provider);

    public void OnThemePaletteSwapped() => _inner.OnThemePaletteSwapped();
    public void UnmountScene() => _inner.UnmountScene();
    public bool CanHandleBack(FrameArena a) => _inner.CanHandleBack(a);
    public bool OnBack(FrameArena a, ref SceneInvalidation inv) => _inner.OnBack(a, ref inv);
    public bool NeedsInitialLayoutSettle(FrameArena a) => _inner.NeedsInitialLayoutSettle(a);

    public void ApplyPostLayoutFlip(FrameArena a, bool hasFreshLayout = true, bool snapToLayout = false) =>
        _inner.ApplyPostLayoutFlip(a, hasFreshLayout, snapToLayout);

    public void ApplyPostLayoutHero(FrameArena a) => _inner.ApplyPostLayoutHero(a);
    public void RestorePostLayoutHero(FrameArena a) => _inner.RestorePostLayoutHero(a);

    public void OnAccessibilityPreferencesChanged(in AccessibilityPreferences preferences, ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilityPreferencesChanged(in preferences, ref invalidation);

    public void ConfigureFocusRingMode(FocusRingMode mode) => _inner.ConfigureFocusRingMode(mode);

    public void SetUseNativeTextInputOverlayForCapture(bool enabled, ref SceneInvalidation invalidation) =>
        _inner.SetUseNativeTextInputOverlayForCapture(enabled, ref invalidation);

    public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) =>
        _inner.OnKeyDown(key, ref invalidation);

    public bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena a) =>
        _inner.OnKeyDown(key, modifiers, ref invalidation, a);

    public bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena a, bool isRepeat) =>
        _inner.OnKeyDown(key, modifiers, ref invalidation, a, isRepeat);

    public bool OnKeyUp(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena a) =>
        _inner.OnKeyUp(key, modifiers, ref invalidation, a);

    public bool OnModifiersChanged(KeyModifiers modifiers, ref SceneInvalidation invalidation) =>
        _inner.OnModifiersChanged(modifiers, ref invalidation);

    public bool HasMatchingShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat, FrameArena a) =>
        _inner.HasMatchingShortcut(key, modifiers, isRepeat, a);

    public bool OnPinchEvent(in PinchInputEvent e, FrameArena a, ref SceneInvalidation invalidation) =>
        _inner.OnPinchEvent(in e, a, ref invalidation);

    public bool TickGestureTimers(FrameArena a, float deltaTimeSeconds, ref SceneInvalidation invalidation) =>
        _inner.TickGestureTimers(a, deltaTimeSeconds, ref invalidation);

    public CursorStyle ResolveCursor(FrameArena a, float logicalX, float logicalY) =>
        _inner.ResolveCursor(a, logicalX, logicalY);

    public bool OnTextInput(ReadOnlySpan<byte> utf8, FrameArena a, ref SceneInvalidation invalidation) =>
        _inner.OnTextInput(utf8, a, ref invalidation);

    public ImeFocusState GetImeFocusState() => _inner.GetImeFocusState();

    public bool TryGetImeCaretRect(out float x, out float y, out float width, out float height) =>
        _inner.TryGetImeCaretRect(out x, out y, out width, out height);

    public bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16) =>
        _inner.TryGetImeSelectionUtf16(out locationUtf16, out lengthUtf16);

    public bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16) =>
        _inner.TryGetImeMarkedRangeUtf16(out locationUtf16, out lengthUtf16);

    public bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16) =>
        _inner.TryCopyImeSubstringUtf8(
            locationUtf16,
            lengthUtf16,
            destination,
            out bytesWritten,
            out actualLocationUtf16,
            out actualLengthUtf16);

    public bool OnImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation) =>
        _inner.OnImeSetMarkedText(
            utf8,
            selectedLocationUtf16,
            selectedLengthUtf16,
            replaceLocationUtf16,
            replaceLengthUtf16,
            ref invalidation);

    public bool OnImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation) =>
        _inner.OnImeCommitText(utf8, replaceLocationUtf16, replaceLengthUtf16, ref invalidation);

    public bool OnImeUnmarkText(ref SceneInvalidation invalidation) =>
        _inner.OnImeUnmarkText(ref invalidation);

    public void SetDiscardImeHandler(Action? handler) => _inner.SetDiscardImeHandler(handler);

    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard) =>
        _inner.AttachPlatformServices(textMetrics, clipboard);

    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard, ImageCacheManager? images) =>
        _inner.AttachPlatformServices(textMetrics, clipboard, images);

    public void AttachBridge(IRaviaBridge? bridge) => _inner.AttachBridge(bridge);
    public void AttachViewportManager(GpuViewportManager? viewports) => _inner.AttachViewportManager(viewports);
    public bool TickGpuViewports(float deltaTimeSeconds) => _inner.TickGpuViewports(deltaTimeSeconds);
    public void PrepareGpuViewports(FrameArena a) => _inner.PrepareGpuViewports(a);
    public bool RenderDirtyGpuViewportsOnly() => _inner.RenderDirtyGpuViewportsOnly();
    public void RestoreViewportDirtyAfterFailedRedraw() => _inner.RestoreViewportDirtyAfterFailedRedraw();
    public void PurgeGpuViewports(bool aggressive) => _inner.PurgeGpuViewports(aggressive);
    public void NotifyGpuDeviceLost() => _inner.NotifyGpuDeviceLost();
    public void AttachVideoManager(VideoManager? videos) => _inner.AttachVideoManager(videos);
    public void AttachNativeHostManager(NativeHostManager? nativeHosts) => _inner.AttachNativeHostManager(nativeHosts);
    public bool TickVideos(float deltaTimeSeconds) => _inner.TickVideos(deltaTimeSeconds);
    public void PrepareVideos(FrameArena a) => _inner.PrepareVideos(a);
    public bool SubmitDirtyVideosOnly() => _inner.SubmitDirtyVideosOnly();
    public void RestoreVideoDirtyAfterFailedRedraw() => _inner.RestoreVideoDirtyAfterFailedRedraw();
    public void PurgeVideos(bool aggressive) => _inner.PurgeVideos(aggressive);
    public void NotifyVideoDeviceLost() => _inner.NotifyVideoDeviceLost();
    public bool SyncNativeHosts(FrameArena a, bool hostVisible = true) => _inner.SyncNativeHosts(a, hostVisible);
    public void HideNativeHosts() => _inner.HideNativeHosts();

    public AccessibilityTree BuildAccessibilityTree(FrameArena a, uint generation) =>
        _inner.BuildAccessibilityTree(a, generation);

    public void GetFocusedAccessibilityTarget(out uint componentId, out uint stableKey) =>
        _inner.GetFocusedAccessibilityTarget(out componentId, out stableKey);

    public bool OnAccessibilityPress(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilityPress(componentId, stableKey, eventSlotId, a, ref invalidation);

    public bool OnAccessibilityAdjust(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool increment,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilityAdjust(componentId, stableKey, eventSlotId, increment, a, ref invalidation);

    public bool OnAccessibilityFocus(
        uint componentId,
        uint stableKey,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilityFocus(componentId, stableKey, a, ref invalidation);

    public bool OnAccessibilitySetValue(
        uint componentId,
        uint stableKey,
        string value,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilitySetValue(componentId, stableKey, value, a, ref invalidation);

    public bool OnAccessibilitySetSelectedTextRange(
        uint componentId,
        uint stableKey,
        int locationUtf16,
        int lengthUtf16,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilitySetSelectedTextRange(componentId, stableKey, locationUtf16, lengthUtf16, a, ref invalidation);

    public bool OnPointerEvent(in PointerInputEvent e, FrameArena a, ref SceneInvalidation invalidation) =>
        _inner.OnPointerEvent(in e, a, ref invalidation);

    public void OnWindowResignKey(ref SceneInvalidation invalidation) =>
        _inner.OnWindowResignKey(ref invalidation);

    public bool OnPointerCancel(ref SceneInvalidation invalidation) =>
        _inner.OnPointerCancel(ref invalidation);

    public bool OnTouchFling(
        float x,
        float y,
        float velocityX,
        float velocityY,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnTouchFling(x, y, velocityX, velocityY, a, ref invalidation);

    public bool OnTouchDownStopScrollMomentum(
        float x,
        float y,
        FrameArena a,
        ref SceneInvalidation invalidation) =>
        _inner.OnTouchDownStopScrollMomentum(x, y, a, ref invalidation);

    public void OnLifecycleChanged(AppLifecycleState state, ref SceneInvalidation invalidation) =>
        _inner.OnLifecycleChanged(state, ref invalidation);

    public void OnMemoryPressure(MemoryPressureLevel level, ref SceneInvalidation invalidation) =>
        _inner.OnMemoryPressure(level, ref invalidation);

    public void TrimImageCache(bool aggressive) => _inner.TrimImageCache(aggressive);
    public void SetUseNativeTextInputOverlay(bool enabled) => _inner.SetUseNativeTextInputOverlay(enabled);

    public void SetSuppressNativeOverlayActivation(bool suppress, ref SceneInvalidation invalidation) =>
        _inner.SetSuppressNativeOverlayActivation(suppress, ref invalidation);

    public void SetActiveNativeOverlayTarget(uint componentId, uint stableKey, ref SceneInvalidation invalidation) =>
        _inner.SetActiveNativeOverlayTarget(componentId, stableKey, ref invalidation);

    public void SetScrollPhysicsProfile(ScrollPhysicsProfile profile) =>
        _inner.SetScrollPhysicsProfile(profile);

    public bool TryGetNativeTextInputOverlaySpec(in ThemePalette palette, out NativeTextInputOverlaySpec spec) =>
        _inner.TryGetNativeTextInputOverlaySpec(in palette, out spec);

    public bool TryGetNativeTextInputOverlaySpec(
        in ThemePalette palette,
        out NativeTextInputOverlaySpec spec,
        out bool isImeProxy) =>
        _inner.TryGetNativeTextInputOverlaySpec(in palette, out spec, out isImeProxy);

    public bool IsCustomMobileTextInputTarget(uint componentId, uint stableKey) =>
        _inner.IsCustomMobileTextInputTarget(componentId, stableKey);

    public bool TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? placeholder) =>
        _inner.TryGetFocusedTextInputTextAndPlaceholder(out text, out placeholder);

    public bool OnNativeOverlayEdit(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision,
        ref SceneInvalidation invalidation) =>
        _inner.OnNativeOverlayEdit(
            componentId,
            stableKey,
            utf8,
            selectionStartUtf16,
            selectionLengthUtf16,
            out newRevision,
            ref invalidation);

    public bool OnNativeOverlaySelectionChanged(
        uint componentId,
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        ref SceneInvalidation invalidation) =>
        _inner.OnNativeOverlaySelectionChanged(
            componentId,
            stableKey,
            selectionStartUtf16,
            selectionLengthUtf16,
            ref invalidation);

    public bool OnNativeOverlayBlur(uint componentId, uint stableKey, ref SceneInvalidation invalidation) =>
        _inner.OnNativeOverlayBlur(componentId, stableKey, ref invalidation);

    public bool OnNativeOverlaySubmit(uint componentId, uint stableKey, ref SceneInvalidation invalidation) =>
        _inner.OnNativeOverlaySubmit(componentId, stableKey, ref invalidation);

    public bool TickAnimations(float deltaTimeSeconds, ref SceneInvalidation invalidation) =>
        _inner.TickAnimations(deltaTimeSeconds, ref invalidation);

    public void OnAfterRender(FrameArena a) => _inner.OnAfterRender(a);
    public void AttachSystemMaterialProvider(ISystemMaterialProvider? provider) => _inner.AttachSystemMaterialProvider(provider);
    public void InvalidateSystemMaterialProvider() => _inner.InvalidateSystemMaterialProvider();
    public void AttachWakeup(Action? postWakeup) => _inner.AttachWakeup(postWakeup);
    public void DetachWakeup() => _inner.DetachWakeup();

    public void Render(ref FrameBuilder b, ViewportMetrics viewport)
    {
        _inner.Render(ref b, viewport);

        ReadOnlySpan<ElementNode> nodes = _arena.ActiveNodes;
        uint count = (uint)nodes.Length;
        for (uint i = 0; i < count; i++)
        {
            ref readonly ElementNode node = ref nodes[(int)i];
            if (node.Kind is not (ElementKind.Text or ElementKind.RichText) || node.TextUtf8Length == 0)
            {
                continue;
            }

            if (_arena.TryGetNodeExt(i, out NodeExt existing))
            {
                if (existing.FontFamilyId == RaviaFontRegistry.InheritFamilyId)
                {
                    NodeExt patched = existing with { FontFamilyId = _goldenFamilyId };
                    _ = b.TryAttachNodeExt(i, in patched);
                }
            }
            else if (b.NodeExtCount < FrameArena.MaxNodeExts)
            {
                // Guard against exhausting MaxNodeExts (which would mark FrameBuilder._truncated
                // and disable ComponentHost subtree memoization on >2048-text-node scenes).
                _ = b.TryAttachNodeExt(i, in _defaultGoldenExt);
            }
        }
    }
}
