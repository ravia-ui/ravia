using System.Text;
using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web.Bridges;

namespace Ravia.Web;

/// <summary>
/// Demand-driven, zero-GC semantic HTML host running portable <c>.ravia</c> components over
/// <see cref="IRaviaWebDomBackend"/> (browser <c>[JSImport]</c> <c>MemoryView</c> or headless
/// <see cref="InMemoryWebDomBackend"/>) with 0% idle CPU, <see cref="TextInputStateTable"/>
/// <c>@bind-Value</c> sync, reflection-free typed component adapters, <see cref="RaviaHotReloadRegistry"/>
/// lifecycle cleanup, and <c>bfcache</c>-safe <see cref="BeforeUnloadGuardBridge"/> integration.
/// </summary>
public sealed class RaviaWebHost : IDisposable
{
    private interface IAdapterSlot
    {
        bool TryInvoke(RaviaComponent component, scoped ref WebTreeBuilder b, ComponentId selfId);
    }

    private sealed class TypedAdapterSlot<TComponent> : IAdapterSlot
        where TComponent : RaviaComponent
    {
        private readonly WebComponentAdapter<TComponent> _adapter;

        public TypedAdapterSlot(WebComponentAdapter<TComponent> adapter) => _adapter = adapter;

        public bool TryInvoke(RaviaComponent component, scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            if (component is TComponent typed)
            {
                _adapter(typed, ref b, selfId);
                return true;
            }

            return false;
        }
    }

    private readonly IRaviaWebDomBackend _backend;
    private readonly ComponentHost _componentHost;
    private readonly FrameArena _scratchArena;
    private readonly WebNodeTree _treeA = new();
    private readonly WebNodeTree _treeB = new();
    private readonly WebFragmentTable _fragments = new();
    private readonly WebTreeDiffer _differ = new();
    private readonly Dictionary<Type, IAdapterSlot> _adapters = new();
    private readonly NavigationController? _navigationController;
    private readonly BeforeUnloadGuardBridge? _beforeUnloadGuard;

    private WebNodeTree _previousTree;
    private WebNodeTree _currentTree;
    private bool _hasMountedRoot;
    private bool _isDarkTheme = true;
    private bool _themeDirty;
    private bool _forceNextFrame;
    private bool _disposed;
    private Action? _wakeupCallback;
    private byte[] _inputSyncScratch = new byte[512];

    /// <summary>Creates a new <see cref="RaviaWebHost"/>.</summary>
    /// <param name="backend">Target DOM backend (<see cref="BrowserWebDomBackend"/> or <see cref="InMemoryWebDomBackend"/>).</param>
    /// <param name="bridge">Optional <see cref="IRaviaBridge"/> providing browser and core OS services.</param>
    /// <param name="navigationController">Optional <see cref="NavigationController"/> synced to <see cref="BeforeUnloadGuardBridge"/>.</param>
    /// <param name="services">Optional DI <see cref="IServiceProvider"/> exposed to <c>@inject</c> components.</param>
    public RaviaWebHost(
        IRaviaWebDomBackend backend,
        IRaviaBridge? bridge = null,
        NavigationController? navigationController = null,
        IServiceProvider? services = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _componentHost = new ComponentHost();
        _scratchArena = new FrameArena();
        _navigationController = navigationController;

        if (bridge is not null)
        {
            _componentHost.AttachBridge(bridge);
            if (bridge.TryGetService<BeforeUnloadGuardBridge>(out BeforeUnloadGuardBridge? guardBridge))
            {
                _beforeUnloadGuard = guardBridge;
            }
        }

        if (services is not null)
        {
            _componentHost.ConfigureServices(services);
        }

        _previousTree = _treeA;
        _currentTree = _treeB;

        RaviaHotReloadRegistry.Register(_componentHost, NotifyWakeup);
        _componentHost.SetCrossThreadWakeup(NotifyWakeup);
    }

    /// <summary>Underlying <see cref="ComponentHost"/> managing component lifetimes and state.</summary>
    public ComponentHost Components => _componentHost;

    /// <summary>Target DOM transport backend.</summary>
    public IRaviaWebDomBackend Backend => _backend;

    /// <summary>True when at least one dirty component, pending external update, or theme toggle requires a render pass.</summary>
    public bool NeedsFrame =>
        !_disposed &&
        _hasMountedRoot &&
        (_forceNextFrame || _themeDirty || _componentHost.HasDirtyComponents || _componentHost.Animations.HasActiveAnimations);

    /// <summary>True when Dark theme CSS custom properties are active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    /// <summary>Optional wakeup callback signaled when Hot Reload or cross-thread dirtying requests a frame.</summary>
    public void SetWakeupCallback(Action? wakeup) => _wakeupCallback = wakeup;

    /// <summary>Registers a zero-reflection typed adapter for non-web-compiled components (e.g., <c>Video</c>, <c>MapView</c>).</summary>
    public void RegisterAdapter<TComponent>(WebComponentAdapter<TComponent> adapter)
        where TComponent : RaviaComponent
    {
        ArgumentNullException.ThrowIfNull(adapter);
        _adapters[typeof(TComponent)] = new TypedAdapterSlot<TComponent>(adapter);
    }

    /// <summary>Mounts a new root component of type <typeparamref name="TRoot"/> into <paramref name="rootElementId"/>.</summary>
    public ComponentId MountRoot<TRoot>(string rootElementId = "app")
        where TRoot : RaviaComponent, new()
    {
        return MountRoot(new TRoot(), rootElementId);
    }

    /// <summary>Mounts <paramref name="root"/> into <paramref name="rootElementId"/> and renders the initial frame.</summary>
    public ComponentId MountRoot(RaviaComponent root, string rootElementId = "app")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(root);

        _backend.MountRootElement(rootElementId);
        ComponentId id = _componentHost.MountRoot(root);
        _hasMountedRoot = true;
        _forceNextFrame = true;
        _ = RenderFrame();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return id;
    }

    /// <summary>Swaps the root CSS theme (<c>data-ravia-theme="light"|"dark"</c>) in O(1) without relayout.</summary>
    public void SetDarkTheme(bool isDark)
    {
        if (_isDarkTheme == isDark)
        {
            return;
        }

        _isDarkTheme = isDark;
        _themeDirty = true;
        NotifyWakeup();
    }

    /// <summary>
    /// Runs a single demand-driven render pass if <see cref="NeedsFrame"/> is <c>true</c>.
    /// Steps active spring animations by <paramref name="deltaTimeSeconds"/> so springs converge and
    /// <see cref="NeedsFrame"/> returns to <c>false</c> (0% idle CPU, 0 B steady-state GC).
    /// </summary>
    /// <param name="deltaTimeSeconds">Elapsed frame delta in seconds (default <c>1/60s</c>).</param>
    /// <returns>The number of binary DOM patches dispatched (0 when idle).</returns>
    public int RenderFrame(float deltaTimeSeconds = 1f / 60f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NeedsFrame)
        {
            return 0;
        }

        int totalPatches = 0;

        if (_themeDirty)
        {
            _themeDirty = false;
            ReadOnlySpan<byte> themeCmd = _differ.EncodeThemePatch(_isDarkTheme);
            _backend.ApplyBinaryPatches(themeCmd);
            totalPatches++;
        }

        if (_componentHost.Animations.HasActiveAnimations)
        {
            _ = _componentHost.Animations.Step(deltaTimeSeconds, _componentHost);
        }

        if (!_forceNextFrame && !_componentHost.HasDirtyComponents && !_componentHost.Animations.HasActiveAnimations)
        {
            SyncBeforeUnloadGuard();
            return totalPatches;
        }

        _forceNextFrame = false;
        _componentHost.BeginRenderFrame();

        LayoutBox viewport = _backend.GetViewportBounds();
        InteractionSnapshot emptyInteraction = default;
        SafeAreaInsets zeroSafeArea = SafeAreaInsets.Zero;
        FrameBuilder scratchBuilder = _scratchArena.BeginFrame(viewport.Width, viewport.Height, 1f, in emptyInteraction, _componentHost, in zeroSafeArea);

        // Wrap scratchBuilder in a synthetic root box so _depth >= 1 for multiple Tier-3 fallback components
        // and multi-root fallback RenderFragments without hitting FrameBuilder's single-root guard.
        _ = scratchBuilder.OpenBox(Style.Default);

        _currentTree.Reset();
        _fragments.Reset();

        RaviaComponent rootInstance = _componentHost.BeginCustomRenderRoot(
            _componentHost.RootId,
            ref scratchBuilder,
            out ComponentHost.CustomRenderRootScope rootScope);
        try
        {
            var webBuilder = new WebTreeBuilder(this, _componentHost, _currentTree, _fragments, scratchBuilder, viewport);
            if (rootInstance is IRaviaWebRenderable webRenderable)
            {
                webRenderable.RenderWeb(ref webBuilder, _componentHost.RootId);
            }
            else if (!TryInvokeAdapter(rootInstance, ref webBuilder, _componentHost.RootId))
            {
                uint start = scratchBuilder.NodeCount;
                rootInstance.Render(ref scratchBuilder, _componentHost.RootId);
                if (scratchBuilder.NodeCount > start)
                {
                    WebFrameArenaTranslator.TranslateRange(_scratchArena, start, scratchBuilder.NodeCount, ref webBuilder);
                }
            }
        }
        finally
        {
            _componentHost.EndCustomRenderRoot(ref rootScope);
            scratchBuilder.CloseBox();
        }

        _componentHost.PruneUnvisitedChildren();

        int diffPatches = _differ.Diff(_previousTree, _currentTree);
        if (diffPatches > 0)
        {
            _backend.ApplyBinaryPatches(_differ.CommandBuffer);
            totalPatches += diffPatches;
        }

        // Ping-pong swap trees (0 B GC).
        (_previousTree, _currentTree) = (_currentTree, _previousTree);

        SyncBeforeUnloadGuard();
        return totalPatches;
    }

    /// <summary>
    /// Dispatches a DOM event (click, keydown, etc.) directly into the owning <see cref="RaviaComponent"/>.
    /// </summary>
    public bool DispatchWebEvent(in WebInputEvent e)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var uiEvent = new UiEvent(
            kind: e.Kind,
            pointerX: e.PointerX,
            pointerY: e.PointerY,
            keyCode: e.KeyCode,
            modifiers: e.Modifiers,
            stableKey: e.StableKey);
        bool handled = _componentHost.DispatchEvent(new ComponentId(e.ComponentId), e.EventSlotId, in uiEvent);
        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>
    /// Synchronizes DOM <c>&lt;input&gt;</c> / <c>&lt;textarea&gt;</c> UTF-8 bytes into
    /// <see cref="ComponentHost.TextInputStates"/> before dispatching <see cref="UiEventKind.Input"/>
    /// or <see cref="UiEventKind.Change"/> so generated <c>@bind-Value</c> (<c>GetInputText(in e)</c>)
    /// reads the exact updated value with zero intermediate allocations.
    /// </summary>
    public bool DispatchTextInputEvent(
        uint componentIdValue,
        uint stableKey,
        ushort eventSlotId,
        ReadOnlySpan<byte> utf8Text,
        UiEventKind kind = UiEventKind.Input)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var compId = new ComponentId(componentIdValue);
        _ = _componentHost.TextInputStates.SetTextUtf8(compId, stableKey, utf8Text, _componentHost);
        var uiEvent = new UiEvent(kind: kind, stableKey: stableKey);
        bool handled = _componentHost.DispatchEvent(compId, eventSlotId, in uiEvent);
        SyncBeforeUnloadGuard();
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return handled;
    }

    /// <summary>Convenience overload syncing a UTF-16 string input value into <see cref="TextInputStateTable"/> before dispatch.</summary>
    public bool DispatchTextInputEvent(
        uint componentIdValue,
        uint stableKey,
        ushort eventSlotId,
        string text,
        UiEventKind kind = UiEventKind.Input)
    {
        ArgumentNullException.ThrowIfNull(text);
        int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (_inputSyncScratch.Length < maxBytes)
        {
            _inputSyncScratch = new byte[Math.Max(maxBytes, _inputSyncScratch.Length * 2)];
        }

        int written = Encoding.UTF8.GetBytes(text.AsSpan(), _inputSyncScratch);
        return DispatchTextInputEvent(componentIdValue, stableKey, eventSlotId, _inputSyncScratch.AsSpan(0, written), kind);
    }

    /// <summary>Forces a synchronization of <see cref="BeforeUnloadGuardBridge"/> against active navigation and root guards.</summary>
    public void SyncBeforeUnloadGuard()
    {
        if (_beforeUnloadGuard is null)
        {
            return;
        }

        RaviaComponent? root = null;
        if (_hasMountedRoot)
        {
            _ = _componentHost.TryGetRootComponent(out root);
        }

        _beforeUnloadGuard.Sync(_navigationController, root);
    }

    internal bool TryInvokeAdapter(RaviaComponent component, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (_adapters.Count == 0)
        {
            return false;
        }

        if (_adapters.TryGetValue(component.GetType(), out IAdapterSlot? slot))
        {
            return slot.TryInvoke(component, ref b, selfId);
        }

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
        _scratchArena.Dispose();
        _backend.Dispose();
    }
}
