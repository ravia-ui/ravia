using Ravia.Bridge;

namespace Ravia.Host;

internal interface IViewScene
{
    void Refresh(FrameArena arena);
    bool Pending { get; }
}

/// <summary>
/// Zero-GC <see cref="IRaviaScene"/> host adapter mounting a root <see cref="RaviaComponent"/>
/// inside a flat <see cref="ComponentHost"/> with clip-aware hit-testing, keyboard focus traversal,
/// spring animations, and live Hot Reload support.
/// </summary>
/// <typeparam name="TRoot">Root component type (compiled from <c>.razor</c> or authored in C#).</typeparam>
public sealed partial class ComponentScene<TRoot> : IRaviaScene, IMobileTextInputRegistry, IViewScene, ISurfaceInputCancellation
    where TRoot : RaviaComponent
{
    private readonly ComponentHost _host;
    void IViewScene.Refresh(FrameArena arena) => _interaction.RefreshView(arena, _host);
    bool IViewScene.Pending => _interaction.PendingView;
    private TRoot? _root;
    private ComponentId _rootId;
    private Func<IServiceProvider, TRoot>? _deferredRootFactory;
    private bool _deferredRootScoped;
    private readonly InteractionController _interaction;
    private readonly ThemePalette _lightPalette;
    private readonly ThemePalette _darkPalette;
    private readonly ThemePalette _initialPalette;
    private readonly ThemeFollowMode _themeFollowMode;
    private readonly bool _enableThemeToggleKey;
    private bool _darkTheme;
    private bool _hasAppliedOsScheme;
    private SystemColorScheme _lastAppliedOsScheme;

    /// <summary>Creates a <see cref="ComponentScene{TRoot}"/> hosting <paramref name="root"/>.</summary>
    /// <param name="root">Pre-constructed root component instance (reflection-free for NativeAOT).</param>
    /// <param name="initialPalette">Optional initial GPU theme palette (defaults to <paramref name="darkPalette"/> or <see cref="ThemePalettes.Dark"/>).</param>
    /// <param name="enableThemeToggleKey">
    /// When <c>true</c> (default), pressing <see cref="KeyCode.T"/> swaps <paramref name="darkPalette"/>
    /// and <paramref name="lightPalette"/> in O(1) without Flexbox relayout.
    /// </param>
    /// <param name="focusRingMode">
    /// Global policy controlling automatic default focus rings on primitives and <c>Ravia.Controls</c>
    /// (defaults to <see cref="FocusRingMode.Always"/>).
    /// </param>
    /// <param name="services">Optional root <see cref="IServiceProvider"/> configured before mounting <paramref name="root"/>.</param>
    /// <param name="serviceScopeFactory">Optional child DI scope factory for <see cref="RaviaScopedAttribute"/> components.</param>
    /// <param name="localization">Optional reactive <see cref="ILocalization"/> attached before mounting <paramref name="root"/>.</param>
    /// <param name="lightPalette">Optional custom Light <see cref="ThemePalette"/> (e.g., <c>RaviaThemeTokens.Light</c>) used by <see cref="KeyCode.T"/> toggle.</param>
    /// <param name="darkPalette">Optional custom Dark <see cref="ThemePalette"/> (e.g., <c>RaviaThemeTokens.Dark</c>) used by default and by <see cref="KeyCode.T"/> toggle.</param>
    /// <param name="initialDarkTheme">
    /// Optional explicit initial theme mode (<c>true</c> = dark, <c>false</c> = light). When <c>null</c>,
    /// inferred from <paramref name="initialPalette"/> (defaulting to dark when unset).
    /// </param>
    /// <param name="themeFollowMode">
    /// Controls whether the active GPU theme palette follows OS <see cref="SystemColorScheme"/> automatically
    /// (<see cref="ThemeFollowMode.System"/>) or remains explicitly app-controlled (<see cref="ThemeFollowMode.Explicit"/>).
    /// </param>
    public ComponentScene(
        TRoot root,
        ThemePalette? initialPalette = null,
        bool enableThemeToggleKey = true,
        FocusRingMode focusRingMode = FocusRingMode.Always,
        IServiceProvider? services = null,
        Func<RaviaServiceScopeHandle>? serviceScopeFactory = null,
        ILocalization? localization = null,
        ThemePalette? lightPalette = null,
        ThemePalette? darkPalette = null,
        bool? initialDarkTheme = null,
        ThemeFollowMode themeFollowMode = ThemeFollowMode.Explicit)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
        _host = new ComponentHost { FocusRingMode = focusRingMode };
        if (services is not null || serviceScopeFactory is not null)
        {
            _host.ConfigureServices(services, serviceScopeFactory);
        }

        if (localization is not null)
        {
            _host.Localization = localization;
        }

        _rootId = _host.MountRoot(root);
        _interaction = new InteractionController();
        _lightPalette = lightPalette ?? ThemePalettes.Light;
        _darkPalette = darkPalette ?? ThemePalettes.Dark;
        _themeFollowMode = themeFollowMode;
        _darkTheme = initialDarkTheme ?? (
            !initialPalette.HasValue ||
            initialPalette.Value.GetColor(ThemeColorId.AppBackground) != _lightPalette.GetColor(ThemeColorId.AppBackground));
        _initialPalette = initialPalette ?? (_darkTheme ? _darkPalette : _lightPalette);
        _explicitInitialPalette = initialPalette;
        _explicitLightPalette = lightPalette;
        _explicitDarkPalette = darkPalette;
        _enableThemeToggleKey = enableThemeToggleKey;
    }

    /// <inheritdoc />
    public void ConfigureFocusRingMode(FocusRingMode mode) => _host.FocusRingMode = mode;

    /// <summary>Underlying flat generational component host.</summary>
    public ComponentHost Host => _host;

    /// <summary>Mounted root component instance.</summary>
    public TRoot Root => _root ?? throw new InvalidOperationException("Deferred root component has not been mounted yet.");

    /// <summary>Mounted root component identifier.</summary>
    public ComponentId RootId => _rootId;

    /// <inheritdoc />
    public void UnmountScene()
    {
        _lastLaidOutArena = null;
        ClearMobileTextInputTargets();
        _host.Clear();
    }

    /// <summary>Stateful pointer capture, hover, and focus controller.</summary>
    public InteractionController InteractionController => _interaction;

    /// <summary>Current per-frame interaction snapshot applied during <see cref="Render"/>.</summary>
    public InteractionSnapshot Interaction => _interaction.Snapshot;

    /// <inheritdoc />
    public ThemePalette InitialPalette => _initialPalette;

    /// <inheritdoc />
    public bool EnableThemeToggleKey => _enableThemeToggleKey;

    /// <inheritdoc />
    public bool HasPendingUpdates => _host.HasDirtyComponents || _host.HasPendingExternalUpdates;

    /// <inheritdoc />
    public bool HasActiveAnimations => _host.HasActiveControlAnimations;

    /// <inheritdoc />
    public bool HasActiveColorAnimations => _host.Animations.HasActiveColorAnimations;

    /// <inheritdoc />
    public void OnThemePaletteSwapped() => _host.Animations.MarkActiveColorOwnersDirty(_host);

    /// <inheritdoc />
    public bool HasGpuViewports => _host.HasGpuViewports;

    /// <inheritdoc />
    public bool HasPendingViewportRedraws => _host.HasPendingViewportRedraws;

    /// <inheritdoc />
    public bool HasActiveViewportAnimations => _host.HasActiveViewportAnimations;

    /// <inheritdoc />
    public bool HasVideos => _host.HasVideos;

    /// <inheritdoc />
    public bool HasPendingVideoRedraws => _host.HasPendingVideoRedraws;

    /// <inheritdoc />
    public bool HasVideosNeedingPrepare => _host.HasVideosNeedingPrepare;

    /// <inheritdoc />
    public bool HasActiveVideoPlayback => _host.HasActiveVideoPlayback;

    /// <inheritdoc />
    public bool HasNativeHosts => _host.HasNativeHosts;

    /// <inheritdoc />
    public bool HasVisibleNativeHosts => _host.HasVisibleNativeHosts;

    /// <inheritdoc />
    public bool HasRawPointerMoveCapture => _interaction.HasRawPointerMoveCapture(_host);

    /// <inheritdoc />
    public bool HasPendingEdgePan => _interaction.HasPendingEdgePan;

    /// <inheritdoc />
    public bool HasActiveEdgePan => _interaction.HasActiveEdgePan;

    /// <inheritdoc />
    public bool HasPendingHorizontalPan => _interaction.HasPendingHorizontalPan;

    /// <inheritdoc />
    public bool HasActiveHorizontalPan => _interaction.HasActiveHorizontalPan;

    /// <inheritdoc />
    public bool HasPendingEagerPan => _interaction.HasPendingEagerPan;

    /// <inheritdoc />
    public bool HasActivePan => _interaction.HasActivePan;

    /// <inheritdoc />
    public bool HasPendingDrag => _interaction.HasPendingDrag;

    /// <inheritdoc />
    public bool HasActiveDrag => _host.DragSession.IsDragging;

    /// <inheritdoc />
    public float NextGestureTimerDelaySeconds => _interaction.NextGestureTimerDelaySeconds;

    /// <inheritdoc />
    public bool CanHandleBack(FrameArena arena) =>
        _interaction.CanHandleBack(arena, _host) || _interaction.CanHandlePredictiveBack(_host);

    /// <inheritdoc />
    public bool OnBack(FrameArena arena, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleBack(arena, _host) || _interaction.TryCommitPredictiveBack(_host);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public int PendingImageDecodeCount => _host.Images?.PendingDecodeCount ?? 0;

    /// <inheritdoc />
    public bool NeedsInitialLayoutSettle(FrameArena arena) =>
        arena.HasOverlays ||
        _host.ScrollStates.HasAnySlots ||
        _host.VirtualizeStates.HasAnySlots ||
        _host.ImageSlots.HasAnySlots ||
        _host.VideoSlots.HasAnySlots ||
        _host.HasPendingLayoutSettleWaiters;

    /// <inheritdoc />
    public bool HasPendingPostLayoutSettle =>
        _host.ScrollStates.HasPendingPostLayoutSettle ||
        _host.VirtualizeStates.HasPendingEnsureVisible ||
        (_host.Images is not null && _host.ImageSlots.HasPendingPostLayoutBucket) ||
        _host.HasUnsettledLayoutWaiters;

    /// <inheritdoc />
    public bool HasLayoutSettleWaiters => _host.HasPendingLayoutSettleWaiters;

    /// <inheritdoc />
    public bool HasCurrentFrameHeroTargets => _host.HeroFlights.HasActiveFlightTargets(_host.CurrentFrame);

    /// <inheritdoc />
    public void ApplyPostLayoutHero(FrameArena arena) => _host.HeroFlights.ApplyPostLayout(arena, _host.CurrentFrame);

    /// <inheritdoc />
    public void RestorePostLayoutHero(FrameArena arena) => _host.HeroFlights.RestoreArenaAfterRender(arena);

    /// <inheritdoc />
    public bool HasAccessibilityPreferencesConsumer => _host.HasAccessibilityPreferencesConsumer;

    /// <inheritdoc />
    public ThemeFollowMode ThemeFollowMode => _themeFollowMode;

    /// <inheritdoc />
    public void OnAccessibilityPreferencesChanged(in AccessibilityPreferences preferences, ref SceneInvalidation invalidation)
    {
        _ = _host.SetAccessibilityPreferences(in preferences);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        if (_appearanceHandle is null &&
            _themeFollowMode == ThemeFollowMode.System &&
            (!_hasAppliedOsScheme || preferences.SystemColorScheme != _lastAppliedOsScheme))
        {
            _hasAppliedOsScheme = true;
            _lastAppliedOsScheme = preferences.SystemColorScheme;
            bool wantDark = preferences.SystemColorScheme == SystemColorScheme.Dark;
            if (wantDark != _darkTheme)
            {
                _darkTheme = wantDark;
                invalidation.SwapThemePalette(_darkTheme ? _darkPalette : _lightPalette);
            }
        }
    }

    /// <inheritdoc />
    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard)
    {
        _host.AttachPlatformServices(textMetrics, clipboard);
    }

    /// <inheritdoc />
    public void AttachPlatformServices(
        ITextMetricsProvider? textMetrics,
        IClipboard? clipboard,
        ImageCacheManager? images)
    {
        _host.AttachPlatformServices(textMetrics, clipboard, images);
    }

    /// <inheritdoc />
    public void AttachBridge(IRaviaBridge? bridge)
    {
        _host.AttachBridge(bridge);
    }

    /// <inheritdoc />
    public void AttachViewportManager(GpuViewportManager? viewports)
    {
        _host.AttachViewportManager(viewports);
    }

    /// <inheritdoc />
    public bool TickGpuViewports(float deltaTimeSeconds) => _host.TickGpuViewports(deltaTimeSeconds);

    /// <inheritdoc />
    public void PrepareGpuViewports(FrameArena arena) => _host.PrepareGpuViewports(arena);

    /// <inheritdoc />
    public bool RenderDirtyGpuViewportsOnly() => _host.RenderDirtyGpuViewportsOnly();

    /// <inheritdoc />
    public void RestoreViewportDirtyAfterFailedRedraw() => _host.RestoreViewportDirtyAfterFailedRedraw();

    /// <inheritdoc />
    public void PurgeGpuViewports(bool aggressive) => _host.PurgeGpuViewports(aggressive);

    /// <inheritdoc />
    public void NotifyGpuDeviceLost() => _host.NotifyGpuDeviceLost();

    /// <inheritdoc />
    public void AttachVideoManager(VideoManager? videos) => _host.AttachVideoManager(videos);

    /// <inheritdoc />
    public void AttachNativeHostManager(NativeHostManager? nativeHosts)
    {
        _nativeHostManager = nativeHosts;
        _host.AttachNativeHostManager(nativeHosts);
    }

    private NativeHostManager? _nativeHostManager;
    NativeHostManager? ISurfaceInputCancellation.NativeHosts => _nativeHostManager;

    void ISurfaceInputCancellation.RestorePreparedProducers(bool viewports, bool videos)
    {
        // Full preparation drains slot flags independently of the cached redraw markers.
        if (viewports) _host.ViewportSlots.MarkAllActiveDirty();
        if (videos) _host.VideoSlots.MarkAllActiveDirty();
    }

    void ISurfaceInputCancellation.CancelForSurfaceFailure()
    {
        _interaction.HandleImeCancelComposition(_host);
        _interaction.CancelPredictiveBack();
    }

    /// <inheritdoc />
    public void AttachSystemMaterialProvider(ISystemMaterialProvider? provider) => _host.AttachSystemMaterialProvider(provider);

    /// <inheritdoc />
    public void InvalidateSystemMaterialProvider() => _host.InvalidateSystemMaterialProvider();

    /// <inheritdoc />
    public bool TickVideos(float deltaTimeSeconds) => _host.TickVideos(deltaTimeSeconds);

    /// <inheritdoc />
    public void PrepareVideos(FrameArena arena) => _host.PrepareVideos(arena);

    /// <inheritdoc />
    public bool SubmitDirtyVideosOnly() => _host.SubmitDirtyVideosOnly();

    /// <inheritdoc />
    public void RestoreVideoDirtyAfterFailedRedraw() => _host.RestoreVideoDirtyAfterFailedRedraw();

    /// <inheritdoc />
    public void PurgeVideos(bool aggressive) => _host.PurgeVideos(aggressive);

    /// <inheritdoc />
    public void NotifyVideoDeviceLost() => _host.NotifyVideoDeviceLost();

    /// <inheritdoc />
    public bool SyncNativeHosts(FrameArena arena, bool hostVisible = true) => _host.SyncNativeHosts(arena, hostVisible);

    /// <inheritdoc />
    public void HideNativeHosts() => _host.HideNativeHosts();

    /// <inheritdoc />
    public AccessibilityTree BuildAccessibilityTree(FrameArena arena, uint generation)
    {
        InteractionSnapshot snapshot = _interaction.Snapshot;
        return AccessibilityTreeBuilder.Build(arena, _host, in snapshot, generation);
    }

    /// <inheritdoc />
    public void GetFocusedAccessibilityTarget(out uint componentId, out uint stableKey)
    {
        InteractionSnapshot snapshot = _interaction.Snapshot;
        componentId = snapshot.FocusedComponentId;
        stableKey = snapshot.FocusedStableKey;
    }

    /// <inheritdoc />
    public bool OnAccessibilityPress(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TryPerformAccessibilityPress(arena, _host, componentId, stableKey, eventSlotId);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilityAdjust(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool increment,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TryPerformAccessibilityAdjust(arena, _host, componentId, stableKey, eventSlotId, increment);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilityFocus(
        uint componentId,
        uint stableKey,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TryPerformAccessibilityFocus(arena, _host, componentId, stableKey);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilitySetValue(
        uint componentId,
        uint stableKey,
        string value,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TryPerformAccessibilitySetValue(arena, _host, componentId, stableKey, value);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilitySetSelectedTextRange(
        uint componentId,
        uint stableKey,
        int locationUtf16,
        int lengthUtf16,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TryPerformAccessibilitySetSelectedRange(
            arena,
            _host,
            componentId,
            stableKey,
            locationUtf16,
            lengthUtf16);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <summary>
    /// Updates the active hover/press/focus snapshot used on subsequent renders, dirtying both old
    /// and new target components so memoized subtrees re-evaluate state variants cleanly.
    /// </summary>
    public void SetInteraction(in InteractionSnapshot interaction)
    {
        _interaction.SetSnapshot(_host, in interaction);
    }

    /// <summary>Dispatches a UI event directly to a mounted component slot.</summary>
    public bool DispatchEvent(ComponentId targetId, int slotId, in UiEvent e) =>
        _host.DispatchEvent(targetId, slotId, in e);

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
    {
        if (_enableThemeToggleKey && key == KeyCode.T)
        {
            if (_appearanceHandle is not null)
            {
                return TryToggleAppearanceColorScheme();
            }

            _darkTheme = !_darkTheme;
            invalidation.SwapThemePalette(_darkTheme ? _darkPalette : _lightPalette);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena) =>
        OnKeyDown(key, modifiers, ref invalidation, arena, isRepeat: false);

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena, bool isRepeat)
    {
        // Pre-HandleKeyDown Tab intercept: inline <FocusScope Trap="true"> confines Tab/Shift+Tab
        // unless superseded by a topmost OverlayFocusTrap.
        if (key == KeyCode.Tab &&
            (modifiers & ~KeyModifiers.Shift) == KeyModifiers.None &&
            _interaction.TryHandleTrappedScopeTab(arena, _host, modifiers))
        {
            if (_host.HasDirtyComponents)
            {
                invalidation.MarkDirty();
            }

            return true;
        }

        bool handled = _interaction.HandleKeyDown(arena, _host, key, modifiers, isRepeat);
        if (handled)
        {
            if (_host.HasDirtyComponents)
            {
                invalidation.MarkDirty();
            }

            return true;
        }

        // Suppress directional arrow focus & theme toggle shortcut while typing inside a focused <TextInput>.
        if (_interaction.IsTextInputFocused(_host))
        {
            return false;
        }

        // Post-HandleKeyDown 2D spatial arrow-key fallback inside <FocusScope Directional2D="true">.
        if (modifiers == KeyModifiers.None && _interaction.TryHandleDirectionalFocus(arena, _host, key))
        {
            if (_host.HasDirtyComponents)
            {
                invalidation.MarkDirty();
            }

            return true;
        }

        if (modifiers == KeyModifiers.None)
        {
            return OnKeyDown(key, ref invalidation);
        }

        return false;
    }

    /// <inheritdoc />
    public bool OnKeyUp(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena)
    {
        bool handled = _interaction.HandleKeyUp(arena, _host, key, modifiers);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnModifiersChanged(KeyModifiers modifiers, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleModifiersChanged(_host, modifiers);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool HasMatchingShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat, FrameArena arena) =>
        _interaction.HasMatchingShortcut(arena, _host, key, modifiers, isRepeat);

    /// <inheritdoc />
    public bool OnPinchEvent(in PinchInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        ViewInput pinch = new()
        {
            Action = e.Phase is GesturePhase.Ended or GesturePhase.Cancelled ? ViewAction.PinchEnd : ViewAction.Pinch,
            PinchStart = e.Phase == GesturePhase.Began,
            PinchCancelled = e.Phase == GesturePhase.Cancelled,
            Touch = e.Modality == InputModality.Touch,
            Scale = e.Scale,
            Dx = e.DeltaX,
            Dy = e.DeltaY,
            Modifiers = e.Modifiers
        };
        bool handled = _interaction.RouteView(arena, _host, e.FocalX, e.FocalY, ref pinch) || _interaction.HandlePinch(
            arena,
            _host,
            e.Phase,
            e.FocalX,
            e.FocalY,
            e.Scale,
            e.RotationRadians,
            e.DeltaX,
            e.DeltaY,
            e.Modifiers);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool TickGestureTimers(FrameArena arena, float deltaTimeSeconds, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.TickGestureTimers(arena, _host, deltaTimeSeconds);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public CursorStyle ResolveCursor(FrameArena arena, float logicalX, float logicalY) =>
        HitTester.ResolveCursorAt(arena, _host, logicalX, logicalY);

    /// <inheritdoc />
    public bool OnTextInput(ReadOnlySpan<byte> utf8, FrameArena arena, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleTextInput(arena, _host, utf8);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public ImeFocusState GetImeFocusState() => _interaction.GetFocusedImeState(_host);

    /// <inheritdoc />
    public bool TryGetImeCaretRect(out float x, out float y, out float width, out float height) =>
        _interaction.TryGetImeCaretRect(_host, out x, out y, out width, out height);

    /// <inheritdoc />
    public bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16) =>
        _interaction.TryGetImeSelectionUtf16(_host, out locationUtf16, out lengthUtf16);

    /// <inheritdoc />
    public bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16) =>
        _interaction.TryGetImeMarkedRangeUtf16(_host, out locationUtf16, out lengthUtf16);

    /// <inheritdoc />
    public bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16) =>
        _interaction.TryCopyImeSubstringUtf8(
            _host,
            locationUtf16,
            lengthUtf16,
            destination,
            out bytesWritten,
            out actualLocationUtf16,
            out actualLengthUtf16);

    /// <inheritdoc />
    public bool OnImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleImeSetMarkedText(
            _host,
            utf8,
            selectedLocationUtf16,
            selectedLengthUtf16,
            replaceLocationUtf16,
            replaceLengthUtf16);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleImeCommitText(_host, utf8, replaceLocationUtf16, replaceLengthUtf16);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnImeUnmarkText(ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleImeUnmarkText(_host);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public void SetDiscardImeHandler(Action? handler)
    {
        _interaction.SetDiscardImeHandler(handler);
        _host.TextInputStates.SetExternalImeResetHandler(handler);
    }

    /// <inheritdoc />
    public bool OnPointerEvent(in PointerInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        ViewInput packet = new()
        {
            Action = e.Kind switch
            {
                PointerEventKind.Down => ViewAction.Down,
                PointerEventKind.Up => ViewAction.Up,
                PointerEventKind.Leave => ViewAction.Exit,
                PointerEventKind.Scroll => ViewAction.Wheel,
                _ => ViewAction.Move
            },
            Secondary = e.Button == PointerButton.Secondary,
            Touch = e.Modality == InputModality.Touch,
            Dx = e.ScrollDeltaX,
            Dy = e.ScrollDeltaY,
            Modifiers = e.Modifiers
        };
        bool routed = e.Button != PointerButton.Auxiliary && !(packet.Touch && packet.Action == ViewAction.Wheel)
            && _interaction.RouteView(arena, _host, e.X, e.Y, ref packet);
        if (packet.Action == ViewAction.Wheel && !packet.Touch)
            routed |= _interaction.RouteWheelResidual(arena, _host, e.X, e.Y, in packet, e.ScrollPhase, e.Precise);
        bool handled = routed || e.Kind switch
        {
            PointerEventKind.Move => _interaction.HandlePointerMove(arena, _host, e.X, e.Y, e.Modifiers),
            PointerEventKind.Down when e.Button == PointerButton.Primary => _interaction.HandlePointerDown(arena, _host, e.X, e.Y, e.Modifiers, e.ClickCount),
            PointerEventKind.Up when e.Button == PointerButton.Primary => _interaction.HandlePointerUp(arena, _host, e.X, e.Y, e.Modifiers),
            PointerEventKind.Down when e.Button == PointerButton.Secondary => _interaction.HandleSecondaryPointerDown(arena, _host, e.X, e.Y, e.Modifiers),
            PointerEventKind.Up when e.Button == PointerButton.Secondary => _interaction.HandleSecondaryPointerUp(arena, _host, e.X, e.Y, e.Modifiers),
            PointerEventKind.Leave => _interaction.HandlePointerLeave(_host, e.Modifiers),
            PointerEventKind.Scroll => _interaction.HandleScroll(arena, _host, e.X, e.Y, e.ScrollDeltaX, e.ScrollDeltaY, e.Modifiers, e.ScrollPhase, e.Precise),
            _ => false,
        };

        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public void OnWindowResignKey(ref SceneInvalidation invalidation)
    {
        if (_interaction.HandleWindowResignKey(_host) && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }

    /// <inheritdoc />
    public bool OnPointerCancel(ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandlePointerCancel(_host);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnTouchFling(
        float x,
        float y,
        float velocityX,
        float velocityY,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandleTouchFling(arena, _host, x, y, velocityX, velocityY);
        if (handled && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public bool OnTouchDownStopScrollMomentum(
        float x,
        float y,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool stopped = _interaction.HandleTouchDownStopScrollMomentum(arena, _host, x, y);
        if (stopped && _host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return stopped;
    }

    /// <inheritdoc />
    public void OnLifecycleChanged(AppLifecycleState state, ref SceneInvalidation invalidation)
    {
        _host.NotifyLifecycleChanged(state);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }

    /// <inheritdoc />
    public void OnMemoryPressure(MemoryPressureLevel level, ref SceneInvalidation invalidation)
    {
        _host.NotifyMemoryPressure(level);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }

    /// <inheritdoc />
    public void TrimImageCache(bool aggressive) => _host.TrimImageCache(aggressive);

    /// <inheritdoc />
    public void SetUseNativeTextInputOverlay(bool enabled)
    {
        _host.TextInputStates.UseNativeTextInputOverlay = enabled;
    }

    /// <inheritdoc />
    public void SetSuppressNativeOverlayActivation(bool suppress, ref SceneInvalidation invalidation)
    {
        _host.TextInputStates.SetSuppressNativeOverlayActivation(suppress, _host);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }

    /// <inheritdoc />
    public void SetActiveNativeOverlayTarget(uint componentId, uint stableKey, ref SceneInvalidation invalidation)
    {
        _host.TextInputStates.SetActiveNativeOverlayTarget(componentId, stableKey, _host);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }
    }

    /// <inheritdoc />
    public void SetScrollPhysicsProfile(ScrollPhysicsProfile profile)
    {
        _host.ScrollPhysicsProfile = profile;
    }

    /// <inheritdoc />
    public bool TickAnimations(float deltaTimeSeconds, ref SceneInvalidation invalidation)
    {
        bool stepped = _host.StepControlAnimations(deltaTimeSeconds);
        if (stepped)
        {
            invalidation.MarkDirty();
        }

        return stepped;
    }

    /// <inheritdoc />
    public void OnAfterRender(FrameArena arena)
    {
        _lastLaidOutArena = arena;
        _host.SyncPostLayoutMetrics(arena);
        _ = _interaction.ReconcileAfterRender(arena, _host);
        _interaction.RefreshView(arena, _host);
    }

    /// <inheritdoc />
    public void AttachWakeup(Action? postWakeup)
    {
        _host.SetCrossThreadWakeup(postWakeup);
        // Pass postWakeup: null so the static WeakReference registry never strongly roots backend/scene/host
        // and ComponentHost.EnqueueHotReload performs the single coalesced wakeup.
        RaviaHotReloadRegistry.Register(_host, postWakeup: null);
    }

    /// <inheritdoc />
    public void DetachWakeup()
    {
        RaviaHotReloadRegistry.Unregister(_host);
        _host.SetCrossThreadWakeup(null);
    }

    /// <inheritdoc />
    public void Render(ref FrameBuilder b, ViewportMetrics viewport)
    {
        _ = viewport;
        _host.BeginRenderFrame();
        InteractionSnapshot snapshot = _interaction.Snapshot;
        b.AttachContext(in snapshot, _host);
        IMobileTextInputRegistry mobileImeRegistry = this;
        using CascadingValueScope<IMobileTextInputRegistry> imeScope =
            _host.PushCascadingValue(ComponentId.None, 0u, 99u, in mobileImeRegistry, name: null, isFixed: true);
        IAppearanceService? cascadedAppearance = ResolveCascadedAppearance();
        using CascadingValueScope<IAppearanceService> appearanceScope = cascadedAppearance is not null
            ? _host.PushCascadingValue(ComponentId.None, 0u, 100u, in cascadedAppearance, name: null, isFixed: true)
            : default;
        _host.RenderRoot(ref b, _rootId);
        _host.PruneUnvisitedChildren();
    }
}
