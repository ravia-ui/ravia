using System.Text.Json;
using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Portable.Tests.Fixtures;
using Xunit;

namespace Ravia.Portable.Tests;

[CollectionDefinition("DesktopHostRegistry", DisableParallelization = true)]
public sealed class DesktopHostRegistryCollection;

[Collection("DesktopHostRegistry")]
public sealed class M9SyncContractsAndFixturesTests
{
    private static nint s_lastPoppedPool;
    private static int s_popCount;

    private static void RecordPoolPop(nint pool)
    {
        s_lastPoppedPool = pool;
        s_popCount++;
    }

    [Fact]
    public void MF1_D1_ProviderRegistryPrecedenceNarrowHooksAndAutoreleaseScope()
    {
        RaviaDesktopHostRegistry.ResetForTesting();
        try
        {
            // Missing provider throws structured exception naming RID and missing host package.
            DesktopHostProviderException missingWin = Assert.Throws<DesktopHostProviderException>(
                () => RaviaDesktopHostRegistry.GetRequiredDefaultProvider("win-arm64"));
            Assert.Equal("win-arm64", missingWin.RequestedRid);
            Assert.Equal("Ravia.Host.Windows", missingWin.MissingPackageId);
            Assert.Contains("Ravia.Host.Windows", missingWin.Message, StringComparison.Ordinal);

            Assert.Equal("Ravia.Host.MacOS", RaviaDesktopHostRegistry.RecommendHostPackageForRid("osx-arm64"));
            Assert.Equal("Ravia.Host.Linux", RaviaDesktopHostRegistry.RecommendHostPackageForRid("linux-arm64"));
            Assert.Contains("Ravia.Host.MacOS", RaviaDesktopHostRegistry.RecommendHostPackageForRid(null), StringComparison.Ordinal);
            Assert.Contains("Ravia.Host.MacOS", RaviaDesktopHostRegistry.RecommendHostPackageForRid("browser-wasm"), StringComparison.Ordinal);

            var defaultProvider = new FakeDesktopHostProvider("default", "Ravia.Host.Default", interactiveExitCode: 11);
            var builderProvider = new FakeDesktopHostProvider("builder", "Ravia.Host.Builder", interactiveExitCode: 22);
            var explicitProvider = new FakeDesktopHostProvider("explicit", "Ravia.Host.Explicit", interactiveExitCode: 33);

            // Explicit Run(..., provider) does not mutate the global registry.
            var scene = new ComponentScene<TwoWindowFixtureRoot>(new TwoWindowFixtureRoot());
            int rcExplicitNoDefault = RaviaApp.Run(new WindowOptions("Explicit", 640, 480), scene, explicitProvider);
            Assert.Equal(33, rcExplicitNoDefault);
            Assert.False(RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? unsetDefault));
            Assert.Null(unsetDefault);

            // Same-PackageId registration is genuinely idempotent (retains the original instance without mutating it).
            RaviaDesktopHostRegistry.RegisterDefaultProvider(defaultProvider);
            RaviaDesktopHostRegistry.RegisterDefaultProvider(new FakeDesktopHostProvider("default", "ravia.host.default", interactiveExitCode: 99));
            Assert.True(RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? registered));
            Assert.Same(defaultProvider, registered);

            // Distinct-PackageId conflict throws naming both packages.
            DesktopHostProviderException conflict = Assert.Throws<DesktopHostProviderException>(
                () => RaviaDesktopHostRegistry.RegisterDefaultProvider(builderProvider));
            Assert.Equal(2, conflict.ConflictingPackageIds.Count);
            Assert.Contains("Ravia.Host.Builder", conflict.Message, StringComparison.Ordinal);

            // Precedence: explicit param > builder extension > registered default (retains original exit code 11).
            int rcExplicitWins = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseDesktopHostProvider(builderProvider)
                    .UseRoot<TwoWindowFixtureRoot>(),
                explicitProvider);
            Assert.Equal(33, rcExplicitWins);

            int rcBuilderWins = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseDesktopHostProvider(builderProvider)
                    .UseRoot<TwoWindowFixtureRoot>());
            Assert.Equal(22, rcBuilderWins);

            int rcDefaultUsed = RaviaApp.Run(
                RaviaAppBuilder.Create().UseRoot<TwoWindowFixtureRoot>());
            Assert.Equal(11, rcDefaultUsed);

            // WarmupShaderCache consults explicit/registered provider (isolated from RAVIA_RENDERER env overrides).
            string? priorRendererEnv = Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName);
            try
            {
                Environment.SetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName, "software");
                Assert.Equal(0, RaviaApp.WarmupShaderCache(scene: null, RaviaRendererMode.Auto, explicitProvider));
                Assert.Equal(0, explicitProvider.WarmupCallCount);

                Environment.SetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName, null);
                Assert.Equal(0, RaviaApp.WarmupShaderCache(scene: null, RaviaRendererMode.Auto, explicitProvider));
                Assert.Equal(1, explicitProvider.WarmupCallCount);
            }
            finally
            {
                Environment.SetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName, priorRendererEnv);
            }

            // ResolveFailureReporter consults provider default unless explicit reporter wins.
            RaviaAppConfiguration cfgWithoutReporter = RaviaAppBuilder.Create()
                .UseDesktopHostProvider(builderProvider)
                .BuildConfiguration();
            Assert.Same(builderProvider.FailureReporter, cfgWithoutReporter.ResolveFailureReporter(isInteractiveSession: true));

            var customReporter = new RecordingFailureReporter();
            RaviaAppConfiguration cfgWithReporter = RaviaAppBuilder.Create()
                .UseDesktopHostProvider(builderProvider)
                .UseRendererFailureReporter(customReporter)
                .BuildConfiguration();
            Assert.Same(customReporter, cfgWithReporter.ResolveFailureReporter(isInteractiveSession: true));

            // Shared smoke-check path delegates narrow OS hooks, enforces acceptance criteria,
            // wires plugin NativeHostBackend + ExternalTextureHost, emits verification telemetry, and unmounts cleanly.
            var fallbackEvents = new List<string>();
            var nativeHostBackend = new RecordingNativeHostBackend();
            var fallbackPlugin = new TrackingSmokePlugin("fallback", fallbackEvents, nativeHostBackend: nativeHostBackend);
            string gpuTelemetry;
            int smokePass;
            TextWriter origOut = Console.Out;
            using (var gpuOut = new StringWriter())
            {
                Console.SetOut(gpuOut);
                try
                {
                    smokePass = RaviaApp.Run(
                        RaviaAppBuilder.Create()
                            .UseSmokeCheck(enabled: true)
                            .UseRendererArgs(["--renderer=hardware"])
                            .UsePlugin(fallbackPlugin)
                            .UseRoot<NativeHostSmokeRoot>(),
                        explicitProvider);
                }
                finally
                {
                    Console.SetOut(origOut);
                }

                gpuTelemetry = gpuOut.ToString();
            }

            Assert.Equal(0, smokePass);
            Assert.Contains("Mode=ProviderGpuWindow", gpuTelemetry, StringComparison.Ordinal);
            Assert.Contains("O(1) ThemeSwap:        PASS", gpuTelemetry, StringComparison.Ordinal);
            Assert.NotNull(fallbackPlugin.ObservedExternalTextures);
            Assert.Equal(["register:fallback", "dispose:fallback"], fallbackEvents);
            Assert.True(nativeHostBackend.AttachUnderlayCount >= 1);
            Assert.True(nativeHostBackend.DetachUnderlayCount >= 1);
            Assert.True(nativeHostBackend.SetUnderlayModeCallCount >= 1);
            Assert.True(explicitProvider.LastCreatedProbe!.LastSession!.FrameRenderer is FakeFrameRenderer fr && fr.RenderCount >= 1 && fr.CachedRedrawCount >= 1);
            Assert.True(explicitProvider.LastCreatedBackend!.Disposed);
            Assert.True(explicitProvider.LastCreatedProbe.LastSession.Disposed);

            // Provider smoke check enforces shared draw-call budget on GPU (MaxExpectedDrawCalls = 0 or 7 > 1 must fail),
            // while BuiltInCpu mode delegates to EvaluateCpuSmokeGates (accepting any DrawCalls > 0 and SW2 FullRender swap).
            int smokeDrawBudgetFail = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(new SmokeCheckOptions(MaxExpectedDrawCalls: 0u))
                    .UseRendererArgs(["--renderer=hardware"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                explicitProvider);
            Assert.Equal(1, smokeDrawBudgetFail);

            var multiDrawProvider = new FakeDesktopHostProvider("multi-draw", "Ravia.Host.MultiDraw", drawCallsPerFrame: 7u);
            int gpuTooManyDraws = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=hardware"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                multiDrawProvider);
            Assert.Equal(1, gpuTooManyDraws);

            int cpuMultiDrawPass = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=software"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                multiDrawProvider);
            Assert.Equal(0, cpuMultiDrawPass);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, multiDrawProvider.LastCreatedProbe!.LastSession!.FrameRenderer.RendererInfo.ActiveBackend);

            // Forced CPU smoke check inspects actual backend surface state and rejects a live Metal layer handle.
            var leakyMetalBackendProvider = new FakeDesktopHostProvider(
                "leaky-metal",
                "Ravia.Host.LeakyMetal",
                surfaceKind: RaviaSurfaceKind.CoreAnimationLayer,
                primaryHandle: (nint)0x1234);
            int leakyMetalCpuRc = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=software"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                leakyMetalBackendProvider);
            Assert.Equal(1, leakyMetalCpuRc);

            // Direct WindowOptions.BridgeFactory is invoked and disposed during provider smoke checks.
            int bridgeFactoryCalls = 0;
            var bridgeMarker = new TrackingBridgeService();
            var directBridgeScene = new ComponentScene<TwoWindowFixtureRoot>(new TwoWindowFixtureRoot());
            int directBridgeRc = RaviaApp.Run(
                new WindowOptions(
                    "DirectBridge",
                    640,
                    480,
                    SmokeCheckMode: true,
                    BridgeFactory: _ =>
                    {
                        bridgeFactoryCalls++;
                        var services = new RaviaBridgeServices();
                        services.RegisterOrUpdateDefault(bridgeMarker, ownsLifetime: true);
                        return services;
                    }),
                directBridgeScene,
                explicitProvider);
            Assert.Equal(0, directBridgeRc);
            Assert.Equal(1, bridgeFactoryCalls);
            Assert.True(bridgeMarker.Disposed);

            // Managed-only provider (UsesNativeGpuContext == false) with guiAvailable == false must not load ravia_native.
            var headlessManagedProvider = new FakeDesktopHostProvider("managed-headless", "Ravia.Host.ManagedHeadless", guiAvailable: false);
            int headlessManagedRc = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=hardware"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                headlessManagedProvider);
            Assert.Equal(0, headlessManagedRc);

            // Smoke-check teardown unwinding: throwing plugin Dispose() still runs reverse-order plugin
            // cleanup, detaches backend ExternalTextureHost, unmounts scene, and disposes session/backend.
            using var simulatedCtx = new SimulatedWindowHostContext("SmokeWin", 1, new FakeMacOsWindowContext(1, 2, 1));
            var teardownProvider = new FakeDesktopHostProvider("teardown", "Ravia.Host.Teardown", bridgeHostContext: simulatedCtx);
            var teardownEvents = new List<string>();
            var rootForTeardown = new TwoWindowFixtureRoot();
            var teardownScene = new ComponentScene<TwoWindowFixtureRoot>(rootForTeardown);
            var plugin1 = new TrackingSmokePlugin("first", teardownEvents);
            var plugin2 = new TrackingSmokePlugin("second", teardownEvents, throwOnDispose: true);
            InvalidOperationException teardownEx = Assert.Throws<InvalidOperationException>(() =>
                RaviaApp.Run(
                    RaviaAppBuilder.Create()
                        .UseSmokeCheck(enabled: true)
                        .UseRendererArgs(["--renderer=hardware"])
                        .UseScene(teardownScene)
                        .UsePlugin(plugin1)
                        .UsePlugin(plugin2),
                    teardownProvider));
            Assert.Contains("second", teardownEx.Message, StringComparison.Ordinal);
            Assert.Equal(["register:first", "register:second", "dispose:second", "dispose:first"], teardownEvents);
            Assert.Equal(1, rootForTeardown.UnmountCount);
            Assert.Equal(1, teardownProvider.LastCreatedBackend!.ExternalTextureAttachCount);
            Assert.Equal(1, teardownProvider.LastCreatedBackend.ExternalTextureDetachCount);
            Assert.Null(teardownProvider.LastCreatedBackend.AttachedExternalTextureHost);
            Assert.True(teardownProvider.LastCreatedBackend.Disposed);
            Assert.True(teardownProvider.LastCreatedProbe!.LastSession!.Disposed);

            var failingProvider = new FakeDesktopHostProvider("fail", "Ravia.Host.Fail", failProbe: true);
            int smokeFail = RaviaApp.Run(
                RaviaAppBuilder.Create()
                    .UseSmokeCheck(enabled: true)
                    .UseRendererArgs(["--renderer=hardware"])
                    .UseRoot<TwoWindowFixtureRoot>(),
                failingProvider);
            Assert.Equal(1, smokeFail);
            Assert.Equal(1, failingProvider.FailureReporter.CallCount);

            // unsafe AutoreleasePoolScope custom pop callback:
            // zero pool no-op, null callback no-op (never falls through to ObjC), non-zero pops once.
            s_lastPoppedPool = 0;
            s_popCount = 0;
            unsafe
            {
                using (var zeroScope = new AutoreleasePoolScope(0, &RecordPoolPop))
                {
                }

                using (var nullCallbackScope = new AutoreleasePoolScope((nint)0x1234, null))
                {
                }

                Assert.Equal(0, s_popCount);

                using (var liveScope = new AutoreleasePoolScope((nint)0x1234, &RecordPoolPop))
                {
                }
            }

            Assert.Equal(1, s_popCount);
            Assert.Equal((nint)0x1234, s_lastPoppedPool);

            // ICpuBitmapPresenter.ActiveBufferCount defaults to 1 and supports override (2).
            ICpuBitmapPresenter defaultBufPresenter = new DefaultBufferFakePresenter();
            ICpuBitmapPresenter doubleBufPresenter = new FakeCpuBitmapPresenter(bufferCount: 2);
            Assert.Equal(1, defaultBufPresenter.ActiveBufferCount);
            Assert.Equal(2, doubleBufPresenter.ActiveBufferCount);

            // Additive INativeWindowBackend.NativeSurfaceHandles snapshot.
            INativeWindowBackend fakeBackend = new FakeWindowBackend(
                ViewportMetrics.FromLogical(640, 480, 2f),
                RaviaSurfaceKind.Wayland,
                primaryHandle: (nint)0xAAA0,
                secondaryHandle: (nint)0xBBB0);
            RaviaNativeSurfaceHandle snap = fakeBackend.NativeSurfaceHandles;
            Assert.Equal(RaviaSurfaceKind.Wayland, snap.Kind);
            Assert.Equal((nint)0xAAA0, snap.Primary);
            Assert.Equal((nint)0xBBB0, snap.Secondary);
        }
        finally
        {
            RaviaDesktopHostRegistry.ResetForTesting();
        }
    }

    [Fact]
    public void MF3_D3_PortableGraphAndManagedOnlyIsolation()
    {
        string repoRoot = FindRepoRoot();
        string csprojPath = Path.Combine(repoRoot, "tests", "Ravia.Portable.Tests", "Ravia.Portable.Tests.csproj");
        string coreSlnxPath = Path.Combine(repoRoot, "solutions", "Ravia.Core.slnx");
        string assetsPath = Path.Combine(repoRoot, "tests", "Ravia.Portable.Tests", "obj", "project.assets.json");

        Assert.True(File.Exists(csprojPath));
        Assert.True(File.Exists(coreSlnxPath));
        Assert.True(File.Exists(assetsPath), $"Expected restore graph at {assetsPath}");

        string[] forbidden =
        [
            "Ravia.Host.MacOS",
            "Ravia.Host.Windows",
            "Ravia.Host.Linux",
            "Ravia.Host.iOS",
            "Ravia.Host.Android",
            "Ravia.Bridge.MauiEssentials",
            "Ravia.Cli",
            "Ravia.Native.",
            "Microsoft.Maui.Controls",
        ];

        string csprojText = File.ReadAllText(csprojPath);
        string coreSlnxText = File.ReadAllText(coreSlnxPath);

        // Two Android frame rules are compiled from source on stand-in types. Exactly these two links are allowed; any other
        // mention of an Android host still fails below.
        string[] linkedAndroidRules =
        [
            "<Compile Include=\"../../src/Ravia.Host.Android.Core/AndroidChoreographerDriver.cs\" Link=\"Linked/AndroidChoreographerDriver.cs\" />",
            "<Compile Include=\"../../src/Ravia.Host.Android.Core/FrameDeliveryWatch.cs\" Link=\"Linked/FrameDeliveryWatch.cs\" />",
        ];
        string projectGraphText = csprojText;
        foreach (string link in linkedAndroidRules)
        {
            Assert.Contains(link, projectGraphText, StringComparison.Ordinal);
            projectGraphText = projectGraphText.Replace(link, "", StringComparison.Ordinal);
        }

        foreach (string bad in forbidden)
        {
            Assert.DoesNotContain(bad, projectGraphText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(bad, coreSlnxText, StringComparison.OrdinalIgnoreCase);
        }

        // Verify ManagedOnly mode is configured on Ravia.Portable.Tests.
        XDocument doc = XDocument.Parse(csprojText);
        string? nativeMode = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "RaviaNativeMode")?.Value;
        Assert.Equal("ManagedOnly", nativeMode);

        // Verify transitive restore graph in project.assets.json has zero forbidden OS hosts/workloads/native packages.
        using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
        if (assets.RootElement.TryGetProperty("libraries", out JsonElement libs))
        {
            foreach (JsonProperty lib in libs.EnumerateObject())
            {
                foreach (string bad in forbidden)
                {
                    Assert.DoesNotContain(bad, lib.Name, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Verify no native desktop library was staged into Ravia.Portable.Tests output directory.
        string outputDir = AppContext.BaseDirectory;
        Assert.False(File.Exists(Path.Combine(outputDir, "libravia_native.dylib")));
        Assert.False(File.Exists(Path.Combine(outputDir, "libravia_native.so")));
        Assert.False(File.Exists(Path.Combine(outputDir, "ravia_native.dll")));
    }

    [Fact]
    public async Task MF4_D4_TypedHostAccessLifecycleStateMachineWaylandAndRecycledHandles()
    {
        var macCtx = new FakeMacOsWindowContext((nint)0x1001, (nint)0x1002, WindowGeneration: 1);
        var winCtx = new FakeWindowsHostContext((nint)0x2001, (nint)0x2002, WindowGeneration: 2);
        var waylandCtx = new FakeLinuxHostContext(LinuxDisplayBackend.Wayland, (nint)0x3001, (nint)0x3002, WindowGeneration: 3, SupportsNativeViewEmbedding: false);
        var x11Ctx = new FakeLinuxHostContext(LinuxDisplayBackend.X11, (nint)0x0040_0001, (nint)0x4002, WindowGeneration: 4, SupportsNativeViewEmbedding: true);
        var noneLinuxCtx = new FakeLinuxHostContext(LinuxDisplayBackend.None, 0, 0, WindowGeneration: 5, SupportsNativeViewEmbedding: false);

        using var window1 = new SimulatedWindowHostContext("Window 1", 1, macCtx);
        using var window2 = new SimulatedWindowHostContext("Window 2", 2, waylandCtx);
        using var winHost = new SimulatedWindowHostContext("Win", 3, winCtx);
        using var x11Host = new SimulatedWindowHostContext("X11", 4, x11Ctx);
        using var headlessLinux = new SimulatedWindowHostContext("HeadlessLinux", 5, noneLinuxCtx);
        using var noOsExt = new SimulatedWindowHostContext("Headless", 6, osContext: null);

        Assert.True(window1.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? resolvedMac));
        Assert.Equal((nint)0x1001, resolvedMac!.NsWindowHandle);
        Assert.False(window1.TryGetHostExtension<IWindowsHostContext>(out IWindowsHostContext? missingWin));
        Assert.Null(missingWin);

        Assert.True(winHost.TryGetHostExtension<IWindowsHostContext>(out IWindowsHostContext? resolvedWin));
        Assert.Equal((nint)0x2001, resolvedWin!.Hwnd);
        Assert.Equal((nint)0x2002, resolvedWin.HInstance);

        // Wayland reports SupportsNativeViewEmbedding == false while service context remains usable.
        Assert.True(window2.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? resolvedWayland));
        Assert.Equal(LinuxDisplayBackend.Wayland, resolvedWayland!.Backend);
        Assert.False(resolvedWayland.SupportsNativeViewEmbedding);

        Assert.True(x11Host.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? resolvedX11));
        Assert.Equal(LinuxDisplayBackend.X11, resolvedX11!.Backend);
        Assert.True(resolvedX11.SupportsNativeViewEmbedding);

        Assert.True(headlessLinux.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? resolvedNone));
        Assert.Equal(LinuxDisplayBackend.None, resolvedNone!.Backend);
        Assert.False(noOsExt.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? missingLinux));
        Assert.Null(missingLinux);

        // Lifecycle ordering, re-entrant unsubscribe idempotency, and post-close suppression.
        var w2Events = new List<HostWindowLifecycleEvent>();
        IDisposable? selfRemovingSub = null;
        int selfRemovingCalls = 0;
        selfRemovingSub = window2.Lifecycle.Subscribe(evt =>
        {
            selfRemovingCalls++;
            if (evt == HostWindowLifecycleEvent.Activated)
            {
                selfRemovingSub?.Dispose();
                selfRemovingSub?.Dispose(); // idempotent double dispose
            }
        });
        using IDisposable sub2 = window2.Lifecycle.Subscribe(evt => w2Events.Add(evt));

        // Creation order: normal events before Created and duplicate Created are suppressed.
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Activated));
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.DpiChanged));
        Assert.True(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        Assert.True(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Activated));
        Assert.True(window2.Lifecycle.Publish(HostWindowLifecycleEvent.DpiChanged));
        Assert.Equal(2, selfRemovingCalls); // Created + Activated, then unsubscribed

        // Worker posts to Window 2 before and after close; Window 1 stays unaffected.
        int w1Delivered = 0;
        int w2Delivered = 0;
        Assert.True(window1.TryPostMainThreadAction(() => w1Delivered++));
        Assert.True(window2.TryPostMainThreadAction(() => w2Delivered++));

        window2.RequestClose();
        Assert.True(window2.Lifecycle.IsClosed);
        Assert.True(window2.ShutdownToken.IsCancellationRequested);
        Assert.False(window2.TryPostMainThreadAction(() => w2Delivered++));
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Activated));
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Closing));
        Assert.False(window2.Lifecycle.Publish(HostWindowLifecycleEvent.Closed));

        // Subscribing after Closed returns no-op without invoking callback.
        int postCloseCalls = 0;
        using (window2.Lifecycle.Subscribe(_ => postCloseCalls++))
        {
            Assert.Equal(0, postCloseCalls);
        }

        Assert.Equal(1, window1.DrainPostedActions());
        Assert.Equal(0, window2.DrainPostedActions());
        Assert.Equal(1, w1Delivered);
        Assert.Equal(0, w2Delivered);
        Assert.Equal(
            [
                HostWindowLifecycleEvent.Created,
                HostWindowLifecycleEvent.Activated,
                HostWindowLifecycleEvent.DpiChanged,
                HostWindowLifecycleEvent.Closing,
                HostWindowLifecycleEvent.Closed,
            ],
            w2Events);

        // Recycled OS handle value gets strictly higher WindowGeneration.
        var recycledHandleCtx = new FakeMacOsWindowContext(macCtx.NsWindowHandle, macCtx.NsViewHandle, WindowGeneration: 99);
        using var reopened = new SimulatedWindowHostContext("Window 1 Reopened", 99, recycledHandleCtx);
        Assert.True(reopened.Lifecycle.WindowGeneration > window1.Lifecycle.WindowGeneration);
        Assert.Throws<ArgumentOutOfRangeException>(() => new HostWindowLifecycleCoordinator(0));

        // Subscriber exception isolation: throwing subscriber #1 still lets subscriber #2 clean up
        // on Closing/Closed, sets IsClosed == true, and rethrows single or AggregateException.
        using var singleThrowCoord = new HostWindowLifecycleCoordinator(10);
        var singleHealthyEvents = new List<HostWindowLifecycleEvent>();
        using IDisposable singleBadSub = singleThrowCoord.Subscribe(evt =>
        {
            if (evt == HostWindowLifecycleEvent.Closed)
            {
                throw new InvalidOperationException("sub1 closed fault");
            }
        });
        using IDisposable singleGoodSub = singleThrowCoord.Subscribe(evt => singleHealthyEvents.Add(evt));
        Assert.True(singleThrowCoord.Publish(HostWindowLifecycleEvent.Closing));
        InvalidOperationException singleFault = Assert.Throws<InvalidOperationException>(
            () => singleThrowCoord.Publish(HostWindowLifecycleEvent.Closed));
        Assert.Contains("sub1", singleFault.Message, StringComparison.Ordinal);
        Assert.True(singleThrowCoord.IsClosed);
        Assert.Equal([HostWindowLifecycleEvent.Closing, HostWindowLifecycleEvent.Closed], singleHealthyEvents);

        using var multiThrowCoord = new HostWindowLifecycleCoordinator(11);
        int multiHealthyCalls = 0;
        using IDisposable multiBad1 = multiThrowCoord.Subscribe(_ => throw new InvalidOperationException("fault-a"));
        using IDisposable multiGood = multiThrowCoord.Subscribe(_ => multiHealthyCalls++);
        using IDisposable multiBad2 = multiThrowCoord.Subscribe(_ => throw new ArgumentException("fault-b"));
        AggregateException agg = Assert.Throws<AggregateException>(
            () => multiThrowCoord.Publish(HostWindowLifecycleEvent.Closed));
        Assert.Equal(2, agg.InnerExceptions.Count);
        Assert.Equal(1, multiHealthyCalls);
        Assert.True(multiThrowCoord.IsClosed);

        // Re-entrant Publish(Closed) inside Closing serializes strictly: subscriber #2 sees Closing (IsClosed=false)
        // before Closed (IsClosed=true), ShutdownToken is already canceled during Closing & Closed, and never receives Closing after terminal closure.
        using var reentrantCtx = new SimulatedWindowHostContext("Reentrant", 12, new FakeMacOsWindowContext(7, 8, 12));
        var sub2Trace = new List<(HostWindowLifecycleEvent Event, bool IsClosed, bool ShutdownCanceled)>();
        bool postInsideClosingAccepted = true;
        using IDisposable reentrantSub1 = reentrantCtx.Lifecycle.Subscribe(evt =>
        {
            if (evt == HostWindowLifecycleEvent.Closing)
            {
                postInsideClosingAccepted = reentrantCtx.TryPostMainThreadAction(static () => { });
                _ = reentrantCtx.Lifecycle.Publish(HostWindowLifecycleEvent.Closed);
            }
        });
        using IDisposable reentrantSub2 = reentrantCtx.Lifecycle.Subscribe(evt =>
            sub2Trace.Add((evt, reentrantCtx.Lifecycle.IsClosed, reentrantCtx.ShutdownToken.IsCancellationRequested)));

        Assert.True(reentrantCtx.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        reentrantCtx.RequestClose();
        Assert.False(postInsideClosingAccepted);
        Assert.Equal(
            [
                (HostWindowLifecycleEvent.Created, false, false),
                (HostWindowLifecycleEvent.Closing, false, true),
                (HostWindowLifecycleEvent.Closed, true, true),
            ],
            sub2Trace);

        // Concurrent background-thread posting racing with main-thread close never executes stale work post-close.
        using var concurrentCtx = new SimulatedWindowHostContext("Concurrent", 13, new FakeMacOsWindowContext(9, 10, 13));
        Assert.True(concurrentCtx.Lifecycle.Publish(HostWindowLifecycleEvent.Created));
        int executedAfterClose = 0;
        using var startGate = new ManualResetEventSlim(false);
        Task bgPoster = Task.Run(() =>
        {
            startGate.Wait();
            for (int i = 0; i < 2000; i++)
            {
                _ = concurrentCtx.TryPostMainThreadAction(() =>
                {
                    if (concurrentCtx.Lifecycle.IsClosed)
                    {
                        Interlocked.Increment(ref executedAfterClose);
                    }
                });
            }
        });
        startGate.Set();
        concurrentCtx.RequestClose();
        await bgPoster;
        Assert.Equal(0, concurrentCtx.DrainPostedActions());
        Assert.Equal(0, executedAfterClose);
    }

    [Fact]
    public void MF6_PortableOsExceptionAuditExternalTextureAndShortcuts()
    {
        // ExternalTextureHost fence fd cleanup uses injectable callback without calling OS libc close.
        var closedFds = new List<int>();
        using var extHost = new ExternalTextureHost(
            tryPostToUiThread: static action =>
            {
                action();
                return true;
            },
            closeFenceFd: fd => closedFds.Add(fd));

        ExternalTextureId id = extHost.RegisterTexture();
        Assert.True(extHost.PublishAndroidHardwareBuffer(id, hardwareBufferPtr: (nint)0x5000, width: 64, height: 64, fenceFd: 42));
        // Overwriting an unconsumed frame retires previous fence fd via custom callback.
        Assert.True(extHost.PublishAndroidHardwareBuffer(id, hardwareBufferPtr: (nint)0x6000, width: 64, height: 64, fenceFd: 43));
        extHost.UnregisterTexture(id);
        Assert.Contains(42, closedFds);
        Assert.Contains(43, closedFds);

        // ShortcutChord + InteractionController.PlatformPrimaryModifier are independent of host OS.
        ShortcutChord saveChord = ShortcutChord.Primary(KeyCode.S);
        Assert.True(saveChord.Matches(KeyCode.S, KeyModifiers.Meta, isRepeat: false, isTextInputFocused: false, KeyModifiers.Meta));
        Assert.False(saveChord.Matches(KeyCode.S, KeyModifiers.Control, isRepeat: false, isTextInputFocused: false, KeyModifiers.Meta));
        Assert.True(saveChord.Matches(KeyCode.S, KeyModifiers.Control, isRepeat: false, isTextInputFocused: false, KeyModifiers.Control));

        var controller = new InteractionController { PlatformPrimaryModifier = KeyModifiers.Control };
        Assert.Equal(KeyModifiers.Control, controller.PlatformPrimaryModifier);
        controller.PlatformPrimaryModifier = KeyModifiers.Meta;
        Assert.Equal(KeyModifiers.Meta, controller.PlatformPrimaryModifier);
    }

    [Fact]
    public void MF7_TwoWindowSharedFixtureAndZeroByteSteadyStateGc()
    {
        var provider = new FakeDesktopHostProvider("fixture", "Ravia.Host.Fixture");
        var windowOpts1 = new WindowOptions("W1", 400f, 240f);
        var windowOpts2 = new WindowOptions("W2", 400f, 240f);

        using INativeWindowBackend backend1 = provider.CreateWindowBackend(windowOpts1, createGpuSurface: false);
        using IDesktopRendererStartupProbe probe1 = provider.CreateStartupProbe(backend1, windowOpts1, backend1.CurrentMetrics);
        Span<RaviaRendererAttemptRecord> attempts1 = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        var req1 = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: backend1.CurrentMetrics.PhysicalWidth,
            PhysicalHeight: backend1.CurrentMetrics.PhysicalHeight,
            DpiScale: backend1.CurrentMetrics.DpiScale,
            MaxImageCacheBytes: windowOpts1.MaxImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: null);
        RaviaRendererSelectionResult sel1 = RaviaRendererSelector.Select(probe1, in req1, attempts1, out _);
        Assert.True(sel1.Succeeded);
        using IDesktopWindowRendererSession session1 = probe1.TakeSession(context: null, in sel1, backend1.CurrentMetrics.DpiScale);

        var root1 = new TwoWindowFixtureRoot();
        var scene1 = new ComponentScene<TwoWindowFixtureRoot>(root1);
        using var arena1 = new FrameArena();
        var controller1 = new FrameLoopController(scene1, arena1, session1.FrameRenderer, backend1.CurrentMetrics);
        using var ctx1 = new SimulatedWindowHostContext("W1", 1, new FakeMacOsWindowContext(1, 2, 1));

        // Initial render of Window 1.
        Assert.Equal(FrameStepKind.FullRender, controller1.StepIfDirty().Kind);

        // Exercise editor text input (Tab -> TextInput -> HandleTextInput) and keyboard-activated button
        // clicks (Tab -> Open Window -> Enter, Tab -> Increment -> Enter) through FrameLoopController.
        Assert.True(controller1.HandleKeyDown(KeyCode.Tab));
        Assert.Equal(FrameStepKind.FullRender, controller1.StepIfDirty().Kind);
        Assert.True(controller1.HandleTextInput("hello"u8));
        Assert.Equal(FrameStepKind.FullRender, controller1.StepIfDirty().Kind);

        Assert.True(controller1.HandleKeyDown(KeyCode.Tab)); // focus OpenSecondWindowKey
        _ = controller1.StepIfDirty();
        Assert.True(controller1.HandleKeyDown(KeyCode.Enter)); // triggers OpenSecondWindowKey click
        Assert.Equal(1, root1.OpenRequests);
        Assert.Equal(FrameStepKind.FullRender, controller1.StepIfDirty().Kind);

        // Open Window 2 via FakeDesktopHostProvider in response to Window 1's Open Window action.
        using INativeWindowBackend backend2 = provider.CreateWindowBackend(windowOpts2, createGpuSurface: false);
        using IDesktopRendererStartupProbe probe2 = provider.CreateStartupProbe(backend2, windowOpts2, backend2.CurrentMetrics);
        Span<RaviaRendererAttemptRecord> attempts2 = stackalloc RaviaRendererAttemptRecord[RaviaRendererSelector.MaxTotalAttempts];
        var req2 = new RaviaRendererSelectionRequest(
            AppRequestedMode: RaviaRendererMode.Auto,
            PhysicalWidth: backend2.CurrentMetrics.PhysicalWidth,
            PhysicalHeight: backend2.CurrentMetrics.PhysicalHeight,
            DpiScale: backend2.CurrentMetrics.DpiScale,
            MaxImageCacheBytes: windowOpts2.MaxImageCacheBytes,
            RequireCpuPresenter: true,
            InheritedBackend: null,
            InheritedPolicyResolution: null);
        RaviaRendererSelectionResult sel2 = RaviaRendererSelector.Select(probe2, in req2, attempts2, out _);
        Assert.True(sel2.Succeeded);
        using IDesktopWindowRendererSession session2 = probe2.TakeSession(context: null, in sel2, backend2.CurrentMetrics.DpiScale);

        var root2 = new TwoWindowFixtureRoot();
        var scene2 = new ComponentScene<TwoWindowFixtureRoot>(root2);
        using var arena2 = new FrameArena();
        var controller2 = new FrameLoopController(scene2, arena2, session2.FrameRenderer, backend2.CurrentMetrics);
        using var ctx2 = new SimulatedWindowHostContext("W2", 2, new FakeMacOsWindowContext(3, 4, 2));

        Assert.Equal(FrameStepKind.FullRender, controller2.StepIfDirty().Kind);

        // Worker posts an update to Window 2 while Window 1 is idle.
        Assert.True(ctx2.TryPostMainThreadAction(() => root2.ApplyWorkerUpdate("from-worker", 1)));
        Assert.Equal(1, ctx2.DrainPostedActions());
        Assert.Equal(FrameStepKind.Idle, controller1.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, controller2.StepIfDirty().Kind);
        Assert.Equal(1, root2.Counter);

        // Close Window 2 with another update queued; Window 1 remains usable and idle produces 0 frames.
        Assert.True(ctx2.TryPostMainThreadAction(() => root2.ApplyWorkerUpdate("stale", 10)));
        ctx2.RequestClose();
        Assert.Equal(0, ctx2.DrainPostedActions());
        Assert.Equal(1, root2.Counter);

        // Focus IncrementKey on Window 1 so steady-state Enter dispatches a real OnEvent click + render.
        Assert.True(controller1.HandleKeyDown(KeyCode.Tab));
        _ = controller1.StepIfDirty();
        Assert.True(controller1.HandleKeyDown(KeyCode.Enter));
        Assert.Equal(1, root1.Counter);
        Assert.Equal(FrameStepKind.FullRender, controller1.StepIfDirty().Kind);

        // Warm steady-state loop on Window 1 (keyboard input + render + idle + lifecycle property reads).
        for (int i = 0; i < 8; i++)
        {
            _ = controller1.HandleKeyDown(KeyCode.Enter);
            _ = controller1.StepIfDirty();
            _ = controller1.StepIfDirty();
        }

        int counterBeforeGc = root1.Counter;
        int framesBeforeGc = controller1.TotalPresentedFrames;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            bool closed = ctx1.Lifecycle.IsClosed;
            long gen = ctx1.Lifecycle.WindowGeneration;
            if (closed || gen <= 0)
            {
                throw new InvalidOperationException("Unexpected closed/invalid window.");
            }

            if (!controller1.HandleKeyDown(KeyCode.Enter))
            {
                throw new InvalidOperationException("Expected Enter key to trigger Increment button.");
            }

            FrameStepResult rendered = controller1.StepIfDirty();
            FrameStepResult idle = controller1.StepIfDirty();
            if (rendered.Kind != FrameStepKind.FullRender || idle.Kind != FrameStepKind.Idle)
            {
                throw new InvalidOperationException("Unexpected frame step kind.");
            }
        }

        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocDelta);
        Assert.Equal(counterBeforeGc + 60, root1.Counter);
        Assert.Equal(framesBeforeGc + 60, controller1.TotalPresentedFrames);

        // Subsequent idle interval produces 0 frames.
        int framesAtIdleStart = controller1.TotalPresentedFrames;
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(FrameStepKind.Idle, controller1.StepIfDirty().Kind);
        }

        Assert.Equal(framesAtIdleStart, controller1.TotalPresentedFrames);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
