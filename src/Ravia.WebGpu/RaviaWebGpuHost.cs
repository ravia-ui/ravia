using Ravia.Bridge;

namespace Ravia.WebGpu;

/// <summary>
/// Demand-driven, zero-GC WebGPU <c>&lt;canvas&gt;</c> host rendering identical portable <c>.ravia</c>
/// components through Ravia's native <see cref="FrameArena"/>, <see cref="WebGpuFlexLayout"/>,
/// <see cref="WebGpuInstanceEmitter"/>, and <see cref="IWebGpuBackend"/> at 0% idle CPU.
/// </summary>
public sealed class RaviaWebGpuHost : IDisposable
{
    private readonly IWebGpuBackend _backend;
    private readonly ComponentHost _componentHost;
    private readonly FrameArena _arena;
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
    private bool _disposed;
    private int _layoutPassCount;
    private InteractionSnapshot _interaction;
    private Action? _wakeupCallback;

    /// <summary>Creates a new <see cref="RaviaWebGpuHost"/>.</summary>
    public RaviaWebGpuHost(
        IWebGpuBackend backend,
        IRaviaBridge? bridge = null,
        IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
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

        RaviaHotReloadRegistry.Register(_componentHost, NotifyWakeup);
        _componentHost.SetCrossThreadWakeup(NotifyWakeup);
    }

    /// <summary>Underlying <see cref="ComponentHost"/>.</summary>
    public ComponentHost Components => _componentHost;

    /// <summary>Underlying 4 MB ping-pong <see cref="FrameArena"/>.</summary>
    public FrameArena Arena => _arena;

    /// <summary>WebGPU primitive emitter inspecting emitted instances and uniforms.</summary>
    public WebGpuInstanceEmitter Emitter => _emitter;

    /// <summary>Target WebGPU backend.</summary>
    public IWebGpuBackend Backend => _backend;

    /// <summary>Cumulative count of Flexbox layout passes executed (verifies O(1) theme swaps trigger 0 relayouts).</summary>
    public int LayoutPassCount => _layoutPassCount;

    /// <summary>True when a dirty component, resize, Hot Reload, animation, or theme swap requires work.</summary>
    public bool NeedsFrame =>
        !_disposed &&
        _hasMountedRoot &&
        (_forceRelayout || _themeDirty || _componentHost.HasDirtyComponents || _componentHost.Animations.HasActiveAnimations);

    /// <summary>Binds an optional wakeup callback signaled on Hot Reload or cross-thread invalidations.</summary>
    public void SetWakeupCallback(Action? wakeup) => _wakeupCallback = wakeup;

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

        bool needsFullFrame = _forceRelayout || _componentHost.HasDirtyComponents || _componentHost.Animations.HasActiveAnimations;

        // O(1) theme-only fast path: upload ThemePaletteUniform with 0 relayouts!
        if (!needsFullFrame && _themeDirty)
        {
            _themeDirty = false;
            _backend.UploadThemePalette(in _emitter.ThemePalette);
            return true;
        }

        _forceRelayout = false;
        _themeDirty = false;

        _componentHost.BeginRenderFrame();
        SafeAreaInsets zeroSafe = SafeAreaInsets.Zero;
        FrameBuilder builder = _arena.BeginFrame(
            _logicalWidth,
            _logicalHeight,
            _dpiScale,
            in _interaction,
            _componentHost,
            in zeroSafe);

        _componentHost.RenderRoot(ref builder, _componentHost.RootId);
        _componentHost.PruneUnvisitedChildren();

        _layout.ComputeLayout(_arena);
        _layoutPassCount++;

        _ = _emitter.EmitFrame(_arena, in _activePalette);
        _backend.SubmitFrame(
            in _emitter.Viewport,
            in _emitter.ThemePalette,
            in _emitter.FrameExtras,
            in _emitter.CanvasClips,
            _emitter.Instances);
        return true;
    }

    /// <summary>
    /// Hit-tests the laid-out <see cref="FrameArena"/> at logical coordinates (<paramref name="logicalX"/>,
    /// <paramref name="logicalY"/>) — checking Pass-2 overlays first, then Pass-1 nodes in reverse paint order —
    /// and dispatches <see cref="UiEventKind.Click"/> with 0 B GC.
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

        // Collect visible hoisted OverlayPortal roots (skipping DisplayNone subtrees).
        int overlayCount = 0;
        CollectVisibleOverlays(nodes, count, rootIdx, ref overlayCount);

        // Pass 2: Test hoisted OverlayPortal subtrees first in reverse paint order (topmost overlay wins).
        for (int i = overlayCount - 1; i >= 0; i--)
        {
            if (HitTestSubtree(
                nodes,
                boxes,
                count,
                _hitOverlayRoots[i],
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

        // Pass 1: Test normal tree in reverse paint order (skipping DisplayNone and OverlayPortal subtrees).
        if (HitTestSubtree(
            nodes,
            boxes,
            count,
            rootIdx,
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
        int count,
        uint nodeIdx,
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
        bool insideBox = b.Width > 0f && b.Height > 0f &&
                         logicalX >= b.X && logicalX <= b.X + b.Width &&
                         logicalY >= b.Y && logicalY <= b.Y + b.Height;

        if ((n.Style.Overflow is OverflowMode.Clip or OverflowMode.Scroll) && !insideBox)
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
                count,
                _hitSiblingScratch[start + i],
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
        RaviaHotReloadRegistry.Unregister(_componentHost);
        _componentHost.SetCrossThreadWakeup(null);
        _componentHost.Clear();
        _arena.Dispose();
        _backend.Dispose();
    }
}
