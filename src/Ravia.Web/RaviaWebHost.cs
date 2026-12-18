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
public sealed partial class RaviaWebHost : IDisposable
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

    private sealed class WebNavigationObserver : IRaviaObserver
    {
        private readonly RaviaWebHost _owner;

        public WebNavigationObserver(RaviaWebHost owner) => _owner = owner;

        public void OnObservableChanged() => _owner.OnObservedNavigatorChanged();
    }

    private struct ObservedNavigatorEntry
    {
        public IRaviaObservable Observable;
        public ShellNavigationController? Shell;
        public NavigationController? Controller;
    }

    private struct RenderedLinkNavigatorEntry
    {
        public uint ComponentId;
        public ShellNavigationController? Shell;
        public INavigator? Navigator;
    }

    internal struct WebScrollSlotRecord
    {
        public bool Active;
        public uint ComponentId;
        public uint StableKey;
        public int ScrollSlotIndex;
        public uint ViewportNodeIndex;
        public uint ContentNodeIndex;
        public int WebNodeIndex;
        public float ViewportWidth;
        public float ViewportHeight;
        public float ContentWidth;
        public float ContentHeight;
        public float OffsetX;
        public float OffsetY;
        public bool HasDomMeasurement;
        public uint VisitedFrame;
    }

    private struct ActiveWebDragBox
    {
        public bool Active;
        public uint ComponentId;
        public uint StableKey;
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    private readonly IRaviaWebDomBackend _backend;
    private readonly ComponentHost _componentHost;
    private readonly FrameArena _scratchArena;
    private readonly WebNodeTree _treeA = new();
    private readonly WebNodeTree _treeB = new();
    private readonly WebFragmentTable _fragments = new();
    private readonly WebTreeDiffer _differ = new();
    private readonly WebCanvas2DEncoder _canvasEncoder = new();
    private readonly Dictionary<Type, IAdapterSlot> _adapters = new();
    private readonly NavigationController? _navigationController;
    private readonly BeforeUnloadGuardBridge? _beforeUnloadGuard;
    private readonly IBrowserHistory? _browserHistory;
    private readonly WebNavigationObserver _navigationObserver;

    private ObservedNavigatorEntry[] _observedNavigators = new ObservedNavigatorEntry[4];
    private int _observedNavigatorCount;
    private RenderedLinkNavigatorEntry[] _renderedLinkNavigators = new RenderedLinkNavigatorEntry[16];
    private int _renderedLinkNavigatorCount;
    private WebNodeTree _previousTree;
    private WebNodeTree _currentTree;
    private WebScrollSlotRecord[] _webScrollSlots = new WebScrollSlotRecord[16];
    private int _webScrollSlotCount;
    private ActiveWebDragBox _activeWebDragSource;
    private ActiveWebDragBox _activeWebDropTarget;
    private WebViewportSnapshot _viewportSnapshot = WebViewportSnapshot.Default;
    private ViewportInfo _lastViewportInfo = WebViewportSnapshot.Default.ToViewportInfo();
    private uint _lastBreakpointEpochMask = ViewportInfo.ComputeBreakpointEpochMask(
        WebViewportSnapshot.Default.LogicalWidth,
        WebViewportSnapshot.Default.LogicalHeight);
    private bool _hasExplicitViewportUpdate;
    private bool _frameReadRawViewportSize;
    private AccessibilityPreferences _environmentPrefs = AccessibilityPreferences.Default;
    private ThemeFollowMode _themeFollowMode = ThemeFollowMode.System;
    private bool _hasManualThemeOverride;
    private bool _envPrefsDirty;
    private bool _hasMountedRoot;
    private bool _isDarkTheme = true;
    private bool _themeDirty;
    private bool _hasThemeDependentCanvas;
    private bool _forceNextFrame;
    private bool _disposed;
    private bool _inPopStateSync;
    private bool _inLinkClickDispatch;
    private string? _pendingAsyncHistoryReplacePath;
    private string? _lastSyncedHistoryUrl;
    private long _appliedCssRegVersion = -1;
    private long _appliedHotReloadCount = -1;
    private string _lastAppliedCss = string.Empty;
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
        _navigationObserver = new WebNavigationObserver(this);

        if (bridge is not null)
        {
            _componentHost.AttachBridge(bridge);
            if (bridge.TryGetService<BeforeUnloadGuardBridge>(out BeforeUnloadGuardBridge? guardBridge))
            {
                _beforeUnloadGuard = guardBridge;
            }

            if (bridge.TryGetService<IBrowserHistory>(out IBrowserHistory? history))
            {
                _browserHistory = history;
                _browserHistory.LocationChanged += OnBrowserLocationChanged;
                _lastSyncedHistoryUrl = _browserHistory.CurrentUrl;
            }
        }

        if (_navigationController is not null)
        {
            EnsureObservingNavigator(_navigationController, shell: null, _navigationController);
            if (!string.IsNullOrEmpty(_navigationController.CurrentPath))
            {
                _lastSyncedHistoryUrl = _navigationController.CurrentPath;
            }
        }

        if (services is not null)
        {
            _componentHost.ConfigureServices(services);
        }

        _previousTree = _treeA;
        _currentTree = _treeB;

        RegisterAdapter<Link>(WebLinkAdapters.RenderLink);
        RegisterAdapter<NavLink>(WebLinkAdapters.RenderNavLink);

        RaviaHotReloadRegistry.Register(_componentHost, NotifyWakeup);
        _componentHost.SetCrossThreadWakeup(NotifyWakeup);
    }

    /// <summary>Underlying <see cref="ComponentHost"/> managing component lifetimes and state.</summary>
    public ComponentHost Components => _componentHost;

    /// <summary>Target DOM transport backend.</summary>
    public IRaviaWebDomBackend Backend => _backend;

    /// <summary>True when at least one dirty component, pending external update, CSS registry update, or theme/media toggle requires a render pass.</summary>
    public bool NeedsFrame =>
        !_disposed &&
        _hasMountedRoot &&
        (_forceNextFrame ||
         _themeDirty ||
         _envPrefsDirty ||
         _appliedCssRegVersion != RaviaWebCssRegistry.RegistrationVersion ||
         _appliedHotReloadCount != RaviaHotReloadRegistry.UpdateCount ||
         _componentHost.HasDirtyComponents ||
         _componentHost.Animations.HasActiveAnimations);

    internal NavigationController? NavigationController => _navigationController;

    internal IBrowserHistory? BrowserHistory => _browserHistory;

    /// <summary>True when Dark theme CSS custom properties are active.</summary>
    public bool IsDarkTheme => _isDarkTheme;

    internal WebCanvas2DEncoder CanvasEncoder => _canvasEncoder;

    internal void MarkFrameHasThemeDependentCanvas() => _hasThemeDependentCanvas = true;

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
        if (!_hasExplicitViewportUpdate)
        {
            _viewportSnapshot = _backend.GetViewportSnapshot();
            _lastViewportInfo = _viewportSnapshot.ToViewportInfo();
            _lastBreakpointEpochMask = ViewportInfo.ComputeBreakpointEpochMask(
                _viewportSnapshot.LogicalWidth,
                _viewportSnapshot.LogicalHeight);
        }

        SyncGeneratedCssIfChanged();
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

        SyncGeneratedCssIfChanged();

        if (_themeDirty || _envPrefsDirty)
        {
            bool themeWasDirty = _themeDirty;
            _themeDirty = false;
            _envPrefsDirty = false;
            ReadOnlySpan<byte> envCmd = _differ.EncodeEnvironmentPrefsPatch(_isDarkTheme, in _environmentPrefs);
            _backend.ApplyBinaryPatches(envCmd);
            totalPatches++;
            if (themeWasDirty && _hasThemeDependentCanvas)
            {
                _forceNextFrame = true;
            }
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
        _frameReadRawViewportSize = false;
        _hasThemeDependentCanvas = false;
        _renderedLinkNavigatorCount = 0;
        if (_pendingAsyncHistoryReplacePath is not null && !HasAnyPendingLeaveGuard())
        {
            _pendingAsyncHistoryReplacePath = null;
        }

        if (!_hasExplicitViewportUpdate)
        {
            _viewportSnapshot = _backend.GetViewportSnapshot();
            _lastViewportInfo = _viewportSnapshot.ToViewportInfo();
            _lastBreakpointEpochMask = ViewportInfo.ComputeBreakpointEpochMask(
                _viewportSnapshot.LogicalWidth,
                _viewportSnapshot.LogicalHeight);
        }

        _componentHost.BeginRenderFrame();

        LayoutBox viewport = _viewportSnapshot.ToLayoutBox();
        InteractionSnapshot emptyInteraction = default;
        SafeAreaInsets safeArea = _viewportSnapshot.SafeArea;
        FrameBuilder scratchBuilder = _scratchArena.BeginFrame(
            _viewportSnapshot.LogicalWidth,
            _viewportSnapshot.LogicalHeight,
            _viewportSnapshot.DpiScale,
            in emptyInteraction,
            _componentHost,
            in safeArea,
            _viewportSnapshot.InputModality);
        scratchBuilder.SetHtmlFallback(true);

        // Wrap scratchBuilder in a synthetic root box so node 0 is always RootNodeIndex and _depth >= 1
        // for synthetic scroll/drag nodes, multiple Tier-3 fallback components, and multi-root fragments.
        _ = scratchBuilder.OpenBox(Style.Default);

        _currentTree.Reset();
        _fragments.Reset();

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
                    MarkFrameReadRawViewportSize();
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
            }
        }
        finally
        {
            rootNavScope.Dispose();
            scratchBuilder.CloseBox();
        }

        _componentHost.PruneUnvisitedChildren();
        SeedScratchArenaLayoutBoxes(in viewport);
        ApplyPostRenderScrollSettleIfNeeded();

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

    /// <summary>
    /// Dispatches an intercepted same-origin SPA <c>&lt;a href&gt;</c> click into the owning <see cref="Link"/>
    /// or <see cref="NavLink"/> and synchronizes <see cref="IBrowserHistory"/> (<c>pushState</c>/<c>replaceState</c>)
    /// only when navigation actually commits (Path B1: unmatched same-origin paths stay a no-op).
    /// </summary>
    public bool DispatchLinkClick(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        string targetPath,
        bool replace = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var compId = new ComponentId(componentId);
        bool isKnownLinkComponent = false;
        bool isDisabled = false;
        bool effectiveReplace = replace;
        bool preventDuplicatePush = true;
        bool hasExplicitNavigator = false;
        ShellNavigationController? governingShell = null;
        INavigator? governingNav = null;
        RaviaCallback onClick = default;
        string effectiveTargetPath = targetPath ?? string.Empty;

        if (_componentHost.TryGetComponent(compId, out RaviaComponent? comp))
        {
            if (comp is Link link)
            {
                isKnownLinkComponent = true;
                isDisabled = link.Disabled;
                effectiveReplace = replace || link.Replace || link.To.Replace;
                preventDuplicatePush = link.PreventDuplicatePush;
                hasExplicitNavigator = link.Navigator is not null;
                governingShell = link.Shell;
                governingNav = link.Navigator;
                onClick = link.OnClick;
                if (string.IsNullOrWhiteSpace(effectiveTargetPath))
                {
                    effectiveTargetPath = link.To.Path;
                }
            }
            else if (comp is NavLink navLink)
            {
                isKnownLinkComponent = true;
                isDisabled = navLink.Disabled;
                effectiveReplace = replace || navLink.Replace || navLink.To.Replace;
                preventDuplicatePush = navLink.PreventDuplicatePush;
                hasExplicitNavigator = navLink.Navigator is not null;
                governingShell = navLink.Shell;
                governingNav = navLink.Navigator;
                onClick = navLink.OnClick;
                if (string.IsNullOrWhiteSpace(effectiveTargetPath))
                {
                    effectiveTargetPath = navLink.To.Path;
                }
            }
        }

        if (isDisabled)
        {
            return false;
        }

        if (!hasExplicitNavigator && (governingShell is null || governingNav is null))
        {
            TryGetRenderedLinkNavigator(componentId, out ShellNavigationController? capturedShell, out INavigator? capturedNav);
            governingShell ??= capturedShell;
            governingNav ??= capturedNav;
        }

        governingNav ??= governingShell?.ActiveController ?? _navigationController;

        if (governingShell is not null || governingNav is not null)
        {
            string pathBefore = hasExplicitNavigator
                ? governingNav!.CurrentPath
                : governingShell is not null
                    ? governingShell.ActiveController.CurrentPath
                    : governingNav?.CurrentPath ?? string.Empty;

            var uiEvent = new UiEvent(kind: UiEventKind.Click, stableKey: stableKey);
            bool handled;
            _pendingAsyncHistoryReplacePath = effectiveReplace ? StripFragment(effectiveTargetPath) : null;
            _inLinkClickDispatch = true;
            try
            {
                handled = _componentHost.DispatchEvent(compId, eventSlotId, in uiEvent);
            }
            finally
            {
                _inLinkClickDispatch = false;
            }

            string pathAfter = hasExplicitNavigator
                ? governingNav!.CurrentPath
                : governingShell is not null
                    ? governingShell.ActiveController.CurrentPath
                    : governingNav?.CurrentPath ?? string.Empty;

            SyncBeforeUnloadGuard();

            bool routeChanged = !string.IsNullOrEmpty(pathAfter) &&
                !string.Equals(pathAfter, pathBefore, StringComparison.Ordinal);

            if (routeChanged)
            {
                _pendingAsyncHistoryReplacePath = null;
                if (_browserHistory is not null && !_inPopStateSync)
                {
                    _lastSyncedHistoryUrl = pathAfter;
                    if (effectiveReplace)
                    {
                        _browserHistory.ReplaceState(pathAfter);
                    }
                    else
                    {
                        _browserHistory.PushState(pathAfter);
                    }
                }

                _forceNextFrame = true;
            }
            else if (governingNav?.IsLeaveGuardPending != true && governingShell?.IsTransitionPending != true)
            {
                _pendingAsyncHistoryReplacePath = null;
            }

            if (NeedsFrame)
            {
                NotifyWakeup();
            }

            return handled;
        }

        if (_browserHistory is not null)
        {
            if (!WebLinkAdapters.IsSafeHref(effectiveTargetPath) || WebLinkAdapters.IsExternalHref(effectiveTargetPath))
            {
                return false;
            }

            SyncBeforeUnloadGuard();
            if (_beforeUnloadGuard is not null && _beforeUnloadGuard.IsGuardAttached)
            {
                return false;
            }

            if (!effectiveReplace && preventDuplicatePush &&
                IsSamePathAndQuery(_browserHistory.CurrentUrl.AsSpan(), effectiveTargetPath.AsSpan()))
            {
                return false;
            }

            if (isKnownLinkComponent)
            {
                onClick.Invoke();
            }
            else if (eventSlotId != 0)
            {
                var uiEvent = new UiEvent(kind: UiEventKind.Click, stableKey: stableKey);
                _ = _componentHost.DispatchEvent(compId, eventSlotId, in uiEvent);
            }

            SyncBeforeUnloadGuard();
            if (_beforeUnloadGuard is not null && _beforeUnloadGuard.IsGuardAttached)
            {
                return false;
            }

            if (effectiveReplace)
            {
                _browserHistory.ReplaceState(effectiveTargetPath);
            }
            else
            {
                _browserHistory.PushState(effectiveTargetPath);
            }

            _lastSyncedHistoryUrl = _browserHistory.CurrentUrl;
            _forceNextFrame = true;
            if (NeedsFrame)
            {
                NotifyWakeup();
            }

            return true;
        }

        return DispatchWebEvent(new WebInputEvent(componentId, stableKey, eventSlotId, UiEventKind.Click));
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

        _beforeUnloadGuard.Sync(ResolvePrimaryNavigationController(), root);
    }

    internal void RecordRenderedLinkNavigator(ComponentId componentId, ShellNavigationController? shell, INavigator? navigator)
    {
        uint id = componentId.Value;
        for (int i = 0; i < _renderedLinkNavigatorCount; i++)
        {
            if (_renderedLinkNavigators[i].ComponentId == id)
            {
                _renderedLinkNavigators[i].Shell = shell;
                _renderedLinkNavigators[i].Navigator = navigator;
                return;
            }
        }

        if (_renderedLinkNavigatorCount == _renderedLinkNavigators.Length)
        {
            Array.Resize(ref _renderedLinkNavigators, _renderedLinkNavigators.Length * 2);
        }

        _renderedLinkNavigators[_renderedLinkNavigatorCount++] = new RenderedLinkNavigatorEntry
        {
            ComponentId = id,
            Shell = shell,
            Navigator = navigator,
        };
    }

    internal void EnsureObservingNavigator(
        IRaviaObservable observable,
        ShellNavigationController? shell,
        NavigationController? controller)
    {
        for (int i = 0; i < _observedNavigatorCount; i++)
        {
            if (ReferenceEquals(_observedNavigators[i].Observable, observable))
            {
                if (shell is not null) _observedNavigators[i].Shell = shell;
                if (controller is not null) _observedNavigators[i].Controller = controller;
                return;
            }
        }

        if (_observedNavigatorCount == _observedNavigators.Length)
        {
            Array.Resize(ref _observedNavigators, _observedNavigators.Length * 2);
        }

        _observedNavigators[_observedNavigatorCount++] = new ObservedNavigatorEntry
        {
            Observable = observable,
            Shell = shell,
            Controller = controller,
        };
        observable.Subscribe(_navigationObserver);
    }

    private void SyncGeneratedCssIfChanged()
    {
        long regVer = RaviaWebCssRegistry.RegistrationVersion;
        long hrCount = RaviaHotReloadRegistry.UpdateCount;
        if (_appliedCssRegVersion == regVer && _appliedHotReloadCount == hrCount)
        {
            return;
        }

        _appliedCssRegVersion = regVer;
        _appliedHotReloadCount = hrCount;
        string combined = RaviaWebCssRegistry.GetCombinedStylesheet();
        if (!string.Equals(combined, _lastAppliedCss, StringComparison.Ordinal))
        {
            _lastAppliedCss = combined;
            _backend.SetGeneratedCss(combined);
        }
    }

    private void TryGetRenderedLinkNavigator(
        uint componentId,
        out ShellNavigationController? shell,
        out INavigator? navigator)
    {
        for (int i = 0; i < _renderedLinkNavigatorCount; i++)
        {
            if (_renderedLinkNavigators[i].ComponentId == componentId)
            {
                shell = _renderedLinkNavigators[i].Shell;
                navigator = _renderedLinkNavigators[i].Navigator;
                return;
            }
        }

        shell = null;
        navigator = null;
    }

    private NavigationController? ResolvePrimaryNavigationController()
    {
        if (_navigationController is not null)
        {
            return _navigationController;
        }

        for (int i = 0; i < _observedNavigatorCount; i++)
        {
            if (_observedNavigators[i].Shell is not null)
            {
                return _observedNavigators[i].Shell!.ActiveController;
            }

            if (_observedNavigators[i].Controller is not null)
            {
                return _observedNavigators[i].Controller;
            }
        }

        return null;
    }

    private void OnBrowserLocationChanged(string url)
    {
        if (_disposed || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        _inPopStateSync = true;
        try
        {
            string cleanUrl = StripFragment(url);
            NavigationController? controller = ResolvePrimaryNavigationController();
            if (controller is not null)
            {
                if (!IsSamePathAndQuery(controller.CurrentPath.AsSpan(), cleanUrl.AsSpan()))
                {
                    if (controller.Depth >= 2 &&
                        IsSamePathAndQuery(controller.Entries[controller.Depth - 2].Path.AsSpan(), cleanUrl.AsSpan()))
                    {
                        _ = controller.Pop();
                    }
                    else if (controller.CanMatch(cleanUrl))
                    {
                        controller.Replace(cleanUrl);
                    }
                }
            }

            _pendingAsyncHistoryReplacePath = null;
            _lastSyncedHistoryUrl = controller is not null && !string.IsNullOrEmpty(controller.CurrentPath)
                ? controller.CurrentPath
                : cleanUrl;
            _forceNextFrame = true;
            SyncBeforeUnloadGuard();
        }
        finally
        {
            _inPopStateSync = false;
        }

        if (NeedsFrame)
        {
            NotifyWakeup();
        }
    }

    private void OnObservedNavigatorChanged()
    {
        if (_disposed)
        {
            return;
        }

        _forceNextFrame = true;
        SyncBeforeUnloadGuard();

        if (!_inPopStateSync && !_inLinkClickDispatch && _browserHistory is not null)
        {
            NavigationController? controller = ResolvePrimaryNavigationController();
            if (controller is not null)
            {
                string current = controller.CurrentPath;
                if (!string.IsNullOrEmpty(current) &&
                    !string.Equals(current, _lastSyncedHistoryUrl, StringComparison.Ordinal))
                {
                    bool replace = _pendingAsyncHistoryReplacePath is not null &&
                        IsSamePathAndQuery(current.AsSpan(), _pendingAsyncHistoryReplacePath.AsSpan());
                    _pendingAsyncHistoryReplacePath = null;
                    _lastSyncedHistoryUrl = current;
                    if (replace)
                    {
                        _browserHistory.ReplaceState(current);
                    }
                    else
                    {
                        _browserHistory.PushState(current);
                    }
                }
                else if (!HasAnyPendingLeaveGuard())
                {
                    _pendingAsyncHistoryReplacePath = null;
                }
            }
            else if (!HasAnyPendingLeaveGuard())
            {
                _pendingAsyncHistoryReplacePath = null;
            }
        }

        if (NeedsFrame)
        {
            NotifyWakeup();
        }
    }

    private bool HasAnyPendingLeaveGuard()
    {
        if (_navigationController?.IsLeaveGuardPending == true)
        {
            return true;
        }

        for (int i = 0; i < _observedNavigatorCount; i++)
        {
            if (_observedNavigators[i].Shell?.IsTransitionPending == true ||
                _observedNavigators[i].Controller?.IsLeaveGuardPending == true)
            {
                return true;
            }
        }

        return false;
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

    private static bool IsSamePathAndQuery(ReadOnlySpan<char> a, ReadOnlySpan<char> b) =>
        NavLinkPathMatcher.IsMatch(a, b, NavLinkMatch.Exact) &&
        NavLinkPathMatcher.IsMatch(b, a, NavLinkMatch.Exact);

    private static string StripFragment(string url)
    {
        int hash = url.IndexOf('#');
        return hash >= 0 ? url.Substring(0, hash) : url;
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
        if (_browserHistory is not null)
        {
            _browserHistory.LocationChanged -= OnBrowserLocationChanged;
        }

        for (int i = 0; i < _observedNavigatorCount; i++)
        {
            _observedNavigators[i].Observable?.Unsubscribe(_navigationObserver);
        }

        Array.Clear(_observedNavigators, 0, _observedNavigatorCount);
        _observedNavigatorCount = 0;
        Array.Clear(_renderedLinkNavigators, 0, _renderedLinkNavigatorCount);
        _renderedLinkNavigatorCount = 0;
        RaviaHotReloadRegistry.Unregister(_componentHost);
        _componentHost.SetCrossThreadWakeup(null);
        _componentHost.Clear();
        _scratchArena.Dispose();
        _backend.Dispose();
    }
}
