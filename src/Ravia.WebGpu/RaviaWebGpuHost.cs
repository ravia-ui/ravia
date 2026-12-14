using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.WebGpu;

/// <summary>
/// Demand-driven, zero-GC WebGPU <c>&lt;canvas&gt;</c> host rendering identical portable <c>.ravia</c>
/// components through Ravia's native <see cref="FrameArena"/>, <see cref="WebGpuGlyphCache"/>,
/// <see cref="WebGpuImageTable"/>, <see cref="WebGpuFlexLayout"/>, <see cref="WebGpuInstanceEmitter"/>,
/// and <see cref="IWebGpuBackend"/> at 0% idle CPU.
/// </summary>
public sealed class RaviaWebGpuHost : IDisposable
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
    private readonly ImageCacheManager _images;
    private readonly ComponentHost _componentHost;
    private readonly FrameArena _arena;
    private readonly NavigationController? _navigationController;
    private readonly WebGpuNavigationObserver? _navigationObserver;
    private readonly WebGpuFlexLayout _layout = new();
    private readonly WebGpuInstanceEmitter _emitter = new();
    private uint[] _hitOverlayRoots = new uint[64];
    private uint[] _hitSiblingScratch = new uint[256];

    private ThemePalette _activePalette = ThemePalettes.Dark;
    private float _logicalWidth = 960f;
    private float _logicalHeight = 640f;
    private float _dpiScale = 1f;
    private bool _hasMountedRoot;
    private bool _forceRelayout;
    private bool _themeDirty;
    private int _hasPendingGpuUploads;
    private bool _disposed;
    private int _layoutPassCount;
    private InteractionSnapshot _interaction;
    private Action? _wakeupCallback;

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
        _componentHost = new ComponentHost();
        _arena = new FrameArena();
        _arena.SetActivePalette(in _activePalette);

        if (bridge is not null)
        {
            _componentHost.AttachBridge(bridge);
        }

        if (services is not null)
        {
            _componentHost.ConfigureServices(services);
        }

        _componentHost.AttachPlatformServices(_textMeasure, clipboard: null, _images);
        _imageTable.SetAsyncStateChangedCallback(OnAsyncImageStateChanged);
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

    /// <summary>WebGPU primitive emitter inspecting emitted instances, uniforms, and draw batches.</summary>
    public WebGpuInstanceEmitter Emitter => _emitter;

    /// <summary>Target WebGPU backend.</summary>
    public IWebGpuBackend Backend => _backend;

    /// <summary>Glyph, color-emoji, and monochrome icon shelf cache.</summary>
    public WebGpuGlyphCache GlyphCache => _glyphCache;

    /// <summary>Generational WebGPU image residency table (<see cref="IImageDecoderBackend"/>).</summary>
    public WebGpuImageTable Images => _imageTable;

    /// <summary>Bounded <see cref="ImageCacheManager"/> attached to this host.</summary>
    public ImageCacheManager ImageCache => _images;

    /// <summary>Active glyph/emoji/image atlas bounds.</summary>
    public WebGpuAtlasOptions AtlasOptions => _atlasOptions;

    /// <summary>Cumulative count of layout passes executed (verifies O(1) theme swaps trigger 0 relayouts).</summary>
    public int LayoutPassCount => _layoutPassCount;

    /// <summary>
    /// True when a dirty component, resize, Hot Reload, animation, theme swap, or completed
    /// async image upload requires work. Returns <c>false</c> when idle (0% idle CPU).
    /// </summary>
    public bool NeedsFrame =>
        !_disposed &&
        _hasMountedRoot &&
        (_forceRelayout ||
         _themeDirty ||
         Volatile.Read(ref _hasPendingGpuUploads) != 0 ||
         _componentHost.HasDirtyComponents ||
         _componentHost.Animations.HasActiveAnimations ||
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
    /// high contrast, and OS text scale) across both <see cref="Components"/> and <see cref="Arena"/>,
    /// scheduling a demand-driven relayout when any field changes.
    /// </summary>
    public bool SetAccessibilityPreferences(in AccessibilityPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool changed = _componentHost.SetAccessibilityPreferences(in preferences);
        _arena.SetAccessibilityPreferences(in preferences);
        if (changed)
        {
            _forceRelayout = true;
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
        if (ok && _hasMountedRoot)
        {
            _forceRelayout = true;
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
    /// <see cref="ThemePaletteUniform"/> (<c>@group(0) @binding(1)</c>) with 0 relayouts and 0 B GC.
    /// </summary>
    public void SetThemePalette(in ThemePalette palette)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _activePalette = palette;
        _arena.SetActivePalette(in palette);
        _emitter.UpdateThemePalette(in palette);
        _themeDirty = true;
        NotifyWakeup();
    }

    /// <summary>
    /// Runs a demand-driven frame pass when <see cref="NeedsFrame"/> is <c>true</c>.
    /// Emits <c>0</c> GPU frames when idle (0% idle CPU, 0 B steady-state GC).
    /// </summary>
    /// <returns><c>true</c> if a GPU update was submitted; <c>false</c> when idle.</returns>
    public bool RenderFrame(float deltaTimeSeconds = 1f / 60f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NeedsFrame)
        {
            return false;
        }

        if (_componentHost.Animations.HasActiveAnimations)
        {
            _ = _componentHost.Animations.Step(deltaTimeSeconds, _componentHost);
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
            _componentHost.HasDirtyComponents ||
            _componentHost.Animations.HasActiveAnimations;

        // O(1) theme-only fast path: upload ThemePaletteUniform with 0 relayouts!
        if (!needsFullFrame && _themeDirty)
        {
            _themeDirty = false;
            _backend.UploadThemePalette(in _emitter.ThemePalette);
            return true;
        }

        _forceRelayout = false;
        _themeDirty = false;

        ExecuteRenderAndLayoutPass();

        bool hadPendingPostLayout = _componentHost.ImageSlots.HasPendingPostLayoutBucket;
        bool upgraded = _componentHost.ImageSlots.SyncFromLayoutAndReportUpgrades(
            _arena,
            _componentHost,
            _componentHost.CurrentFrame);

        // Bounded 1-pass pre-present settle when warm-cached or synchronous Percent/Auto images
        // resolved on their post-layout bucket upgrade (eliminates a 1-frame placeholder flash).
        if ((hadPendingPostLayout || upgraded) &&
            (_images.SynchronousMode || (!_images.HasPendingCompletions && _componentHost.HasDirtyComponents)))
        {
            ExecuteRenderAndLayoutPass();
            _ = _componentHost.ImageSlots.SyncFromLayoutAndReportUpgrades(
                _arena,
                _componentHost,
                _componentHost.CurrentFrame);
        }

        _ = _emitter.EmitFrame(_arena, in _activePalette, _glyphCache, _imageTable, _componentHost.CurrentFrame);
        _backend.SubmitFrame(
            in _emitter.Viewport,
            in _emitter.ThemePalette,
            in _emitter.FrameExtras,
            in _emitter.CanvasClips,
            _emitter.Instances,
            _emitter.DrawBatches);

        if (_images.DrainEvictionsOnUiThread(_componentHost) > 0)
        {
            _forceRelayout = true;
            NotifyWakeup();
        }

        return true;
    }

    private void ExecuteRenderAndLayoutPass()
    {
        _componentHost.BeginRenderFrame();
        uint frame = _componentHost.CurrentFrame;
        _textMeasure.SetCurrentFrame(frame);
        _imageTable.SetCurrentFrame(frame);

        SafeAreaInsets zeroSafe = SafeAreaInsets.Zero;
        FrameBuilder builder = _arena.BeginFrame(
            _logicalWidth,
            _logicalHeight,
            _dpiScale,
            in _interaction,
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
        _componentHost.ScrollStates.SyncFromLayout(_arena, _componentHost, frame);
        _layoutPassCount++;
    }

    /// <summary>
    /// Hit-tests the laid-out <see cref="FrameArena"/> at logical coordinates (<paramref name="logicalX"/>,
    /// <paramref name="logicalY"/>) — composing hierarchical <see cref="Transform2D"/> matrices and checking
    /// Pass-2 overlays first, then Pass-1 nodes in reverse paint order — and dispatches
    /// <see cref="UiEventKind.Click"/> with 0 B GC.
    /// </summary>
    public bool DispatchPointerClick(float logicalX, float logicalY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        if (!TryHitTest(logicalX, logicalY, InteractionFlags.Clickable, out uint componentId, out uint stableKey, out ushort eventSlotId, out uint nodeIdx) ||
            eventSlotId == 0)
        {
            return false;
        }

        var ev = new UiEvent(
            kind: UiEventKind.Click,
            pointerX: logicalX,
            pointerY: logicalY,
            nodeIndex: nodeIdx,
            stableKey: stableKey);
        bool handled = _componentHost.DispatchEvent(new ComponentId(componentId), eventSlotId, in ev);
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Updates hover state at (<paramref name="logicalX"/>, <paramref name="logicalY"/>) and marks dirty only when target changes.</summary>
    public bool DispatchPointerMove(float logicalX, float logicalY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasMountedRoot || _arena.NodeCount == 0)
        {
            return false;
        }

        bool hit = TryHitTest(logicalX, logicalY, InteractionFlags.Hoverable, out uint compId, out uint stableKey, out _, out _);
        InteractionSnapshot next = hit
            ? new InteractionSnapshot(compId, stableKey, _interaction.PressedComponentId, _interaction.PressedStableKey, _interaction.FocusedComponentId, _interaction.FocusedStableKey, _interaction.IsKeyboardFocus)
            : new InteractionSnapshot(0, 0, _interaction.PressedComponentId, _interaction.PressedStableKey, _interaction.FocusedComponentId, _interaction.FocusedStableKey, _interaction.IsKeyboardFocus);

        if (next.Equals(_interaction))
        {
            return false;
        }

        _interaction = next;
        _forceRelayout = true;
        NotifyWakeup();
        return true;
    }

    /// <summary>Finds the topmost interactive node matching <paramref name="requiredFlag"/> at logical coordinates.</summary>
    public bool TryHitTest(
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlag,
        out uint componentId,
        out uint stableKey,
        out ushort eventSlotId,
        out uint nodeIndex)
    {
        ReadOnlySpan<ElementNode> nodes = _arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = _arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = _arena.ActiveVisualEffects;
        int count = Math.Min(nodes.Length, boxes.Length);
        uint rootIdx = _arena.RootNodeIndex;
        if (count == 0 || rootIdx == ElementNode.NoneIndex || rootIdx >= (uint)count)
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            nodeIndex = ElementNode.NoneIndex;
            return false;
        }

        int overlayCount = 0;
        CollectVisibleOverlays(nodes, count, rootIdx, ref overlayCount);

        Transform2D identity = Transform2D.Identity;
        for (int i = overlayCount - 1; i >= 0; i--)
        {
            if (HitTestSubtree(
                nodes,
                boxes,
                effects,
                count,
                _hitOverlayRoots[i],
                in identity,
                logicalX,
                logicalY,
                requiredFlag,
                inOverlayPass: true,
                scratchTop: 0,
                out componentId,
                out stableKey,
                out eventSlotId,
                out nodeIndex))
            {
                return true;
            }
        }

        if (HitTestSubtree(
            nodes,
            boxes,
            effects,
            count,
            rootIdx,
            in identity,
            logicalX,
            logicalY,
            requiredFlag,
            inOverlayPass: false,
            scratchTop: 0,
            out componentId,
            out stableKey,
            out eventSlotId,
            out nodeIndex))
        {
            return true;
        }

        componentId = 0u;
        stableKey = 0u;
        eventSlotId = 0;
        nodeIndex = ElementNode.NoneIndex;
        return false;
    }

    private void CollectVisibleOverlays(ReadOnlySpan<ElementNode> nodes, int count, uint nodeIdx, ref int overlayCount)
    {
        if (nodeIdx >= (uint)count)
        {
            return;
        }

        ref readonly ElementNode n = ref nodes[(int)nodeIdx];
        if ((n.Style.Flags & StyleFlags.DisplayNone) != 0)
        {
            return;
        }

        if ((n.Style.Flags & StyleFlags.OverlayPortal) != 0)
        {
            if (overlayCount == _hitOverlayRoots.Length)
            {
                Array.Resize(ref _hitOverlayRoots, _hitOverlayRoots.Length * 2);
            }

            _hitOverlayRoots[overlayCount++] = nodeIdx;
            return;
        }

        uint child = n.FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < (uint)count && guard++ < FrameArena.MaxNodes)
        {
            CollectVisibleOverlays(nodes, count, child, ref overlayCount);
            child = nodes[(int)child].NextSiblingIndex;
        }
    }

    private bool HitTestSubtree(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        int count,
        uint nodeIdx,
        in Transform2D parentTransform,
        float logicalX,
        float logicalY,
        InteractionFlags requiredFlag,
        bool inOverlayPass,
        int scratchTop,
        out uint componentId,
        out uint stableKey,
        out ushort eventSlotId,
        out uint hitNodeIndex)
    {
        if (nodeIdx >= (uint)count)
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            hitNodeIndex = ElementNode.NoneIndex;
            return false;
        }

        ref readonly ElementNode n = ref nodes[(int)nodeIdx];
        if ((n.Style.Flags & StyleFlags.DisplayNone) != 0 ||
            (!inOverlayPass && (n.Style.Flags & StyleFlags.OverlayPortal) != 0))
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            hitNodeIndex = ElementNode.NoneIndex;
            return false;
        }

        ref readonly LayoutBox b = ref boxes[(int)nodeIdx];
        Transform2D world = effects.IsEmpty
            ? parentTransform
            : parentTransform.ComposeNode(in n, in b, effects);

        float localX = 0f;
        float localY = 0f;
        bool validInv = b.Width > 0f && b.Height > 0f &&
                        world.TryInverseTransformPoint(logicalX, logicalY, out localX, out localY);
        bool insideX = validInv && localX >= b.X && localX <= b.X + b.Width;
        bool insideY = validInv && localY >= b.Y && localY <= b.Y + b.Height;
        bool insideBox = insideX && insideY;

        bool clippedX = (n.Style.EffectiveOverflowX is OverflowMode.Clip or OverflowMode.Scroll) && !insideX;
        bool clippedY = (n.Style.EffectiveOverflowY is OverflowMode.Clip or OverflowMode.Scroll) && !insideY;
        if (clippedX || clippedY)
        {
            componentId = 0u;
            stableKey = 0u;
            eventSlotId = 0;
            hitNodeIndex = ElementNode.NoneIndex;
            return false;
        }

        // Gather children into reusable scratch stack so we test them in reverse paint order (0 B GC).
        int start = scratchTop;
        int childCount = 0;
        uint child = n.FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < (uint)count && guard++ < FrameArena.MaxNodes)
        {
            int slot = start + childCount;
            if (slot == _hitSiblingScratch.Length)
            {
                Array.Resize(ref _hitSiblingScratch, _hitSiblingScratch.Length * 2);
            }

            _hitSiblingScratch[slot] = child;
            childCount++;
            child = nodes[(int)child].NextSiblingIndex;
        }

        int nextTop = start + childCount;
        for (int i = childCount - 1; i >= 0; i--)
        {
            if (HitTestSubtree(
                nodes,
                boxes,
                effects,
                count,
                _hitSiblingScratch[start + i],
                in world,
                logicalX,
                logicalY,
                requiredFlag,
                inOverlayPass,
                nextTop,
                out componentId,
                out stableKey,
                out eventSlotId,
                out hitNodeIndex))
            {
                return true;
            }
        }

        if (insideBox && (n.InteractionFlags & requiredFlag) != 0 &&
            (requiredFlag == InteractionFlags.Hoverable || n.EventSlotId != 0))
        {
            componentId = n.ComponentId;
            stableKey = n.StableKey;
            eventSlotId = n.EventSlotId;
            hitNodeIndex = nodeIdx;
            return true;
        }

        componentId = 0u;
        stableKey = 0u;
        eventSlotId = 0;
        hitNodeIndex = ElementNode.NoneIndex;
        return false;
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

    private void NotifyWakeup()
    {
        if (!_disposed)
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
        if (_navigationController is not null && _navigationObserver is not null)
        {
            _navigationController.Unsubscribe(_navigationObserver);
        }

        _imageTable.SetAsyncStateChangedCallback(null);
        RaviaHotReloadRegistry.Unregister(_componentHost);
        _componentHost.SetCrossThreadWakeup(null);
        _componentHost.Clear();
        _images.Dispose();
        _imageTable.DrainStagedBitmapReleasesOnUiThread();
        _glyphCache.Clear();
        _arena.Dispose();
        _backend.Dispose();
    }
}
