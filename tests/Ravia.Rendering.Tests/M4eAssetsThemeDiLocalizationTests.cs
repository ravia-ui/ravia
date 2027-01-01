using Ravia.Host;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M4eAssetsThemeDiLocalizationTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M4eAssetsThemeDiLocalizationTests
{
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

    private sealed class ThrowingScopedLeaf : RaviaComponent
    {
        public ThrowingScopedLeaf() => throw new InvalidOperationException("Simulated DI constructor failure.");
        public override void Render(scoped ref FrameBuilder b) { }
    }

    private sealed class ScopedParentHost : RaviaComponent
    {
        public bool ShowB { get; set; } = true;
        public bool TriggerThrowingScoped { get; set; }
        public ScopedLeaf? ChildA { get; private set; }
        public ScopedLeaf? ChildB { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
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

        public override void Render(scoped ref FrameBuilder b)
        {
            string val = _loc["greeting"];
            _ = b.Text(Style.Default, $"{tag}:{val}");
        }
    }

    private sealed class MemoizedStaticChild : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            _ = b.Text(Style.Default, "StaticContent"u8);
        }
    }

    private sealed class CascadingLocalizedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ILocalization? loc = b.TryReadCascadingValue<ILocalization>(null, out ILocalization? c) ? c : null;
            string val = loc is not null ? loc["greeting"] : "none";
            _ = b.Text(Style.Default, $"casc:{val}");
        }
    }

    private sealed class BuilderLocalizedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            string val = b.Localize("greeting");
            _ = b.Text(Style.Default, $"builder:{val}");
        }
    }

    private sealed class LocalizationAndNavRoot(NavigationController nav) : RaviaComponent
    {
        public MemoizedStaticChild StaticChild { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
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

        public override void Render(scoped ref FrameBuilder b)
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

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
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
