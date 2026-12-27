using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

/// <summary>
/// macOS host <c>D9b</c> (<c>M16d.2</c>) platform appearance tests covering two-window
/// <see cref="DesktopWindowCoordinator"/> OS notification ordering and accessibility fan-out (<c>MF4</c>),
/// <see cref="AppleMaterialPolicy"/> High Contrast / Reduced Transparency material degradation (<c>MF5</c>),
/// and macOS embedded <see cref="RaviaView"/> <c>EmbeddedBridgeHostContext</c> coalescing &amp;
/// <c>SharedBridge</c> isolation (<c>MF7</c>).
/// </summary>
[Collection("MacOsHostRegistry")]
public sealed class LaneDM16MacOsAppearanceTests
{
    private static readonly DesignSystemId GlassId = DesignSystemId.FromName("Glass");
    private static readonly DesignSystemId CompactId = DesignSystemId.FromName("Compact");
    private static readonly IStyleProvider GlassProvider = new LocalStyleProvider(GlassId, "Glass", 1u, 14f, 96f);
    private static readonly IStyleProvider CompactProvider = new LocalStyleProvider(CompactId, "Compact", 1u, 12f, 120f);
    private static readonly IStyleProvider[] Providers = [GlassProvider, CompactProvider];

    [Fact]
    public void MF4_MacOsTwoWindowCoordinator_OsNotificationOrderIndependentAndHighContrastFanOut()
    {
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseWindowTitle("MacOsTwoWindowAppearance")
            .UseAppearance(Providers, initialSystem: GlassId, initialColorScheme: ColorScheme.System)
            .UseRoot<MacOsAppearanceRoot>()
            .BuildConfiguration();

        var driver = new FakeMacOsDesktopDriver(SystemColorScheme.Light);
        IWindowAppearanceHandle? winA = null;
        IWindowAppearanceHandle? winB = null;
        DesktopWindowSession? sessionA = null;
        DesktopWindowSession? sessionB = null;

        int bFramesBeforeOsDark = 0;
        int bFramesAfterOsDark = 0;
        int aCachedAfterOsDark = 0;
        int aFullAfterOsDark = 0;
        int bFramesBeforeOsLight = 0;
        int bFramesAfterOsLight = 0;
        int aCachedAfterOsLight = 0;
        bool bothDegradedHighContrast = false;
        bool bothDegradedReducedTransparency = false;

        driver.OnPumpTurn = turn =>
        {
            DesktopWindowCoordinator coord = driver.Coordinator!;
            if (turn == 1)
            {
                sessionA = coord.MainSession!;
                Assert.True(coord.MainWindow!.TryGetAppearance(out winA));
                ValueTask<IRaviaWindow?> openB = coord.OpenWindowAsync<MacOsAppearanceRoot>(new WindowCreateOptions("Window B"));
                Assert.True(openB.IsCompletedSuccessfully && openB.Result is not null);
                sessionB = coord.Sessions[1];
                Assert.True(openB.Result.TryGetAppearance(out winB));

                // Pin Window B to Glass / Dark while Window A follows ColorScheme.System.
                Assert.True(winB!.SetDesignSystem(GlassId));
                Assert.True(winB.SetColorScheme(ColorScheme.Dark));
            }
            else if (turn == 2)
            {
                // Order 1: Window B (pinned Dark) receives OS Dark notification BEFORE Window A.
                bFramesBeforeOsDark = sessionB!.Controller.TotalPresentedFrames;
                int aFullBefore = sessionA!.Controller.FullRenderCount;
                var osDark = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(osDark);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(osDark);
                Assert.Equal(aFullBefore, sessionA.Controller.FullRenderCount);
            }
            else if (turn == 3)
            {
                bFramesAfterOsDark = sessionB!.Controller.TotalPresentedFrames;
                aCachedAfterOsDark = sessionA!.Controller.CachedRedrawCount;
                aFullAfterOsDark = sessionA.Controller.FullRenderCount;

                // Order 2: Window A receives OS Light BEFORE Window B.
                bFramesBeforeOsLight = sessionB.Controller.TotalPresentedFrames;
                var osLight = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(osLight);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(osLight);
            }
            else if (turn == 4)
            {
                bFramesAfterOsLight = sessionB!.Controller.TotalPresentedFrames;
                aCachedAfterOsLight = sessionA!.Controller.CachedRedrawCount;

                // Toggle OS High Contrast + Reduced Transparency -> fans out to BOTH windows.
                var hcRt = new AccessibilityPreferences(
                    prefersReducedTransparency: true,
                    prefersHighContrast: true,
                    systemColorScheme: SystemColorScheme.Light);
                driver.Backends[0].RaiseAccessibilityPreferencesChanged(hcRt);
                driver.Backends[1].RaiseAccessibilityPreferencesChanged(hcRt);
            }
            else if (turn == 5)
            {
                bothDegradedHighContrast =
                    sessionA!.Controller.AccessibilityPreferences.PrefersHighContrast &&
                    sessionB!.Controller.AccessibilityPreferences.PrefersHighContrast;
                bothDegradedReducedTransparency =
                    sessionA!.Controller.AccessibilityPreferences.PrefersReducedTransparency &&
                    sessionB!.Controller.AccessibilityPreferences.PrefersReducedTransparency &&
                    sessionA.Controller.AccessibilityPreferences.ShouldDegradeGlass &&
                    sessionB.Controller.AccessibilityPreferences.ShouldDegradeGlass;

                coord.RequestGuardedQuitFromUser();
            }
        };

        Assert.Equal(0, driver.Run(config));
        Assert.Equal(bFramesBeforeOsDark, bFramesAfterOsDark);
        Assert.True(aCachedAfterOsDark >= 1);
        Assert.Equal(1, aFullAfterOsDark);
        Assert.Equal(bFramesBeforeOsLight, bFramesAfterOsLight);
        Assert.True(aCachedAfterOsLight >= aCachedAfterOsDark + 1);
        Assert.True(bothDegradedHighContrast);
        Assert.True(bothDegradedReducedTransparency);
    }

    [Fact]
    public void MF5_AppleMaterialPolicy_DegradesToOpaqueUnderHighContrastAndReducedTransparency()
    {
        var normal = new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark);
        var highContrast = new AccessibilityPreferences(prefersHighContrast: true, systemColorScheme: SystemColorScheme.Dark);
        var reducedTransparency = new AccessibilityPreferences(prefersReducedTransparency: true, systemColorScheme: SystemColorScheme.Light);

        Assert.False(normal.ShouldDegradeGlass);
        Assert.True(highContrast.ShouldDegradeGlass);
        Assert.True(reducedTransparency.ShouldDegradeGlass);

        // Backdrop effects are disabled and FxFallbackPolicy resolves alpha == 255 opaque fills.
        Assert.True(FxFallbackPolicy.IsBackdropEffectEnabled(in normal, RenderCapabilities.AllGpu, RenderCapabilities.SystemMaterial));
        Assert.False(FxFallbackPolicy.IsBackdropEffectEnabled(in highContrast, RenderCapabilities.AllGpu, RenderCapabilities.SystemMaterial));
        Assert.False(FxFallbackPolicy.IsBackdropEffectEnabled(in reducedTransparency, RenderCapabilities.AllGpu, RenderCapabilities.SystemMaterial));

        ThemePalette darkPalette = ThemePalettes.Dark;
        ThemePalette lightPalette = ThemePalettes.Light;
        ColorToken translucentGlass = ColorToken.FromHexRgba(0xFFFFFF20u);
        ColorToken degradedDark = FxFallbackPolicy.ResolveFallbackFill(
            explicitFallback: ColorToken.Transparent,
            baseBackground: translucentGlass,
            defaultSurface: ColorToken.FromTheme(ThemeColorId.Surface),
            in darkPalette);
        ColorToken degradedLight = FxFallbackPolicy.ResolveFallbackFill(
            explicitFallback: ColorToken.Transparent,
            baseBackground: translucentGlass,
            defaultSurface: ColorToken.FromTheme(ThemeColorId.Surface),
            in lightPalette);

        Assert.True(FxFallbackPolicy.IsOpaque(degradedDark, in darkPalette));
        Assert.True(FxFallbackPolicy.IsOpaque(degradedLight, in lightPalette));
        Assert.Equal(0xFFu, darkPalette.Resolve(degradedDark).ToHexRgba() & 0xFFu);
        Assert.Equal(0xFFu, lightPalette.Resolve(degradedLight).ToHexRgba() & 0xFFu);

        // AppleMaterialPolicy keeps SystemMaterial capability gated when unavailable or degraded.
        RenderCapabilities capsWithoutMaterial = AppleMaterialPolicy.ResolveEffectiveCapabilities(
            RenderCapabilities.AllGpu,
            systemMaterialSupported: false,
            edrEnabled: false,
            edrHeadroom: 1.0f);
        Assert.Equal(RenderCapabilities.None, capsWithoutMaterial & RenderCapabilities.SystemMaterial);
    }

    [Fact]
    public void MF7_MacOsEmbeddedHostContext_CoalescesMainThreadAppearanceAndIsolatesSharedBridge()
    {
        using var lifecycle = new HostWindowLifecycleCoordinator(MacOsWindowBackend.AllocateNextWindowGeneration());
        var hostContext = new RaviaView.EmbeddedBridgeHostContext(
            "MacOsEmbeddedCoalesce",
            Environment.CurrentManagedThreadId,
            lifecycle,
            static () => (nint)0x1001,
            static () => (nint)0x2002);

        using var sharedBridge = new RaviaBridgeServices();
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRoot<MacOsAppearanceRoot>()
            .UseAppearance(Providers, initialSystem: GlassId, initialColorScheme: ColorScheme.System)
            .BuildConfiguration();

        var initialPrefs = new AccessibilityPreferences(
            prefersHighContrast: true,
            systemColorScheme: SystemColorScheme.Dark);
        var renderer = new FakeMacOsFrameRenderer();

        using var runtime = new RaviaEmbeddedRuntime(
            config,
            hostContext,
            options: new RaviaViewOptions { SharedBridge = sharedBridge },
            initialRenderer: renderer,
            initialMetrics: ViewportMetrics.FromLogical(500f, 360f, 2f),
            initialAccessibilityPreferences: initialPrefs,
            postAppearanceFlush: hostContext.TryPostCoalescedAction);
        hostContext.AttachRuntime(runtime);

        // SharedBridge was not mutated; Frame 1 seeded from initialPrefs (Dark + HighContrast).
        Assert.False(sharedBridge.TryGetService<IAppearanceService>(out IAppearanceService? sharedApp));
        Assert.Null(sharedApp);
        Assert.NotNull(runtime.Appearance);
        Assert.Equal(SystemColorScheme.Dark, runtime.Appearance!.Current.EffectiveColorScheme);
        Assert.True(runtime.Controller.AccessibilityPreferences.PrefersHighContrast);

        // Frame 1 renders once; back-to-back main-thread mutations queue via TryPostCoalescedAction
        // instead of executing synchronously, coalescing into 1 frame on DrainMainThreadActions!
        Assert.Equal(FrameStepKind.FullRender, runtime.StepIfDirty().Kind);
        int rendersBeforeBatch = renderer.RenderCount;

        Assert.True(runtime.Appearance.SetDesignSystem(CompactId));
        Assert.True(runtime.Appearance.SetColorScheme(ColorScheme.Light));
        // Still unpublished until drained on the wakeup turn.
        Assert.Equal(GlassId, runtime.Appearance.Current.EffectiveSystemId);

        hostContext.DrainMainThreadActions();
        Assert.Equal(FrameStepKind.FullRender, runtime.StepIfDirty().Kind);
        Assert.Equal(rendersBeforeBatch + 1, renderer.RenderCount);
        Assert.Equal(CompactId, runtime.Appearance.Current.EffectiveSystemId);
        Assert.Equal(SystemColorScheme.Light, runtime.Appearance.Current.EffectiveColorScheme);
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);

        // TryPostMainThreadAction on main thread executes action without throwing when clean.
        int ran = 0;
        Assert.True(hostContext.TryPostMainThreadAction(() => ran++));
        Assert.Equal(1, ran);
        Assert.Equal(FrameStepKind.Idle, runtime.StepIfDirty().Kind);

        // After BeginClosing, TryPostCoalescedAction returns false cleanly.
        hostContext.BeginClosing();
        Assert.False(hostContext.TryPostCoalescedAction(static () => { }));
    }

    private sealed class LocalStyleProvider(
        DesignSystemId id,
        string name,
        uint version,
        float fontSize,
        float minWidth) : IStyleProvider
    {
        private static readonly StyleTargetId ButtonTarget = StyleTargetId.ForPrimitive("Button");
        private readonly StyleOverride _patch = StyleOverride.Empty
            .WithFontSize(fontSize)
            .WithMinWidth(Dimension.Px(minWidth));

        public DesignSystemId Id => id;
        public string Name => name;
        public uint Version => version;
        public bool HasTarget(StyleTargetId target) => target == ButtonTarget;
        public bool HasPublicClass(StyleClassId classId) => false;

        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact)
        {
            if (key.Target == ButtonTarget && key.State == StyleConditionBucket.Base)
            {
                target = StyleOverride.Merge(in target, in _patch);
                impact |= StyleImpact.Layout | StyleImpact.Metrics;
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

    private sealed class MacOsAppearanceRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Ravia.Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, componentId: Id.Value, stableKey: 1u);
            _ = b.Text(Ravia.Style.Default, "MacOS Appearance"u8, stableKey: 2u);
            b.CloseCol();
        }
    }

    private sealed class FakeMacOsFrameRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }
        public int CachedRedrawCount { get; private set; }
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached()
        {
            CachedRedrawCount++;
            return new RaviaRenderStats(1, 1, 0, 0);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            stats = RedrawCached();
            return true;
        }
    }

    private sealed class FakeMacOsDesktopDriver(SystemColorScheme initialOsScheme)
    {
        private readonly FakeEventPump _pump = new();
        private readonly List<FakeWindowBackend> _backends = new();
        private int _turn;

        public DesktopWindowCoordinator? Coordinator { get; private set; }
        public IReadOnlyList<FakeWindowBackend> Backends => _backends;
        public Action<int>? OnPumpTurn { get; set; }

        public int Run(RaviaAppConfiguration config)
        {
            _pump.OnWait = timeout =>
            {
                if (timeout is not null)
                {
                    return;
                }

                _turn++;
                OnPumpTurn?.Invoke(_turn);
            };

            WindowOptions opts = config.ToWindowOptions();
            var hooks = new DesktopCoordinatorHostHooks
            {
                EventPump = _pump,
                CreateBackend = (w, _, _) =>
                {
                    var backend = new FakeWindowBackend(w, initialOsScheme);
                    _backends.Add(backend);
                    return backend;
                },
                CreateStartupProbe = (_, _, _) => new FakeProbe(),
                GetDefaultFailureReporter = _ => new ConsoleRendererFailureReporter(),
                UsesNativeGpuContext = false,
                QueryIsSoftwareCompiled = () => true,
            };

            using var coordinator = new DesktopWindowCoordinator(opts, config, hooks);
            Coordinator = coordinator;
            IRaviaScene scene = ComponentSceneFactory.CreateDeferred(config);
            return coordinator.RunPrimary(scene);
        }

        private sealed class FakeEventPump : IDesktopEventPump
        {
            private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
            public Action<double?>? OnWait { get; set; }
            public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
            public void Wake() { }
            public void ClearWakeupLatch() { }
            public void WaitAndPumpEvents(double? timeoutSeconds) => OnWait?.Invoke(timeoutSeconds);
        }

        private sealed class FakeProbe : IDesktopRendererStartupProbe
        {
            public bool IsSoftwareCompiled => true;
            public int MaxHardwareAttempts => 1;

            public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.HardwareGpu, adapterName: "FakeGpu", isFallbackAdapter: false);

            public RaviaStartupProbeOutcome TryCreateSystemSoftware() =>
                new(false, RaviaRendererBackendKind.SystemSoftwareGpu, RaviaRendererFailureStage.AdapterEnumeration, RaviaStatus.GpuInitFailed, Detail: "unused");

            public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);

            public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
                RaviaStartupProbeOutcome.Ok(RaviaRendererBackendKind.BuiltInCpu);

            public IDesktopWindowRendererSession TakeSession(RaviaGpuContext? context, in RaviaRendererSelectionResult selection, float dpiScale) =>
                new FakeRendererSession(selection.RendererInfo);

            public void Dispose() { }
        }

        internal sealed class FakeWindowBackend(WindowOptions options, SystemColorScheme initialOsScheme) : INativeWindowBackend
        {
            private Action<AccessibilityPreferences>? _onA11y;
            private AccessibilityPreferences _prefs = new(systemColorScheme: initialOsScheme);

            public nint NativeSurfaceHandle => 0;
            public RaviaSurfaceKind SurfaceKind => RaviaSurfaceKind.CoreAnimationLayer;
            public ViewportMetrics CurrentMetrics { get; } = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
            public AccessibilityPreferences CurrentAccessibilityPreferences => _prefs;
            public bool ShouldClose { get; private set; }

            public void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown) { }
            public void SetInputCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode, KeyModifiers>? onKeyDown, Action<PointerInputEvent>? onPointer, Action? onWindowResignKey = null) { }
            public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged) => _onA11y = onChanged;
            public void RaiseAccessibilityPreferencesChanged(AccessibilityPreferences next)
            {
                _prefs = next;
                _onA11y?.Invoke(next);
            }

            public void PostWakeup() { }
            public void WaitAndPumpEvents(double? timeoutSeconds) => _ = timeoutSeconds;
            public void RequestClose() => ShouldClose = true;
            public AutoreleasePoolScope EnterAutoreleasePool() => default;
            public void Dispose() => ShouldClose = true;
        }

        private sealed class FakeRendererSession(RaviaRendererInfo info) : IDesktopWindowRendererSession
        {
            public bool IsBuiltInCpu => false;
            public IFrameRenderer FrameRenderer { get; } = new FakeMacOsFrameRenderer();
            public RaviaGpuSurface? GpuSurface => null;
            public CpuFrameRenderer? CpuRenderer => null;
            public RaviaRendererInfo RendererInfo => info;
            public void Dispose() { }
        }
    }
}
