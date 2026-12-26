using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.WebGpu;

/// <summary>
/// Demand-driven, zero-GC WebGPU <c>&lt;canvas&gt;</c> host rendering identical portable <c>.ravia</c>
/// components through Ravia's native <see cref="FrameArena"/>, <see cref="InteractionController"/>,
/// <see cref="WebGpuGlyphCache"/>, <see cref="WebGpuImageTable"/>, <see cref="WebGpuCanvasSurfaceCache"/>,
/// <see cref="WebGpuFlexLayout"/>, <see cref="WebGpuInstanceEmitter"/>, and <see cref="IWebGpuBackend"/>
/// at 0% idle CPU.
/// </summary>
public sealed partial class RaviaWebGpuHost : IStyleInvalidationTarget, IDisposable
{
    private sealed class WebGpuNavigationObserver : IRaviaObserver
    {
        private readonly RaviaWebGpuHost _owner;

        public WebGpuNavigationObserver(RaviaWebGpuHost owner) => _owner = owner;

        public void OnObservableChanged() => _owner.OnNavigationChanged();
    }

    private readonly IWebGpuBackend _backend;
    private readonly WebGpuAtlasOptions _atlasOptions;
    private readonly WebGpuGlyphCache _glyphCache;
    private readonly WebGpuTextMeasure _textMeasure;
    private readonly WebGpuImageTable _imageTable;
    private readonly WebGpuCanvasSurfaceCache _canvasSurfaceCache;
    private readonly WebGpuViewportBackend _viewportBackend;
    private readonly GpuViewportManager _viewportManager;
    private readonly ImageCacheManager _images;
    private readonly ComponentHost _componentHost;
    private readonly FrameArena _arena;
    private readonly InteractionController _interaction = new();
    private readonly NavigationController? _navigationController;
    private readonly WebGpuNavigationObserver? _navigationObserver;
    private readonly WebGpuFlexLayout _layout = new();
    private readonly WebGpuInstanceEmitter _emitter = new();

    private RenderCapabilities _requestedCapabilities = RenderCapabilities.StandardGpu;
    private RenderCapabilities _activeCapabilities = RenderCapabilities.StandardGpu;
    private ThemePalette _activePalette = ThemePalettes.Dark;
    private float _logicalWidth = 960f;
    private float _logicalHeight = 640f;
    private float _dpiScale = 1f;
    private bool _hasMountedRoot;
    private bool _hasRenderedInitialFrame;
    private bool _forceRelayout;
    private bool _resizedThisFrame;
    private bool _themeDirty;
    private bool _dragOverlayDirty;
    private int _hasPendingGpuUploads;
    private bool _disposed;
    private int _layoutPassCount;
    private Action? _wakeupCallback;

    private CursorStyle _lastCursor = CursorStyle.Default;
    private float _lastScheduledGestureDelay = -1f;
    private WebGpuImeOverlayState _lastImeOverlay;

    private bool _isHidden;
    private bool _isDeviceLost;
    private int _deviceLostCount;
    private int _deviceRestoredCount;

    /// <summary>Creates a new <see cref="RaviaWebGpuHost"/>.</summary>
    public RaviaWebGpuHost(
        IWebGpuBackend backend,
        IRaviaBridge? bridge = null,
        IServiceProvider? services = null,
        WebGpuAtlasOptions? atlasOptions = null,
        IImageFetcher? imageFetcher = null,
        NavigationController? navigationController = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _atlasOptions = atlasOptions ?? backend.AtlasOptions;
        _glyphCache = new WebGpuGlyphCache(_backend, _atlasOptions);
        _textMeasure = new WebGpuTextMeasure(_glyphCache);
        _imageTable = new WebGpuImageTable(_backend);
        _canvasSurfaceCache = new WebGpuCanvasSurfaceCache(_backend, _atlasOptions);
        _viewportBackend = new WebGpuViewportBackend(_backend);
        _viewportManager = new GpuViewportManager(_viewportBackend);
        _navigationController = navigationController;

        IImageFetcher localFetcher;
        Func<IImageFetcher>? remoteFetcherFactory;
        if (imageFetcher is not null)
        {
            localFetcher = imageFetcher;
            remoteFetcherFactory = () => imageFetcher;
        }
        else if (OperatingSystem.IsBrowser())
        {
            var browserFetcher = new BrowserWebGpuImageFetcher();
            localFetcher = browserFetcher;
            remoteFetcherFactory = () => browserFetcher;
        }
        else
        {
            localFetcher = new LocalFileImageFetcher();
            remoteFetcherFactory = null;
        }

        _images = new ImageCacheManager(_imageTable, localFetcher, remoteFetcherFactory);
        _images.SetTrimGpuCacheHandler(OnTrimImageGpuCache);
        _componentHost = new ComponentHost();
        _emitter.ActiveDragSession = _componentHost.DragSession;
        _emitter.SetViewportBackend(_viewportBackend);
        _componentHost.AttachViewportManager(_viewportManager);
        _componentHost.TextInputStates.UseNativeTextInputOverlay = false;
        _arena = new FrameArena();
        _arena.SetActivePalette(in _activePalette);
        SyncEffectiveCapabilities();

        if (bridge is not null)
        {
            _componentHost.AttachBridge(bridge);
        }

        if (services is not null)
        {
            _componentHost.ConfigureServices(services);
        }

        _componentHost.AttachPlatformServices(_textMeasure, clipboard: null, _images);
        _interaction.AttachHost(_componentHost);
        _interaction.SetDiscardImeHandler(OnDiscardBrowserIme);
        _componentHost.TextInputStates.SetExternalImeResetHandler(OnDiscardBrowserIme);
        _imageTable.SetAsyncStateChangedCallback(OnAsyncImageStateChanged);
        _backend.SetLifecycleCallbacks(NotifyDeviceLost, NotifyDeviceRestored, NotifyVisibilityChanged);

        if (_navigationController is not null)
        {
            _navigationObserver = new WebGpuNavigationObserver(this);
            _navigationController.Subscribe(_navigationObserver);
        }

        RaviaHotReloadRegistry.Register(_componentHost, NotifyWakeup);
        _componentHost.SetCrossThreadWakeup(NotifyWakeup);
    }

    /// <summary>Underlying <see cref="ComponentHost"/>.</summary>
    public ComponentHost Components => _componentHost;

    /// <summary>Underlying 4 MB ping-pong <see cref="FrameArena"/>.</summary>
    public FrameArena Arena => _arena;

    /// <summary>Shared zero-GC <see cref="InteractionController"/> driving pointer, scroll, gesture, focus, and IME state.</summary>
    public InteractionController Interaction => _interaction;

    /// <summary>Current immutable hover/press/focus <see cref="InteractionSnapshot"/>.</summary>
    public InteractionSnapshot InteractionSnapshot => _interaction.Snapshot;

    /// <summary>WebGPU primitive emitter inspecting emitted instances, uniforms, and draw batches.</summary>
    public WebGpuInstanceEmitter Emitter => _emitter;

    /// <summary>Target WebGPU backend.</summary>
    public IWebGpuBackend Backend => _backend;

    /// <summary>Glyph, color-emoji, and monochrome icon shelf cache.</summary>
    public WebGpuGlyphCache GlyphCache => _glyphCache;

    /// <summary>Generational WebGPU image residency table (<see cref="IImageDecoderBackend"/>).</summary>
    public WebGpuImageTable Images => _imageTable;

    /// <summary>Bounded <c>16 MB</c> 2D <c>&lt;Canvas&gt;</c> standalone surface LRU cache.</summary>
    public WebGpuCanvasSurfaceCache CanvasSurfaces => _canvasSurfaceCache;

    /// <summary>Bounded <see cref="ImageCacheManager"/> attached to this host.</summary>
    public ImageCacheManager ImageCache => _images;

    /// <summary>Active glyph/emoji/image/canvas atlas bounds.</summary>
    public WebGpuAtlasOptions AtlasOptions => _atlasOptions;

    /// <summary>Cumulative count of layout passes executed (verifies O(1) theme swaps trigger 0 relayouts).</summary>
    public int LayoutPassCount => _layoutPassCount;

    /// <summary>WebGPU offscreen <c>&lt;GpuViewport&gt;</c> and compute backend.</summary>
    public WebGpuViewportBackend ViewportBackend => _viewportBackend;

    /// <summary>Active <see cref="RenderCapabilities"/> bitmask (defaults to <see cref="RenderCapabilities.StandardGpu"/> intersected with backend compute support).</summary>
    public RenderCapabilities ActiveCapabilities => _activeCapabilities;

    /// <summary>True when WGSL compute shaders are both supported by the backend and enabled in <see cref="ActiveCapabilities"/>.</summary>
    public bool SupportsCompute =>
        (_activeCapabilities & RenderCapabilities.ComputeShaders) != 0 && _backend.SupportsCompute;

    /// <summary>
    /// Updates the host's requested <see cref="RenderCapabilities"/> mask (excluding SDR-unsupported
    /// <see cref="RenderCapabilities.ExtendedDynamicRange"/> and <see cref="RenderCapabilities.SystemMaterial"/>),
    /// intersecting <see cref="RenderCapabilities.ComputeShaders"/> with backend support and scheduling a
    /// demand-driven redraw when effective capabilities change (0 B GC).
    /// </summary>
    public bool SetRenderCapabilities(RenderCapabilities capabilities)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _requestedCapabilities = capabilities & RenderCapabilities.StandardGpu;
        bool changed = SyncEffectiveCapabilities();
        if (changed)
        {
            _forceRelayout = true;
            NotifyWakeup();
        }

        return changed;
    }

    /// <summary>Returns a zero-allocation snapshot of M13 visual FX, glass, lighting, and compute metrics.</summary>
    public WebGpuM13Metrics GetM13Metrics() =>
        _emitter.GetM13Metrics(_viewportBackend.ComputeDispatchCount);

    /// <summary>
    /// True when a dirty component, resize, Hot Reload, animation, theme swap, pending viewport redraw,
    /// or completed async image upload requires work while the tab is visible and the GPU device is healthy.
    /// Returns <c>false</c> when idle, hidden, or device-lost (0.0% idle CPU).
    /// </summary>
    public bool NeedsFrame =>
        !_disposed &&
        !_isHidden &&
        !_isDeviceLost &&
        _hasMountedRoot &&
        (_forceRelayout ||
         _themeDirty ||
         _dragOverlayDirty ||
         Volatile.Read(ref _hasPendingGpuUploads) != 0 ||
         _componentHost.HasDirtyComponents ||
         _componentHost.NeedsPaint ||
         _componentHost.HasActiveControlAnimations ||
         _componentHost.HasPendingViewportRedraws ||
         _componentHost.HasActiveViewportAnimations ||
         _images.HasPendingCompletions);

    /// <summary>Binds an optional wakeup callback signaled on Hot Reload, async images, or cross-thread invalidations.</summary>
    public void SetWakeupCallback(Action? wakeup) => _wakeupCallback = wakeup;

    /// <summary>
    /// Registers a named custom font family with both <see cref="RaviaFontRegistry"/> and the
    /// underlying <see cref="IWebGpuBackend"/> (mapping <c>font-[Name]</c> utility classes to
    /// <paramref name="cssStack"/> on browser canvas rasterization).
    /// </summary>
    public ushort RegisterFontFamily(string familyName, string? cssStack = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        ushort id = RaviaFontRegistry.GetOrRegisterId(familyName);
        if (id != RaviaFontRegistry.InheritFamilyId)
        {
            _backend.RegisterFontFamily(id, string.IsNullOrWhiteSpace(cssStack) ? familyName : cssStack);
        }

        return id;
    }

    /// <summary>
    /// Updates <see cref="AccessibilityPreferences"/> (including reduced transparency, reduced motion,
    /// high contrast, OS text scale, and OS <see cref="SystemColorScheme"/>) across <see cref="Components"/>,
    /// <see cref="Arena"/>, and any attached <see cref="Appearance"/> service.
    /// When <see cref="Appearance"/> is configured and only <see cref="AccessibilityPreferences.SystemColorScheme"/>
    /// changes with no <see cref="AccessibilityPreferences"/> cascading consumers, triggers an O(1)
    /// <see cref="StyleImpact.PaletteOnly"/> redraw (0 relayouts) when following <see cref="ColorScheme.System"/>,
    /// or schedules 0 frames when pinned to an explicit Light/Dark scheme; other preference changes or
    /// combined updates schedule a single demand-driven relayout wakeup after all state is committed (0 B GC).
    /// </summary>
    public bool SetAccessibilityPreferences(in AccessibilityPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AccessibilityPreferences prevPrefs = _componentHost.AccessibilityPreferences;
        bool changed = _componentHost.SetAccessibilityPreferences(in preferences);
        _arena.SetAccessibilityPreferences(in preferences);

        bool nonSchemeChanged =
            preferences.ToFramePacketFlags() != prevPrefs.ToFramePacketFlags() ||
            MathF.Abs(preferences.OsTextScale - prevPrefs.OsTextScale) > 1e-4f ||
            preferences.PrefersReducedMotion != prevPrefs.PrefersReducedMotion ||
            preferences.PrefersReducedTransparency != prevPrefs.PrefersReducedTransparency ||
            preferences.PrefersHighContrast != prevPrefs.PrefersHighContrast ||
            preferences.InvertColors != prevPrefs.InvertColors ||
            preferences.LowPowerMode != prevPrefs.LowPowerMode;

        bool needsWakeup = false;
        if (changed && (_appearanceService is null || nonSchemeChanged || _componentHost.HasDirtyComponents))
        {
            _forceRelayout = true;
            needsWakeup = true;
        }

        if (preferences.SystemColorScheme != prevPrefs.SystemColorScheme)
        {
            if (_appearanceService is not null)
            {
                if (_appearanceService.NotifyOsColorSchemeChanged(preferences.SystemColorScheme, deferWakeup: true))
                {
                    needsWakeup = true;
                }
            }
            else if (RefreshDirectProviderPaletteForOsScheme())
            {
                needsWakeup = true;
            }
        }

        if (needsWakeup)
        {
            NotifyWakeup();
        }

        return changed;
    }

    /// <summary>Returns a zero-allocation snapshot of current glyph, emoji, and image VRAM state.</summary>
    public WebGpuAtlasMetrics GetAtlasMetrics()
    {
        _imageTable.GetResidencyStats(
            out int shelfCount,
            out int standaloneCount,
            out long standaloneVramBytes,
            out int totalEvictions);
        return new WebGpuAtlasMetrics(
            GlyphEntryCount: _glyphCache.EntryCount,
            GlyphAtlasGeneration: _glyphCache.GlyphAtlasGeneration,
            ColorEmojiAtlasGeneration: _glyphCache.ColorEmojiAtlasGeneration,
            GlyphAtlasWidthPx: (int)_glyphCache.GlyphAtlasWidthPx,
            GlyphAtlasHeightPx: (int)_glyphCache.GlyphAtlasHeightPx,
            ColorEmojiAtlasWidthPx: (int)_glyphCache.ColorEmojiAtlasWidthPx,
            ColorEmojiAtlasHeightPx: (int)_glyphCache.ColorEmojiAtlasHeightPx,
            ImageShelfSlotCount: shelfCount,
            StandaloneImageCount: standaloneCount,
            StandaloneImageVramBytes: standaloneVramBytes,
            TotalImageEvictions: totalEvictions,
            TotalGlyphRasterizations: _glyphCache.TotalRasterizations);
    }

    /// <summary>Initializes the underlying WebGPU surface for <paramref name="canvasElementId"/>.</summary>
    public async ValueTask<bool> InitializeAsync(
        string canvasElementId,
        float width,
        float height,
        float dpiScale = 1f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _logicalWidth = MathF.Max(1f, width);
        _logicalHeight = MathF.Max(1f, height);
        _dpiScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        bool ok = await _backend.InitializeAsync(canvasElementId, _logicalWidth, _logicalHeight, _dpiScale).ConfigureAwait(false);
        if (ok)
        {
            _ = SyncEffectiveCapabilities();
            if (_hasMountedRoot)
            {
                _forceRelayout = true;
            }
        }

        return ok;
    }

    /// <summary>Handles HiDPI <c>ResizeObserver</c> updates from the browser canvas.</summary>
    public void Resize(float logicalWidth, float logicalHeight, float dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        float w = MathF.Max(1f, logicalWidth);
        float h = MathF.Max(1f, logicalHeight);
        float d = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        if (MathF.Abs(w - _logicalWidth) < 0.01f &&
            MathF.Abs(h - _logicalHeight) < 0.01f &&
            MathF.Abs(d - _dpiScale) < 0.001f)
        {
            return;
        }

        _logicalWidth = w;
        _logicalHeight = h;
        _dpiScale = d;
        _backend.Resize(w, h, d);
        _resizedThisFrame = true;
        _forceRelayout = true;
        NotifyWakeup();
    }

    /// <summary>Mounts a root component of type <typeparamref name="TRoot"/> and renders its initial GPU frame.</summary>
    public ComponentId MountRoot<TRoot>()
        where TRoot : RaviaComponent, new() =>
        MountRoot(new TRoot());

    /// <summary>Mounts <paramref name="root"/> and renders its initial GPU frame.</summary>
    public ComponentId MountRoot(RaviaComponent root)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(root);
        ComponentId id = _componentHost.MountRoot(root);
        _hasMountedRoot = true;
        _hasRenderedInitialFrame = false;
        _forceRelayout = true;
        _ = RenderFrame();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return id;
    }

    /// <summary>
    /// Swaps the active <see cref="ThemePalette"/> in <c>O(1)</c> by uploading only
    /// <see cref="ThemePaletteUniform"/> (<c>@group(0) @binding(1)</c>) with 0 relayouts and 0 B GC
    /// (or re-emitting without relayout when a rasterized 2D <c>&lt;Canvas&gt;</c> references theme tokens).
    /// </summary>
    public void SetThemePalette(in ThemePalette palette)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _hasDirectBasePalette = false;
        _activePalette = palette;
        _arena.SetActivePalette(in palette);
        _emitter.UpdateThemePalette(in palette);
        _themeDirty = true;
        NotifyWakeup();
    }

    /// <summary>
    /// Runs a demand-driven frame pass when <see cref="NeedsFrame"/> is <c>true</c>.
    /// Emits <c>0</c> GPU frames when idle, hidden, or device-lost (0.0% idle CPU, 0 B steady-state GC).
    /// </summary>
    /// <returns><c>true</c> if a GPU update was submitted; <c>false</c> when idle, hidden, or device-lost.</returns>
    public bool RenderFrame(float deltaTimeSeconds = 1f / 60f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NeedsFrame)
        {
            return false;
        }

        bool steppedControlAnims = false;
        if (_componentHost.HasActiveControlAnimations)
        {
            steppedControlAnims = _componentHost.StepControlAnimations(deltaTimeSeconds);
        }

        if (_componentHost.HasActiveViewportAnimations)
        {
            _ = _componentHost.TickGpuViewports(deltaTimeSeconds);
        }

        bool pendingGpuUploads = Interlocked.Exchange(ref _hasPendingGpuUploads, 0) != 0;
        int drainedEvictions = _images.DrainEvictionsOnUiThread(_componentHost);
        bool drainedCompletions = _images.DrainCompletionsOnUiThread(_componentHost, dispatchStatusEvents: true);
        if (drainedCompletions)
        {
            drainedEvictions += _images.DrainEvictionsOnUiThread(_componentHost);
        }

        bool needsFullFrame =
            _forceRelayout ||
            pendingGpuUploads ||
            drainedEvictions > 0 ||
            drainedCompletions ||
            steppedControlAnims ||
            _componentHost.HasDirtyComponents ||
            (_componentHost.NeedsPaint && !_componentHost.NeedsPaletteRedraw) ||
            _componentHost.HasActiveControlAnimations;

        bool hasPendingViewportRedraw = _componentHost.HasPendingViewportRedraws;

        // O(1) theme-only / palette-only / drag-overlay fast path (0 relayouts!):
        if (!needsFullFrame && (_themeDirty || _dragOverlayDirty || _componentHost.NeedsPaletteRedraw))
        {
            if (hasPendingViewportRedraw && !_componentHost.RenderDirtyGpuViewportsOnly())
            {
                _componentHost.RestoreViewportDirtyAfterFailedRedraw();
                needsFullFrame = true;
            }
            else
            {
                bool dragDirty = _dragOverlayDirty;
                bool wasThemeOrPaletteDirty = _themeDirty || _componentHost.NeedsPaletteRedraw;
                _themeDirty = false;
                _dragOverlayDirty = false;
                if (!dragDirty && !_emitter.HasThemeDependentRasterizedCanvas)
                {
                    if (_emitter.HasThemeDependentBackdropGlass)
                    {
                        _emitter.RefreshThemeResolvedBackdropColors(in _activePalette);
                        _backend.UploadThemePaletteAndReplay(in _emitter.ThemePalette, _emitter.BackdropBlurs);
                    }
                    else
                    {
                        _backend.UploadThemePalette(in _emitter.ThemePalette);
                    }

                    _componentHost.CompletePaletteOnlyRedraw();
                    if (wasThemeOrPaletteDirty)
                    {
                        _paletteOnlyRedrawCount++;
                    }

                    return true;
                }

                _ = _emitter.EmitFrame(_arena, in _activePalette, _glyphCache, _imageTable, _canvasSurfaceCache, _componentHost.CurrentFrame);
                SubmitCurrentFrame();
                _componentHost.CompletePaletteOnlyRedraw();
                if (wasThemeOrPaletteDirty)
                {
                    _paletteOnlyRedrawCount++;
                }

                return true;
            }
        }

        // Zero-relayout <GpuViewport>-only offscreen redraw fast path (0 relayouts, 0 B GC):
        if (!needsFullFrame && hasPendingViewportRedraw)
        {
            if (_componentHost.RenderDirtyGpuViewportsOnly())
            {
                _backend.ReplayLastFrame();
                return true;
            }

            _componentHost.RestoreViewportDirtyAfterFailedRedraw();
            needsFullFrame = true;
        }

        // A non-dirty WantsAnimationTick viewport tick needs 0 relayouts and 0 GPU submits.
        if (!needsFullFrame)
        {
            return false;
        }

        _forceRelayout = false;
        _themeDirty = false;
        _dragOverlayDirty = false;
        bool resizedBeforePass = _resizedThisFrame;

        ExecuteRenderAndLayoutPass();

        // Bounded pre-present settle loop (up to 2 passes, matching FrameLoopController.Settle.cs)
        // covering initial layout settle, <Virtualize>, <ScrollView>, nested LayoutSettleWaiters,
        // and synchronous/warm Percent/Auto <Image> bucket upgrades without prematurely draining
        // newly enqueued background image decodes.
        const int MaxSettlePasses = 2;
        for (int settle = 0; settle < MaxSettlePasses; settle++)
        {
            bool hadPendingPostLayout = _componentHost.ImageSlots.HasPendingPostLayoutBucket;
            bool allowSettlePass =
                (!_hasRenderedInitialFrame && NeedsInitialLayoutSettle()) ||
                HasPendingPostLayoutSettle() ||
                (resizedBeforePass && _componentHost.HasPendingLayoutSettleWaiters);
            _componentHost.SyncPostLayoutMetrics(_arena);
            _ = _interaction.ReconcileAfterRender(_arena, _componentHost);

            bool shouldSettle =
                allowSettlePass &&
                ((_componentHost.HasDirtyComponents && (_images.SynchronousMode || !_images.HasPendingCompletions)) ||
                 (hadPendingPostLayout && _images.SynchronousMode));
            if (!shouldSettle)
            {
                break;
            }

            ExecuteRenderAndLayoutPass();
            if (settle == MaxSettlePasses - 1)
            {
                _componentHost.SyncPostLayoutMetrics(_arena);
                _ = _interaction.ReconcileAfterRender(_arena, _componentHost);
            }
        }

        if (_componentHost.HasGpuViewports)
        {
            _componentHost.PrepareGpuViewports(_arena);
        }

        _hasRenderedInitialFrame = true;

        uint frame = _componentHost.CurrentFrame;
        _ = _emitter.EmitFrame(_arena, in _activePalette, _glyphCache, _imageTable, _canvasSurfaceCache, frame);
        SubmitCurrentFrame();
        StyleInvalidationWorkPlan consumed = _componentHost.ConsumeStyleInvalidationWork();
        _componentHost.RecordLayoutSolve(textRemeasured: consumed.RequiresTextRemeasure);
        _componentHost.RecordPaintPass();
        _ = _canvasSurfaceCache.PruneUnvisited(frame);

        SyncImeOverlay();
        SyncGestureTimerSchedule();

        if (_images.DrainEvictionsOnUiThread(_componentHost) > 0)
        {
            _forceRelayout = true;
            NotifyWakeup();
        }

        return true;
    }

    private bool NeedsInitialLayoutSettle() =>
        _arena.HasOverlays ||
        _componentHost.ScrollStates.HasAnySlots ||
        _componentHost.VirtualizeStates.HasAnySlots ||
        _componentHost.ImageSlots.HasAnySlots ||
        _componentHost.VideoSlots.HasAnySlots ||
        _componentHost.HasPendingLayoutSettleWaiters;

    private bool HasPendingPostLayoutSettle() =>
        _componentHost.ScrollStates.HasPendingPostLayoutSettle ||
        _componentHost.VirtualizeStates.HasPendingEnsureVisible ||
        _componentHost.ImageSlots.HasPendingPostLayoutBucket ||
        _componentHost.HasUnsettledLayoutWaiters;

    private void ExecuteRenderAndLayoutPass()
    {
        _componentHost.BeginRenderFrame();
        uint frame = _componentHost.CurrentFrame;
        _textMeasure.SetCurrentFrame(frame);
        _imageTable.SetCurrentFrame(frame);

        InteractionSnapshot snapshot = _interaction.Snapshot;
        SafeAreaInsets zeroSafe = SafeAreaInsets.Zero;
        FrameBuilder builder = _arena.BeginFrame(
            _logicalWidth,
            _logicalHeight,
            _dpiScale,
            in snapshot,
            _componentHost,
            in zeroSafe);

        INavigator? rootNav = _navigationController;
        CascadingValueScope<INavigator> rootNavScope = rootNav is not null
            ? _componentHost.PushCascadingValue(
                ComponentId.None,
                0u,
                3u,
                in rootNav,
                name: null,
                isFixed: true)
            : default;

        try
        {
            _componentHost.RenderRoot(ref builder, _componentHost.RootId);
        }
        finally
        {
            rootNavScope.Dispose();
        }

        _componentHost.PruneUnvisitedChildren();

        _layout.ComputeLayout(_arena, _glyphCache, _textMeasure, _imageTable, frame);
        _componentHost.ApplyPostLayoutFlip(_arena, hasFreshLayout: true, snapToLayout: _resizedThisFrame);
        _resizedThisFrame = false;
        _layoutPassCount++;
    }

    private void OnNavigationChanged()
    {
        if (!_disposed)
        {
            _forceRelayout = true;
            NotifyWakeup();
        }
    }

    private void OnAsyncImageStateChanged()
    {
        if (!_disposed)
        {
            Volatile.Write(ref _hasPendingGpuUploads, 1);
            NotifyWakeup();
        }
    }

    private bool SyncEffectiveCapabilities()
    {
        RenderCapabilities effective = _requestedCapabilities;
        if (!_backend.SupportsCompute)
        {
            effective &= ~RenderCapabilities.ComputeShaders;
        }

        bool changed = effective != _activeCapabilities;
        _activeCapabilities = effective;
        _viewportBackend.ComputeCapabilityEnabled = (effective & RenderCapabilities.ComputeShaders) != 0;
        _arena.SetRenderCapabilities(effective);
        return changed;
    }

    private void SubmitCurrentFrame()
    {
        if (_emitter.UsesExtendedFrame)
        {
            _backend.SubmitExtendedFrame(
                in _emitter.Viewport,
                in _emitter.ThemePalette,
                in _emitter.FrameExtras,
                in _emitter.CanvasClips,
                _emitter.Instances,
                _emitter.FxInstances,
                _emitter.LightScenes,
                _emitter.BackdropBlurs,
                _emitter.RenderCommands);
        }
        else
        {
            _backend.SubmitFrame(
                in _emitter.Viewport,
                in _emitter.ThemePalette,
                in _emitter.FrameExtras,
                in _emitter.CanvasClips,
                _emitter.Instances,
                _emitter.DrawBatches);
        }
    }

    private void NotifyWakeup()
    {
        if (!_disposed && !_isHidden && !_isDeviceLost)
        {
            _wakeupCallback?.Invoke();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _appearanceService?.MarkDisposed();
        if (_navigationController is not null && _navigationObserver is not null)
        {
            _navigationController.Unsubscribe(_navigationObserver);
        }

        _interaction.SetDiscardImeHandler(null);
        _componentHost.TextInputStates.SetExternalImeResetHandler(null);
        _images.SetTrimGpuCacheHandler(null);
        _backend.SetLifecycleCallbacks(null, null, null);
        _imageTable.SetAsyncStateChangedCallback(null);
        RaviaHotReloadRegistry.Unregister(_componentHost);
        _componentHost.SetCrossThreadWakeup(null);
        _componentHost.Clear();
        _componentHost.AttachViewportManager(null);
        _emitter.SetViewportBackend(null);
        _viewportManager.Dispose();
        _images.Dispose();
        _imageTable.DrainStagedBitmapReleasesOnUiThread();
        _canvasSurfaceCache.Clear();
        _glyphCache.Clear();
        _arena.Dispose();
        _backend.Dispose();
    }
}
