using System.Collections.Concurrent;
using System.Reflection;
using Acme.Controls;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Portable <c>ManagedOnly</c> <c>D9b</c> (<c>M16d.2</c>) platform appearance verification covering
/// <see cref="MobileOverlayAppearancePolicy"/> (<c>MF1</c>),
/// <see cref="HostAppearanceCoordinator.TryReloadProvider"/> atomic versioning, rejection, <c>StyleImpact.None</c>
/// metadata updates, and concurrent reader safety (<c>MF6</c>),
/// <see cref="AppearanceHostWiring"/> two-phase registration &amp; rollback, and
/// <see cref="RaviaEmbeddedRuntime"/> <c>SharedBridge</c> isolation, constructor failure cleanup,
/// initial <see cref="AccessibilityPreferences"/> seeding, and <c>postAppearanceFlush</c> coalescing (<c>MF7</c>),
/// plus <c>0 B</c> steady-state GC proofs (<c>MF8</c>).
/// </summary>
public sealed class LaneDM16PlatformAppearancePortableTests
{
    [Fact]
    public void MF1_MobileOverlayAppearancePolicy_CoversAllBranchesAndZeroGc()
    {
        // 1. Not first responder never reloads or defers regardless of traits or marked text.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: false,
                traitsChanged: true,
                nonAppearanceTraitChanged: true,
                hasMarkedText: true,
                previouslyDeferred: true));

        // 2. Non-appearance trait changes reload immediately even during active IME marked text.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: true, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: true,
                nonAppearanceTraitChanged: true,
                hasMarkedText: true,
                previouslyDeferred: true));

        // 3. Appearance-only change during active marked text defers without reloading.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: true),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: true,
                nonAppearanceTraitChanged: false,
                hasMarkedText: true,
                previouslyDeferred: false));

        // 4. Subsequent sync while still composing with traitsChanged == false preserves deferred latch.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: true),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: false,
                nonAppearanceTraitChanged: false,
                hasMarkedText: true,
                previouslyDeferred: true));

        // 5. No traits changed and not previously deferred while composing -> neither reload nor defer.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: false,
                nonAppearanceTraitChanged: false,
                hasMarkedText: true,
                previouslyDeferred: false));

        // 6. Composition completes (hasMarkedText == false) -> flushes deferred reload even when traitsChanged == false!
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: true, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: false,
                nonAppearanceTraitChanged: false,
                hasMarkedText: false,
                previouslyDeferred: true));

        // 7. Appearance-only change without marked text reloads immediately.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: true, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: true,
                nonAppearanceTraitChanged: false,
                hasMarkedText: false,
                previouslyDeferred: false));

        // 8. Clean steady-state sync without marked text -> no-op.
        Assert.Equal(
            new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: false),
            MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(
                isFirstResponder: true,
                traitsChanged: false,
                nonAppearanceTraitChanged: false,
                hasMarkedText: false,
                previouslyDeferred: false));

        // 9. Android LayoutParams skip logic: first layout always true; unchanged bounds false; any delta true.
        Assert.True(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(false, 10, 20, 200, 40, 10, 20, 200, 40));
        Assert.False(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 20, 200, 40));
        Assert.True(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 12, 20, 200, 40));
        Assert.True(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 22, 200, 40));
        Assert.True(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 20, 210, 40));
        Assert.True(MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 20, 200, 44));

        // 10. Android FontWeight normalization & legacy bold fallback boundary.
        Assert.Equal(400, MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(0, out bool bold0));
        Assert.False(bold0);
        Assert.Equal(599, MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(599, out bool bold599));
        Assert.False(bold599);
        Assert.Equal(600, MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(600, out bool bold600));
        Assert.True(bold600);
        Assert.Equal(1000, MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(1500, out bool bold1500));
        Assert.True(bold1500);

        // 11. 0 B steady-state GC across all pure helpers.
        for (int w = 0; w < 8; w++)
        {
            _ = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(true, true, false, true, false);
            _ = MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 20, 200, 40);
            _ = MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(700, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 256; i++)
        {
            _ = MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews(true, (i & 1) == 0, false, (i & 2) == 0, (i & 4) == 0);
            _ = MobileOverlayAppearancePolicy.ShouldUpdateAndroidLayoutParams(true, 10, 20, 200, 40, 10, 20, 200, 40);
            _ = MobileOverlayAppearancePolicy.NormalizeAndroidFontWeight(600, out _);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public async Task MF6_TryReloadProvider_AtomicSwapRejectionStyleImpactNoneAndConcurrentReads()
    {
        var uiQueue = new Queue<Action>();
        IStyleProvider glassV1 = CreateImmutableGlass(version: 1u, darkBgHex: 0x101828FFu, buttonWidth: 96f);
        IStyleProvider glassV2 = CreateImmutableGlass(version: 2u, darkBgHex: 0x1B263BFFu, buttonWidth: 112f);
        IStyleProvider glassV3NoImpact = CreateImmutableGlass(version: 3u, darkBgHex: 0x1B263BFFu, buttonWidth: 112f);
        var glassZeroVersion = new VersionedGlassProvider(version: 0u, darkBgHex: 0x111111FFu, buttonWidth: 96f);
        IStyleProvider glassStaleV2 = CreateImmutableGlass(version: 2u, darkBgHex: 0x222222FFu, buttonWidth: 96f);
        IStyleProvider glassEqualV3 = CreateImmutableGlass(version: 3u, darkBgHex: 0x333333FFu, buttonWidth: 96f);
        var unknownSystem = new VersionedGlassProvider(version: 5u, darkBgHex: 0x444444FFu, buttonWidth: 96f, idOverride: DesignSystemId.FromName("Unregistered"));
        var invalidId = new VersionedGlassProvider(version: 5u, darkBgHex: 0x444444FFu, buttonWidth: 96f, idOverride: DesignSystemId.None);

        using var coordinator = new HostAppearanceCoordinator(
            [M16FakeStyleProviders.Default, glassV1, M16FakeStyleProviders.Compact],
            initialSystem: M16FakeStyleProviders.GlassId,
            initialColorScheme: ColorScheme.System,
            initialOsScheme: SystemColorScheme.Light,
            postToUiThread: action =>
            {
                uiQueue.Enqueue(action);
                return true;
            },
            isUiThread: static () => true,
            coalesceNotifications: true);

        var targetA = new FakeStyleInvalidationTarget();
        var targetB = new FakeStyleInvalidationTarget();
        using IWindowAppearanceHandle winA = coordinator.AttachWindow(targetA);
        using IWindowAppearanceHandle winB = coordinator.AttachWindow(targetB);

        // Pin Window B to Compact so Glass reloads leave Window B untouched.
        Assert.True(winB.SetDesignSystem(M16FakeStyleProviders.CompactId));
        DrainQueue(uiQueue);
        int bCallsBefore = targetB.CallCount;
        Assert.Same(glassV1, winA.ActiveProvider);
        Assert.Same(M16FakeStyleProviders.Compact, winB.ActiveProvider);

        // Reject invalid inputs before any valid reload: 0 mutation, 0 queued posts.
        Assert.False(coordinator.TryReloadProvider(null));
        Assert.False(coordinator.TryReloadProvider(invalidId));
        Assert.False(coordinator.TryReloadProvider(glassZeroVersion));
        Assert.False(coordinator.TryReloadProvider(unknownSystem));
        Assert.False(coordinator.TryReloadProvider(glassV1)); // same reference & equal version
        Assert.Empty(uiQueue);
        Assert.Same(glassV1, coordinator.ActiveProvider);
        Assert.Same(glassV1, winA.ActiveProvider);
        Assert.Equal(0, targetA.CallCount);

        // Valid reload Glass v1 -> v2 notifies Window A only; Window B on Compact does 0 work.
        Assert.True(coordinator.TryReloadProvider(glassV2));
        Assert.Single(uiQueue);
        DrainQueue(uiQueue);
        Assert.Same(glassV2, coordinator.ActiveProvider);
        Assert.Same(glassV2, winA.ActiveProvider);
        Assert.Equal(1, targetA.CallCount);
        Assert.Equal(bCallsBefore, targetB.CallCount);

        // Same-ID reload with identical rules & palettes (StyleImpact.None) still updates ActiveProvider without invalidating!
        uint styleVersionBeforeV3 = winA.Current.StyleVersion;
        Assert.True(coordinator.TryReloadProvider(glassV3NoImpact));
        DrainQueue(uiQueue);
        Assert.Same(glassV3NoImpact, coordinator.ActiveProvider);
        Assert.Same(glassV3NoImpact, winA.ActiveProvider);
        Assert.Equal(1, targetA.CallCount);
        Assert.Equal(styleVersionBeforeV3, winA.Current.StyleVersion);
        Assert.Equal(bCallsBefore, targetB.CallCount);

        // Reject stale (v2) and equal (v3) reloads; last-good v3 survives subsequent OS Dark switch!
        Assert.False(coordinator.TryReloadProvider(glassStaleV2));
        Assert.False(coordinator.TryReloadProvider(glassEqualV3));
        Assert.Empty(uiQueue);
        Assert.Same(glassV3NoImpact, coordinator.ActiveProvider);

        coordinator.SetOsColorScheme(SystemColorScheme.Dark);
        DrainQueue(uiQueue);
        Assert.Same(glassV3NoImpact, winA.ActiveProvider);
        Assert.Equal(SystemColorScheme.Dark, winA.Current.EffectiveColorScheme);
        Assert.Equal(2, targetA.CallCount);
        Assert.Equal(StyleImpact.PaletteOnly, targetA.LastImpact);
        Assert.Equal(glassV3NoImpact.DarkPaletteOverride!.Value.GetColor(ThemeColorId.AppBackground),
            coordinator.ResolvePalette(winA.ActiveProvider, SystemColorScheme.Dark).GetColor(ThemeColorId.AppBackground));

        // Concurrent TryFindProvider / ActiveProvider readers while reloading v4..v64 (Volatile safety).
        var errors = new ConcurrentQueue<Exception>();
        using var initialReadReady = new CountdownEvent(4);
        using var doneCts = new CancellationTokenSource();
        long readCount = 0;
        Task[] readers = new Task[4];
        for (int t = 0; t < readers.Length; t++)
        {
            readers[t] = Task.Run(() =>
            {
                bool signaled = false;
                try
                {
                    while (!doneCts.IsCancellationRequested)
                    {
                        if (!coordinator.TryGetProvider(M16FakeStyleProviders.GlassId, out IStyleProvider? found) ||
                            found.Id != M16FakeStyleProviders.GlassId ||
                            found.Version < 3u)
                        {
                            errors.Enqueue(new InvalidOperationException("Unexpected provider during concurrent reload."));
                            return;
                        }

                        Interlocked.Increment(ref readCount);
                        if (!signaled)
                        {
                            signaled = true;
                            initialReadReady.Signal();
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
                finally
                {
                    if (!signaled)
                    {
                        initialReadReady.Signal();
                    }
                }
            });
        }

        try
        {
            Assert.True(initialReadReady.Wait(TimeSpan.FromSeconds(10)), "Timed out waiting for concurrent readers to complete their initial read.");

            IStyleProvider firstNext = CreateImmutableGlass(4u, darkBgHex: 0x1B263BFFu, buttonWidth: 112f);
            Assert.True(coordinator.TryReloadProvider(firstNext));
            DrainQueue(uiQueue);

            long readsAfterFirstCommit = Volatile.Read(ref readCount);
            Assert.True(
                SpinWait.SpinUntil(() => Volatile.Read(ref readCount) > readsAfterFirstCommit || !errors.IsEmpty, TimeSpan.FromSeconds(5)),
                "Timed out waiting for a concurrent reader to observe a read between commit 1 and subsequent commits.");

            for (uint v = 5u; v <= 64u; v++)
            {
                IStyleProvider next = CreateImmutableGlass(v, darkBgHex: 0x1B263BFFu, buttonWidth: 112f);
                Assert.True(coordinator.TryReloadProvider(next));
                DrainQueue(uiQueue);
            }
        }
        finally
        {
            doneCts.Cancel();
            await Task.WhenAll(readers);
        }

        Assert.Empty(errors);
        Assert.True(Volatile.Read(ref readCount) >= readers.Length + 1, "Expected concurrent readers to overlap commits.");
        Assert.Equal(64u, coordinator.ActiveProvider!.Version);

        // 0 B steady-state GC for rejected reloads and alternating valid reloads (pre-allocated providers).
        var preAlloc = new IStyleProvider[16];
        for (int i = 0; i < preAlloc.Length; i++)
        {
            preAlloc[i] = CreateImmutableGlass(100u + (uint)i, darkBgHex: 0x1B263BFFu, buttonWidth: 112f);
        }

        for (int w = 0; w < 4; w++)
        {
            _ = coordinator.TryReloadProvider(glassZeroVersion);
            _ = coordinator.TryReloadProvider(glassStaleV2);
            _ = coordinator.TryReloadProvider(preAlloc[w]);
            DrainQueue(uiQueue);
        }

        long beforeGc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 4; i < preAlloc.Length; i++)
        {
            _ = coordinator.TryReloadProvider(null);
            _ = coordinator.TryReloadProvider(glassZeroVersion);
            _ = coordinator.TryReloadProvider(glassStaleV2);
            _ = coordinator.TryReloadProvider(preAlloc[i]);
            DrainQueue(uiQueue);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeGc);

        // Disposed coordinator rejects TryReloadProvider cleanly.
        coordinator.Dispose();
        Assert.False(coordinator.TryReloadProvider(new VersionedGlassProvider(999u, 0x111111FFu, 100f)));
    }

    [Fact]
    public void MF7_EmbeddedRuntime_SharedBridgeIsolationTwoPhaseOrderingRollbackAndCoalescing()
    {
        // 1. Owned bridge: plugin during ApplyToHost resolves IAppearanceService, initial AccessibilityPreferences
        //    seed Frame 1 (Dark + HighContrast + ReducedTransparency), and postAppearanceFlush coalesces!
        IAppearanceService? pluginObservedAppearance = null;
        int pluginDisposedCount = 0;
        var flushQueue = new Queue<Action>();
        int flushPosts = 0;

        RaviaAppConfiguration ownedConfig = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .UseAppearance(
                M16FakeStyleProviders.All,
                initialSystem: M16FakeStyleProviders.GlassId,
                initialColorScheme: ColorScheme.System)
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    if (ctx.Bridge.TryGetService<IAppearanceService>(out IAppearanceService? svc))
                    {
                        pluginObservedAppearance = svc;
                    }
                },
                onDispose: () => pluginDisposedCount++))
            .BuildConfiguration();

        var initialPrefs = new AccessibilityPreferences(
            prefersReducedTransparency: true,
            prefersHighContrast: true,
            systemColorScheme: SystemColorScheme.Dark);
        var renderer = new PortableTrackingRenderer();

        using (var ownedRuntime = new RaviaEmbeddedRuntime(
            ownedConfig,
            new PortableHostContext(),
            initialRenderer: renderer,
            initialMetrics: ViewportMetrics.FromLogical(640f, 480f, 1f),
            initialAccessibilityPreferences: initialPrefs,
            postAppearanceFlush: action =>
            {
                flushPosts++;
                flushQueue.Enqueue(action);
                return true;
            }))
        {
            Assert.NotNull(pluginObservedAppearance);
            Assert.NotNull(ownedRuntime.Appearance);
            Assert.Equal(SystemColorScheme.Dark, ownedRuntime.Appearance!.Current.EffectiveColorScheme);
            Assert.True(ownedRuntime.Controller.AccessibilityPreferences.PrefersHighContrast);
            Assert.True(ownedRuntime.Controller.AccessibilityPreferences.PrefersReducedTransparency);
            Assert.True(ownedRuntime.Controller.AccessibilityPreferences.ShouldDegradeGlass);

            // Frame 1 renders once; back-to-back main-thread mutations coalesce into 1 post & 1 frame.
            Assert.Equal(FrameStepKind.FullRender, ownedRuntime.StepIfDirty().Kind);
            int rendersAfterFrame1 = renderer.RenderCount;
            flushPosts = 0;

            Assert.True(ownedRuntime.Appearance.SetDesignSystem(M16FakeStyleProviders.CompactId));
            Assert.True(ownedRuntime.Appearance.SetColorScheme(ColorScheme.Light));
            Assert.Equal(1, flushPosts);
            Assert.Single(flushQueue);

            DrainQueue(flushQueue);
            Assert.Equal(FrameStepKind.FullRender, ownedRuntime.StepIfDirty().Kind);
            Assert.Equal(rendersAfterFrame1 + 1, renderer.RenderCount);
            Assert.Equal(M16FakeStyleProviders.CompactId, ownedRuntime.Appearance.Current.EffectiveSystemId);
            Assert.Equal(SystemColorScheme.Light, ownedRuntime.Appearance.Current.EffectiveColorScheme);
        }

        Assert.Equal(1, pluginDisposedCount);

        // 2. SharedBridge isolation (_ownsBridge == false): two views share one RaviaBridgeServices without
        //    mutating its default IAppearanceService; disposing View 2 leaves SharedBridge & View 1 intact!
        using var sharedBridge = new RaviaBridgeServices();
        Assert.False(sharedBridge.TryGetService<IAppearanceService>(out IAppearanceService? beforeAny));
        Assert.Null(beforeAny);

        RaviaAppConfiguration sharedConfig = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();

        var viewOptions = new RaviaViewOptions { SharedBridge = sharedBridge };
        using var view1 = new RaviaEmbeddedRuntime(
            sharedConfig,
            new PortableHostContext(),
            options: viewOptions,
            initialRenderer: new PortableTrackingRenderer(),
            initialMetrics: ViewportMetrics.FromLogical(400f, 300f, 1f));
        var view2 = new RaviaEmbeddedRuntime(
            sharedConfig,
            new PortableHostContext(),
            options: viewOptions,
            initialRenderer: new PortableTrackingRenderer(),
            initialMetrics: ViewportMetrics.FromLogical(400f, 300f, 1f));

        // SharedBridge itself was NOT mutated with a per-view coordinator!
        Assert.False(sharedBridge.TryGetService<IAppearanceService>(out IAppearanceService? afterAttach));
        Assert.Null(afterAttach);
        Assert.NotNull(view1.Appearance);
        Assert.NotNull(view2.Appearance);
        Assert.NotSame(view1.Appearance, view2.Appearance);

        // Mutating View 1 does not affect View 2; disposing View 2 does not break SharedBridge or View 1!
        Assert.True(view1.Appearance!.SetColorScheme(ColorScheme.Dark));
        Assert.Equal(FrameStepKind.FullRender, view1.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, view2.StepIfDirty().Kind);
        Assert.Equal(SystemColorScheme.Dark, view1.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(SystemColorScheme.Light, view2.Appearance!.Current.EffectiveColorScheme);

        view2.Dispose();
        Assert.False(view1.IsDisposed);
        Assert.True(view1.Appearance.SetDesignSystem(M16FakeStyleProviders.CompactId));
        Assert.Equal(FrameStepKind.FullRender, view1.StepIfDirty().Kind);
        Assert.Equal(M16FakeStyleProviders.CompactId, view1.Appearance.Current.EffectiveSystemId);

        // 3. Constructor failure rollback: throwing in ctor cancels ShutdownToken and disposes coordinator, plugins,
        //    and owned bridge while leaving SharedBridge untouched!
        HostAppearanceCoordinator? capturedCoordinator = null;
        CancellationToken observedRollbackShutdownToken = default;
        int rollbackPluginDisposed = 0;
        RaviaAppConfiguration throwingConfig = RaviaAppBuilder.Create()
            .UseRoot(_ => new ThrowingInitRoot())
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    if (ctx.Bridge.TryGetService<HostAppearanceCoordinator>(out HostAppearanceCoordinator? c))
                    {
                        capturedCoordinator = c;
                    }
                },
                onDispose: () => rollbackPluginDisposed++))
            .BuildConfiguration();

        Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(
                throwingConfig,
                new PortableHostContext(),
                onHostInfrastructureReady: (_, ct) => observedRollbackShutdownToken = ct));
        Assert.True(observedRollbackShutdownToken.CanBeCanceled);
        Assert.True(observedRollbackShutdownToken.IsCancellationRequested);
        Assert.NotNull(capturedCoordinator);
        Assert.True(capturedCoordinator!.IsDisposed);
        Assert.Equal(1, rollbackPluginDisposed);

        // 4. Throwing scene inside AttachSceneToCoordinator rolls back coordinator cleanly.
        RaviaAppConfiguration throwingSceneConfig = RaviaAppBuilder.Create()
            .UseScene(new ThrowingAttachScene())
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .BuildConfiguration();
        Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(throwingSceneConfig, new PortableHostContext()));
    }

    [Fact]
    public void H2_RollbackAndDispose_CompleteAllResourceDisposalWhenSceneDetachThrows()
    {
        // 1. Constructor rollback: AttachAppearanceService(non-null) fails AND both AttachAppearanceService(null)
        //    and AttachBridge(null) throw during rollback -> original exception preserved AND every resource disposed!
        HostAppearanceCoordinator? capturedCoordinator = null;
        IExternalTextureHost? capturedExternalTextures = null;
        CancellationToken capturedShutdownToken = default;
        var ownedBridgeService = new TrackingDisposableService();
        int pluginDisposedCount = 0;

        RaviaAppConfiguration rollbackConfig = RaviaAppBuilder.Create()
            .UseScene(new ThrowingDetachScene(throwOnAttachAppearance: true, throwOnDetachBridge: true, throwOnDetachAppearance: true))
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .ConfigureBridge((bridge, _) => bridge.RegisterService(ownedBridgeService, ownsLifetime: true))
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    if (ctx.Bridge.TryGetService<HostAppearanceCoordinator>(out HostAppearanceCoordinator? c))
                    {
                        capturedCoordinator = c;
                    }
                },
                onDispose: () => pluginDisposedCount++))
            .BuildConfiguration();

        InvalidOperationException ctorEx = Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(
                rollbackConfig,
                new PortableHostContext(),
                onHostInfrastructureReady: (ext, ct) =>
                {
                    capturedExternalTextures = ext;
                    capturedShutdownToken = ct;
                }));
        Assert.Contains("Simulated AttachAppearanceService failure", ctorEx.Message, StringComparison.Ordinal);
        Assert.NotNull(capturedCoordinator);
        Assert.True(capturedCoordinator!.IsDisposed);
        Assert.Equal(1, pluginDisposedCount);
        Assert.Equal(1, ownedBridgeService.DisposeCount);
        Assert.True(capturedShutdownToken.IsCancellationRequested);
        Assert.NotNull(capturedExternalTextures);
        Assert.Throws<ObjectDisposedException>(() => capturedExternalTextures!.RegisterTexture());

        // 2. registerPlatformDefaults throws AFTER registering an owned disposable service -> owned bridge disposed!
        var platformOwnedService = new TrackingDisposableService();
        RaviaAppConfiguration basicConfig = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .BuildConfiguration();

        InvalidOperationException regEx = Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(
                basicConfig,
                new PortableHostContext(),
                registerPlatformDefaults: (services, _) =>
                {
                    services.RegisterService(platformOwnedService, ownsLifetime: true);
                    throw new InvalidOperationException("Simulated platform default registration failure.");
                }));
        Assert.Contains("platform default registration failure", regEx.Message, StringComparison.Ordinal);
        Assert.Equal(1, platformOwnedService.DisposeCount);

        // 3. Normal Dispose(): both AttachAppearanceService(null) and AttachBridge(null) throw -> all 5 stages still dispose!
        HostAppearanceCoordinator? disposeCoordinator = null;
        var disposeBridgeService = new TrackingDisposableService();
        int disposePluginCount = 0;
        int surfaceDisposedCount = 0;

        RaviaAppConfiguration disposeConfig = RaviaAppBuilder.Create()
            .UseScene(new ThrowingDetachScene(throwOnAttachAppearance: false, throwOnDetachBridge: true, throwOnDetachAppearance: true))
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
            .ConfigureBridge((bridge, _) => bridge.RegisterService(disposeBridgeService, ownsLifetime: true))
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    if (ctx.Bridge.TryGetService<HostAppearanceCoordinator>(out HostAppearanceCoordinator? c))
                    {
                        disposeCoordinator = c;
                    }
                },
                onDispose: () => disposePluginCount++))
            .BuildConfiguration();

        var liveRuntime = new RaviaEmbeddedRuntime(
            disposeConfig,
            new PortableHostContext(),
            onDisposeSurface: () => surfaceDisposedCount++);
        IExternalTextureHost liveExt = liveRuntime.ExternalTextures;
        CancellationToken liveShutdown = liveRuntime.ShutdownToken;

        liveRuntime.Dispose();

        Assert.True(liveRuntime.IsDisposed);
        Assert.NotNull(disposeCoordinator);
        Assert.True(disposeCoordinator!.IsDisposed);
        Assert.Equal(1, disposePluginCount);
        Assert.Equal(1, disposeBridgeService.DisposeCount);
        Assert.Equal(1, surfaceDisposedCount);
        Assert.True(liveShutdown.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => liveExt.RegisterTexture());
    }

    [Fact]
    public void M1_RaviaEmbeddedRuntime_BinaryCompatible11ParamAndExtended13ParamConstructors()
    {
        Type[] original11ParamTypes =
        [
            typeof(RaviaAppConfiguration),
            typeof(IBridgeHostContext),
            typeof(RaviaViewOptions),
            typeof(IFrameRenderer),
            typeof(ViewportMetrics),
            typeof(RaviaGpuContext),
            typeof(INativeHostBackend),
            typeof(Action<RaviaBridgeServices, IBridgeHostContext>),
            typeof(Action),
            typeof(ScrollPhysicsProfile?),
            typeof(Action<IExternalTextureHost, CancellationToken>),
        ];

        Type[] extended13ParamTypes =
        [
            .. original11ParamTypes,
            typeof(AccessibilityPreferences?),
            typeof(Func<Action, bool>),
        ];

        ConstructorInfo? originalCtor = typeof(RaviaEmbeddedRuntime).GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            original11ParamTypes,
            modifiers: null);
        ConstructorInfo? extendedCtor = typeof(RaviaEmbeddedRuntime).GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            extended13ParamTypes,
            modifiers: null);

        Assert.NotNull(originalCtor);
        Assert.NotNull(extendedCtor);
        Assert.NotSame(originalCtor, extendedCtor);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.System)
            .BuildConfiguration();

        // Invoke original 11-parameter binary signature via reflection.
        using var runtime11 = (RaviaEmbeddedRuntime)originalCtor!.Invoke([
            config,
            new PortableHostContext(),
            default(RaviaViewOptions),
            null,
            default(ViewportMetrics),
            null,
            null,
            null,
            null,
            null,
            null,
        ]);
        Assert.NotNull(runtime11.Appearance);
        Assert.Equal(SystemColorScheme.Light, runtime11.Appearance!.Current.EffectiveColorScheme);

        // Invoke extended 13-parameter signature with initialAccessibilityPreferences.
        using var runtime13 = (RaviaEmbeddedRuntime)extendedCtor!.Invoke([
            config,
            new PortableHostContext(),
            default(RaviaViewOptions),
            null,
            default(ViewportMetrics),
            null,
            null,
            null,
            null,
            null,
            null,
            new AccessibilityPreferences(prefersHighContrast: true, systemColorScheme: SystemColorScheme.Dark),
            null,
        ]);
        Assert.NotNull(runtime13.Appearance);
        Assert.Equal(SystemColorScheme.Dark, runtime13.Appearance!.Current.EffectiveColorScheme);
        Assert.True(runtime13.Controller.AccessibilityPreferences.PrefersHighContrast);
    }

    [Fact]
    public void M2_RaviaEmbeddedRuntime_SharedBridgeNeverMutatedAcrossTwoViewsRollbackAndDispose()
    {
        using var callerAppearance = new HostAppearanceCoordinator(M16FakeStyleProviders.All, M16FakeStyleProviders.DefaultId);
        using var callerExtTextures = new ExternalTextureHost(static a => { a(); return true; }, 1024UL * 1024UL);
        var callerCustomService = new TrackingDisposableService();

        using var sharedBridge = new RaviaBridgeServices();
        sharedBridge.RegisterOrUpdateDefault<IAppearanceService>(callerAppearance, ownsLifetime: false);
        sharedBridge.RegisterOrUpdateDefault<IExternalTextureHost>(callerExtTextures, ownsLifetime: false);
        sharedBridge.RegisterService<ICallerSharedMarker>(callerCustomService, ownsLifetime: false);

        int viewPluginServiceCreations = 0;
        var viewPluginDisposables = new List<TrackingDisposableService>();

        RaviaAppConfiguration MakeViewConfig(bool throwOnRoot = false)
        {
            RaviaAppBuilder builder = RaviaAppBuilder.Create()
                .UseAppearance(M16FakeStyleProviders.All, M16FakeStyleProviders.GlassId, ColorScheme.Light)
                .ConfigureBridge((bridge, _) =>
                {
                    var perViewSvc = new TrackingDisposableService();
                    viewPluginServiceCreations++;
                    viewPluginDisposables.Add(perViewSvc);
                    bridge.RegisterOrUpdateDefault<IViewLocalMarker>(perViewSvc, ownsLifetime: true);
                });

            return throwOnRoot
                ? builder.UseRoot(_ => new ThrowingInitRoot()).BuildConfiguration()
                : builder.UseRoot<PortableProbeRoot>().BuildConfiguration();
        }

        void AssertSharedBridgeUntouched()
        {
            Assert.True(sharedBridge.TryGetService<IAppearanceService>(out IAppearanceService? appSvc));
            Assert.Same(callerAppearance, appSvc);
            Assert.True(sharedBridge.TryGetService<IExternalTextureHost>(out IExternalTextureHost? extSvc));
            Assert.Same(callerExtTextures, extSvc);
            Assert.True(sharedBridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? callerSvc));
            Assert.Same(callerCustomService, callerSvc);
            Assert.False(sharedBridge.TryGetService<IViewLocalMarker>(out IViewLocalMarker? viewLocal));
            Assert.Null(viewLocal);
            Assert.Equal(0, callerCustomService.DisposeCount);
            Assert.False(callerAppearance.IsDisposed);
        }

        var options = new RaviaViewOptions { SharedBridge = sharedBridge };

        // Open View 1 and View 2 on the same SharedBridge.
        var view1 = new RaviaEmbeddedRuntime(MakeViewConfig(), new PortableHostContext(), options);
        AssertSharedBridgeUntouched();

        var view2 = new RaviaEmbeddedRuntime(MakeViewConfig(), new PortableHostContext(), options);
        AssertSharedBridgeUntouched();

        // Each view sees its OWN IExternalTextureHost, its OWN IViewLocalMarker, AND falls back to caller's ICallerSharedMarker!
        Assert.True(view1.Bridge.TryGetService<IExternalTextureHost>(out IExternalTextureHost? v1Ext));
        Assert.True(view2.Bridge.TryGetService<IExternalTextureHost>(out IExternalTextureHost? v2Ext));
        Assert.Same(view1.ExternalTextures, v1Ext);
        Assert.Same(view2.ExternalTextures, v2Ext);
        Assert.NotSame(v1Ext, v2Ext);
        Assert.NotSame(callerExtTextures, v1Ext);

        Assert.True(view1.Bridge.TryGetService<IViewLocalMarker>(out IViewLocalMarker? v1Local));
        Assert.True(view2.Bridge.TryGetService<IViewLocalMarker>(out IViewLocalMarker? v2Local));
        Assert.NotSame(v1Local, v2Local);

        Assert.True(view1.Bridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? v1Shared));
        Assert.True(view2.Bridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? v2Shared));
        Assert.Same(callerCustomService, v1Shared);
        Assert.Same(callerCustomService, v2Shared);

        // View 3 throws during construction -> rolls back ONLY View 3's local registrations; SharedBridge, View 1, View 2 untouched!
        Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(MakeViewConfig(throwOnRoot: true), new PortableHostContext(), options));
        AssertSharedBridgeUntouched();
        Assert.Equal(3, viewPluginServiceCreations);
        Assert.Equal(0, viewPluginDisposables[0].DisposeCount);
        Assert.Equal(0, viewPluginDisposables[1].DisposeCount);
        Assert.Equal(1, viewPluginDisposables[2].DisposeCount);

        // Dispose View 2 -> View 2's local service disposed; SharedBridge and View 1 stay intact!
        view2.Dispose();
        AssertSharedBridgeUntouched();
        Assert.Equal(0, viewPluginDisposables[0].DisposeCount);
        Assert.Equal(1, viewPluginDisposables[1].DisposeCount);

        // Dispose View 1 -> View 1's local service disposed; caller's SharedBridge STILL untouched and alive!
        view1.Dispose();
        AssertSharedBridgeUntouched();
        Assert.Equal(1, viewPluginDisposables[0].DisposeCount);
        Assert.Equal(0, callerCustomService.DisposeCount);
    }

    [Fact]
    public void M21_EmbeddedConfiguratorAndPluginReadThroughSharedBridgeAndKeepOverridesLocal()
    {
        var callerSharedMarker = new TrackingDisposableService();
        var sharedClipboard = new InMemoryClipboard();
        var view1LocalOverride = new TrackingDisposableService();
        var unusedDefaultFallback = new TrackingDisposableService();

        using var sharedBridge = new RaviaBridgeServices();
        sharedBridge.RegisterService<ICallerSharedMarker>(callerSharedMarker, ownsLifetime: false);
        sharedBridge.RegisterOrUpdateDefault<IClipboard>(sharedClipboard, ownsLifetime: false);

        ICallerSharedMarker? v1ConfiguratorObserved = null;
        IClipboard? v1ConfiguratorClipboard = null;
        ICallerSharedMarker? v1PluginObservedBeforeOverride = null;
        ICallerSharedMarker? v1PluginObservedAfterOverride = null;
        ICallerSharedMarker? v2ConfiguratorObserved = null;
        ICallerSharedMarker? v2PluginObserved = null;

        RaviaAppConfiguration view1Config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, _ctx) =>
            {
                _ = bridge.TryGetService<ICallerSharedMarker>(out v1ConfiguratorObserved);
                v1ConfiguratorClipboard = bridge.Clipboard;
                // RegisterDefaultIfMissing must respect existing shared service and NOT shadow it.
                bridge.RegisterDefaultIfMissing<ICallerSharedMarker>(unusedDefaultFallback, ownsLifetime: true);
            })
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    _ = ctx.Bridge.TryGetService<ICallerSharedMarker>(out v1PluginObservedBeforeOverride);
                    ctx.Bridge.ReplaceService<ICallerSharedMarker>(view1LocalOverride, ownsLifetime: true);
                    _ = ctx.Bridge.TryGetService<ICallerSharedMarker>(out v1PluginObservedAfterOverride);
                },
                onDispose: static () => { }))
            .BuildConfiguration();

        RaviaAppConfiguration view2Config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, _ctx) => _ = bridge.TryGetService<ICallerSharedMarker>(out v2ConfiguratorObserved))
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx => _ = ctx.Bridge.TryGetService<ICallerSharedMarker>(out v2PluginObserved),
                onDispose: static () => { }))
            .BuildConfiguration();

        var options = new RaviaViewOptions { SharedBridge = sharedBridge };
        using var view1 = new RaviaEmbeddedRuntime(view1Config, new PortableHostContext(), options);
        using var view2 = new RaviaEmbeddedRuntime(view2Config, new PortableHostContext(), options);

        // Both configurators and plugins saw caller's SharedBridge services during startup!
        Assert.Same(callerSharedMarker, v1ConfiguratorObserved);
        Assert.Same(sharedClipboard, v1ConfiguratorClipboard);
        Assert.Same(callerSharedMarker, v1PluginObservedBeforeOverride);
        Assert.Same(view1LocalOverride, v1PluginObservedAfterOverride);

        Assert.Same(callerSharedMarker, v2ConfiguratorObserved);
        Assert.Same(callerSharedMarker, v2PluginObserved);

        // View 1's local override stayed strictly local: SharedBridge and View 2 still resolve callerSharedMarker!
        Assert.True(view1.Bridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? v1Live));
        Assert.Same(view1LocalOverride, v1Live);
        Assert.True(view2.Bridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? v2Live));
        Assert.Same(callerSharedMarker, v2Live);
        Assert.True(sharedBridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? sharedLive));
        Assert.Same(callerSharedMarker, sharedLive);

        // Disposing View 1 disposes ONLY View 1's local override, never callerSharedMarker or unusedDefaultFallback.
        view1.Dispose();
        Assert.Equal(1, view1LocalOverride.DisposeCount);
        Assert.Equal(0, unusedDefaultFallback.DisposeCount);
        Assert.Equal(0, callerSharedMarker.DisposeCount);
        Assert.True(view2.Bridge.TryGetService<ICallerSharedMarker>(out ICallerSharedMarker? v2AfterV1Dispose));
        Assert.Same(callerSharedMarker, v2AfterV1Dispose);
    }

    [Fact]
    public void M22_ThrowingBridgeServiceDispose_StillDisposesAllEarlierOwnedPeers()
    {
        // 1. Direct RaviaBridgeServices.Dispose(): last service throws -> earlier peers still dispose in reverse order!
        var order = new List<string>();
        var peerA = new OrderedDisposableService("A", order, throwOnDispose: false);
        var peerB = new OrderedDisposableService("B", order, throwOnDispose: false);
        var throwingLast = new OrderedDisposableService("C", order, throwOnDispose: true);

        var directBridge = new RaviaBridgeServices();
        directBridge.RegisterService<IPeerMarkerA>(peerA, ownsLifetime: true);
        directBridge.RegisterService<IPeerMarkerB>(peerB, ownsLifetime: true);
        directBridge.RegisterService<IPeerMarkerC>(throwingLast, ownsLifetime: true);

        InvalidOperationException directEx = Assert.Throws<InvalidOperationException>(() => directBridge.Dispose());
        Assert.Contains("Peer C dispose failure", directEx.Message, StringComparison.Ordinal);
        Assert.Equal(["C", "B", "A"], order);
        Assert.Equal(1, peerA.DisposeCount);
        Assert.Equal(1, peerB.DisposeCount);
        Assert.Equal(1, throwingLast.DisposeCount);

        // Multiple throwing services -> AggregateException after disposing every peer!
        var multiOrder = new List<string>();
        var multiA = new OrderedDisposableService("A", multiOrder, throwOnDispose: false);
        var multiB = new OrderedDisposableService("B", multiOrder, throwOnDispose: true);
        var multiC = new OrderedDisposableService("C", multiOrder, throwOnDispose: true);
        var multiBridge = new RaviaBridgeServices();
        multiBridge.RegisterService<IPeerMarkerA>(multiA, ownsLifetime: true);
        multiBridge.RegisterService<IPeerMarkerB>(multiB, ownsLifetime: true);
        multiBridge.RegisterService<IPeerMarkerC>(multiC, ownsLifetime: true);
        AggregateException aggEx = Assert.Throws<AggregateException>(() => multiBridge.Dispose());
        Assert.Equal(2, aggEx.InnerExceptions.Count);
        Assert.Equal(["C", "B", "A"], multiOrder);
        Assert.Equal(1, multiA.DisposeCount);

        // 2. RaviaEmbeddedRuntime constructor rollback: last owned bridge service throws in Dispose() ->
        //    all earlier owned peers still dispose exactly once AND original ctor exception is preserved!
        var rollbackOrder = new List<string>();
        var rbA = new OrderedDisposableService("A", rollbackOrder, throwOnDispose: false);
        var rbB = new OrderedDisposableService("B", rollbackOrder, throwOnDispose: false);
        var rbThrowingLast = new OrderedDisposableService("C", rollbackOrder, throwOnDispose: true);

        RaviaAppConfiguration rollbackConfig = RaviaAppBuilder.Create()
            .UseRoot(_ => new ThrowingInitRoot())
            .ConfigureBridge((bridge, _) =>
            {
                bridge.RegisterService<IPeerMarkerA>(rbA, ownsLifetime: true);
                bridge.RegisterService<IPeerMarkerB>(rbB, ownsLifetime: true);
                bridge.RegisterService<IPeerMarkerC>(rbThrowingLast, ownsLifetime: true);
            })
            .BuildConfiguration();

        InvalidOperationException ctorEx = Assert.Throws<InvalidOperationException>(() =>
            new RaviaEmbeddedRuntime(rollbackConfig, new PortableHostContext()));
        Assert.Contains("Simulated init failure", ctorEx.Message, StringComparison.Ordinal);
        Assert.Equal(["C", "B", "A"], rollbackOrder);
        Assert.Equal(1, rbA.DisposeCount);
        Assert.Equal(1, rbB.DisposeCount);
        Assert.Equal(1, rbThrowingLast.DisposeCount);

        // 3. Normal RaviaEmbeddedRuntime.Dispose(): last owned bridge service throws -> all earlier peers
        //    AND later teardown stages (ExternalTextures, surface callback) still dispose cleanly!
        var disposeOrder = new List<string>();
        var dispA = new OrderedDisposableService("A", disposeOrder, throwOnDispose: false);
        var dispB = new OrderedDisposableService("B", disposeOrder, throwOnDispose: false);
        var dispThrowingLast = new OrderedDisposableService("C", disposeOrder, throwOnDispose: true);
        int surfaceDisposed = 0;

        RaviaAppConfiguration normalConfig = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, _) =>
            {
                bridge.RegisterService<IPeerMarkerA>(dispA, ownsLifetime: true);
                bridge.RegisterService<IPeerMarkerB>(dispB, ownsLifetime: true);
                bridge.RegisterService<IPeerMarkerC>(dispThrowingLast, ownsLifetime: true);
            })
            .BuildConfiguration();

        var runtime = new RaviaEmbeddedRuntime(
            normalConfig,
            new PortableHostContext(),
            onDisposeSurface: () => surfaceDisposed++);
        IExternalTextureHost ext = runtime.ExternalTextures;

        runtime.Dispose();

        Assert.True(runtime.IsDisposed);
        Assert.Equal(["C", "B", "A"], disposeOrder);
        Assert.Equal(1, dispA.DisposeCount);
        Assert.Equal(1, dispB.DisposeCount);
        Assert.Equal(1, dispThrowingLast.DisposeCount);
        Assert.Equal(1, surfaceDisposed);
        Assert.Throws<ObjectDisposedException>(() => ext.RegisterTexture());
    }

    [Fact]
    public void M21_PropertyOnlySharedBridgePreservesBuiltInPropertiesAcrossConfiguratorPluginLookupAndLocalOverrides()
    {
        var sharedCustomClipboard = new InMemoryClipboard();
        var view1OverrideClipboard = new InMemoryClipboard();
        var propertyOnlySharedBridge = new PropertyOnlyClipboardBridge(sharedCustomClipboard);

        IRaviaBridge sharedAsBridge = propertyOnlySharedBridge;
        Assert.False(sharedAsBridge is IServiceProvider);
        Assert.False(sharedAsBridge.TryGetService<IClipboard>(out IClipboard? directTryGet));
        Assert.Null(directTryGet);

        IClipboard? v1ConfigProp = null;
        IClipboard? v1ConfigTryGet = null;
        object? v1ConfigGetService = null;
        IClipboard? v1PluginBeforeProp = null;
        IClipboard? v1PluginBeforeTryGet = null;
        object? v1PluginBeforeGetService = null;
        IClipboard? v1PluginAfterProp = null;
        IClipboard? v1PluginAfterTryGet = null;
        object? v1PluginAfterGetService = null;

        IClipboard? v2ConfigProp = null;
        IClipboard? v2ConfigTryGet = null;
        object? v2ConfigGetService = null;
        IClipboard? v2PluginProp = null;
        IClipboard? v2PluginTryGet = null;
        object? v2PluginGetService = null;

        RaviaAppConfiguration view1Config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                v1ConfigProp = bridge.Clipboard;
                _ = bridge.TryGetService<IClipboard>(out v1ConfigTryGet);
                v1ConfigGetService = bridge.GetService(typeof(IClipboard));
            })
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    v1PluginBeforeProp = ctx.Bridge.Clipboard;
                    _ = ctx.Bridge.TryGetService<IClipboard>(out v1PluginBeforeTryGet);
                    v1PluginBeforeGetService = ctx.Bridge.GetService(typeof(IClipboard));

                    ctx.Bridge.ReplaceService<IClipboard>(view1OverrideClipboard, ownsLifetime: false);

                    v1PluginAfterProp = ctx.Bridge.Clipboard;
                    _ = ctx.Bridge.TryGetService<IClipboard>(out v1PluginAfterTryGet);
                    v1PluginAfterGetService = ctx.Bridge.GetService(typeof(IClipboard));
                },
                onDispose: static () => { }))
            .BuildConfiguration();

        RaviaAppConfiguration view2Config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                v2ConfigProp = bridge.Clipboard;
                _ = bridge.TryGetService<IClipboard>(out v2ConfigTryGet);
                v2ConfigGetService = bridge.GetService(typeof(IClipboard));
            })
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    v2PluginProp = ctx.Bridge.Clipboard;
                    _ = ctx.Bridge.TryGetService<IClipboard>(out v2PluginTryGet);
                    v2PluginGetService = ctx.Bridge.GetService(typeof(IClipboard));
                },
                onDispose: static () => { }))
            .BuildConfiguration();

        var options = new RaviaViewOptions { SharedBridge = propertyOnlySharedBridge };
        using var view1 = new RaviaEmbeddedRuntime(view1Config, new PortableHostContext(), options);
        using var view2 = new RaviaEmbeddedRuntime(view2Config, new PortableHostContext(), options);

        // View 1 saw the property-only shared clipboard in ConfigureBridge & IRaviaPlugin.Register before overriding.
        Assert.Same(sharedCustomClipboard, v1ConfigProp);
        Assert.Same(sharedCustomClipboard, v1ConfigTryGet);
        Assert.Same(sharedCustomClipboard, v1ConfigGetService);
        Assert.Same(sharedCustomClipboard, v1PluginBeforeProp);
        Assert.Same(sharedCustomClipboard, v1PluginBeforeTryGet);
        Assert.Same(sharedCustomClipboard, v1PluginBeforeGetService);

        // After View 1 replaced IClipboard locally, View 1 sees view1OverrideClipboard across every lookup surface.
        Assert.Same(view1OverrideClipboard, v1PluginAfterProp);
        Assert.Same(view1OverrideClipboard, v1PluginAfterTryGet);
        Assert.Same(view1OverrideClipboard, v1PluginAfterGetService);
        Assert.Same(view1OverrideClipboard, view1.Bridge.Clipboard);
        Assert.True(view1.Bridge.TryGetService<IClipboard>(out IClipboard? v1RuntimeTryGet));
        Assert.Same(view1OverrideClipboard, v1RuntimeTryGet);
        Assert.Same(view1OverrideClipboard, ((IServiceProvider)view1.Bridge).GetService(typeof(IClipboard)));

        // SharedBridge and View 2 stay completely unaffected and see sharedCustomClipboard everywhere.
        Assert.Same(sharedCustomClipboard, propertyOnlySharedBridge.Clipboard);
        Assert.Same(sharedCustomClipboard, v2ConfigProp);
        Assert.Same(sharedCustomClipboard, v2ConfigTryGet);
        Assert.Same(sharedCustomClipboard, v2ConfigGetService);
        Assert.Same(sharedCustomClipboard, v2PluginProp);
        Assert.Same(sharedCustomClipboard, v2PluginTryGet);
        Assert.Same(sharedCustomClipboard, v2PluginGetService);
        Assert.Same(sharedCustomClipboard, view2.Bridge.Clipboard);
        Assert.True(view2.Bridge.TryGetService<IClipboard>(out IClipboard? v2RuntimeTryGet));
        Assert.Same(sharedCustomClipboard, v2RuntimeTryGet);
        Assert.Same(sharedCustomClipboard, ((IServiceProvider)view2.Bridge).GetService(typeof(IClipboard)));
    }

    [Fact]
    public void M28_RegisterDefaultIfMissing_DoesNotMaterializeSharedLazyFactoriesDuringConstruction()
    {
        int sharedLazyACalls = 0;
        int sharedLazyBCalls = 0;
        int fallbackFactoryACalls = 0;
        var sharedLazyAInstance = new TrackingDisposableService();
        var unusedDefaultA = new TrackingDisposableService();
        var localOverrideB = new TrackingDisposableService();
        var unusedDefaultB = new TrackingDisposableService();

        using var sharedBridge = new RaviaBridgeServices();
        sharedBridge.RegisterService<ILazyMarkerA>(
            () =>
            {
                sharedLazyACalls++;
                return sharedLazyAInstance;
            },
            ownsLifetime: false);
        sharedBridge.RegisterService<ILazyMarkerB>(
            () =>
            {
                sharedLazyBCalls++;
                throw new InvalidOperationException("Overridden shared lazy factory must never be invoked.");
            },
            ownsLifetime: false);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                // No local override for ILazyMarkerA: RegisterDefaultIfMissing must NOT materialize sharedBridge's lazy factory.
                bridge.RegisterDefaultIfMissing<ILazyMarkerA>(unusedDefaultA, ownsLifetime: true);
                bridge.RegisterDefaultIfMissing<ILazyMarkerA>(
                    () =>
                    {
                        fallbackFactoryACalls++;
                        return unusedDefaultA;
                    },
                    ownsLifetime: true);

                // Local override for ILazyMarkerB + RegisterDefaultIfMissing: must NOT materialize sharedBridge's throwing factory.
                bridge.ReplaceService<ILazyMarkerB>(localOverrideB, ownsLifetime: true);
                bridge.RegisterDefaultIfMissing<ILazyMarkerB>(unusedDefaultB, ownsLifetime: true);
            })
            .BuildConfiguration();

        var sharedOptions = new RaviaViewOptions { SharedBridge = sharedBridge };
        using (var runtime = new RaviaEmbeddedRuntime(config, new PortableHostContext(), sharedOptions))
        {
            Assert.Equal(0, sharedLazyACalls);
            Assert.Equal(0, sharedLazyBCalls);
            Assert.Equal(0, fallbackFactoryACalls);

            // Locally overridden ILazyMarkerB resolves locally without invoking sharedBridge's throwing factory.
            Assert.True(runtime.Bridge.TryGetService<ILazyMarkerB>(out ILazyMarkerB? resolvedB));
            Assert.Same(localOverrideB, resolvedB);
            Assert.Equal(0, sharedLazyBCalls);

            // Actual lookup of ILazyMarkerA now materializes sharedBridge's lazy factory exactly once.
            Assert.True(runtime.Bridge.TryGetService<ILazyMarkerA>(out ILazyMarkerA? resolvedA));
            Assert.Same(sharedLazyAInstance, resolvedA);
            Assert.Equal(1, sharedLazyACalls);
            Assert.Equal(0, fallbackFactoryACalls);
        }

        Assert.Equal(1, localOverrideB.DisposeCount);
        Assert.Equal(0, unusedDefaultA.DisposeCount);
        Assert.Equal(0, unusedDefaultB.DisposeCount);

        // Opaque custom IRaviaBridge: RegisterDefaultIfMissing also must NOT eagerly call TryGetService during construction.
        var opaqueBridge = new CountingOpaqueBridge();
        var opaqueDefaultA = new TrackingDisposableService();
        RaviaAppConfiguration opaqueConfig = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                bridge.RegisterDefaultIfMissing<ILazyMarkerA>(opaqueDefaultA, ownsLifetime: true);
            })
            .BuildConfiguration();

        using (var opaqueRuntime = new RaviaEmbeddedRuntime(
            opaqueConfig,
            new PortableHostContext(),
            new RaviaViewOptions { SharedBridge = opaqueBridge }))
        {
            Assert.Equal(0, opaqueBridge.LazyMarkerACalls);

            Assert.True(opaqueRuntime.Bridge.TryGetService<ILazyMarkerA>(out ILazyMarkerA? resolvedOpaqueA));
            Assert.Equal(1, opaqueBridge.LazyMarkerACalls);
            Assert.Same(opaqueDefaultA, resolvedOpaqueA);
        }

        Assert.Equal(1, opaqueDefaultA.DisposeCount);
    }

    [Fact]
    public void M36_GenericOnlyCustomSharedBridgeMatchesAcrossGetServiceTypeTryGetServiceAndBuiltInProperties()
    {
        var realCustomClipboard = new InMemoryClipboard();
        var fallbackDefaultClipboard = new InMemoryClipboard();
        var localOverrideClipboard = new InMemoryClipboard();
        var genericOnlyBridge = new GenericOnlyClipboardBridge(realCustomClipboard);

        IRaviaBridge bridgeAsInterface = genericOnlyBridge;
        Assert.False(bridgeAsInterface is IServiceProvider);
        Assert.Same(NullClipboard.Instance, bridgeAsInterface.Clipboard);
        Assert.True(bridgeAsInterface.TryGetService<IClipboard>(out IClipboard? directGenericClip));
        Assert.Same(realCustomClipboard, directGenericClip);

        // 1. Direct RaviaBridgeServices.CreateScoped with competing RegisterDefaultIfMissing<IClipboard>.
        using (var scoped = RaviaBridgeServices.CreateScoped(genericOnlyBridge))
        {
            scoped.RegisterDefaultIfMissing<IClipboard>(fallbackDefaultClipboard, ownsLifetime: false);

            Assert.Same(realCustomClipboard, scoped.Clipboard);
            Assert.True(scoped.TryGetService<IClipboard>(out IClipboard? scopedTryGet));
            Assert.Same(realCustomClipboard, scopedTryGet);
            Assert.Same(realCustomClipboard, scoped.GetService(typeof(IClipboard)));

            // Explicit local override still takes precedence across all 3 surfaces.
            scoped.ReplaceService<IClipboard>(localOverrideClipboard, ownsLifetime: false);
            Assert.Same(localOverrideClipboard, scoped.Clipboard);
            Assert.True(scoped.TryGetService<IClipboard>(out IClipboard? scopedOverrideTryGet));
            Assert.Same(localOverrideClipboard, scopedOverrideTryGet);
            Assert.Same(localOverrideClipboard, scoped.GetService(typeof(IClipboard)));
        }

        // 2. Full RaviaEmbeddedRuntime + ScopedEmbeddedBridge with competing RegisterDefaultIfMissing<IClipboard>.
        IClipboard? configProp = null;
        IClipboard? configTryGet = null;
        object? configGetService = null;
        IClipboard? pluginProp = null;
        IClipboard? pluginTryGet = null;
        object? pluginGetService = null;

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                bridge.RegisterDefaultIfMissing<IClipboard>(fallbackDefaultClipboard, ownsLifetime: false);
                configProp = bridge.Clipboard;
                _ = bridge.TryGetService<IClipboard>(out configTryGet);
                configGetService = bridge.GetService(typeof(IClipboard));
            })
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    pluginProp = ctx.Bridge.Clipboard;
                    _ = ctx.Bridge.TryGetService<IClipboard>(out pluginTryGet);
                    pluginGetService = ctx.Bridge.GetService(typeof(IClipboard));
                },
                onDispose: static () => { }))
            .BuildConfiguration();

        using var runtime = new RaviaEmbeddedRuntime(
            config,
            new PortableHostContext(),
            new RaviaViewOptions { SharedBridge = genericOnlyBridge });

        Assert.Same(realCustomClipboard, configProp);
        Assert.Same(realCustomClipboard, configTryGet);
        Assert.Same(realCustomClipboard, configGetService);
        Assert.Same(realCustomClipboard, pluginProp);
        Assert.Same(realCustomClipboard, pluginTryGet);
        Assert.Same(realCustomClipboard, pluginGetService);

        Assert.Same(realCustomClipboard, runtime.Bridge.Clipboard);
        Assert.True(runtime.Bridge.TryGetService<IClipboard>(out IClipboard? runtimeTryGet));
        Assert.Same(realCustomClipboard, runtimeTryGet);
        Assert.Same(realCustomClipboard, ((IServiceProvider)runtime.Bridge).GetService(typeof(IClipboard)));
    }

    [Fact]
    public void M45_ServiceProviderOnlyCustomSharedBridgeMatchesAcrossPropertiesTryGetServiceAndGetService()
    {
        var realCustomClipboard = new InMemoryClipboard();
        var fallbackDefaultClipboard = new InMemoryClipboard();
        var localOverrideClipboard = new InMemoryClipboard();
        var fallbackDefaultFileDialog = new InMemoryFileDialog();
        using var sharedCustomAppearance = new HostAppearanceCoordinator(
            M16FakeStyleProviders.All,
            M16FakeStyleProviders.GlassId);
        var spOnlyBridge = new ServiceProviderOnlyClipboardBridge(realCustomClipboard, sharedCustomAppearance);

        IRaviaBridge bridgeAsInterface = spOnlyBridge;
        Assert.Same(NullClipboard.Instance, bridgeAsInterface.Clipboard);
        Assert.False(bridgeAsInterface.TryGetService<IClipboard>(out IClipboard? directGenericClip));
        Assert.Null(directGenericClip);
        Assert.Same(realCustomClipboard, spOnlyBridge.GetService(typeof(IClipboard)));
        Assert.Same(UnsupportedFileDialog.Instance, spOnlyBridge.GetService(typeof(IFileDialog)));

        // 1. Direct RaviaBridgeServices.CreateScoped with competing RegisterDefaultIfMissing registrations.
        using (var scoped = RaviaBridgeServices.CreateScoped(spOnlyBridge))
        {
            scoped.RegisterDefaultIfMissing<IClipboard>(fallbackDefaultClipboard, ownsLifetime: false);
            scoped.RegisterDefaultIfMissing<IFileDialog>(fallbackDefaultFileDialog, ownsLifetime: false);

            // Real IServiceProvider clipboard wins across ALL three surfaces.
            Assert.Same(realCustomClipboard, scoped.Clipboard);
            Assert.True(scoped.TryGetService<IClipboard>(out IClipboard? scopedTryGet));
            Assert.Same(realCustomClipboard, scopedTryGet);
            Assert.Same(realCustomClipboard, scoped.GetService(typeof(IClipboard)));

            // UnsupportedFileDialog.Instance from IServiceProvider falls through to local RegisterDefaultIfMissing!
            Assert.Same(fallbackDefaultFileDialog, scoped.FileDialog);
            Assert.True(scoped.TryGetService<IFileDialog>(out IFileDialog? scopedFileDialog));
            Assert.Same(fallbackDefaultFileDialog, scopedFileDialog);
            Assert.Same(fallbackDefaultFileDialog, scoped.GetService(typeof(IFileDialog)));

            // Explicit local override still takes precedence across all 3 surfaces.
            scoped.ReplaceService<IClipboard>(localOverrideClipboard, ownsLifetime: false);
            Assert.Same(localOverrideClipboard, scoped.Clipboard);
            Assert.True(scoped.TryGetService<IClipboard>(out IClipboard? scopedOverrideTryGet));
            Assert.Same(localOverrideClipboard, scopedOverrideTryGet);
            Assert.Same(localOverrideClipboard, scoped.GetService(typeof(IClipboard)));
        }

        // 2. Full RaviaEmbeddedRuntime + ScopedEmbeddedBridge with competing RegisterDefaultIfMissing registrations.
        IClipboard? configProp = null;
        IClipboard? configTryGet = null;
        object? configGetService = null;
        IFileDialog? configFileDialog = null;
        IClipboard? pluginProp = null;
        IClipboard? pluginTryGet = null;
        object? pluginGetService = null;

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<PortableProbeRoot>()
            .ConfigureBridge((bridge, hostCtx) =>
            {
                _ = hostCtx;
                bridge.RegisterDefaultIfMissing<IClipboard>(fallbackDefaultClipboard, ownsLifetime: false);
                bridge.RegisterDefaultIfMissing<IFileDialog>(fallbackDefaultFileDialog, ownsLifetime: false);
                configProp = bridge.Clipboard;
                _ = bridge.TryGetService<IClipboard>(out configTryGet);
                configGetService = bridge.GetService(typeof(IClipboard));
                configFileDialog = bridge.FileDialog;
            })
            .UsePlugin(new DelegatePlugin(
                onRegister: ctx =>
                {
                    pluginProp = ctx.Bridge.Clipboard;
                    _ = ctx.Bridge.TryGetService<IClipboard>(out pluginTryGet);
                    pluginGetService = ctx.Bridge.GetService(typeof(IClipboard));
                },
                onDispose: static () => { }))
            .BuildConfiguration();

        using var runtime = new RaviaEmbeddedRuntime(
            config,
            new PortableHostContext(),
            new RaviaViewOptions { SharedBridge = spOnlyBridge });

        Assert.Same(realCustomClipboard, configProp);
        Assert.Same(realCustomClipboard, configTryGet);
        Assert.Same(realCustomClipboard, configGetService);
        Assert.Same(fallbackDefaultFileDialog, configFileDialog);
        Assert.Same(realCustomClipboard, pluginProp);
        Assert.Same(realCustomClipboard, pluginTryGet);
        Assert.Same(realCustomClipboard, pluginGetService);

        Assert.Same(realCustomClipboard, runtime.Bridge.Clipboard);
        Assert.True(runtime.Bridge.TryGetService<IClipboard>(out IClipboard? runtimeTryGet));
        Assert.Same(realCustomClipboard, runtimeTryGet);
        Assert.Same(realCustomClipboard, ((IServiceProvider)runtime.Bridge).GetService(typeof(IClipboard)));

        Assert.Same(fallbackDefaultFileDialog, runtime.Bridge.FileDialog);
        Assert.True(runtime.Bridge.TryGetService<IFileDialog>(out IFileDialog? runtimeFileDialog));
        Assert.Same(fallbackDefaultFileDialog, runtimeFileDialog);
        Assert.Same(fallbackDefaultFileDialog, ((IServiceProvider)runtime.Bridge).GetService(typeof(IFileDialog)));

        Assert.True(runtime.Bridge.TryGetService<IAppearanceService>(out IAppearanceService? runtimeAppearance));
        Assert.Same(sharedCustomAppearance, runtimeAppearance);
        Assert.Same(sharedCustomAppearance, ((IServiceProvider)runtime.Bridge).GetService(typeof(IAppearanceService)));
    }

    private static ImmutableStyleProvider CreateImmutableGlass(uint version, uint darkBgHex, float buttonWidth)
    {
        ThemePalette dark = ThemePalettes.Dark;
        dark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(darkBgHex));
        StyleOverride patch = StyleOverride.Empty.WithWidth(Dimension.Px(buttonWidth));
        var rule = new StyleRuleEntry(
            new StyleRuleLookupKey(M16FakeStyleProviders.ButtonTarget),
            in patch);
        return ImmutableStyleProvider.Create(
            M16FakeStyleProviders.GlassId,
            "Glass",
            version,
            rules: [rule],
            lightPaletteOverride: ThemePalettes.Light,
            darkPaletteOverride: dark);
    }

    private static void DrainQueue(Queue<Action> queue)
    {
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }
    }

    private sealed class VersionedGlassProvider : IStyleProvider
    {
        private readonly StyleOverride _buttonOverride;
        private readonly ThemePalette _darkPalette;

        public VersionedGlassProvider(uint version, uint darkBgHex, float buttonWidth, DesignSystemId? idOverride = null)
        {
            Id = idOverride ?? M16FakeStyleProviders.GlassId;
            Version = version;
            _buttonOverride = StyleOverride.Empty.WithWidth(Dimension.Px(buttonWidth));
            ThemePalette dark = ThemePalettes.Dark;
            dark.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(darkBgHex));
            _darkPalette = dark;
        }

        public DesignSystemId Id { get; }
        public string Name => "Glass";
        public uint Version { get; }
        public ThemePalette? LightPaletteOverride => ThemePalettes.Light;
        public ThemePalette? DarkPaletteOverride => _darkPalette;
        public bool HasTarget(StyleTargetId target) => target == M16FakeStyleProviders.ButtonTarget;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Target == M16FakeStyleProviders.ButtonTarget &&
                key.Part == StylePartId.None &&
                key.Scope == StyleScopeId.None &&
                key.Variant == StyleVariantId.None &&
                key.State == StyleConditionBucket.Base &&
                key.Breakpoint == StyleBreakpointBucket.None)
            {
                target = StyleOverride.Merge(in target, in _buttonOverride);
                impact |= StyleImpact.Layout;
                return true;
            }

            return false;
        }

        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact) => false;
    }

    private sealed class PortableProbeRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, componentId: Id.Value, stableKey: 1u);
            _ = b.Text(Ravia.Style.Default, "Portable"u8, stableKey: 2u);
            b.CloseCol();
        }
    }

    private sealed class ThrowingInitRoot : RaviaComponent
    {
        public ThrowingInitRoot() => throw new InvalidOperationException("Simulated init failure.");
        public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Ravia.Style.Default, Id.Value, 1u);
    }

    private sealed class ThrowingAttachScene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Light;
        public void AttachBridge(IRaviaBridge? bridge) => throw new InvalidOperationException("Simulated AttachBridge failure.");
        public void Render(ref FrameBuilder b, ViewportMetrics metrics) { }
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
    }

    private sealed class ThrowingDetachScene(
        bool throwOnAttachAppearance,
        bool throwOnDetachBridge,
        bool throwOnDetachAppearance) : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Light;

        public void AttachBridge(IRaviaBridge? bridge)
        {
            if (bridge is null && throwOnDetachBridge)
            {
                throw new InvalidOperationException("Simulated AttachBridge(null) failure.");
            }
        }

        public void AttachAppearanceService(IWindowAppearanceHandle? appearance)
        {
            if (appearance is not null && throwOnAttachAppearance)
            {
                throw new InvalidOperationException("Simulated AttachAppearanceService failure.");
            }

            if (appearance is null && throwOnDetachAppearance)
            {
                throw new InvalidOperationException("Simulated AttachAppearanceService(null) failure.");
            }
        }

        public void Render(ref FrameBuilder b, ViewportMetrics metrics) { }
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
    }

    private interface ICallerSharedMarker { }
    private interface IViewLocalMarker { }
    private interface ILazyMarkerA { }
    private interface ILazyMarkerB { }
    private interface IPeerMarkerA { }
    private interface IPeerMarkerB { }
    private interface IPeerMarkerC { }

    private sealed class TrackingDisposableService : ICallerSharedMarker, IViewLocalMarker, ILazyMarkerA, ILazyMarkerB, IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private sealed class PropertyOnlyClipboardBridge(IClipboard clipboard) : IRaviaBridge
    {
        public IClipboard Clipboard { get; } = clipboard;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;
    }

    private sealed class GenericOnlyClipboardBridge(IClipboard clipboard) : IRaviaBridge
    {
        public IClipboard Clipboard => NullClipboard.Instance;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;

        public bool TryGetService<TService>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TService service)
            where TService : class
        {
            if (typeof(TService) == typeof(IClipboard))
            {
                service = (TService)(object)clipboard;
                return true;
            }

            service = null;
            return false;
        }
    }

    private sealed class ServiceProviderOnlyClipboardBridge(
        IClipboard clipboard,
        IAppearanceService? appearance = null) : IRaviaBridge, IServiceProvider
    {
        public IClipboard Clipboard => NullClipboard.Instance;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IClipboard))
            {
                return clipboard;
            }

            if (serviceType == typeof(IFileDialog))
            {
                return UnsupportedFileDialog.Instance;
            }

            if (serviceType == typeof(IAppearanceService))
            {
                return appearance;
            }

            return null;
        }
    }

    private sealed class CountingOpaqueBridge : IRaviaBridge
    {
        public int LazyMarkerACalls { get; private set; }
        public IClipboard Clipboard => NullClipboard.Instance;
        public IFileDialog FileDialog => UnsupportedFileDialog.Instance;
        public ISecureStore SecureStore => UnsupportedSecureStore.Instance;
        public IShare Share => UnsupportedShare.Instance;
        public INotifications Notifications => UnsupportedNotifications.Instance;
        public IMenuBar MenuBar => UnsupportedMenuBar.Instance;
        public ITrayIcon TrayIcon => UnsupportedTrayIcon.Instance;

        public bool TryGetService<TService>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TService service)
            where TService : class
        {
            if (typeof(TService) == typeof(ILazyMarkerA))
            {
                LazyMarkerACalls++;
            }

            service = null;
            return false;
        }
    }

    private sealed class OrderedDisposableService(string name, List<string> order, bool throwOnDispose)
        : IPeerMarkerA, IPeerMarkerB, IPeerMarkerC, IDisposable
    {
        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
            order.Add(name);
            if (throwOnDispose)
            {
                throw new InvalidOperationException($"Peer {name} dispose failure.");
            }
        }
    }

    private sealed class DelegatePlugin(Action<RaviaPluginContext> onRegister, Action onDispose) : IRaviaPlugin, IDisposable
    {
        public void Register(RaviaPluginContext context) => onRegister(context);
        public void Dispose() => onDispose();
    }

    private sealed class PortableTrackingRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);
        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = RedrawCached();
            return true;
        }
    }

    private sealed class PortableHostContext : IBridgeHostContext
    {
        private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "PortableAppearanceTest";
        public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 640f; height = 480f; }
    }
}
