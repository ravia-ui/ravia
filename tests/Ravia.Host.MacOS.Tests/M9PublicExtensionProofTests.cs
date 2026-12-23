using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// Strictly public-API-only extension proofs (<c>M9.1D</c> <c>MF5</c> / <c>extensions.md</c>):
/// private app service, typed <see cref="IMacOsWindowContext"/> + <see cref="IHostWindowLifecycle"/> hook,
/// <see cref="NativeViewAdapter{TProps}"/> lifecycle, <see cref="IRaviaPlugin"/> + explicit
/// <see cref="RaviaAppBuilder.ReplaceBridgeService{TService}(Func{IBridgeHostContext, TService}, bool)"/> override
/// with an eagerly resolved root, and Wayland <c>SupportsNativeViewEmbedding == false</c> fallback.
/// Also serves as the permanent manual-registration control fixture for the post-<c>M9.1</c> <c>M9c</c> reassessment.
/// </summary>
public sealed class M9PublicExtensionProofTests
{
    public enum ScannerState { Unsupported, PermissionRequired, Denied, Disconnected, Ready }

    public interface IInventoryScanner
    {
        ScannerState State { get; }
        long BoundWindowGeneration { get; }
        ValueTask<string> ScanAsync(CancellationToken cancellationToken);
    }

    public readonly record struct ScannerPreviewProps(int DeviceIndex, bool TorchEnabled);

    private sealed class PublicMacOsInventoryScanner : IInventoryScanner, IDisposable
    {
        private readonly IBridgeHostContext _host;
        private readonly IHostWindowLifecycle? _lifecycle;
        private readonly IDisposable? _lifecycleSub;
        private readonly long _windowGeneration;
        private int _disposed;

        public PublicMacOsInventoryScanner(IBridgeHostContext host)
        {
            _host = host;
            if (host.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? macCtx))
            {
                _windowGeneration = macCtx.WindowGeneration;
                State = macCtx.NsWindowHandle != 0 ? ScannerState.Ready : ScannerState.Unsupported;
            }
            else if (host.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? linuxCtx))
            {
                _windowGeneration = linuxCtx.WindowGeneration;
                State = linuxCtx.Backend != LinuxDisplayBackend.None ? ScannerState.Ready : ScannerState.Unsupported;
            }
            else
            {
                State = ScannerState.Unsupported;
            }

            if (host.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? lifecycle))
            {
                _lifecycle = lifecycle;
                _lifecycleSub = lifecycle.Subscribe(evt =>
                {
                    if (evt is HostWindowLifecycleEvent.Closing or HostWindowLifecycleEvent.Closed)
                    {
                        State = ScannerState.Disconnected;
                    }
                });
            }
        }

        public ScannerState State { get; private set; }
        public long BoundWindowGeneration => _windowGeneration;
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public async ValueTask<string> ScanAsync(CancellationToken cancellationToken)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _host.ShutdownToken);
            await Task.Yield();
            linked.Token.ThrowIfCancellationRequested();

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool posted = _host.TryPostMainThreadAction(() =>
            {
                if (IsDisposed || _lifecycle is { IsClosed: true })
                {
                    _ = tcs.TrySetCanceled();
                    return;
                }

                if (_host.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? currentMac))
                {
                    if (currentMac.WindowGeneration != _windowGeneration || currentMac.NsWindowHandle == 0)
                    {
                        _ = tcs.TrySetCanceled();
                        return;
                    }

                    _ = tcs.TrySetResult($"SKU-MAC-GEN-{currentMac.WindowGeneration}");
                    return;
                }

                if (_host.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? currentLinux))
                {
                    if (currentLinux.WindowGeneration != _windowGeneration || currentLinux.Backend == LinuxDisplayBackend.None)
                    {
                        _ = tcs.TrySetCanceled();
                        return;
                    }

                    _ = tcs.TrySetResult($"SKU-LINUX-{currentLinux.Backend}-GEN-{currentLinux.WindowGeneration}");
                    return;
                }

                _ = tcs.TrySetCanceled();
            });

            if (!posted)
            {
                throw new OperationCanceledException(_host.ShutdownToken);
            }

            return await tcs.Task.ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _lifecycleSub?.Dispose();
            }
        }
    }

    private sealed class FakeOverrideScanner(string fixedCode) : IInventoryScanner
    {
        public ScannerState State => ScannerState.Ready;
        public long BoundWindowGeneration => 0;
        public ValueTask<string> ScanAsync(CancellationToken cancellationToken) => ValueTask.FromResult(fixedCode);
    }

    private sealed class CountingPreviewAdapter : NativeViewAdapter<ScannerPreviewProps>
    {
        private static int s_nextHandle = 1000;
        private nint _handle;

        public int CreateCount { get; private set; }
        public int PropsWriteCount { get; private set; }
        public int DisposeCount { get; private set; }
        public ScannerPreviewProps LastProps { get; private set; }

        protected override bool TryEnsureNativeViewCreated()
        {
            CreateCount++;
            _handle = Interlocked.Increment(ref s_nextHandle);
            return true;
        }

        protected override nint GetNativeViewHandle() => _handle;

        protected override void OnPropsUpdated(in ScannerPreviewProps previous, in ScannerPreviewProps next, bool isInitial)
        {
            _ = previous;
            _ = isInitial;
            PropsWriteCount++;
            LastProps = next;
        }

        protected override void DisposeNativeView()
        {
            DisposeCount++;
            _handle = 0;
        }
    }

    private sealed class ScannerPlugin(List<CountingPreviewAdapter> createdAdapters, List<string> orderLog) : IRaviaPlugin, IDisposable
    {
        public const string PreviewViewKey = "Acme.Scanner.Preview";
        public const string AlternateViewKey = "Acme.Scanner.Alternate";

        public void Register(RaviaPluginContext context)
        {
            orderLog.Add("plugin-register");
            IBridgeHostContext host = context.HostContext;
            context.Bridge.RegisterOrUpdateDefault<IInventoryScanner>(
                () => new PublicMacOsInventoryScanner(host),
                ownsLifetime: true);
            context.Bridge.RegisterNativeView<ScannerPreviewProps>(
                PreviewViewKey,
                host,
                _ =>
                {
                    var adapter = new CountingPreviewAdapter();
                    createdAdapters.Add(adapter);
                    return adapter;
                });
            context.Bridge.RegisterNativeView<ScannerPreviewProps>(
                AlternateViewKey,
                host,
                _ =>
                {
                    var adapter = new CountingPreviewAdapter();
                    createdAdapters.Add(adapter);
                    return adapter;
                });
        }

        public void Dispose() => orderLog.Add("plugin-dispose");
    }

    private sealed class PublicWindowHandle(IBridgeHostContext hostContext) : IRaviaWindow
    {
        public WindowId Id => new(1);
        public bool IsMainWindow => true;
        public bool IsClosed => false;
        public IBridgeHostContext? HostContext => hostContext;
        public string Title => "PublicWindow";
        public WindowState State => WindowState.Normal;
        public WindowTitleBarStyle TitleBarStyle => WindowTitleBarStyle.Default;
        public float TitleBarInsetHeight => 0f;
        public WindowBounds LogicalBounds => new(0f, 0f, 400f, 300f);
        public WindowConstraints Constraints => default;
        public WindowMaterial Material => WindowMaterial.None;
        public bool IsEdrEnabled => false;
        public float EdrHeadroom => 1f;
        public event Action<FileDropEvent>? FileDropped { add { } remove { } }
        public event Action<WindowState>? StateChanged { add { } remove { } }
        public event Action? Closed { add { } remove { } }
        public void SetTitle(string title) => _ = title;
        public void SetPosition(float logicalX, float logicalY) => _ = (logicalX, logicalY);
        public void SetSize(float logicalWidth, float logicalHeight) => _ = (logicalWidth, logicalHeight);
        public void SetConstraints(WindowConstraints constraints) => _ = constraints;
        public void Minimize() { }
        public void Maximize() { }
        public void Restore() { }
        public void SetFullscreen(bool fullscreen) => _ = fullscreen;
        public void Focus() { }
        public void BeginDrag() { }
        public void SetMaterial(WindowMaterial material) => _ = material;
        public ValueTask<bool> CloseAsync(bool force = false, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
    }

    private sealed class EagerScannerRoot : RaviaComponent
    {
        public EagerScannerRoot(IInventoryScanner? scanner, List<string> orderLog)
        {
            Scanner = scanner;
            orderLog.Add($"root-ctor:{scanner?.GetType().Name ?? "null"}");
        }

        public IInventoryScanner? Scanner { get; }
        public ScannerState EffectiveState => Scanner?.State ?? ScannerState.Unsupported;
        public string ActiveViewKey { get; set; } = ScannerPlugin.PreviewViewKey;
        public ScannerPreviewProps PreviewProps { get; set; } = new(DeviceIndex: 0, TorchEnabled: false);
        public bool ShowPreview { get; set; } = true;
        public bool ShowSecondPreview { get; set; }
        public bool IsHidden { get; set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });
            if (ShowPreview)
            {
                if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out NativeView<ScannerPreviewProps>? view1, out ComponentId id1))
                {
                    view1 = new NativeView<ScannerPreviewProps>();
                    id1 = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, view1);
                }

                view1.ViewKey = ActiveViewKey;
                view1.Props = PreviewProps;
                view1.Hidden = IsHidden;
                b.RenderChild(view1, id1, paramsChanged: true);
            }

            if (ShowSecondPreview)
            {
                if (!b.TryGetChild(selfId, callSiteId: 2u, stableKey: 2u, out NativeView<ScannerPreviewProps>? view2, out ComponentId id2))
                {
                    view2 = new NativeView<ScannerPreviewProps>();
                    id2 = b.MountChild(selfId, callSiteId: 2u, stableKey: 2u, view2);
                }

                view2.ViewKey = ActiveViewKey;
                view2.Props = PreviewProps;
                view2.Hidden = false;
                b.RenderChild(view2, id2, paramsChanged: true);
            }

            b.CloseCol();
        }
    }

    private sealed class PublicMacContext(nint nsWindow, nint nsView, long generation) : IMacOsWindowContext
    {
        public nint NsWindowHandle => nsWindow;
        public nint NsViewHandle => nsView;
        public long WindowGeneration => generation;
    }

    private sealed class PublicLinuxContext(
        LinuxDisplayBackend backend,
        nint primary,
        nint display,
        long generation,
        bool supportsEmbedding) : ILinuxHostContext
    {
        public LinuxDisplayBackend Backend => backend;
        public nint PrimaryHandle => primary;
        public nint DisplayHandle => display;
        public long WindowGeneration => generation;
        public bool SupportsNativeViewEmbedding => supportsEmbedding;
    }

    private sealed class PublicTestHostContext : IBridgeHostContext, IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Queue<Action> _actions = new();
        private readonly object? _osContext;
        private readonly HostWindowLifecycleCoordinator _lifecycle;
        private IExternalTextureHost? _externalTextures;

        public PublicTestHostContext(long generation, object? osContext)
        {
            _osContext = osContext;
            _lifecycle = new HostWindowLifecycleCoordinator(generation);
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Created);
        }

        public HostWindowLifecycleCoordinator Lifecycle => _lifecycle;
        public void AttachExternalTextures(IExternalTextureHost host) => _externalTextures = host;

        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "PublicExtensionHost";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => _cts.Token;
        public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);

        public bool TryPostMainThreadAction(Action action)
        {
            if (_cts.IsCancellationRequested || _lifecycle.IsClosed)
            {
                return false;
            }

            _actions.Enqueue(action);
            return true;
        }

        public int Drain()
        {
            int count = 0;
            while (_actions.Count > 0 && !_cts.IsCancellationRequested)
            {
                _actions.Dequeue()();
                count++;
            }

            return count;
        }

        public void RequestClose()
        {
            _actions.Clear();
            if (!_cts.IsCancellationRequested)
            {
                _cts.Cancel();
            }

            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closing);
            _ = _lifecycle.Publish(HostWindowLifecycleEvent.Closed);
        }

        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 400f;
            height = 300f;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (_osContext is TExtension osExt)
            {
                extension = osExt;
                return true;
            }

            if (_lifecycle is TExtension life)
            {
                extension = life;
                return true;
            }

            if (_externalTextures is TExtension extTex)
            {
                extension = extTex;
                return true;
            }

            extension = null;
            return false;
        }

        public void Dispose()
        {
            RequestClose();
            _lifecycle.Dispose();
            _cts.Dispose();
        }
    }

    private sealed class PublicRecordingOverlayBackend : INativeHostBackend
    {
        public int AttachCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int DetachCount { get; private set; }
        public void SetUnderlayModeActive(bool active) => _ = active;
        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            _ = hostId;
            AttachCount++;
            surface.OnAttached((nint)0xBEEF);
        }
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            _ = hostId;
            _ = surface;
            _ = placement;
            UpdateCount++;
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            _ = hostId;
            DetachCount++;
            surface.OnDetached();
        }
    }

    private sealed class PublicStubFrameRenderer : IFrameRenderer
    {
        public RaviaRendererInfo RendererInfo => RaviaRendererInfo.DefaultHardware;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
        {
            PopulateBoxes(arena);
            return new RaviaRenderStats(1, 4, 0, 0);
        }

        public unsafe bool ComputeLayoutOnly(FrameArena arena)
        {
            PopulateBoxes(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => new(1, 4, 0, 0);

        private static unsafe void PopulateBoxes(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            for (uint i = 0; i < packet.NodeCount; i++)
            {
                packet.LayoutBoxesOut[i] = new LayoutBox(0f, 0f, 400f, 300f, 400f, 300f);
            }
        }
    }

    [Fact]
    public async Task MF5_PublicApiPrivateServiceNativeViewOverrideAndFallback()
    {
        // 1. Missing registration maps cleanly to Unsupported.
        var missingOrderLog = new List<string>();
        var unregisteredRoot = new EagerScannerRoot(scanner: null, missingOrderLog);
        Assert.Equal(ScannerState.Unsupported, unregisteredRoot.EffectiveState);

        // 2. Private app service + typed IMacOsWindowContext + IRaviaWindow.HostContext + UI-thread affinity + scope disposal.
        using var macHostCtx = new PublicTestHostContext(generation: 41, new PublicMacContext((nint)0xAA01, (nint)0xBB01, 41));
        using var macExtTex = new ExternalTextureHost(macHostCtx.TryPostMainThreadAction);
        macHostCtx.AttachExternalTextures(macExtTex);
        IRaviaWindow publicWindow = new PublicWindowHandle(macHostCtx);
        IBridgeHostContext windowHostContext = publicWindow.HostContext!;
        Assert.Same(macHostCtx, windowHostContext);

        PublicMacOsInventoryScanner? createdPrivateScanner = null;
        RaviaAppConfiguration privateCfg = RaviaAppBuilder.Create()
            .RegisterBridgeService<IInventoryScanner>(host =>
            {
                createdPrivateScanner = new PublicMacOsInventoryScanner(host);
                return createdPrivateScanner;
            }, ownsLifetime: true)
            .BuildConfiguration();

        var privateBridge = new RaviaBridgeServices();
        var privatePluginDisposables = new List<IDisposable>();
        _ = privateCfg.ApplyToHost(windowHostContext, privateBridge, macExtTex, privatePluginDisposables);

        Assert.True(privateBridge.TryGetService<IInventoryScanner>(out IInventoryScanner? resolvedPrivate));
        Assert.Equal(ScannerState.Ready, resolvedPrivate!.State);
        Assert.Equal(41, resolvedPrivate.BoundWindowGeneration);

        ValueTask<string> scanTask = resolvedPrivate.ScanAsync(CancellationToken.None);
        await Task.Delay(15);
        Assert.Equal(1, macHostCtx.Drain());
        Assert.Equal("SKU-MAC-GEN-41", await scanTask);

        privateBridge.Dispose();
        Assert.True(createdPrivateScanner!.IsDisposed);

        // 3. Precedence: app defaults -> IRaviaPlugin -> ReplaceBridgeService<T> override -> eager root init,
        //    AND service replacement does NOT clobber the plugin's native view factory!
        var orderLog = new List<string>();
        var createdAdapters = new List<CountingPreviewAdapter>();
        EagerScannerRoot? eagerRoot = null;

        RaviaAppConfiguration overrideCfg = RaviaAppBuilder.Create()
            .ConfigureBridge((bridge, host) =>
            {
                orderLog.Add("app-default");
                bridge.RegisterOrUpdateDefault<IInventoryScanner>(() => new PublicMacOsInventoryScanner(host));
            })
            .UsePlugin(new ScannerPlugin(createdAdapters, orderLog))
            .ReplaceBridgeService<IInventoryScanner>(_ =>
            {
                orderLog.Add("override-factory");
                return new FakeOverrideScanner("OVERRIDE-SKU");
            })
            .UseRoot(sp =>
            {
                eagerRoot = new EagerScannerRoot(sp.GetService(typeof(IInventoryScanner)) as IInventoryScanner, orderLog);
                return eagerRoot;
            })
            .BuildConfiguration();

        using var overrideHostCtx = new PublicTestHostContext(generation: 42, new PublicMacContext((nint)0xAA02, (nint)0xBB02, 42));
        using var overrideExtTex = new ExternalTextureHost(overrideHostCtx.TryPostMainThreadAction);
        overrideHostCtx.AttachExternalTextures(overrideExtTex);

        var overrideBridge = new RaviaBridgeServices();
        var pluginDisposables = new List<IDisposable>();
        _ = overrideCfg.ApplyToHost(overrideHostCtx, overrideBridge, overrideExtTex, pluginDisposables);

        // Mount deferred eager root AFTER ApplyToHost, proving override won before root constructor ran!
        IRaviaScene scene = ComponentSceneFactory.CreateDeferred(overrideCfg);
        var overlayBackend = new PublicRecordingOverlayBackend();
        using var nativeHosts = new NativeHostManager(overlayBackend);
        scene.AttachBridge(overrideBridge);
        scene.AttachNativeHostManager(nativeHosts);
        ComponentSceneFactory.MountDeferredRootIfPending(scene);

        Assert.NotNull(eagerRoot);
        Assert.Equal("OVERRIDE-SKU", await eagerRoot!.Scanner!.ScanAsync(CancellationToken.None));
        Assert.Equal(["app-default", "plugin-register", "override-factory", "root-ctor:FakeOverrideScanner"], orderLog);

        // 4. NativeViewAdapter<ScannerPreviewProps> lifecycle:
        //    - Two mounts get distinct instances (no shared view)
        //    - 1,000 equal props -> 0 duplicate SDK writes & 0 B steady-state GC
        //    - Hidden suspends without disposing; showing resumes with current props
        //    - Key change / unmount detaches & disposes once (zero double-release)
        using var arena = new FrameArena();
        var loop = new FrameLoopController(scene, arena, new PublicStubFrameRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f))
        {
            HostNativeHosts = nativeHosts,
        };

        _ = loop.StepIfDirty();
        Assert.Single(createdAdapters);
        CountingPreviewAdapter adapter1 = createdAdapters[0];
        Assert.Equal(1, adapter1.CreateCount);
        Assert.Equal(1, adapter1.PropsWriteCount);

        // Warm, then repeat equal props 1,000 times -> 0 duplicate SDK writes and 0 B GC!
        for (int i = 0; i < 4; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        int writesBefore = adapter1.PropsWriteCount;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            loop.MarkDirty();
            _ = loop.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(writesBefore, adapter1.PropsWriteCount);
        Assert.Equal(0L, gcDelta);

        // Second mount gets a distinct adapter instance.
        eagerRoot.ShowSecondPreview = true;
        eagerRoot.TriggerRerender();
        _ = loop.StepIfDirty();
        Assert.Equal(2, createdAdapters.Count);
        Assert.NotSame(createdAdapters[0], createdAdapters[1]);

        // Hide preserves adapter for reuse (no disposal); unhide resumes cleanly.
        eagerRoot.IsHidden = true;
        eagerRoot.TriggerRerender();
        _ = loop.StepIfDirty();
        Assert.Equal(0, adapter1.DisposeCount);

        eagerRoot.IsHidden = false;
        eagerRoot.PreviewProps = new ScannerPreviewProps(DeviceIndex: 1, TorchEnabled: true);
        eagerRoot.TriggerRerender();
        _ = loop.StepIfDirty();
        Assert.Equal(0, adapter1.DisposeCount);
        Assert.Equal(new ScannerPreviewProps(1, true), adapter1.LastProps);

        // Key change detaches & disposes previous adapters once and creates fresh adapters for the new ViewKey.
        eagerRoot.ActiveViewKey = ScannerPlugin.AlternateViewKey;
        eagerRoot.TriggerRerender();
        _ = loop.StepIfDirty();
        Assert.Equal(4, createdAdapters.Count);
        Assert.Equal(1, createdAdapters[0].DisposeCount);
        Assert.Equal(1, createdAdapters[1].DisposeCount);
        Assert.Equal(0, createdAdapters[2].DisposeCount);
        Assert.Equal(0, createdAdapters[3].DisposeCount);

        // Unmount disposes remaining adapters once with zero double-release.
        eagerRoot.ShowPreview = false;
        eagerRoot.ShowSecondPreview = false;
        eagerRoot.TriggerRerender();
        _ = loop.StepIfDirty();
        Assert.Equal(1, createdAdapters[0].DisposeCount);
        Assert.Equal(1, createdAdapters[1].DisposeCount);
        Assert.Equal(1, createdAdapters[2].DisposeCount);
        Assert.Equal(1, createdAdapters[3].DisposeCount);

        scene.UnmountScene();
        RaviaApp.DisposePluginsReverse(pluginDisposables);
        overrideBridge.Dispose();
        Assert.Equal(1, createdAdapters[0].DisposeCount);
        Assert.Equal(1, createdAdapters[2].DisposeCount);
        Assert.Contains("plugin-dispose", orderLog);

        // 5. Wayland capability fallback: SupportsNativeViewEmbedding == false keeps scanner service usable
        //    while cross-OS IMacOsWindowContext returns false cleanly.
        using var waylandCtx = new PublicTestHostContext(
            generation: 43,
            new PublicLinuxContext(LinuxDisplayBackend.Wayland, (nint)0x5001, (nint)0x6001, 43, supportsEmbedding: false));
        Assert.False(waylandCtx.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? missingMac));
        Assert.Null(missingMac);
        Assert.True(waylandCtx.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? linuxExt));
        Assert.False(linuxExt!.SupportsNativeViewEmbedding);

        using var waylandScanner = new PublicMacOsInventoryScanner(waylandCtx);
        Assert.Equal(ScannerState.Ready, waylandScanner.State);
        ValueTask<string> waylandScan = waylandScanner.ScanAsync(CancellationToken.None);
        await Task.Delay(15);
        Assert.Equal(1, waylandCtx.Drain());
        Assert.Equal("SKU-LINUX-Wayland-GEN-43", await waylandScan);
    }
}
