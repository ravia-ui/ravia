using Ravia.Navigation;
using Xunit;

namespace Ravia.Controls.Tests;

public sealed class M4b2aNavigationTests
{
    private sealed class TestRouteModule : IRouteModule
    {
        public void RegisterRoutes(RouteRegistry registry)
        {
            registry
                .Map("/", static _ => new ScrollableRoutePage("home"))
                .Map("/items/featured", static _ => new ScrollableRoutePage("featured"))
                .Map("/items/{id}", static p => new ScrollableRoutePage("item:" + p.GetString("id"), p.GetString("tab")));
        }
    }


    private sealed class ScrollableRoutePage(string label, string extra = "") : RaviaComponent
    {
        public string Label { get; } = label;
        public string Extra { get; } = extra;

        public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default);
    }

    [Fact]
    public void RouteRegistry_LiteralBeatsParam_And_ParsesQueryParams_ZeroReflection()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        Assert.Equal(3, registry.Count);

        Assert.True(registry.TryMatch("/items/featured", out var featuredFactory, out RouteParams featuredParams));
        var featured = Assert.IsType<ScrollableRoutePage>(featuredFactory(featuredParams));
        Assert.Equal("featured", featured.Label);

        Assert.True(registry.TryMatch("/items/42?tab=photos&id=ignored", out var itemFactory, out RouteParams itemParams));
        Assert.True(itemParams.TryGetInt("id", out int id));
        Assert.Equal(42, id);
        Assert.Equal("photos", itemParams.GetString("tab"));
        var item = Assert.IsType<ScrollableRoutePage>(itemFactory(itemParams));
        Assert.Equal("item:42", item.Label);
        Assert.Equal("photos", item.Extra);

        Assert.False(registry.TryMatch("/unknown/route", out _, out _));
    }

    [Fact]
    public async Task NavigationController_PushAsync_PopResult_And_PopToRoot_Cancel()
    {
        var registry = new RouteRegistry().MapModule(new TestRouteModule());
        using var nav = new NavigationController(registry, "/");
        Assert.Equal(1, nav.Depth);
        Assert.False(nav.CanPop);

        Task<NavResult<string>> t1 = nav.PushAsync<string>("/items/7", NavTransitionKind.None);
        Assert.Equal(2, nav.Depth);
        Assert.True(nav.CanPop);
        Assert.True(nav.Pop("saved"));

        NavResult<string> r1 = await t1;
        Assert.True(r1.IsCompleted);
        Assert.Equal("saved", r1.Value);

        Task<NavResult<int>> t2 = nav.PushAsync<int>("/items/8", NavTransitionKind.None);
        nav.Push("/items/9", NavTransitionKind.None);
        Assert.Equal(3, nav.Depth);
        nav.PopToRoot();
        Assert.Equal(1, nav.Depth);

        NavResult<int> r2 = await t2;
        Assert.False(r2.IsCompleted);
    }

}
