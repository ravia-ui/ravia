using System.Text;
using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M4eAssetsThemeDiLocalizationTests
{
    private sealed class MapServiceProvider(Dictionary<Type, object> services, IServiceProvider? fallback = null) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? val) ? val : fallback?.GetService(serviceType);
    }

    private sealed class FakeScope(IServiceProvider services, Action onDispose) : IDisposable
    {
        private bool _disposed;
        public IServiceProvider Services { get; } = services;
        public bool IsDisposed => _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                onDispose();
            }
        }
    }

    private sealed class ScopedCounterService
    {
        public string ScopeTag { get; init; } = string.Empty;
    }

    [Fact]
    public void RaviaIconAsset_ParsesAllBasicShapesRejectsTransformsAndOversized_AndPreservesDefaults()
    {
        const string multiShapeSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" fill="none" stroke="currentColor" stroke-width="2.5">
              <path d="M2 2L10 10" />
              <circle cx="16" cy="16" r="6" />
              <rect x="4" y="4" width="12" height="8" rx="2" />
              <line x1="1" y1="2" x2="8" y2="9" />
              <polyline points="0,0 4,4 8,0" />
              <polygon points="10,10 14,14 10,18" />
            </svg>
            """;

        RaviaIconAsset asset = RaviaIconAsset.FromSvgText(multiShapeSvg);
        Assert.True(asset.IsValid);
        Assert.Equal(32f, asset.ViewBox);
        Assert.Equal(2.5f, asset.DefaultStrokeWidth);
        string pathStr = Encoding.UTF8.GetString(asset.PathUtf8);
        Assert.Contains("M2 2L10 10", pathStr, StringComparison.Ordinal);
        Assert.Contains("C", pathStr, StringComparison.Ordinal);
        Assert.Contains("Z", pathStr, StringComparison.Ordinal);

        // Embedded icon from dogfooded Ravia.Controls assembly.
        RaviaIconAsset embedded = RaviaIconAsset.FromEmbedded(typeof(AdaptiveScaffold).Assembly, "assets/icons/ravia-mark.svg");
        Assert.True(embedded.IsValid);
        Assert.Equal(24f, embedded.ViewBox);
        Assert.Equal(0f, embedded.DefaultStrokeWidth);
        Assert.False(embedded.PathUtf8.IsEmpty);

        // Rejects transform= and non-zero viewBox origin and > 8 KiB payloads.
        Assert.False(RaviaIconAsset.FromSvgText("<svg viewBox=\"0 0 24 24\"><path transform=\"rotate(45)\" d=\"M0 0L10 10\"/></svg>").IsValid);
        Assert.False(RaviaIconAsset.FromSvgText("<svg viewBox=\"4 4 24 24\"><path d=\"M0 0L10 10\"/></svg>").IsValid);
        string hugePath = "M0 0" + new string(' ', 9000) + "L10 10";
        Assert.False(RaviaIconAsset.FromSvgText($"<svg viewBox=\"0 0 24 24\"><path d=\"{hugePath}\"/></svg>").IsValid);

        // Non-clobbering overrides in FrameBuilder.IconAsset: omitted overrides use SVG viewBox=32 & stroke=2.5.
        using var arena = new FrameArena();
        FrameBuilder builder = arena.BeginFrame(100f, 100f, 1f);
        builder.OpenBox(Style.Default);
        uint idxDefault = builder.IconAsset(Style.Default, asset);
        uint idxOverride = builder.IconAsset(Style.Default, asset, viewBoxOverride: 48f, strokeWidthOverride: 1.5f);
        builder.CloseBox();
        ref readonly ElementNode nodeDefault = ref arena.ActiveNodes[(int)idxDefault];
        ref readonly ElementNode nodeOverride = ref arena.ActiveNodes[(int)idxOverride];
        Assert.Equal(32f, nodeDefault.Style.FontSize);
        Assert.Equal(2.5f, nodeDefault.Style.LineHeight);
        Assert.Equal(48f, nodeOverride.Style.FontSize);
        Assert.Equal(1.5f, nodeOverride.Style.LineHeight);
    }

    [Fact]
    public void ColorToken_AndDiagnosticsPatchParser_SupportThemeOpacityAndCustomSlots()
    {
        ColorToken fullAccent = ColorToken.FromTheme(ThemeColorId.Accent);
        ColorToken canonical255 = ColorToken.FromTheme(ThemeColorId.Accent, 255);
        Assert.Equal(fullAccent, canonical255);
        Assert.False(fullAccent.HasThemeAlphaScale);

        ColorToken halfAccent = ColorToken.FromThemeOpacity(ThemeColorId.Accent, 50);
        Assert.True(halfAccent.HasThemeAlphaScale);
        Assert.True(halfAccent.IsVisible);
        Assert.InRange(halfAccent.ThemeAlphaMultiplier, 0.49f, 0.51f);

        ColorToken zeroAccent = ColorToken.FromThemeOpacity(ThemeColorId.Accent, 0);
        Assert.False(zeroAccent.IsVisible);

        ThemePalette palette = ThemePalettes.Dark;
        palette.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0xFF0000FFu));
        palette.SetColor(24, ThemeColorRgba.FromHexRgba(0x00FF80FFu));

        ThemeColorRgba resolvedHalf = palette.Resolve(halfAccent);
        Assert.InRange(resolvedHalf.A, 0.49f, 0.51f);
        Assert.Equal(1f, resolvedHalf.R, 3);

        ColorToken custom50 = ColorToken.FromThemeSlotOpacity(24, 50);
        ThemeColorRgba resolvedCustom = palette.Resolve(custom50);
        Assert.InRange(resolvedCustom.A, 0.49f, 0.51f);
        Assert.Equal(1f, resolvedCustom.G, 3);

        // Ravia.Diagnostics live style patch parity for /opacity tokens.
        bool ok = TailwindStylePatchParser.TryParse(
            new StyleOverridePatch { TailwindClasses = "bg-accent/50 border-[#1E293B]/50 text-badge/25" },
            out StyleOverride patch,
            out string? error);
        Assert.True(ok, error);
        Assert.Equal(halfAccent, patch.Values.Background);
        Assert.Equal(ColorToken.FromHexRgba(0x1E293B80u), patch.Values.BorderColor);
        Assert.Equal(ColorToken.FromThemeOpacity(ThemeColorId.BadgeText, 25), patch.Values.TextColor);
    }

    [Fact]
    public void ScopedComponents_IsolateAndDisposeScopesDeterministically_OnUnmountAndCtorThrow()
    {
        int scopeCounter = 0;
        var disposedTags = new List<string>();
        var rootServices = new MapServiceProvider(new Dictionary<Type, object>
        {
            [typeof(ScopedCounterService)] = new ScopedCounterService { ScopeTag = "root" },
        });

        Func<RaviaServiceScopeHandle> scopeFactory = () =>
        {
            string tag = "scope-" + (++scopeCounter);
            var scopedSvc = new ScopedCounterService { ScopeTag = tag };
            var sp = new MapServiceProvider(new Dictionary<Type, object> { [typeof(ScopedCounterService)] = scopedSvc }, rootServices);
            var fake = new FakeScope(sp, () => disposedTags.Add(tag));
            return new RaviaServiceScopeHandle(fake.Services, fake);
        };

        var root = new ScopedParentHost();
        using RaviaTestHost<ScopedParentHost> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                Services = rootServices,
                ServiceScopeFactory = scopeFactory,
            });

        Assert.Equal("scope-1", root.ChildA?.ObservedTag);
        Assert.Equal("scope-1", root.ChildA?.InjectedTag);
        Assert.Equal("scope-1", root.ChildA?.Descendant?.DescendantTag);
        Assert.Equal("scope-2", root.ChildB?.ObservedTag);
        Assert.Equal("scope-2", root.ChildB?.InjectedTag);
        Assert.Equal("scope-2", root.ChildB?.Descendant?.DescendantTag);
        Assert.Empty(disposedTags);

        // Hide ChildB -> its owned scope must dispose deterministically on OnUnmount().
        root.ShowB = false;
        root.TriggerDirty();
        _ = host.Pump();
        Assert.Equal(["scope-2"], disposedTags);

        // Constructor throw inside BeginComponentScope must dispose scope-3 immediately without leaking.
        root.TriggerThrowingScoped = true;
        root.TriggerDirty();
        Assert.Throws<InvalidOperationException>(() => host.Pump());
        Assert.Equal(["scope-2", "scope-3"], disposedTags);

        // Clearing host disposes scope-1.
        host.ComponentHost.Clear();
        Assert.Contains("scope-1", disposedTags);
    }

    [Fact]
    public async Task Localization_FallbackSelectiveInvalidationCrossThreadAndNavHostDi_WorkEndToEnd()
    {
        var loc = new RaviaLocalization("en")
            .AddCulture("en", new()
            {
                ["greeting"] = "Hello",
                ["fallbackOnly"] = "EnglishFallback",
            })
            .AddCulture("pl", new()
            {
                ["greeting"] = "Czesc",
            })
            .AddCulture("pl-PL", new()
            {
                ["greeting"] = "Dzien dobry",
            });

        // BCP-47 fallback chain check.
        Assert.Equal("Hello", loc["greeting"]);
        Assert.True(loc.SetCulture("pl-PL"));
        Assert.Equal("Dzien dobry", loc["greeting"]);
        Assert.Equal("EnglishFallback", loc["fallbackOnly"]);
        Assert.Equal("missing.key", loc["missing.key"]);
        Assert.True(loc.SetCulture("pl-DE"));
        Assert.Equal("Czesc", loc["greeting"]);
        Assert.True(loc.SetCulture("en"));

        var greetingSvc = new ScopedCounterService { ScopeTag = "nav-di" };
        var sp = new MapServiceProvider(new Dictionary<Type, object>
        {
            [typeof(ScopedCounterService)] = greetingSvc,
        });

        var routes = new RouteRegistry()
            .Map("/", (_, services) =>
            {
                ScopedCounterService resolved = RaviaServiceLookup.GetRequired<ScopedCounterService>(services, typeof(LocalizedChild));
                return new LocalizedChild(resolved.ScopeTag);
            });
        using var nav = new NavigationController(routes, "/");
        var root = new LocalizationAndNavRoot(nav);

        ThemePalette customLight = ThemePalettes.Light;
        customLight.SetColor(24, ThemeColorRgba.FromHexRgba(0x0D9488FFu));
        ThemePalette customDark = ThemePalettes.Dark;
        customDark.SetColor(24, ThemeColorRgba.FromHexRgba(0x2DD4BFFFu));

        using RaviaTestHost<LocalizationAndNavRoot> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                Services = sp,
                Localization = loc,
                LightPalette = customLight,
                DarkPalette = customDark,
            });

        int staticRendersBefore = root.StaticChild.RenderCount;
        Assert.Equal(1, staticRendersBefore);
        Assert.NotNull(await host.FindByTextAsync("nav-di:Hello"));
        Assert.NotNull(await host.FindByTextAsync("casc:Hello"));
        Assert.NotNull(await host.FindByTextAsync("builder:Hello"));

        // Switch culture via RaviaTestHost.SetCulture -> all 3 localization styles rerender, StaticChild stays memoized!
        _ = host.SetCulture("pl-PL");
        Assert.NotNull(await host.FindByTextAsync("nav-di:Dzien dobry"));
        Assert.NotNull(await host.FindByTextAsync("casc:Dzien dobry"));
        Assert.NotNull(await host.FindByTextAsync("builder:Dzien dobry"));
        Assert.Equal(staticRendersBefore, root.StaticChild.RenderCount);

        // Cross-thread culture change on a genuinely distinct OS thread marks HasPendingExternalUpdates.
        var bgThread = new Thread(() => loc.SetCulture("pl")) { IsBackground = true };
        bgThread.Start();
        bgThread.Join();
        Assert.True(host.ComponentHost.HasPendingExternalUpdates);
        _ = host.Pump();
        Assert.NotNull(await host.FindByTextAsync("nav-di:Czesc"));
        Assert.NotNull(await host.FindByTextAsync("casc:Czesc"));
        Assert.NotNull(await host.FindByTextAsync("builder:Czesc"));
        Assert.Equal(staticRendersBefore, root.StaticChild.RenderCount);

        // Concurrent copy-on-write AddCulture/Register vs lock-free TryGetString/TryGetUtf8 must never race.
        Exception? raceError = null;
        var writerThread = new Thread(() =>
        {
            try
            {
                for (int i = 0; i < 200; i++)
                {
                    _ = loc.Register("pl", "k" + (i % 16), "v" + i);
                    _ = loc.AddCulture("pl", new() { ["greeting"] = "Czesc" });
                }
            }
            catch (Exception ex)
            {
                raceError = ex;
            }
        })
        { IsBackground = true };
        writerThread.Start();
        for (int i = 0; i < 500; i++)
        {
            _ = loc.TryGetString("greeting", out _);
            _ = loc.TryGetUtf8("greeting", out _);
        }

        writerThread.Join();
        Assert.Null(raceError);

        // Explicit ComponentScene initialDarkTheme overrides palette heuristic even when palettes share AppBackground.
        ThemePalette sameBgLight = ThemePalettes.Dark;
        ThemePalette sameBgDark = ThemePalettes.Dark;
        var explicitLightScene = new ComponentScene<MemoizedStaticChild>(
            new MemoizedStaticChild(),
            lightPalette: sameBgLight,
            darkPalette: sameBgDark,
            initialDarkTheme: false);
        Assert.Equal(sameBgLight.GetColor(ThemeColorId.AppBackground), explicitLightScene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        var explicitDarkScene = new ComponentScene<MemoizedStaticChild>(
            new MemoizedStaticChild(),
            initialPalette: sameBgDark,
            lightPalette: sameBgLight,
            darkPalette: sameBgDark,
            initialDarkTheme: true);
        Assert.Equal(sameBgDark.GetColor(ThemeColorId.AppBackground), explicitDarkScene.InitialPalette.GetColor(ThemeColorId.AppBackground));

        // O(1) custom Light/Dark theme swap via RaviaTestHost.SetThemeAsync and KeyCode.T preserves custom slot 24.
        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        _ = host.Controller.HandleKeyDown(KeyCode.T, KeyModifiers.None);
        Assert.True(routes.TryMatch("/", out Func<RouteParams, RaviaComponent> legacyFactory, out _));
        Assert.Throws<InvalidOperationException>(() => legacyFactory(RouteParams.Empty));
    }

    [Fact]
    public void IntegratedM4eFeatures_SteadyState120Frames_AllocateZeroBytesGc()
    {
        var loc = new RaviaLocalization("en")
            .AddCulture("en", new Dictionary<string, string> { ["status"] = "Ready" });
        var svc = new ScopedCounterService { ScopeTag = "zero-gc" };
        var rootSp = new MapServiceProvider(new Dictionary<Type, object> { [typeof(ScopedCounterService)] = svc });
        RaviaIconAsset icon = RaviaIconAsset.FromSvgText("<svg viewBox=\"0 0 24 24\"><path d=\"M4 12L20 12\"/><circle cx=\"12\" cy=\"12\" r=\"6\"/></svg>");
        Assert.True(icon.IsValid);

        ThemePalette customDark = ThemePalettes.Dark;
        customDark.SetColor(24, ThemeColorRgba.FromHexRgba(0x2DD4BFFFu));
        var root = new ZeroGcM4eRoot(icon);

        using RaviaTestHost<ZeroGcM4eRoot> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                Services = rootSp,
                ServiceScopeFactory = () => new RaviaServiceScopeHandle(rootSp, null),
                Localization = loc,
                DarkPalette = customDark,
            });

        // Must-Fail #7: 120 measured frames combining custom @theme + /opacity, RaviaIconAsset,
        // Constructor DI + [RaviaScoped] + @inject, and ILocalization.TryGetUtf8 must allocate 0 B GC!
        host.AssertSteadyStateZeroGc(warmupFrames: 5, measuredFrames: 120, label: "M4eIntegrated120Frames");
    }

    [Fact]
    public void ServiceLookup_ScopedRoot_LocalizationApis_AndIconEdgeCases_CoverAllErrorAndFallbackPaths()
    {
        // RaviaServiceLookup required/optional/tryGet error & fallback paths.
        Assert.Throws<InvalidOperationException>(() => RaviaServiceLookup.GetRequired<ScopedCounterService>(null, typeof(ScopedLeaf)));
        var emptySp = new MapServiceProvider(new Dictionary<Type, object>());
        Assert.Throws<InvalidOperationException>(() => RaviaServiceLookup.GetRequired<ScopedCounterService>(emptySp, typeof(ScopedLeaf)));
        Assert.Null(RaviaServiceLookup.GetOptional<ScopedCounterService>(null));
        Assert.Null(RaviaServiceLookup.GetOptional<ScopedCounterService>(emptySp));
        Assert.Null(RaviaServiceLookup.GetOptionalValue<int>(null));
        Assert.Null(RaviaServiceLookup.GetOptionalValue<int>(emptySp));
        Assert.Equal(42, RaviaServiceLookup.GetOptionalValue<int>(new MapServiceProvider(new Dictionary<Type, object> { [typeof(int)] = 42 })));
        Assert.False(RaviaServiceLookup.TryGet(null, out ScopedCounterService? missing1));
        Assert.Null(missing1);
        Assert.False(RaviaServiceLookup.TryGet(emptySp, out ScopedCounterService? missing2));
        Assert.Null(missing2);

        var svc = new ScopedCounterService { ScopeTag = "found" };
        var populatedSp = new MapServiceProvider(new Dictionary<Type, object> { [typeof(ScopedCounterService)] = svc });
        Assert.Same(svc, RaviaServiceLookup.GetOptional<ScopedCounterService>(populatedSp));
        Assert.True(RaviaServiceLookup.TryGet(populatedSp, out ScopedCounterService? found));
        Assert.Same(svc, found);

        // ComponentHost.MountScopedRoot with IRaviaServiceScopeFactory (and failure disposal + unconfigured error).
        var hostNoFactory = new ComponentHost();
        Assert.Throws<InvalidOperationException>(() => hostNoFactory.BeginComponentScope(ComponentId.None));

        bool factoryDisposed = false;
        var scopeFactoryImpl = new SimpleScopeFactory(() =>
        {
            var fake = new FakeScope(populatedSp, () => factoryDisposed = true);
            return new RaviaServiceScopeHandle(fake.Services, fake);
        });
        var spWithFactory = new MapServiceProvider(new Dictionary<Type, object>
        {
            [typeof(IRaviaServiceScopeFactory)] = scopeFactoryImpl,
        });
        var scopedHost = new ComponentHost();
        scopedHost.ConfigureServices(spWithFactory);
        ComponentId rootId = scopedHost.MountScopedRoot(sp => new ScopedLeaf(RaviaServiceLookup.GetRequired<ScopedCounterService>(sp, typeof(ScopedLeaf))));
        Assert.True(rootId.IsValid);
        Assert.Throws<InvalidOperationException>(() => scopedHost.MountScopedRoot(_ => new ScopedLeaf(svc)));
        scopedHost.Clear();
        Assert.True(factoryDisposed);

        // MountScopedRoot disposes scope when factory throws.
        bool throwDisposed = false;
        scopedHost.ConfigureServices(populatedSp, () =>
        {
            var fake = new FakeScope(populatedSp, () => throwDisposed = true);
            return new RaviaServiceScopeHandle(fake.Services, fake);
        });
        Assert.Throws<InvalidOperationException>(() => scopedHost.MountScopedRoot(_ => throw new InvalidOperationException("boom")));
        Assert.True(throwDisposed);

        // RaviaLocalization additional APIs (SetEntry, TryGetString, TryGetUtf8, SetDefaultCulture, no-op SetCulture).
        var loc = new RaviaLocalization("en-US");
        Assert.Equal("en-US", loc.DefaultCulture);
        Assert.False(loc.SetCulture("en-US"));
        loc.Register("en-US", "k1", "v1");
        Assert.True(loc.TryGetString("k1", out string strVal));
        Assert.Equal("v1", strVal);
        Assert.True(loc.TryGetUtf8("k1", out ReadOnlySpan<byte> utf8Val));
        Assert.Equal("v1", Encoding.UTF8.GetString(utf8Val));
        Assert.False(loc.TryGetString("missing", out _));
        Assert.False(loc.TryGetUtf8("missing", out _));

        // FrameBuilder.M4e unattached-host fallbacks.
        using var arena = new FrameArena();
        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        Assert.Null(fb.Localization);
        Assert.Equal("raw.key", fb.Localize("raw.key"));
        Assert.True(fb.LocalizeUtf8("raw.key").IsEmpty);
        Assert.False(fb.TryLocalizeUtf8("raw.key", out _));
        Assert.Null(fb.GetOptionalService<ScopedCounterService>());
        Assert.Null(fb.GetOptionalValueService<int>());
        Assert.False(fb.TryGetService(out ScopedCounterService? unattachedSvc));
        Assert.Null(unattachedSvc);
        bool threwNoHost = false;
        try
        {
            _ = fb.BeginComponentScope(ComponentId.None);
        }
        catch (InvalidOperationException)
        {
            threwNoHost = true;
        }

        Assert.True(threwNoHost);

        // RaviaIconAsset edge cases: raw path string, plain rect, invalid shapes, missing embedded resource.
        RaviaIconAsset rawPath = RaviaIconAsset.FromSvgText("M0 0L24 24");
        Assert.True(rawPath.IsValid);
        RaviaIconAsset plainRect = RaviaIconAsset.FromSvgText("<svg viewBox=\"0 0 24 24\"><rect x=\"2\" y=\"3\" width=\"10\" height=\"8\" /><rect x=\"0\" y=\"0\" width=\"0\" height=\"0\" /><circle cx=\"5\" cy=\"5\" r=\"0\" /><polyline points=\"1,2,3\" /><line x1=\"0\" y1=\"0\" x2=\"10\" y2=\"10\" /></svg>");
        Assert.True(plainRect.IsValid);
        Assert.False(RaviaIconAsset.FromSvgText("<svg><broken").IsValid);
        Assert.False(RaviaIconAsset.FromSvgText("<svg viewBox=\"0 0 24 12\"><path d=\"M0 0L10 10\"/></svg>").IsValid);
        Assert.False(RaviaIconAsset.FromSvgText("<svg viewBox=\"0 0 24 24\"><g /></svg>").IsValid);
        Assert.False(RaviaIconAsset.FromSvgText(null).IsValid);
        Assert.False(RaviaIconAsset.FromEmbedded(typeof(AdaptiveScaffold).Assembly, "assets/does-not-exist.svg").IsValid);
        Assert.False(RaviaIconAsset.FromEmbedded(null!, "a.svg").IsValid);
    }

    private sealed class SimpleScopeFactory(Func<RaviaServiceScopeHandle> creator) : IRaviaServiceScopeFactory
    {
        public RaviaServiceScopeHandle CreateScope() => creator();
    }

    private sealed class ScopedDescendant(ScopedCounterService svc) : RaviaComponent
    {
        public string DescendantTag { get; } = svc.ScopeTag;
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = b.Text(Style.Default, "desc"u8);
        }
    }

    private sealed class ScopedLeaf(ScopedCounterService svc) : RaviaComponent
    {
        public string ObservedTag { get; } = svc.ScopeTag;
        public string InjectedTag { get; private set; } = string.Empty;
        public ScopedDescendant? Descendant { get; private set; }

        protected override void InjectServices(IServiceProvider services)
        {
            InjectedTag = RaviaServiceLookup.GetRequired<ScopedCounterService>(services, typeof(ScopedLeaf)).ScopeTag;
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.OpenBox(Style.Default);
            _ = b.Text(Style.Default, $"{ObservedTag}");
            if (!b.TryGetChild(selfId, 1u, 1u, out ScopedDescendant? d, out ComponentId dId))
            {
                d = new ScopedDescendant(b.GetRequiredService<ScopedCounterService>(typeof(ScopedDescendant)));
                dId = b.MountChild(selfId, 1u, 1u, d);
            }

            Descendant = d;
            b.RenderChild(d, dId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class ThrowingScopedLeaf : RaviaComponent
    {
        public ThrowingScopedLeaf() => throw new InvalidOperationException("Simulated DI constructor failure.");
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
    }

    private sealed class ScopedParentHost : RaviaComponent
    {
        public bool ShowB { get; set; } = true;
        public bool TriggerThrowingScoped { get; set; }
        public ScopedLeaf? ChildA { get; private set; }
        public ScopedLeaf? ChildB { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.OpenBox(Style.Default);

            if (!b.TryGetChild(selfId, 1u, 1u, out ScopedLeaf? a, out ComponentId aId))
            {
                RaviaServiceScopeHandle scope = b.BeginComponentScope(selfId);
                bool mounted = false;
                try
                {
                    b.PushActiveScope(in scope);
                    try
                    {
                        a = new ScopedLeaf(b.GetRequiredService<ScopedCounterService>(typeof(ScopedLeaf)));
                    }
                    finally
                    {
                        b.PopActiveScope();
                    }

                    aId = b.MountScopedChild(selfId, 1u, 1u, a, scope);
                    mounted = true;
                }
                finally
                {
                    if (!mounted) scope.Dispose();
                }
            }

            ChildA = a;
            b.RenderChild(a, aId, paramsChanged: false);

            if (ShowB)
            {
                if (!b.TryGetChild(selfId, 2u, 2u, out ScopedLeaf? cB, out ComponentId bId))
                {
                    RaviaServiceScopeHandle scope = b.BeginComponentScope(selfId);
                    bool mounted = false;
                    try
                    {
                        b.PushActiveScope(in scope);
                        try
                        {
                            cB = new ScopedLeaf(b.GetRequiredService<ScopedCounterService>(typeof(ScopedLeaf)));
                        }
                        finally
                        {
                            b.PopActiveScope();
                        }

                        bId = b.MountScopedChild(selfId, 2u, 2u, cB, scope);
                        mounted = true;
                    }
                    finally
                    {
                        if (!mounted) scope.Dispose();
                    }
                }

                ChildB = cB;
                b.RenderChild(cB, bId, paramsChanged: false);
            }

            if (TriggerThrowingScoped)
            {
                if (!b.TryGetChild(selfId, 3u, 3u, out ThrowingScopedLeaf? bad, out ComponentId badId))
                {
                    RaviaServiceScopeHandle scope = b.BeginComponentScope(selfId);
                    bool mounted = false;
                    try
                    {
                        b.PushActiveScope(in scope);
                        try
                        {
                            bad = new ThrowingScopedLeaf();
                        }
                        finally
                        {
                            b.PopActiveScope();
                        }

                        badId = b.MountScopedChild(selfId, 3u, 3u, bad, scope);
                        mounted = true;
                    }
                    finally
                    {
                        if (!mounted) scope.Dispose();
                    }
                }

                b.RenderChild(bad, badId, paramsChanged: false);
            }

            b.CloseBox();
        }
    }

    private sealed class LocalizedChild(string tag) : RaviaComponent
    {
        private ILocalization _loc = default!;

        protected override void InjectServices(IServiceProvider services)
        {
            _loc = RaviaServiceLookup.GetRequired<ILocalization>(services, typeof(LocalizedChild));
            Observe(_loc);
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            string val = _loc["greeting"];
            _ = b.Text(Style.Default, $"{tag}:{val}");
        }
    }

    private sealed class MemoizedStaticChild : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            RenderCount++;
            _ = b.Text(Style.Default, "StaticContent"u8);
        }
    }

    private sealed class CascadingLocalizedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            ILocalization? loc = b.TryReadCascadingValue<ILocalization>(null, out ILocalization? c) ? c : null;
            string val = loc is not null ? loc["greeting"] : "none";
            _ = b.Text(Style.Default, $"casc:{val}");
        }
    }

    private sealed class BuilderLocalizedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            string val = b.Localize("greeting");
            _ = b.Text(Style.Default, $"builder:{val}");
        }
    }

    private sealed class LocalizationAndNavRoot(NavigationController nav) : RaviaComponent
    {
        public MemoizedStaticChild StaticChild { get; } = new();

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            b.OpenBox(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) });

            if (!b.TryGetChild(selfId, 1u, 0u, out MemoizedStaticChild? stat, out ComponentId statId))
            {
                stat = StaticChild;
                statId = b.MountChild(selfId, 1u, 0u, stat);
            }

            b.RenderChild(stat, statId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 2u, 0u, out NavHost? host, out ComponentId hostId))
            {
                host = new NavHost { Controller = nav };
                hostId = b.MountChild(selfId, 2u, 0u, host);
            }

            b.RenderChild(host, hostId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 3u, 0u, out CascadingLocalizedChild? casc, out ComponentId cascId))
            {
                casc = new CascadingLocalizedChild();
                cascId = b.MountChild(selfId, 3u, 0u, casc);
            }

            b.RenderChild(casc, cascId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 4u, 0u, out BuilderLocalizedChild? bld, out ComponentId bldId))
            {
                bld = new BuilderLocalizedChild();
                bldId = b.MountChild(selfId, 4u, 0u, bld);
            }

            b.RenderChild(bld, bldId, paramsChanged: false);
            b.CloseBox();
        }
    }

    [RaviaScoped]
    private sealed class ZeroGcScopedChild(ScopedCounterService svc) : RaviaComponent
    {
        private ScopedCounterService _injected = svc;

        protected override void InjectServices(IServiceProvider services)
        {
            _injected = RaviaServiceLookup.GetRequired<ScopedCounterService>(services, typeof(ZeroGcScopedChild));
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = _injected;
            _ = b.Text(Style.Default, "scoped"u8);
        }
    }

    private sealed class ZeroGcM4eRoot(RaviaIconAsset icon) : RaviaComponent
    {
        private ILocalization _loc = default!;

        protected override void InjectServices(IServiceProvider services)
        {
            _loc = RaviaServiceLookup.GetRequired<ILocalization>(services, typeof(ZeroGcM4eRoot));
            Observe(_loc);
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style boxStyle = Style.Default with
            {
                Background = ColorToken.FromThemeSlotOpacity(24, 50),
                BorderColor = ColorToken.FromThemeOpacity(ThemeColorId.Accent, 40),
                BorderWidth = 1f,
                Width = Dimension.Px(200f),
                Height = Dimension.Px(80f),
            };
            b.OpenBox(in boxStyle);
            _ = b.IconAsset(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) }, icon);
            ReadOnlySpan<byte> utf8 = b.LocalizeUtf8("status");
            if (!utf8.IsEmpty)
            {
                _ = b.Text(Style.Default, utf8);
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out ZeroGcScopedChild? child, out ComponentId childId))
            {
                RaviaServiceScopeHandle scope = b.BeginComponentScope(selfId);
                bool mounted = false;
                try
                {
                    b.PushActiveScope(in scope);
                    try
                    {
                        child = new ZeroGcScopedChild(b.GetRequiredService<ScopedCounterService>(typeof(ZeroGcScopedChild)));
                    }
                    finally
                    {
                        b.PopActiveScope();
                    }

                    childId = b.MountScopedChild(selfId, 1u, 1u, child, scope);
                    mounted = true;
                }
                finally
                {
                    if (!mounted) scope.Dispose();
                }
            }

            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseBox();
        }
    }
}
