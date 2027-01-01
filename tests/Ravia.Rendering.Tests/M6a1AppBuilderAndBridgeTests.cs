using Ravia.Bridge;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6a1AppBuilderAndBridgeTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M6a1AppBuilderAndBridgeTests
{
    private sealed class RecordingPlugin(
        string id,
        List<string> log,
        Action<RaviaPluginContext>? onRegister = null) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context)
        {
            log.Add($"plugin:register:{id}");
            onRegister?.Invoke(context);
        }

        public void Dispose() => log.Add($"plugin:dispose:{id}");
    }

    private sealed class FakeUserServiceProvider(Dictionary<Type, object> services) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? value) ? value : null;
    }

    private sealed class DiInspectorRoot(
        IFileDialog ctorDialog,
        ITestCustomPluginService ctorPlugin,
        IPrintService ctorPrint,
        List<string> lifecycleLog) : RaviaComponent
    {
        public IFileDialog CtorDialog { get; } = ctorDialog;
        public ITestCustomPluginService CtorPlugin { get; } = ctorPlugin;
        public IPrintService CtorPrint { get; } = ctorPrint;
        public IFileDialog? InjectedDialog { get; private set; }
        public IPrintService? InjectedPrint { get; private set; }
        public IRaviaBridge? InjectedBridge { get; private set; }
        public IFileDialog? BridgeDialogAtInit { get; private set; }
        public ITestCustomPluginService? BridgePluginAtInit { get; private set; }

        protected override void InjectServices(IServiceProvider services)
        {
            InjectedDialog = RaviaServiceLookup.GetRequired<IFileDialog>(services, typeof(DiInspectorRoot));
            InjectedPrint = RaviaServiceLookup.GetRequired<IPrintService>(services, typeof(DiInspectorRoot));
            InjectedBridge = RaviaServiceLookup.GetRequired<IRaviaBridge>(services, typeof(DiInspectorRoot));
        }

        protected override void OnInitialized()
        {
            lifecycleLog.Add("root:init");
            BridgeDialogAtInit = Bridge.FileDialog;
            _ = Bridge.TryGetService<ITestCustomPluginService>(out ITestCustomPluginService? svc);
            BridgePluginAtInit = svc;
        }

        public override void OnUnmount() => lifecycleLog.Add("root:unmount");

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style style = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in style, selfId.Value);
            _ = b.Text(Style.Default, "M6a1 DI Inspector"u8);
            b.CloseCol();
        }
    }

    // Must-Fail #2: Two-phase E2E fake replacement & deferred-mount Constructor DI consistency
    [Fact]
    public void MustFail2_ReplaceBridgeServiceWinsAcrossConstructorDiInjectAndBridgeRegardlessOfOrder()
    {
        var log = new List<string>();
        var userDiDialog = new InMemoryFileDialog();
        var pluginDefaultDialog = new InMemoryFileDialog();
        var e2eFakeDialog = new InMemoryFileDialog();
        e2eFakeDialog.EnqueueOpenResult(FileDialogResult.Selected("/fake/album"));

        var userServices = new FakeUserServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IFileDialog)] = userDiDialog,
        });

        // Call ReplaceBridgeService BEFORE ConfigureBridge and UsePlugin to prove call-order independence!
        DiInspectorRoot? root = null;
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 E2E Test")
            .UseInitialSize(640f, 480f)
            .UseServices(userServices)
            .ReplaceBridgeService<IFileDialog>(e2eFakeDialog)
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(pluginDefaultDialog))
            .UsePlugin(new RecordingPlugin("p1", log, ctx =>
            {
                ctx.Bridge.RegisterOrUpdateDefault<IFileDialog>(pluginDefaultDialog);
                ctx.Bridge.RegisterOrUpdateDefault<ITestCustomPluginService>(new TestCustomPluginService("alpha"));
            }))
            .UseRoot(sp =>
            {
                root = new DiInspectorRoot(
                    RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(DiInspectorRoot)),
                    RaviaServiceLookup.GetRequired<ITestCustomPluginService>(sp, typeof(DiInspectorRoot)),
                    RaviaServiceLookup.GetRequired<IPrintService>(sp, typeof(DiInspectorRoot)),
                    log);
                return root;
            });

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.NotNull(root);

        Assert.Same(e2eFakeDialog, root.CtorDialog);
        Assert.Same(e2eFakeDialog, root.InjectedDialog);
        Assert.Same(e2eFakeDialog, root.BridgeDialogAtInit);
        Assert.Same(e2eFakeDialog, host.Bridge.FileDialog);
        Assert.True(host.Bridge.TryGetService<IFileDialog>(out IFileDialog? resolvedViaGeneric));
        Assert.Same(e2eFakeDialog, resolvedViaGeneric);

        Assert.Equal("alpha", root.CtorPlugin.Name);
        Assert.Same(root.CtorPlugin, root.BridgePluginAtInit);
        Assert.Same(host.Bridge, root.InjectedBridge);
        Assert.NotNull(root.CtorPrint);
        Assert.Same(root.CtorPrint, root.InjectedPrint);

        // Unconfigured built-in capability on an empty RaviaBridgeServices resolves Unsupported* singleton via DI.
        var emptyBridge = new RaviaBridgeServices();
        Assert.Same(UnsupportedPrintService.Instance, emptyBridge.GetService(typeof(IPrintService)));
        Assert.Same(NullClipboard.Instance, emptyBridge.GetService(typeof(IClipboard)));
        Assert.Null(emptyBridge.GetService(typeof(ITestCustomPluginService)));

        // Parallel RaviaBridgeServices instances never cross-contaminate O(1) slots.
        using var bridgeA = new RaviaBridgeServices();
        using var bridgeB = new RaviaBridgeServices();
        bridgeA.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("A"));
        bridgeB.RegisterService<ITestCustomPluginService>(new TestCustomPluginService("B"));
        Assert.Equal("A", bridgeA.GetRequiredService<ITestCustomPluginService>().Name);
        Assert.Equal("B", bridgeB.GetRequiredService<ITestCustomPluginService>().Name);
    }

    // Must-Fail #3: Lazy factory isolation & 5-stage reverse teardown ordering
    [Fact]
    public void MustFail3_LazyFactoriesNeverInvokeUnusedAndTeardownRunsInReverseOrder()
    {
        var log = new List<string>();
        int unusedFactoryInvocations = 0;
        int usedFactoryInvocations = 0;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("M6a1 Lifecycle")
            .UsePlugin(new RecordingPlugin("first", log, ctx =>
            {
                ctx.Bridge.RegisterService<ITestCustomPluginService>(() =>
                {
                    usedFactoryInvocations++;
                    return new TestCustomPluginService("used", log);
                });
                ctx.Bridge.RegisterOrUpdateDefault<IWebAuthenticator>(() =>
                {
                    unusedFactoryInvocations++;
                    return new InMemoryWebAuthenticator();
                });
            }))
            .UsePlugin(new RecordingPlugin("second", log))
            .UseRoot(sp => new DiInspectorRoot(
                RaviaServiceLookup.GetRequired<IFileDialog>(sp, typeof(DiInspectorRoot)),
                RaviaServiceLookup.GetRequired<ITestCustomPluginService>(sp, typeof(DiInspectorRoot)),
                RaviaServiceLookup.GetRequired<IPrintService>(sp, typeof(DiInspectorRoot)),
                log));

        using (RaviaTestHost host = RaviaTestHost.Create(builder))
        {
            Assert.Equal(1, usedFactoryInvocations);
            Assert.Equal(0, unusedFactoryInvocations);
            Assert.Equal(["plugin:register:first", "plugin:register:second", "root:init"], log);
        }

        // Unused lazy factory was never materialized, even during Dispose().
        Assert.Equal(0, unusedFactoryInvocations);

        // Exact 5-stage reverse teardown order: root:unmount -> plugin:dispose:second -> plugin:dispose:first -> service:used.
        Assert.Equal(
            [
                "plugin:register:first",
                "plugin:register:second",
                "root:init",
                "root:unmount",
                "plugin:dispose:second",
                "plugin:dispose:first",
                "service:used",
            ],
            log);
    }

    [Fact]
    public void Regression_Phase1BridgeLayeringPreservesOrder_AndVideoFactoryInvokedOnce()
    {
        var baseDialog = new InMemoryFileDialog();
        var layeredPlatformDialog = new InMemoryFileDialog();
        int videoFactoryCalls = 0;

        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(baseDialog))
            .ConfigureBridge((bridge, _) => bridge.RegisterOrUpdateDefault<IFileDialog>(layeredPlatformDialog))
            .UseVideoPlayerFactory(() =>
            {
                videoFactoryCalls++;
                return new NullVideoPlayerFactory();
            })
            .UseRoot<SimpleRoot>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.Same(layeredPlatformDialog, host.Bridge.FileDialog);
        Assert.Equal(1, videoFactoryCalls);
    }

    private sealed class SimpleRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in s, selfId.Value);
            b.CloseCol();
        }
    }

    private sealed class NullVideoPlayerFactory : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? sourceUri, bool requireDrm = false)
        {
            _ = sourceUri;
            _ = requireDrm;
            throw new NotSupportedException();
        }
    }
}
