using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Ravia.Compiler.Styling;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.Wave9EM16F5IntegrationTestsSupport;

namespace Ravia.Tools.Tests;

/// <summary>
/// Wave <c>9E</c> serial cross-lane integration proof (<c>F5</c> — <c>B9e + D9b</c> + <c>E9b</c>):
/// compiles a real Debug consumer assembly via <see cref="RaviaStylesheetGenerator"/>, mounts it on a
/// live <see cref="HostAppearanceCoordinator"/> + <see cref="FrameLoopController"/> backed by real
/// <see cref="RaviaGpuContext"/> Taffy layout (with a focused <c>&lt;TextInput&gt;</c> mobile overlay,
/// active <see cref="InteractionController.HasPointerCapture"/>, and a second pinned window), and verifies:
/// <list type="bullet">
///   <item><description>Valid Debug Hot Reload (<c>ClearCache</c> -&gt; <c>RaviaHotReloadHandler</c> filter -&gt; <c>UpdateApplication</c>) automatically flows through <see cref="RaviaStyleReloadRegistry.ProvidersReloaded"/> into <see cref="HostAppearanceCoordinator.TryReloadProviders"/>, updating active windows to <c>v2</c> without remounting or losing focus/capture.</description></item>
///   <item><description>Failed reload (<see cref="StyleReloadFailureKind.BuildFailed"/> and <see cref="StyleReloadFailureKind.ManifestShapeChanged"/>) triggers <c>0</c> <see cref="ComponentHost"/> invalidations and <c>0</c> frames, and preserves last-good <c>v2</c> rules cleanly through subsequent OS and app <see cref="ColorScheme"/> swaps (<see cref="FrameStepKind.CachedThemeRedraw"/>, <c>0</c> layout solves, <c>0</c> synthetic text commits).</description></item>
///   <item><description>Disposing <see cref="HostAppearanceCoordinator"/> unsubscribes from <see cref="RaviaStyleReloadRegistry.ProvidersReloaded"/> cleanly, and steady-state post-reload scheme switches allocate <c>0 B</c> GC with <c>0</c> idle frames.</description></item>
///   <item><description><c>B9e</c> Debug <c>public static float</c> <c>RaviaStyleTokens</c> interoperates seamlessly with <c>E9b</c> runtime <c>float</c> token consumers.</description></item>
/// </list>
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave9EM16F5IntegrationTests
{
    [Fact]
    public void Wave9E_F5_InvalidReloadPreservesLastGoodStateThroughSchemeChangesAndZeroGc()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alc = new AssemblyLoadContext("Wave9EF5Alc", isCollectible: true);
        try
        {
            Assembly asm = CompileDebugConsumerAssembly(alc);

            Type providersType = asm.GetType("F5App.RaviaStyleProviders", throwOnError: true)!;
            Type designSystemsType = asm.GetType("F5App.DesignSystems", throwOnError: true)!;
            Type themeTokensType = asm.GetType("F5App.RaviaThemeTokens", throwOnError: true)!;
            Type styleTokensType = asm.GetType("F5App.RaviaStyleTokens", throwOnError: true)!;

            // Cross-lane B9e + E9b check: Debug RaviaStyleTokens uses static float properties (EnC-safe)
            // and yields the canonical re-resolved var(--spacing-control) values at runtime.
            Type glassSpacingType = styleTokensType.GetNestedType("Glass")!.GetNestedType("Spacing")!;
            PropertyInfo? toolbarProp = glassSpacingType.GetProperty("Toolbar", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(toolbarProp);
            Assert.Equal(10f, (float)toolbarProp!.GetValue(null)!);

            var defaultId = (DesignSystemId)designSystemsType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var glassId = (DesignSystemId)designSystemsType.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var compactId = (DesignSystemId)designSystemsType.GetProperty("Compact", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

            var lightPalette = (ThemePalette)themeTokensType.GetProperty("Light", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var darkPalette = (ThemePalette)themeTokensType.GetProperty("Dark", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

            var allV1 = (ImmutableStyleProvider[])providersType.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.Equal(3, allV1.Length);
            Assert.Equal(1u, (uint)providersType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            ulong initialShapeHash = (ulong)providersType.GetField("ManifestShapeHash", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
            MethodInfo createAllMethod = providersType.GetMethod("CreateAll", BindingFlags.Public | BindingFlags.Static, [typeof(uint), typeof(bool)])!;

            // Mount two live scenes under a single HostAppearanceCoordinator (which auto-subscribes to
            // RaviaStyleReloadRegistry.ProvidersReloaded).
            var queue = new Queue<Action>();
            using var coordinator = new HostAppearanceCoordinator(
                allV1,
                initialSystem: glassId,
                initialColorScheme: ColorScheme.System,
                initialOsScheme: SystemColorScheme.Light,
                lightPalette: lightPalette,
                darkPalette: darkPalette,
                postToUiThread: action =>
                {
                    queue.Enqueue(action);
                    return true;
                },
                isUiThread: () => true,
                coalesceNotifications: true);

            var rootA = new F5InteractiveRoot();
            var rootB = new F5InteractiveRoot();
            var sceneA = new ComponentScene<F5InteractiveRoot>(rootA, lightPalette);
            var sceneB = new ComponentScene<F5InteractiveRoot>(rootB, lightPalette);
            using var arenaA = new FrameArena();
            using var arenaB = new FrameArena();
            using var gpu = new RaviaGpuContext();
            var rendererA = new F5GpuLayoutRenderer(gpu);
            var rendererB = new F5GpuLayoutRenderer(gpu);
            ViewportMetrics metrics = ViewportMetrics.FromLogical(800f, 600f, 1f, initialModality: InputModality.Touch);
            var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, metrics);
            var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, metrics);

            using var overlayHost = new InMemoryTextInputOverlayHost();
            using var overlayCoordinator = new NativeTextInputOverlayCoordinator(controllerA, overlayHost);
            var recognizerA = new TouchScrollGestureRecognizer(controllerA, overlayCoordinator);

            using IWindowAppearanceHandle windowA = coordinator.AttachWindow(controllerA);
            using IWindowAppearanceHandle windowB = coordinator.AttachWindow(controllerB);
            // Pin Window B to Compact / Dark so it stays isolated from Glass reloads & OS Light/Dark.
            Assert.True(windowB.SetDesignSystem(compactId));
            Assert.True(windowB.SetColorScheme(ColorScheme.Dark));
            DrainQueue(queue);

            // Initial render for both windows.
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.Equal(1, rootA.MountCount);
            Assert.Equal(1, rootB.MountCount);

            // Verify v1 Glass Button padding (10/18, min-width 96) and Compact Button width (120).
            ElementNode v1ButtonA = FindNodeByStableKey(arenaA, F5InteractiveRoot.ButtonKey);
            Assert.Equal(10f, v1ButtonA.Style.Padding.Top);
            Assert.Equal(18f, v1ButtonA.Style.Padding.Left);
            Assert.Equal(96f, v1ButtonA.Style.MinWidth.Value);

            ElementNode v1ButtonB = FindNodeByStableKey(arenaB, F5InteractiveRoot.ButtonKey);
            Assert.Equal(120f, v1ButtonB.Style.Width.Value);

            // Focus <TextInput> in Window A via mobile touch tap and verify initial overlay push (TextPushCount == 1).
            LayoutBox inputBoxA = arenaA.ActiveLayoutBoxes[(int)FindNodeIndexByStableKey(arenaA, F5InteractiveRoot.InputKey)];
            Tap(recognizerA, inputBoxA.X + 12f, inputBoxA.Y + 12f, pointerId: 1, tDown: 1.00);
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.True(overlayHost.IsVisible);
            Assert.Equal(1, overlayHost.TextPushCount);
            Assert.Equal(F5InteractiveRoot.InputKey, sceneA.Interaction.FocusedStableKey);
            Assert.Equal(IosKeyboardAppearanceKind.Light, MobileAutofillMapping.ResolveKeyboardAppearance(overlayHost.CurrentSpec.TextColor));

            // Press and hold PointerCapture on the styled Button in Window A.
            LayoutBox btnBoxA = arenaA.ActiveLayoutBoxes[(int)FindNodeIndexByStableKey(arenaA, F5InteractiveRoot.ButtonKey)];
            _ = controllerA.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, btnBoxA.X + 8f, btnBoxA.Y + 8f, PointerButton.Primary));
            _ = controllerA.StepIfDirty();
            Assert.True(sceneA.InteractionController.HasPointerCapture);

            int hostInvalidations = 0;
            Action<Type[]?>? hotReloadListener = _ => hostInvalidations++;
            RaviaHotReloadRegistry.HotReloadApplied += hotReloadListener;
            try
            {
                // --- Step 1: Valid Debug Hot Reload (Glass v1 -> v2 via ClearCache -> RaviaHotReloadHandler -> UpdateApplication) ---
                ImmutableStyleProvider glassV2 = BuildCustomGlassProvider(glassId, version: 2u, paddingTop: 14f, paddingLeft: 26f, minWidth: 112f);
                Func<uint, ImmutableStyleProvider[]> v2Factory = ver =>
                {
                    var rebuilt = (ImmutableStyleProvider[])createAllMethod.Invoke(null, [ver, false])!;
                    for (int i = 0; i < rebuilt.Length; i++)
                    {
                        if (rebuilt[i].Id == glassId)
                        {
                            rebuilt[i] = glassV2;
                        }
                    }

                    return rebuilt;
                };

                MethodInfo tryReloadForClearCache = providersType.GetMethod("__TryReloadForClearCache", BindingFlags.NonPublic | BindingFlags.Static)!;
                MethodInfo updateAppCore = providersType.GetMethod("__UpdateApplicationCore", BindingFlags.NonPublic | BindingFlags.Static)!;

                int framesBeforeReloadA = controllerA.FullRenderCount;
                int framesBeforeReloadB = controllerB.FullRenderCount;

                object?[] v2Args = [0u, null, v2Factory, (ulong?)initialShapeHash];
                Assert.True((bool)tryReloadForClearCache.Invoke(null, v2Args)!);
                RaviaHotReloadHandler.UpdateApplicationCore([providersType]);
                updateAppCore.Invoke(null, [new[] { providersType }]);

                // RaviaHotReloadHandler filtered providersType out (0 spurious component invalidations).
                Assert.Equal(0, hostInvalidations);
                Assert.Equal(2u, (uint)providersType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);

                // Drain coordinator flush queued by ProvidersReloaded -> Window A rebuilds to Glass v2!
                Assert.NotEmpty(queue);
                DrainQueue(queue);
                Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
                Assert.Equal(framesBeforeReloadA + 1, controllerA.FullRenderCount);

                // Window B (Compact) had identical rules in v2 -> 0 frames!
                Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);
                Assert.Equal(framesBeforeReloadB, controllerB.FullRenderCount);

                // Verify Window A renders v2 rules with 0 remounts, preserved pointer capture, 0 synthetic commits.
                ElementNode v2ButtonA = FindNodeByStableKey(arenaA, F5InteractiveRoot.ButtonKey);
                Assert.Equal(14f, v2ButtonA.Style.Padding.Top);
                Assert.Equal(26f, v2ButtonA.Style.Padding.Left);
                Assert.Equal(112f, v2ButtonA.Style.MinWidth.Value);
                Assert.Equal(1, rootA.MountCount);
                Assert.True(sceneA.InteractionController.HasPointerCapture);
                Assert.Equal(1, overlayHost.TextPushCount);
                Assert.Equal(0, rootA.InputEventCount);

                // --- Step 2: Invalid Reload #1 (BuildFailed) -> 0 invalidations, 0 frames, last-good v2 retained across OS Dark & Light! ---
                Func<uint, ImmutableStyleProvider[]> throwingFactory = _ => throw new InvalidOperationException("Simulated broken Glass.ravia.css syntax");
                int queueBeforeFail = queue.Count;
                int fullRendersBeforeFailA = controllerA.FullRenderCount;
                int cachedRedrawsBeforeFailA = controllerA.CachedRedrawCount;

                object?[] failArgs = [0u, null, throwingFactory, (ulong?)initialShapeHash];
                Assert.False((bool)tryReloadForClearCache.Invoke(null, failArgs)!);
                RaviaHotReloadHandler.UpdateApplicationCore([providersType]);
                updateAppCore.Invoke(null, [new[] { providersType }]);

                Assert.Equal(0, hostInvalidations);
                Assert.Equal(queueBeforeFail, queue.Count);
                Assert.Equal(2u, (uint)providersType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
                Assert.Equal(StyleReloadFailureKind.BuildFailed, (StyleReloadFailureKind)providersType.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
                Assert.Equal(2u, RaviaStyleReloadRegistry.LastGoodSnapshot!.Value.Version);
                Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);
                Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);

                // Now trigger OS Light -> Dark scheme change after the failed reload!
                coordinator.SetOsColorScheme(SystemColorScheme.Dark);
                DrainQueue(queue);
                Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
                Assert.Equal(fullRendersBeforeFailA, controllerA.FullRenderCount); // 0 layout solves!
                Assert.Equal(cachedRedrawsBeforeFailA + 1, controllerA.CachedRedrawCount);
                Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind); // Window B pinned Dark -> 0 work

                // Window A still holds last-good v2 rules AND Dark palette!
                Assert.Equal(2u, sceneA.Host.ActiveStyleProvider!.Version);
                Assert.Equal(glassId, sceneA.Host.ActiveStyleProvider.Id);
                Assert.Equal(SystemColorScheme.Dark, windowA.Current.EffectiveColorScheme);
                Assert.Equal(darkPalette.GetColor((ThemeColorId)24), arenaA.ActivePalette.GetColor((ThemeColorId)24));
                ElementNode afterDarkButtonA = FindNodeByStableKey(arenaA, F5InteractiveRoot.ButtonKey);
                Assert.Equal(14f, afterDarkButtonA.Style.Padding.Top);
                Assert.Equal(26f, afterDarkButtonA.Style.Padding.Left);
                Assert.Equal(112f, afterDarkButtonA.Style.MinWidth.Value);
                Assert.Equal(1, overlayHost.TextPushCount);
                Assert.Equal(0, rootA.InputEventCount);

                // --- Step 3: Invalid Reload #2 (ManifestShapeChanged) -> 0 invalidations, 0 frames, last-good v2 retained across app Dark -> Light! ---
                object?[] shapeArgs = [0u, null, v2Factory, (ulong?)(initialShapeHash ^ 0x55AAUL)];
                Assert.False((bool)tryReloadForClearCache.Invoke(null, shapeArgs)!);
                RaviaHotReloadHandler.UpdateApplicationCore([providersType]);
                updateAppCore.Invoke(null, [new[] { providersType }]);

                Assert.Equal(0, hostInvalidations);
                Assert.Empty(queue);
                Assert.Equal(2u, (uint)providersType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
                Assert.Equal(StyleReloadFailureKind.ManifestShapeChanged, (StyleReloadFailureKind)providersType.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
                Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

                // App-level Light scheme switch preserves last-good v2 rules with 0 layout solves!
                Assert.True(coordinator.SetColorScheme(ColorScheme.Light));
                DrainQueue(queue);
                Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
                Assert.Equal(fullRendersBeforeFailA, controllerA.FullRenderCount);
                Assert.Equal(cachedRedrawsBeforeFailA + 2, controllerA.CachedRedrawCount);
                Assert.Equal(2u, sceneA.Host.ActiveStyleProvider!.Version);
                Assert.Equal(lightPalette.GetColor((ThemeColorId)24), arenaA.ActivePalette.GetColor((ThemeColorId)24));
                Assert.Equal(1, rootA.MountCount);

                // --- Step 4: Steady-state 0 B GC across post-failed-reload scheme switches & 0 idle frames ---
                _ = controllerA.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, btnBoxA.X + 8f, btnBoxA.Y + 8f, PointerButton.Primary));
                _ = controllerA.StepIfDirty();

                for (int w = 0; w < 4; w++)
                {
                    coordinator.SetColorScheme(ColorScheme.Dark);
                    DrainQueue(queue);
                    _ = controllerA.StepIfDirty();
                    coordinator.SetColorScheme(ColorScheme.Light);
                    DrainQueue(queue);
                    _ = controllerA.StepIfDirty();
                }

                int cachedMatches = 0;
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 16; i++)
                {
                    coordinator.SetColorScheme(ColorScheme.Dark);
                    DrainQueue(queue);
                    if (controllerA.StepIfDirty().Kind == FrameStepKind.CachedThemeRedraw)
                    {
                        cachedMatches++;
                    }

                    coordinator.SetColorScheme(ColorScheme.Light);
                    DrainQueue(queue);
                    if (controllerA.StepIfDirty().Kind == FrameStepKind.CachedThemeRedraw)
                    {
                        cachedMatches++;
                    }
                }

                long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                Assert.Equal(32, cachedMatches);
                Assert.Equal(0L, allocDelta);
                Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);
                Assert.Equal(FrameStepKind.Idle, controllerB.StepIfDirty().Kind);
            }
            finally
            {
                RaviaHotReloadRegistry.HotReloadApplied -= hotReloadListener;
            }

            // --- Step 5: Coordinator Dispose unsubscribes from RaviaStyleReloadRegistry cleanly (GC proof, L2) ---
            coordinator.Dispose();
            ImmutableStyleProvider glassV3 = BuildCustomGlassProvider(glassId, version: 3u, paddingTop: 20f, paddingLeft: 30f, minWidth: 128f);
            RaviaStyleReloadRegistry.PublishCommittedReload(new StyleReloadSnapshot(3u, [glassV3], initialShapeHash));
            Assert.Empty(queue);
            Assert.Equal(FrameStepKind.Idle, controllerA.StepIfDirty().Kind);

            // Dedicated GC collection proof: a disposed HostAppearanceCoordinator subscribed to generated
            // providers MUST become garbage-collectable while RaviaStyleReloadRegistry is still live (before ResetForTests)!
            WeakReference disposedCoordRef = CreateVerifyAndDisposeSubscribedCoordinator(providersType, glassId, initialShapeHash);
            for (int attempt = 0; attempt < 10 && disposedCoordRef.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.False(
                disposedCoordRef.IsAlive,
                "Disposed HostAppearanceCoordinator remained rooted in RaviaStyleReloadRegistry.ProvidersReloaded.");
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alc.Unload();
        }
    }

    [Fact]
    public void H1_ReloadProvenanceIsolatesIndependentAppsCustomProvidersFixedRtlAndRejectsOlderVersions()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("H1AppAAlc", isCollectible: true);
        var alcB = new AssemblyLoadContext("H1AppBAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "H1ConsumerA", rootNamespace: "AppA");
            Assembly asmB = CompileDebugConsumerAssembly(alcB, assemblyName: "H1ConsumerB", rootNamespace: "AppB");

            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type provTypeB = asmB.GetType("AppB.RaviaStyleProviders", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;
            Type dsTypeB = asmB.GetType("AppB.DesignSystems", throwOnError: true)!;

            var glassIdA = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var glassIdB = (DesignSystemId)dsTypeB.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.Equal(glassIdA, glassIdB); // Both apps share identical name-derived DesignSystemId!

            var allA1 = (ImmutableStyleProvider[])provTypeA.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var allB1 = (ImmutableStyleProvider[])provTypeB.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            MethodInfo createGlassA = provTypeA.GetMethod("CreateGlass", BindingFlags.Public | BindingFlags.Static, [typeof(uint), typeof(bool)])!;
            var fixedRtlGlassA1 = (ImmutableStyleProvider)createGlassA.Invoke(null, [1u, true])!;
            var customUserProvider = new UnrelatedCustomGlassProvider(glassIdA, version: 1u);
            ImmutableStyleProvider untaggedImmutableV1 = BuildCustomGlassProvider(glassIdA, version: 1u, paddingTop: 6f, paddingLeft: 10f, minWidth: 80f);

            using var coordA = new HostAppearanceCoordinator(allA1, initialSystem: glassIdA, coalesceNotifications: false);
            using var coordB = new HostAppearanceCoordinator(allB1, initialSystem: glassIdB, coalesceNotifications: false);
            using var coordCustom = new HostAppearanceCoordinator([customUserProvider], initialSystem: glassIdA, coalesceNotifications: false);
            using var coordUntagged = new HostAppearanceCoordinator([untaggedImmutableV1], initialSystem: glassIdA, coalesceNotifications: false);
            using var coordFixedRtl = new HostAppearanceCoordinator([fixedRtlGlassA1], initialSystem: glassIdA, coalesceNotifications: false);

            // 1. Reload App A v1 -> v2: ONLY coordA updates; App B, custom provider, untagged provider, and fixed-RTL stay at v1!
            MethodInfo tryReloadA = provTypeA.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
            object?[] argsA2 = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, argsA2)!);
            Assert.Equal(2u, (uint)argsA2[0]!);

            Assert.Equal(2u, coordA.ActiveProvider!.Version);
            Assert.Equal(1u, coordB.ActiveProvider!.Version);
            Assert.Same(customUserProvider, coordCustom.ActiveProvider);
            Assert.Same(untaggedImmutableV1, coordUntagged.ActiveProvider);
            Assert.Same(fixedRtlGlassA1, coordFixedRtl.ActiveProvider);

            // 2. Reload App B v1 -> v2: App B updates cleanly (NOT rejected as equal!); App A remains at its own v2!
            IStyleProvider appAV2Provider = coordA.ActiveProvider;
            MethodInfo tryReloadB = provTypeB.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
            object?[] argsB2 = [0u, null, null, null];
            Assert.True((bool)tryReloadB.Invoke(null, argsB2)!);
            Assert.Equal(2u, (uint)argsB2[0]!);

            Assert.Equal(2u, coordB.ActiveProvider!.Version);
            Assert.NotSame(appAV2Provider, coordB.ActiveProvider);
            Assert.Same(appAV2Provider, coordA.ActiveProvider);
            Assert.Same(customUserProvider, coordCustom.ActiveProvider);
            Assert.Same(untaggedImmutableV1, coordUntagged.ActiveProvider);
            Assert.Same(fixedRtlGlassA1, coordFixedRtl.ActiveProvider);

            // 3. Reload App A v2 -> v3, then test ApplyLatestProviderOnUiThread & stale/older version rejection!
            object?[] argsA3 = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, argsA3)!);
            Assert.Equal(3u, coordA.ActiveProvider!.Version);
            Assert.Equal(2u, coordB.ActiveProvider!.Version);

            // ComponentHost holding App A v1 updates to App A v3 (even though App B also reloaded);
            // ComponentHost holding App B v1 updates to App B v2 (NOT App A v3);
            // ComponentHost holding fixed-RTL v1 or custom IStyleProvider is untouched;
            // ComponentHost holding untagged v5 rejects stale v2 snapshot (monotonic check)!
            var hostA = new ComponentHost();
            hostA.AttachStyleProvider(allA1.Single(p => p.Id == glassIdA));
            _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostA);
            Assert.Equal(3u, hostA.ActiveStyleProvider!.Version);

            var hostB = new ComponentHost();
            hostB.AttachStyleProvider(allB1.Single(p => p.Id == glassIdB));
            _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostB);
            Assert.Equal(2u, hostB.ActiveStyleProvider!.Version);
            Assert.Same(coordB.ActiveProvider, hostB.ActiveStyleProvider);

            var hostFixedRtl = new ComponentHost();
            hostFixedRtl.AttachStyleProvider(fixedRtlGlassA1);
            Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostFixedRtl));
            Assert.Same(fixedRtlGlassA1, hostFixedRtl.ActiveStyleProvider);

            var hostCustom = new ComponentHost();
            hostCustom.AttachStyleProvider(customUserProvider);
            Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostCustom));
            Assert.Same(customUserProvider, hostCustom.ActiveStyleProvider);

            // Stale / older snapshot version is rejected by BOTH coordinator AND ApplyLatestProviderOnUiThread!
            ImmutableStyleProvider untaggedV5 = BuildCustomGlassProvider(glassIdA, version: 5u, paddingTop: 18f, paddingLeft: 24f, minWidth: 120f);
            ImmutableStyleProvider untaggedStaleV2 = BuildCustomGlassProvider(glassIdA, version: 2u, paddingTop: 4f, paddingLeft: 4f, minWidth: 40f);
            RaviaStyleReloadRegistry.PublishCommittedReload(new StyleReloadSnapshot(2u, [untaggedStaleV2], 0x99UL));

            var hostNewer = new ComponentHost();
            hostNewer.AttachStyleProvider(untaggedV5);
            Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostNewer));
            Assert.Same(untaggedV5, hostNewer.ActiveStyleProvider);
            Assert.False(coordA.TryReloadProvider(untaggedStaleV2));
            Assert.Equal(3u, coordA.ActiveProvider!.Version);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
            alcB.Unload();
        }
    }

    [Fact]
    public void H1_TryReloadRejectsForeignGeneratedSetAndFixedRtlProvidersAtomically()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("H1FactoryAAlc", isCollectible: true);
        var alcB = new AssemblyLoadContext("H1FactoryBAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "H1FactoryConsumerA", rootNamespace: "AppA");
            Assembly asmB = CompileDebugConsumerAssembly(alcB, assemblyName: "H1FactoryConsumerB", rootNamespace: "AppB");

            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type provTypeB = asmB.GetType("AppB.RaviaStyleProviders", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;
            Type dsTypeB = asmB.GetType("AppB.DesignSystems", throwOnError: true)!;

            var glassIdA = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var glassIdB = (DesignSystemId)dsTypeB.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.Equal(glassIdA, glassIdB);

            var allA1 = (ImmutableStyleProvider[])provTypeA.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var allB1 = (ImmutableStyleProvider[])provTypeB.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            MethodInfo createAllA = provTypeA.GetMethod("CreateAll", BindingFlags.Public | BindingFlags.Static, [typeof(uint), typeof(bool)])!;
            MethodInfo createAllB = provTypeB.GetMethod("CreateAll", BindingFlags.Public | BindingFlags.Static, [typeof(uint), typeof(bool)])!;
            MethodInfo tryReloadA = provTypeA.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
            MethodInfo tryReloadB = provTypeB.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;

            using var coordA = new HostAppearanceCoordinator(allA1, initialSystem: glassIdA, coalesceNotifications: false);
            using var coordB = new HostAppearanceCoordinator(allB1, initialSystem: glassIdB, coalesceNotifications: false);

            // Advance App A to v2 legitimately.
            object?[] validA2 = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, validA2)!);
            Assert.Equal(2u, (uint)validA2[0]!);
            var cachedGlassA2 = (ImmutableStyleProvider)provTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.Same(cachedGlassA2, coordA.ActiveProvider);
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(cachedGlassA2, out ulong originA, out bool isFixedRtlA));
            Assert.NotEqual(0UL, originA);
            Assert.False(isFixedRtlA);

            // 1. A.TryReload with a factory returning B.CreateAll(v) MUST fail atomically!
            Func<uint, ImmutableStyleProvider[]> foreignFactory =
                ver => (ImmutableStyleProvider[])createAllB.Invoke(null, [ver, false])!;
            object?[] foreignArgs = [0u, null, foreignFactory, null];
            Assert.False((bool)tryReloadA.Invoke(null, foreignArgs)!);
            Assert.Equal(2u, (uint)foreignArgs[0]!);
            Assert.NotNull(foreignArgs[1]);
            Assert.Equal(2u, (uint)provTypeA.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Equal(StyleReloadFailureKind.ValidationFailed, (StyleReloadFailureKind)provTypeA.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Same(cachedGlassA2, provTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null));
            Assert.Same(cachedGlassA2, coordA.ActiveProvider);

            // Subsequent B reloads (v1 -> v2 -> v3) MUST update coordB only; App A NEVER adopts B's reloads!
            object?[] b2Args = [0u, null, null, null];
            object?[] b3Args = [0u, null, null, null];
            Assert.True((bool)tryReloadB.Invoke(null, b2Args)!);
            Assert.True((bool)tryReloadB.Invoke(null, b3Args)!);
            Assert.Equal(3u, coordB.ActiveProvider!.Version);
            Assert.Same(cachedGlassA2, coordA.ActiveProvider);
            Assert.Equal(2u, coordA.ActiveProvider!.Version);

            // 2. A.TryReload with a factory returning A.CreateAll(v, isRtl: true) MUST fail atomically!
            Func<uint, ImmutableStyleProvider[]> fixedRtlFactory =
                ver => (ImmutableStyleProvider[])createAllA.Invoke(null, [ver, true])!;
            object?[] fixedRtlArgs = [0u, null, fixedRtlFactory, null];
            Assert.False((bool)tryReloadA.Invoke(null, fixedRtlArgs)!);
            Assert.Equal(2u, (uint)fixedRtlArgs[0]!);
            Assert.NotNull(fixedRtlArgs[1]);
            Assert.Equal(2u, (uint)provTypeA.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Equal(StyleReloadFailureKind.ValidationFailed, (StyleReloadFailureKind)provTypeA.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Same(cachedGlassA2, provTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null));
            Assert.Same(cachedGlassA2, coordA.ActiveProvider);

            // 3. Direct CanReloadReplace defense-in-depth rejects snapshot/candidate provenance disagreements!
            var foreignB4 = ((ImmutableStyleProvider[])createAllB.Invoke(null, [4u, false])!).Single(p => p.Id == glassIdB);
            var fixedRtlA4 = ((ImmutableStyleProvider[])createAllA.Invoke(null, [4u, true])!).Single(p => p.Id == glassIdA);
            var fixedRtlA1 = ((ImmutableStyleProvider[])createAllA.Invoke(null, [1u, true])!).Single(p => p.Id == glassIdA);
            var spoofedSnapClaimingA = new StyleReloadSnapshot(4u, [foreignB4], 0x1234UL, originA, isFixedRtl: false);
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(cachedGlassA2, foreignB4, in spoofedSnapClaimingA));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(cachedGlassA2, fixedRtlA4, in spoofedSnapClaimingA));
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(fixedRtlA1, fixedRtlA4, in spoofedSnapClaimingA));

            // 4. Legitimate A.TryReload v2 -> v3 still succeeds cleanly after rejected reloads.
            object?[] validA3 = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, validA3)!);
            Assert.Equal(3u, (uint)validA3[0]!);
            Assert.Equal(3u, coordA.ActiveProvider!.Version);
            Assert.NotSame(coordB.ActiveProvider, coordA.ActiveProvider);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
            alcB.Unload();
        }
    }

    [Fact]
    public void H1_SpoofedTaggedSnapshotWithUntaggedProviderIsRejectedByCoordinatorAndUiThreadApplyAndNextTaggedReloadSucceeds()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("H1SpoofUntaggedAAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "H1SpoofConsumerA", rootNamespace: "AppA");
            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;

            var glassIdA = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            ulong shapeHashA = (ulong)provTypeA.GetField("ManifestShapeHash", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
            var allA1 = (ImmutableStyleProvider[])provTypeA.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            MethodInfo tryReloadA = provTypeA.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;

            using var coordA = new HostAppearanceCoordinator(allA1, initialSystem: glassIdA, coalesceNotifications: false);
            var hostA = new ComponentHost();
            hostA.AttachStyleProvider(allA1.Single(p => p.Id == glassIdA));

            // 1. Advance App A legitimately from v1 -> v2.
            object?[] v2Args = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, v2Args)!);
            Assert.Equal(2u, (uint)v2Args[0]!);
            var taggedGlassA2 = (ImmutableStyleProvider)coordA.ActiveProvider!;
            Assert.Equal(2u, taggedGlassA2.Version);
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(taggedGlassA2, out ulong originA, out bool isFixedRtlA));
            Assert.NotEqual(0UL, originA);
            Assert.False(isFixedRtlA);

            _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostA);
            Assert.Same(taggedGlassA2, hostA.ActiveStyleProvider);

            // 2. Publish a spoofed snapshot carrying A's OriginId with a newer UNTAGGED ImmutableStyleProvider of A's ID.
            ImmutableStyleProvider untaggedSpoofV3 = BuildCustomGlassProvider(glassIdA, version: 3u, paddingTop: 22f, paddingLeft: 28f, minWidth: 140f);
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(untaggedSpoofV3));

            var spoofedV3Snapshot = new StyleReloadSnapshot(3u, [untaggedSpoofV3], shapeHashA, originA, isFixedRtl: false);
            Assert.False(RaviaStyleReloadRegistry.CanReloadReplace(taggedGlassA2, untaggedSpoofV3, in spoofedV3Snapshot));

            RaviaStyleReloadRegistry.PublishCommittedReload(spoofedV3Snapshot);

            // Both HostAppearanceCoordinator AND ApplyLatestProviderOnUiThread MUST reject the untagged candidate.
            Assert.Same(taggedGlassA2, coordA.ActiveProvider);
            Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostA));
            Assert.Same(taggedGlassA2, hostA.ActiveStyleProvider);

            // Also verify a much higher untagged spoofed version (v9) is rejected without poisoning origin snapshots.
            ImmutableStyleProvider untaggedSpoofV9 = BuildCustomGlassProvider(glassIdA, version: 9u, paddingTop: 30f, paddingLeft: 30f, minWidth: 160f);
            RaviaStyleReloadRegistry.PublishCommittedReload(new StyleReloadSnapshot(9u, [untaggedSpoofV9], shapeHashA, originA, isFixedRtl: false));
            Assert.Same(taggedGlassA2, coordA.ActiveProvider);
            Assert.Equal(StyleImpact.None, RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostA));
            Assert.Same(taggedGlassA2, hostA.ActiveStyleProvider);

            // 3. The next genuine tagged reload for App A (v2 -> v3) MUST succeed on BOTH coordinator and ComponentHost!
            object?[] v3Args = [0u, null, null, null];
            Assert.True((bool)tryReloadA.Invoke(null, v3Args)!);
            Assert.Equal(3u, (uint)v3Args[0]!);
            Assert.Equal(3u, coordA.ActiveProvider!.Version);
            Assert.NotSame(untaggedSpoofV3, coordA.ActiveProvider);
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(coordA.ActiveProvider, out ulong originAfter, out bool isFixedRtlAfter));
            Assert.Equal(originA, originAfter);
            Assert.False(isFixedRtlAfter);

            _ = RaviaStyleReloadRegistry.ApplyLatestProviderOnUiThread(hostA);
            Assert.Same(coordA.ActiveProvider, hostA.ActiveStyleProvider);
            Assert.Equal(3u, hostA.ActiveStyleProvider!.Version);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
        }
    }

    [Fact]
    public async Task M33_ConcurrentReloadsSharingUntaggedCandidatesClaimAtomicallyWithSingleWinnerAndZeroPartialTags()
    {
        RaviaStyleReloadRegistry.ResetForTests();
        var alcA = new AssemblyLoadContext("M33AppAAlc", isCollectible: true);
        var alcB = new AssemblyLoadContext("M33AppBAlc", isCollectible: true);
        try
        {
            Assembly asmA = CompileDebugConsumerAssembly(alcA, assemblyName: "M33ConsumerA", rootNamespace: "AppA");
            Assembly asmB = CompileDebugConsumerAssembly(alcB, assemblyName: "M33ConsumerB", rootNamespace: "AppB");

            Type provTypeA = asmA.GetType("AppA.RaviaStyleProviders", throwOnError: true)!;
            Type provTypeB = asmB.GetType("AppB.RaviaStyleProviders", throwOnError: true)!;
            Type dsTypeA = asmA.GetType("AppA.DesignSystems", throwOnError: true)!;
            Type dsTypeB = asmB.GetType("AppB.DesignSystems", throwOnError: true)!;

            var defaultId = (DesignSystemId)dsTypeA.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var glassId = (DesignSystemId)dsTypeA.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var compactId = (DesignSystemId)dsTypeA.GetProperty("Compact", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            Assert.Equal(glassId, (DesignSystemId)dsTypeB.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);

            var allA1 = (ImmutableStyleProvider[])provTypeA.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var allB1 = (ImmutableStyleProvider[])provTypeB.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            ImmutableStyleProvider initialGlassA1 = allA1.Single(p => p.Id == glassId);
            ImmutableStyleProvider initialGlassB1 = allB1.Single(p => p.Id == glassId);

            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(initialGlassA1, out ulong originA, out bool rtlA));
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(initialGlassB1, out ulong originB, out bool rtlB));
            Assert.NotEqual(originA, originB);
            Assert.False(rtlA);
            Assert.False(rtlB);

            // 1. Verify atomic rollback (zero partial tags) when a later candidate in the batch belongs to a foreign origin.
            ImmutableStyleProvider untaggedProbeDefault = ImmutableStyleProvider.Create(defaultId, "Default", 2u);
            ImmutableStyleProvider untaggedProbeCompact = ImmutableStyleProvider.Create(compactId, "Compact", 2u);
            ImmutableStyleProvider[] mixedBatch = [untaggedProbeDefault, initialGlassB1, untaggedProbeCompact];
            Assert.False(RaviaStyleReloadRegistry.TryValidateAndClaimReloadProviders(mixedBatch, originA, expectedIsFixedRtl: false));
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(untaggedProbeDefault));
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(untaggedProbeCompact));

            // 2. Race App A and App B concurrently with the exact same initially untagged v2 candidate instances.
            using var coordA = new HostAppearanceCoordinator(allA1, initialSystem: glassId, coalesceNotifications: false);
            using var coordB = new HostAppearanceCoordinator(allB1, initialSystem: glassId, coalesceNotifications: false);

            ImmutableStyleProvider sharedDefaultV2 = ImmutableStyleProvider.Create(defaultId, "Default", 2u);
            ImmutableStyleProvider sharedGlassV2 = BuildCustomGlassProvider(glassId, version: 2u, paddingTop: 15f, paddingLeft: 21f, minWidth: 108f);
            ImmutableStyleProvider sharedCompactV2 = ImmutableStyleProvider.Create(compactId, "Compact", 2u);
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(sharedDefaultV2));
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(sharedGlassV2));
            Assert.False(RaviaStyleReloadRegistry.HasGeneratedOrigin(sharedCompactV2));

            MethodInfo tryReloadA = provTypeA.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
            MethodInfo tryReloadB = provTypeB.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;

            using var barrier = new Barrier(2);

            Task<(bool Succeeded, uint Version, string? Error, bool Rendezvous, uint ObservedVersion)> taskA = Task.Run(() =>
            {
                bool rendezvous = false;
                uint observedVersion = 0u;
                Func<uint, ImmutableStyleProvider[]> factoryA = ver =>
                {
                    observedVersion = ver;
                    rendezvous = barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                    return [sharedDefaultV2, sharedGlassV2, sharedCompactV2];
                };
                object?[] args = [0u, null, factoryA, null];
                bool ok = (bool)tryReloadA.Invoke(null, args)!;
                return (ok, (uint)args[0]!, (string?)args[1], rendezvous, observedVersion);
            });

            Task<(bool Succeeded, uint Version, string? Error, bool Rendezvous, uint ObservedVersion)> taskB = Task.Run(() =>
            {
                bool rendezvous = false;
                uint observedVersion = 0u;
                Func<uint, ImmutableStyleProvider[]> factoryB = ver =>
                {
                    observedVersion = ver;
                    rendezvous = barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                    return [sharedDefaultV2, sharedGlassV2, sharedCompactV2];
                };
                object?[] args = [0u, null, factoryB, null];
                bool ok = (bool)tryReloadB.Invoke(null, args)!;
                return (ok, (uint)args[0]!, (string?)args[1], rendezvous, observedVersion);
            });

            (bool Succeeded, uint Version, string? Error, bool Rendezvous, uint ObservedVersion)[] outcomes = await Task.WhenAll(taskA, taskB);
            bool rendezvousA = outcomes[0].Rendezvous;
            bool rendezvousB = outcomes[1].Rendezvous;
            Assert.True(rendezvousA, "Task A timed out before rendezvousing at the concurrency barrier.");
            Assert.True(rendezvousB, "Task B timed out before rendezvousing at the concurrency barrier.");
            Assert.Equal(2u, outcomes[0].ObservedVersion);
            Assert.Equal(2u, outcomes[1].ObservedVersion);

            bool aWon = outcomes[0].Succeeded;
            bool bWon = outcomes[1].Succeeded;
            Assert.True(aWon ^ bWon, $"Expected exactly one concurrent winner, got A={aWon}, B={bWon}.");

            Type winnerProvType = aWon ? provTypeA : provTypeB;
            Type loserProvType = aWon ? provTypeB : provTypeA;
            HostAppearanceCoordinator winnerCoord = aWon ? coordA : coordB;
            HostAppearanceCoordinator loserCoord = aWon ? coordB : coordA;
            ImmutableStyleProvider loserInitialGlass = aWon ? initialGlassB1 : initialGlassA1;
            ulong winnerOrigin = aWon ? originA : originB;
            ulong loserOrigin = aWon ? originB : originA;
            (bool Succeeded, uint Version, string? Error, bool Rendezvous, uint ObservedVersion) winnerOutcome = aWon ? outcomes[0] : outcomes[1];
            (bool Succeeded, uint Version, string? Error, bool Rendezvous, uint ObservedVersion) loserOutcome = aWon ? outcomes[1] : outcomes[0];

            // Winner committed cleanly and owns provenance on all 3 claimed providers.
            Assert.Equal(2u, winnerOutcome.Version);
            Assert.Null(winnerOutcome.Error);
            Assert.Equal(2u, (uint)winnerProvType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Equal(StyleReloadFailureKind.None, (StyleReloadFailureKind)winnerProvType.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Same(sharedGlassV2, winnerCoord.ActiveProvider);
            foreach (ImmutableStyleProvider claimed in new[] { sharedDefaultV2, sharedGlassV2, sharedCompactV2 })
            {
                Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(claimed, out ulong claimedOrigin, out bool claimedRtl));
                Assert.Equal(winnerOrigin, claimedOrigin);
                Assert.False(claimedRtl);
            }

            // Loser failed atomically with unchanged version, generation, and host provider.
            Assert.Equal(1u, loserOutcome.Version);
            Assert.NotNull(loserOutcome.Error);
            Assert.Equal(1u, (uint)loserProvType.GetProperty("CurrentVersion", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Equal(StyleReloadFailureKind.ValidationFailed, (StyleReloadFailureKind)loserProvType.GetProperty("LastReloadFailureKind", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!);
            Assert.Same(loserInitialGlass, loserProvType.GetProperty("Glass", BindingFlags.Public | BindingFlags.Static)!.GetValue(null));
            Assert.Same(loserInitialGlass, loserCoord.ActiveProvider);

            // Loser can still perform a clean subsequent reload with its own providers without affecting winner.
            MethodInfo loserTryReload = loserProvType.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
            object?[] loserNextArgs = [0u, null, null, null];
            Assert.True((bool)loserTryReload.Invoke(null, loserNextArgs)!);
            Assert.Equal(2u, (uint)loserNextArgs[0]!);
            Assert.Equal(2u, loserCoord.ActiveProvider!.Version);
            Assert.NotSame(sharedGlassV2, loserCoord.ActiveProvider);
            Assert.True(RaviaStyleReloadRegistry.TryGetProviderOrigin(loserCoord.ActiveProvider, out ulong loserNewOrigin, out bool loserNewRtl));
            Assert.Equal(loserOrigin, loserNewOrigin);
            Assert.False(loserNewRtl);
            Assert.Same(sharedGlassV2, winnerCoord.ActiveProvider);
        }
        finally
        {
            RaviaStyleReloadRegistry.ResetForTests();
            alcA.Unload();
            alcB.Unload();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateVerifyAndDisposeSubscribedCoordinator(
        Type providersType,
        DesignSystemId glassId,
        ulong initialShapeHash)
    {
        var allCurrent = (ImmutableStyleProvider[])providersType.GetProperty("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var coord = new HostAppearanceCoordinator(allCurrent, initialSystem: glassId, coalesceNotifications: false);
        uint beforeVer = coord.ActiveProvider!.Version;

        MethodInfo tryReload = providersType.GetMethod("TryReload", BindingFlags.Public | BindingFlags.Static)!;
        object?[] args = [0u, null, null, (ulong?)initialShapeHash];
        Assert.True((bool)tryReload.Invoke(null, args)!);
        Assert.True(coord.ActiveProvider!.Version > beforeVer, "Coordinator must have been subscribed to ProvidersReloaded before Dispose.");

        coord.Dispose();
        return new WeakReference(coord);
    }

    private sealed class UnrelatedCustomGlassProvider(DesignSystemId id, uint version) : IStyleProvider
    {
        public DesignSystemId Id => id;
        public string Name => "CustomGlass";
        public uint Version => version;
        public bool HasTarget(StyleTargetId target) => false;
        public bool HasPublicClass(StyleClassId classId) => false;
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) => false;
        public bool TryApplyPublicClass(
            StyleClassId classId,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            ref StyleOverride target,
            ref StyleImpact impact) => false;
    }

    private static void DrainQueue(Queue<Action> queue)
    {
        while (queue.Count > 0)
        {
            queue.Dequeue()();
        }
    }

    private static void Tap(TouchScrollGestureRecognizer recognizer, float x, float y, int pointerId, double tDown)
    {
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId, x, y, tDown));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId, x, y, tDown + 0.02));
    }

    private static uint FindNodeIndexByStableKey(FrameArena arena, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                return (uint)i;
            }
        }

        throw new InvalidOperationException($"StableKey 0x{stableKey:X8} not found.");
    }

    private static ElementNode FindNodeByStableKey(FrameArena arena, uint stableKey) =>
        arena.ActiveNodes[(int)FindNodeIndexByStableKey(arena, stableKey)];

    private sealed class F5InteractiveRoot : RaviaComponent
    {
        public const uint InputKey = 0xF500_0001u;
        public const uint ButtonKey = 0xF500_0002u;

        public int MountCount { get; private set; }
        public int InputEventCount { get; private set; }

        protected override void OnInitialized() => MountCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(
                Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    GapRow = 8f,
                    Padding = Edges.All(12f),
                },
                Id.Value,
                1u);

            Ravia.Style inputStyle = Ravia.Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(36f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(
                in inputStyle,
                value: "Hello F5",
                hasControlledValue: false,
                componentId: Id.Value,
                stableKey: InputKey,
                placeholderUtf8: "Type..."u8);

            _ = b.Button("Action"u8, ButtonKey);

            b.CloseCol();
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind is UiEventKind.Input or UiEventKind.Change or UiEventKind.Submit)
            {
                InputEventCount++;
            }
        }
    }

    private sealed class F5GpuLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = RedrawCached();
            return true;
        }
    }
}
