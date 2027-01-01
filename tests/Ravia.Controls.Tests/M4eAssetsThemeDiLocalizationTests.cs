using System.Text;
using Xunit;
using static Ravia.Tests.M4eAssetsThemeDiLocalizationTestsSupport;

namespace Ravia.Controls.Tests;

public sealed class M4eAssetsThemeDiLocalizationTests
{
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
}
