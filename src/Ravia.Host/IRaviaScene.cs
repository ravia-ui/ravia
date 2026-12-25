using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Declarative UI scene rendered into a zero-GC <see cref="FrameBuilder"/> on demand.
/// </summary>
public interface IRaviaScene
{
    /// <summary>Initial GPU theme palette uploaded before the first frame.</summary>
    ThemePalette InitialPalette { get; }

    /// <summary>
    /// True when runtime <see cref="KeyCode.T"/> theme toggling is enabled on this scene.
    /// Single-theme scenes return <c>false</c> so automated smoke checks exercise <c>O(1)</c>
    /// cached palette redraw programmatically rather than sending <see cref="KeyCode.T"/>.
    /// </summary>
    bool EnableThemeToggleKey => true;

    /// <summary>True when the scene has dirty components, pending Hot Reload edits, or cross-thread invalidations.</summary>
    bool HasPendingUpdates => false;

    /// <summary>True while at least one vsync-driven spring, tween, transition, or loop animation is active.</summary>
    bool HasActiveAnimations => false;

    /// <summary>True while at least one active color transition needs palette re-resolution on Light/Dark theme swap.</summary>
    bool HasActiveColorAnimations => false;

    /// <summary>
    /// Invoked when the host swaps the active <see cref="ThemePalette"/> while <see cref="HasActiveColorAnimations"/>
    /// is <c>true</c>, allowing memoized child components owning active color transitions to re-resolve their targets (0 B GC).
    /// </summary>
    void OnThemePaletteSwapped()
    {
    }

    /// <summary>
    /// Unmounts all mounted components on host shutdown (Stage 1 of 5-stage teardown) so component
    /// <c>OnUnmount</c>/<c>Dispose</c> hooks run cleanly before plugins, bridge services, and GPU resources dispose.
    /// </summary>
    void UnmountScene()
    {
    }

    /// <summary>True when at least one <c>&lt;GpuViewport&gt;</c> is currently mounted.</summary>
    bool HasGpuViewports => false;

    /// <summary>True when a mounted <c>&lt;GpuViewport&gt;</c> requested an offscreen redraw.</summary>
    bool HasPendingViewportRedraws => false;

    /// <summary>True when at least one mounted <c>&lt;GpuViewport&gt;</c> has <see cref="IGpuViewport.WantsAnimationTick"/> enabled.</summary>
    bool HasActiveViewportAnimations => false;

    /// <summary>True when at least one <c>&lt;Video&gt;</c> is currently mounted or pending handle cleanup.</summary>
    bool HasVideos => false;

    /// <summary>True when a mounted <c>&lt;Video&gt;</c> has a new frame ready for zero-relayout presentation.</summary>
    bool HasPendingVideoRedraws => false;

    /// <summary>True when at least one active non-DRM <c>&lt;Video&gt;</c> slot lacks a native handle and needs a full render.</summary>
    bool HasVideosNeedingPrepare => false;

    /// <summary>True when at least one mounted <c>&lt;Video&gt;</c> is actively playing and requests vsync ticks.</summary>
    bool HasActiveVideoPlayback => false;

    /// <summary>True when at least one <c>&lt;NativeHost&gt;</c> (or DRM <c>&lt;Video&gt;</c>) slot is mounted or pending detach.</summary>
    bool HasNativeHosts => false;

    /// <summary>True when at least one <c>&lt;NativeHost&gt;</c> slot is visible and requires transparent swapchain compositing.</summary>
    bool HasVisibleNativeHosts => false;

    /// <summary>True when active pointer capture belongs to a raw <c>OnPointerMove</c> drag target (e.g., <c>&lt;GpuViewport&gt;</c>).</summary>
    bool HasRawPointerMoveCapture => false;

    /// <summary>True when a leading-edge pointer press may promote into a directional edge pan (e.g., iOS swipe-back).</summary>
    bool HasPendingEdgePan => false;

    /// <summary>True while a directional leading-edge pan gesture is actively captured.</summary>
    bool HasActiveEdgePan => false;

    /// <summary>True when a pointer press inside a bidirectional horizontal-pan viewport may promote into a swipe.</summary>
    bool HasPendingHorizontalPan => false;

    /// <summary>True while a bidirectional horizontal pan gesture is actively captured.</summary>
    bool HasActiveHorizontalPan => false;

    /// <summary>True when a pending 2D pan gesture has <c>GestureEager</c> enabled.</summary>
    bool HasPendingEagerPan => false;

    /// <summary>True while a 2D pan gesture is actively tracking pointer/touch movement.</summary>
    bool HasActivePan => false;

    /// <summary>True while a <c>&lt;Draggable&gt;</c> source is armed and awaiting drag activation.</summary>
    bool HasPendingDrag => false;

    /// <summary>True while an in-app <c>&lt;Draggable&gt;</c> drag session is active.</summary>
    bool HasActiveDrag => false;

    /// <summary>Remaining seconds until the next demand-driven gesture timer fires, or <c>-1</c> when idle.</summary>
    float NextGestureTimerDelaySeconds => -1f;

    /// <summary>Returns <c>true</c> if a platform Back navigation action would currently be handled by this scene.</summary>
    bool CanHandleBack(FrameArena arena)
    {
        _ = arena;
        return false;
    }

    /// <summary>Dispatches a platform Back action into this scene, returning <c>true</c> when consumed.</summary>
    bool OnBack(FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = arena;
        _ = invalidation;
        return false;
    }

    /// <summary>Number of background image fetch/decode jobs currently in flight.</summary>
    int PendingImageDecodeCount => 0;

    /// <summary>
    /// Returns <c>true</c> when the scene contains post-layout reactive controls (<c>&lt;ScrollView&gt;</c>,
    /// <c>&lt;Virtualize&gt;</c>, or <c>OverlayPortal</c>) that benefit from a bounded Frame-1 pre-present settle pass.
    /// </summary>
    bool NeedsInitialLayoutSettle(FrameArena arena)
    {
        _ = arena;
        return false;
    }

    /// <summary>
    /// True when a mounted control requires a pre-present layout-only settle pass on the current frame
    /// (for example, when <c>&lt;ScrollView ScrollToEndKey&gt;</c> changed or a newly mounted
    /// <c>&lt;LayoutBox&gt;</c> / <c>&lt;Video&gt;</c> has not yet settled its initial measured box).
    /// </summary>
    bool HasPendingPostLayoutSettle => false;

    /// <summary>
    /// True when at least one mounted component has a registered layout-settle waiter (<c>&lt;LayoutBox&gt;</c>
    /// or <c>&lt;Video&gt;</c>) that should settle before presenting after a viewport or safe-area change.
    /// </summary>
    bool HasLayoutSettleWaiters => false;

    /// <summary>True when at least one <c>transition-layout</c> FLIP slot is tracked (including slots awaiting committed-frame pruning).</summary>
    bool HasAnyFlipLayoutTargets => false;

    /// <summary>True when at least one <c>transition-layout</c> FLIP target was emitted or rebased on the current frame and requires pre-present layout boxes.</summary>
    bool HasCurrentFrameFlipLayoutTargets => false;

    /// <summary>
    /// Prunes stale FLIP slots once per committed frame and, when <paramref name="hasFreshLayout"/> is
    /// <c>true</c>, composes inverted GPU translates onto <paramref name="arena"/>'s fresh
    /// <see cref="FrameArena.ActiveLayoutBoxes"/> before GPU submission (0 B GC).
    /// Pass <paramref name="snapToLayout"/> = <c>true</c> on viewport/safe-area resize frames so elements
    /// track live window resizing 1:1 without freezing or lagging.
    /// </summary>
    void ApplyPostLayoutFlip(FrameArena arena, bool hasFreshLayout = true, bool snapToLayout = false)
    {
        _ = arena;
        _ = hasFreshLayout;
        _ = snapToLayout;
    }

    /// <summary>
    /// True when at least one cross-route <see cref="HeroKey"/> target is participating in an active
    /// transition on the current frame and requires fresh post-layout boxes before GPU submission.
    /// </summary>
    bool HasCurrentFrameHeroTargets => false;

    /// <summary>
    /// Applies post-layout GPU-only Hero shared-element flight transforms (<see cref="NodeEffectFlags.HeroOverlay"/>)
    /// onto <paramref name="arena"/> before GPU submission (0 B GC, 0 relayouts).
    /// </summary>
    void ApplyPostLayoutHero(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>
    /// Restores every node temporarily patched by <see cref="ApplyPostLayoutHero"/> (must run inside
    /// a <c>finally</c> block around <c>RenderFrame</c> so memoization and hit-testing stay pristine).
    /// </summary>
    void RestorePostLayoutHero(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>True when at least one mounted component reads cascaded <see cref="AccessibilityPreferences"/>.</summary>
    bool HasAccessibilityPreferencesConsumer => false;

    /// <summary>Theme synchronization policy with OS light/dark appearance.</summary>
    ThemeFollowMode ThemeFollowMode => ThemeFollowMode.Explicit;

    /// <summary>
    /// Optional <see cref="IStyleInvalidationTarget"/> exposed by this scene (for example,
    /// <see cref="ComponentScene{TRoot}.Host"/>) so <see cref="HostAppearanceCoordinator"/> can
    /// deliver coalesced <c>InvalidateStyles(version, impact)</c> notifications directly (0 B GC).
    /// </summary>
    IStyleInvalidationTarget? StyleInvalidationTarget => null;

    /// <summary>
    /// Attaches or detaches the window's per-window <see cref="IWindowAppearanceHandle"/> on this scene
    /// (default no-op for custom non-component scenes).
    /// </summary>
    void AttachAppearanceService(IWindowAppearanceHandle? appearance)
    {
        _ = appearance;
    }

    /// <summary>
    /// Synchronizes the active <see cref="IStyleProvider"/> onto the underlying scene host without
    /// duplicating style invalidations (default no-op for custom non-component scenes).
    /// </summary>
    void ApplyStyleProvider(IStyleProvider? provider)
    {
        _ = provider;
    }

    /// <summary>
    /// Applies updated OS <see cref="AccessibilityPreferences"/> and <see cref="SystemColorScheme"/>
    /// to this scene, dirtying consumers and/or requesting an O(1) theme palette swap as needed.
    /// </summary>
    void OnAccessibilityPreferencesChanged(in AccessibilityPreferences preferences, ref SceneInvalidation invalidation)
    {
        _ = preferences;
        _ = invalidation;
    }

    /// <summary>
    /// Applies a host-configured global <see cref="FocusRingMode"/> (e.g., from <see cref="WindowOptions.FocusRingMode"/>).
    /// </summary>
    void ConfigureFocusRingMode(FocusRingMode mode)
    {
        _ = mode;
    }

    /// <summary>Optional underlying <see cref="ComponentHost"/> exposed for <c>Ravia.Diagnostics</c> introspection.</summary>
    ComponentHost? DiagnosticsComponentHost => null;

    /// <summary>Optional underlying <see cref="InteractionController"/> exposed for <c>Ravia.Diagnostics</c> introspection.</summary>
    InteractionController? DiagnosticsInteractionController => null;

    /// <summary>
    /// True when mobile native <c>&lt;TextInput&gt;</c> overlay mode suppressed GPU glyphs on a focused input during the last render.
    /// </summary>
    bool HasSuppressedMobileGpuText => false;

    /// <summary>
    /// Temporarily toggles mobile native <c>&lt;TextInput&gt;</c> GPU glyph suppression around on-demand screenshot readback.
    /// </summary>
    void SetUseNativeTextInputOverlayForCapture(bool enabled, ref SceneInvalidation invalidation)
    {
        _ = enabled;
        _ = invalidation;
    }

    /// <summary>Handles a key-down event, optionally marking layout or O(1) theme invalidation.</summary>
    /// <param name="key">Pressed key code.</param>
    /// <param name="invalidation">Zero-allocation invalidation sink.</param>
    /// <returns><c>true</c> if the event was handled.</returns>
    bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation);

    /// <summary>
    /// Handles a key-down event with modifier flags and active <see cref="FrameArena"/> access
    /// (defaults to forwarding to <see cref="OnKeyDown(KeyCode, ref SceneInvalidation)"/>).
    /// </summary>
    bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena)
    {
        _ = modifiers;
        _ = arena;
        return OnKeyDown(key, ref invalidation);
    }

    /// <summary>
    /// Handles a key-down event with modifier flags, active <see cref="FrameArena"/>, and OS repeat state
    /// (defaults to forwarding to <see cref="OnKeyDown(KeyCode, KeyModifiers, ref SceneInvalidation, FrameArena)"/>).
    /// </summary>
    bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena, bool isRepeat)
    {
        _ = isRepeat;
        return OnKeyDown(key, modifiers, ref invalidation, arena);
    }

    /// <summary>Handles a key-up event, updating held modifiers and dispatching <see cref="UiEventKind.KeyUp"/>.</summary>
    bool OnKeyUp(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena)
    {
        _ = key;
        _ = modifiers;
        _ = arena;
        return false;
    }

    /// <summary>Handles a live held-modifier transition (e.g., macOS <c>FlagsChanged</c>).</summary>
    bool OnModifiersChanged(KeyModifiers modifiers, ref SceneInvalidation invalidation)
    {
        _ = modifiers;
        return false;
    }

    /// <summary>Read-only peek checking whether an active <c>&lt;ShortcutScope&gt;</c> matches the chord.</summary>
    bool HasMatchingShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat, FrameArena arena)
    {
        _ = key;
        _ = modifiers;
        _ = isRepeat;
        _ = arena;
        return false;
    }

    /// <summary>Handles a 2-finger touch or trackpad pinch/scale/rotate gesture event.</summary>
    bool OnPinchEvent(in PinchInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = e;
        _ = arena;
        return false;
    }

    /// <summary>Advances demand-driven gesture timers (<c>OnLongPress</c> / long-press drag).</summary>
    bool TickGestureTimers(FrameArena arena, float deltaTimeSeconds, ref SceneInvalidation invalidation)
    {
        _ = arena;
        _ = deltaTimeSeconds;
        return false;
    }

    /// <summary>Resolves the effective desktop <see cref="CursorStyle"/> at (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    CursorStyle ResolveCursor(FrameArena arena, float logicalX, float logicalY)
    {
        _ = arena;
        _ = logicalX;
        _ = logicalY;
        return CursorStyle.Default;
    }

    /// <summary>Handles printable UTF-8 text input routed to a focused <c>&lt;TextInput&gt;</c>.</summary>
    bool OnTextInput(ReadOnlySpan<byte> utf8, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = utf8;
        _ = arena;
        return false;
    }

    /// <summary>Queries the focused <c>&lt;TextInput&gt;</c>'s IME focus, password, read-only, and marked state.</summary>
    ImeFocusState GetImeFocusState() => default;

    /// <summary>Gets the view-local logical caret/marked rectangle for OS IME candidate window positioning.</summary>
    bool TryGetImeCaretRect(out float x, out float y, out float width, out float height)
    {
        x = y = width = height = 0f;
        return false;
    }

    /// <summary>Returns the current selection range in UTF-16 code units for OS IME queries.</summary>
    bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16)
    {
        locationUtf16 = 0;
        lengthUtf16 = 0;
        return false;
    }

    /// <summary>Returns the active IME marked text range in UTF-16 code units.</summary>
    bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16)
    {
        locationUtf16 = 0;
        lengthUtf16 = 0;
        return false;
    }

    /// <summary>Copies a UTF-16 addressed substring from the focused <c>&lt;TextInput&gt;</c> into UTF-8 bytes.</summary>
    bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16)
    {
        bytesWritten = 0;
        actualLocationUtf16 = 0;
        actualLengthUtf16 = 0;
        return false;
    }

    /// <summary>Updates IME marked preedit text on the focused <c>&lt;TextInput&gt;</c>.</summary>
    bool OnImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        _ = utf8;
        _ = selectedLocationUtf16;
        _ = selectedLengthUtf16;
        _ = replaceLocationUtf16;
        _ = replaceLengthUtf16;
        return false;
    }

    /// <summary>Commits final IME text into the focused <c>&lt;TextInput&gt;</c>.</summary>
    bool OnImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        _ = utf8;
        _ = replaceLocationUtf16;
        _ = replaceLengthUtf16;
        return false;
    }

    /// <summary>Commits the active IME marked text in-place.</summary>
    bool OnImeUnmarkText(ref SceneInvalidation invalidation) => false;

    /// <summary>Registers the host callback discarding OS IME marked text on focus/programmatic interrupts.</summary>
    void SetDiscardImeHandler(Action? handler)
    {
        _ = handler;
    }

    /// <summary>Attaches platform text-metrics and clipboard services owned by the active host.</summary>
    void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard)
    {
        _ = textMetrics;
        _ = clipboard;
    }

    /// <summary>Attaches platform text-metrics, clipboard, and optional bounded image cache manager.</summary>
    void AttachPlatformServices(
        ITextMetricsProvider? textMetrics,
        IClipboard? clipboard,
        ImageCacheManager? images)
    {
        _ = images;
        AttachPlatformServices(textMetrics, clipboard);
    }

    /// <summary>Attaches a zero-reflection <see cref="IRaviaBridge"/> service container owned by the active host.</summary>
    void AttachBridge(IRaviaBridge? bridge)
    {
        _ = bridge;
    }

    /// <summary>Attaches a host-owned <see cref="GpuViewportManager"/> (or detaches when <c>null</c>).</summary>
    void AttachViewportManager(GpuViewportManager? viewports)
    {
        _ = viewports;
    }

    /// <summary>Advances active <c>&lt;GpuViewport&gt;</c> animations without dirtying UI layout.</summary>
    bool TickGpuViewports(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;
        return false;
    }

    /// <summary>Sizes and executes dirty offscreen <c>&lt;GpuViewport&gt;</c> passes post-layout and patches <paramref name="arena"/> handles.</summary>
    void PrepareGpuViewports(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>Executes offscreen passes strictly for dirty viewports at existing physical dimensions (0 relayouts, 0 B GC).</summary>
    bool RenderDirtyGpuViewportsOnly() => false;

    /// <summary>Restores dirty viewport bits when cached presentation failed transiently.</summary>
    void RestoreViewportDirtyAfterFailedRedraw()
    {
    }

    /// <summary>Purges allocated offscreen viewport textures on mobile background / critical memory pressure.</summary>
    void PurgeGpuViewports(bool aggressive)
    {
        _ = aggressive;
    }

    /// <summary>Notifies all mounted viewports that the underlying GPU device was lost or replaced.</summary>
    void NotifyGpuDeviceLost()
    {
    }

    /// <summary>Attaches a host-owned <see cref="VideoManager"/> (or detaches when <c>null</c>).</summary>
    void AttachVideoManager(VideoManager? videos)
    {
        _ = videos;
    }

    /// <summary>Attaches a host-owned <see cref="NativeHostManager"/> (or detaches when <c>null</c>).</summary>
    void AttachNativeHostManager(NativeHostManager? nativeHosts)
    {
        _ = nativeHosts;
    }

    /// <summary>Attaches a host-owned <see cref="ISystemMaterialProvider"/> for <see cref="SystemMaterial"/> components (or detaches when <c>null</c>).</summary>
    void AttachSystemMaterialProvider(ISystemMaterialProvider? provider)
    {
        _ = provider;
    }

    /// <summary>
    /// Invalidates memoized <see cref="SystemMaterial"/> subtrees when the attached
    /// <see cref="ISystemMaterialProvider"/> changes availability on the same instance (0 B GC).
    /// </summary>
    void InvalidateSystemMaterialProvider()
    {
    }

    /// <summary>Advances playing <c>&lt;Video&gt;</c> slots without dirtying UI layout (0 B GC).</summary>
    bool TickVideos(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;
        return false;
    }

    /// <summary>Prepares non-DRM <c>&lt;Video&gt;</c> GPU handles and patches <paramref name="arena"/> post-layout.</summary>
    void PrepareVideos(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>Submits newly decoded video frames without running <c>.ravia</c> <c>Render()</c> or Flexbox relayout.</summary>
    bool SubmitDirtyVideosOnly() => false;

    /// <summary>Restores video dirty bits if cached presentation transiently failed or invalidated.</summary>
    void RestoreVideoDirtyAfterFailedRedraw()
    {
    }

    /// <summary>Purges resident video GPU textures and CoreVideo caches on mobile background / critical memory pressure.</summary>
    void PurgeVideos(bool aggressive)
    {
        _ = aggressive;
    }

    /// <summary>Notifies mounted video players that the underlying GPU device was lost or replaced.</summary>
    void NotifyVideoDeviceLost()
    {
    }

    /// <summary>Synchronizes post-layout <c>&lt;NativeHost&gt;</c> underlay geometry and returns whether transparent swapchain mode is required.</summary>
    bool SyncNativeHosts(FrameArena arena, bool hostVisible = true)
    {
        _ = arena;
        _ = hostVisible;
        return false;
    }

    /// <summary>Hides all mounted <c>&lt;NativeHost&gt;</c> underlays immediately (mobile background / surface suspend).</summary>
    void HideNativeHosts()
    {
    }

    /// <summary>Materializes an on-demand <see cref="AccessibilityTree"/> snapshot for assistive technology.</summary>
    AccessibilityTree BuildAccessibilityTree(FrameArena arena, uint generation)
    {
        _ = arena;
        _ = generation;
        return AccessibilityTree.Empty;
    }

    /// <summary>Reads the currently focused component and stable key for accessibility focus-change notifications.</summary>
    void GetFocusedAccessibilityTarget(out uint componentId, out uint stableKey)
    {
        componentId = 0;
        stableKey = 0;
    }

    /// <summary>Performs an accessibility press action against the active laid-out <paramref name="arena"/>.</summary>
    bool OnAccessibilityPress(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = eventSlotId;
        _ = arena;
        return false;
    }

    /// <summary>Performs an accessibility range increment or decrement action against the active laid-out <paramref name="arena"/>.</summary>
    bool OnAccessibilityAdjust(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool increment,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = eventSlotId;
        _ = increment;
        _ = arena;
        return false;
    }

    /// <summary>Performs an accessibility focus request against the active laid-out <paramref name="arena"/>.</summary>
    bool OnAccessibilityFocus(
        uint componentId,
        uint stableKey,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = arena;
        return false;
    }

    /// <summary>Replaces a <c>&lt;TextInput&gt;</c> value via accessibility.</summary>
    bool OnAccessibilitySetValue(
        uint componentId,
        uint stableKey,
        string value,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = value;
        _ = arena;
        return false;
    }

    /// <summary>Updates a <c>&lt;TextInput&gt;</c> UTF-16 selection range via accessibility.</summary>
    bool OnAccessibilitySetSelectedTextRange(
        uint componentId,
        uint stableKey,
        int locationUtf16,
        int lengthUtf16,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = locationUtf16;
        _ = lengthUtf16;
        _ = arena;
        return false;
    }

    /// <summary>Handles a pointer or scroll event against the active laid-out <see cref="FrameArena"/>.</summary>
    bool OnPointerEvent(in PointerInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = e;
        _ = arena;
        return false;
    }

    /// <summary>Invoked when the host window resigns key focus (cancels pointer capture and blurs focus).</summary>
    void OnWindowResignKey(ref SceneInvalidation invalidation)
    {
    }

    /// <summary>Cancels active pointer capture/hover/press without firing click or blurring focus (mobile touch-to-scroll).</summary>
    bool OnPointerCancel(ref SceneInvalidation invalidation) => false;

    /// <summary>Launches a mobile touch fling velocity against the deepest scrollable container at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    bool OnTouchFling(
        float x,
        float y,
        float velocityX,
        float velocityY,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = x;
        _ = y;
        _ = velocityX;
        _ = velocityY;
        _ = arena;
        return false;
    }

    /// <summary>Arrests active scroll momentum on any moving scrollable container under (<paramref name="x"/>, <paramref name="y"/>) on touch-down.</summary>
    bool OnTouchDownStopScrollMomentum(
        float x,
        float y,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        _ = x;
        _ = y;
        _ = arena;
        return false;
    }

    /// <summary>Broadcasts an OS application lifecycle state change to mounted components.</summary>
    void OnLifecycleChanged(AppLifecycleState state, ref SceneInvalidation invalidation)
    {
        _ = state;
    }

    /// <summary>Broadcasts an OS memory-pressure warning to mounted components.</summary>
    void OnMemoryPressure(MemoryPressureLevel level, ref SceneInvalidation invalidation)
    {
        _ = level;
    }

    /// <summary>Requests GPU image cache trimming (<paramref name="aggressive"/> drops all resident textures and resets the shelf atlas).</summary>
    void TrimImageCache(bool aggressive)
    {
        _ = aggressive;
    }

    /// <summary>Enables or disables opt-in mobile pooled native <c>&lt;TextInput&gt;</c> overlay rendering suppression.</summary>
    void SetUseNativeTextInputOverlay(bool enabled)
    {
        _ = enabled;
    }

    /// <summary>Temporarily suppresses mobile native <c>&lt;TextInput&gt;</c> focus activation and GPU text hiding during touch-slop disambiguation.</summary>
    void SetSuppressNativeOverlayActivation(bool suppress, ref SceneInvalidation invalidation)
    {
        _ = suppress;
    }

    /// <summary>Records the currently visible pooled native mobile <c>&lt;TextInput&gt;</c> overlay target (<c>0, 0</c> when hidden).</summary>
    void SetActiveNativeOverlayTarget(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
    }

    /// <summary>Configures the platform-matched scroll physics profile (<see cref="ScrollPhysicsProfile.AppleRubberBand"/> or <see cref="ScrollPhysicsProfile.AndroidSplineFling"/>).</summary>
    void SetScrollPhysicsProfile(ScrollPhysicsProfile profile)
    {
        _ = profile;
    }

    /// <summary>Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> for the focused <c>&lt;TextInput&gt;</c>.</summary>
    bool TryGetNativeTextInputOverlaySpec(in ThemePalette palette, out NativeTextInputOverlaySpec spec)
    {
        _ = palette;
        spec = default;
        return false;
    }

    /// <summary>
    /// Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> for either a focused <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c>
    /// (<paramref name="isImeProxy"/> = <c>false</c>) or a focused <see cref="IMobileTextInputTarget"/>
    /// (<paramref name="isImeProxy"/> = <c>true</c> when GPU continues rendering formatted text and caret).
    /// </summary>
    bool TryGetNativeTextInputOverlaySpec(
        in ThemePalette palette,
        out NativeTextInputOverlaySpec spec,
        out bool isImeProxy)
    {
        isImeProxy = false;
        return TryGetNativeTextInputOverlaySpec(in palette, out spec);
    }

    /// <summary>
    /// Returns <c>true</c> when (<paramref name="componentId"/>, <paramref name="stableKey"/>) belongs to a mounted
    /// <see cref="IMobileTextInputTarget"/> rather than a <c>TextInputStateTable</c> slot (0 B GC).
    /// </summary>
    bool IsCustomMobileTextInputTarget(uint componentId, uint stableKey)
    {
        _ = componentId;
        _ = stableKey;
        return false;
    }

    /// <summary>Decodes focused <c>&lt;TextInput&gt;</c> text and optional placeholder strictly on overlay target switch or revision mismatch.</summary>
    bool TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? placeholder)
    {
        text = string.Empty;
        placeholder = null;
        return false;
    }

    /// <summary>Applies a UTF-8 edit originating from the pooled native mobile <c>UITextField</c>/<c>EditText</c> overlay.</summary>
    bool OnNativeOverlayEdit(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = utf8;
        _ = selectionStartUtf16;
        _ = selectionLengthUtf16;
        newRevision = 0;
        return false;
    }

    /// <summary>Applies a selection-only cursor move originating from the pooled native mobile overlay (0 B GC).</summary>
    bool OnNativeOverlaySelectionChanged(
        uint componentId,
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        _ = selectionStartUtf16;
        _ = selectionLengthUtf16;
        _ = invalidation;
        return false;
    }

    /// <summary>Handles a target-scoped native overlay blur without disturbing newly focused controls.</summary>
    bool OnNativeOverlayBlur(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        return false;
    }

    /// <summary>Handles a native soft-keyboard return/submit action.</summary>
    bool OnNativeOverlaySubmit(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        _ = componentId;
        _ = stableKey;
        return false;
    }

    /// <summary>Advances active vsync spring animations by <paramref name="deltaTimeSeconds"/>.</summary>
    /// <returns><c>true</c> if any animation stepped.</returns>
    bool TickAnimations(float deltaTimeSeconds, ref SceneInvalidation invalidation)
    {
        _ = deltaTimeSeconds;
        return false;
    }

    /// <summary>Invoked immediately after <c>RenderFrame</c> completes layout on <paramref name="arena"/>.</summary>
    void OnAfterRender(FrameArena arena)
    {
        _ = arena;
    }

    /// <summary>Attaches a thread-safe host wakeup callback for Hot Reload and cross-thread invalidations.</summary>
    void AttachWakeup(Action? postWakeup)
    {
        _ = postWakeup;
    }

    /// <summary>Detaches any previously registered host wakeup and Hot Reload registration.</summary>
    void DetachWakeup()
    {
    }

    /// <summary>Emits the scene graph into <paramref name="b"/> with 0 managed GC allocations.</summary>
    /// <param name="b">Stack-only frame builder writing into <see cref="FrameArena"/>.</param>
    /// <param name="viewport">Current per-window logical and DPI metrics.</param>
    void Render(ref FrameBuilder b, ViewportMetrics viewport);

    /// <summary>Current zero-GC snapshot of any active Android API 34+ continuous predictive-back gesture.</summary>
    PredictiveBackState PredictiveBackState => default;

    /// <summary>
    /// Dispatches an Android API 34+ continuous predictive-back update (<see cref="PredictiveBackEvent"/>)
    /// into mounted <see cref="IPredictiveBackHandler"/> registrations (0 B GC).
    /// </summary>
    bool OnPredictiveBack(in PredictiveBackEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        _ = e;
        _ = arena;
        _ = invalidation;
        return false;
    }

    /// <summary>
    /// Optional close guard exposed by the root component (e.g., when a root component implements
    /// <see cref="Ravia.Bridge.IWindowCloseGuard"/> directly).
    /// </summary>
    Ravia.Bridge.IWindowCloseGuard? TryGetRootCloseGuard() => null;

    /// <summary>
    /// Returns <c>true</c> when an enabled interactive Ravia element (<see cref="InteractionFlags.Clickable"/>,
    /// <see cref="InteractionFlags.Focusable"/>, or <see cref="InteractionFlags.PointerCapture"/>) or a modal/dismissible
    /// overlay occupies logical coordinates (<paramref name="logicalX"/>, <paramref name="logicalY"/>), so custom
    /// <see cref="Ravia.Bridge.WindowTitleBarStyle.InsetCustom"/> drag/zoom only triggers on unhandled background clicks.
    /// </summary>
    bool HasInteractiveHitAt(FrameArena arena, float logicalX, float logicalY)
    {
        _ = arena;
        _ = logicalX;
        _ = logicalY;
        return false;
    }
}
