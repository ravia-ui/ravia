using Ravia.Navigation;
using Xunit;

namespace Ravia.Controls.Tests;

public sealed class M4b3NavigationGuardsAndShellTests
{
    private sealed class GuardedRoutePage(string label) : RaviaComponent
    {
        public string Label { get; } = label;

        public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default);
    }

    [Fact]
    public async Task DeepLink_ParentFallback_SubstitutesParams_AnimatesPop_And_ValidatesAtMap()
    {
        // 1. Validation at Map time: missing placeholder, direct self-cycle, and indirect parent cycles throw ArgumentException.
        var badRegistry = new RouteRegistry();
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/locations/{locId}/employees/{empId}", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/locations/{missing}")));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/locations/{locId}", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/locations/{locId}")));

        // Indirect 2-cycle (/a -> /b -> /a), 3-cycle (/x -> /y -> /z -> /x), and parameterized 2-cycle must fail atomically at Map time.
        badRegistry.Map("/a", static _ => new GuardedRoutePage("a"), new RouteOptions(ParentPath: "/b"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/b", static _ => new GuardedRoutePage("b"), new RouteOptions(ParentPath: "/a")));
        Assert.False(badRegistry.CanMatch("/b")); // rejected route was not added

        badRegistry.Map("/x", static _ => new GuardedRoutePage("x"), new RouteOptions(ParentPath: "/y"));
        badRegistry.Map("/z", static _ => new GuardedRoutePage("z"), new RouteOptions(ParentPath: "/x"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/y", static _ => new GuardedRoutePage("y"), new RouteOptions(ParentPath: "/z")));
        Assert.False(badRegistry.CanMatch("/y"));

        badRegistry.Map("/orgs/{a}/left", static _ => new GuardedRoutePage("l"), new RouteOptions(ParentPath: "/orgs/{a}/right"));
        Assert.Throws<ArgumentException>(() =>
            badRegistry.Map("/orgs/{b}/right", static _ => new GuardedRoutePage("r"), new RouteOptions(ParentPath: "/orgs/{b}/left")));

        // Mixed literal + parameterized cycle (`/b/foo` -> `/a/foo` paired with `/a/{id}` -> `/b/{id}`) must fail in BOTH registration orders.
        var mixedOrder1 = new RouteRegistry();
        mixedOrder1.Map("/b/foo", static _ => new GuardedRoutePage("bf"), new RouteOptions(ParentPath: "/a/foo"));
        Assert.Throws<ArgumentException>(() =>
            mixedOrder1.Map("/a/{id}", static _ => new GuardedRoutePage("ai"), new RouteOptions(ParentPath: "/b/{id}")));
        Assert.False(mixedOrder1.CanMatch("/a/foo"));

        var mixedOrder2 = new RouteRegistry();
        mixedOrder2.Map("/a/{id}", static _ => new GuardedRoutePage("ai"), new RouteOptions(ParentPath: "/b/{id}"));
        Assert.Throws<ArgumentException>(() =>
            mixedOrder2.Map("/b/foo", static _ => new GuardedRoutePage("bf"), new RouteOptions(ParentPath: "/a/foo")));
        Assert.False(mixedOrder2.CanMatch("/b/foo"));

        // Acyclic literal shadowing a parameterized route must NOT false-positive.
        var acyclicShadow = new RouteRegistry()
            .Map("/", static _ => new GuardedRoutePage("root"))
            .Map("/items/all", static _ => new GuardedRoutePage("all"), new RouteOptions(ParentPath: "/"))
            .Map("/items/featured", static _ => new GuardedRoutePage("feat"), new RouteOptions(ParentPath: "/items/all"))
            .Map("/items/{id}", static _ => new GuardedRoutePage("item"), new RouteOptions(ParentPath: "/items/featured"));
        Assert.Equal(4, acyclicShadow.Count);

        // Acyclic registration on the same registry still succeeds (including literal overriding catch-all).
        badRegistry.Map("/b", static _ => new GuardedRoutePage("b-root"));
        Assert.True(badRegistry.CanMatch("/b"));

        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, Array.Empty<ShellBranch>()));
        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, [new ShellBranch("", "/")]));
        Assert.Throws<ArgumentException>(() =>
            new ShellNavigationController(badRegistry, [new ShellBranch("dup", "/"), new ShellBranch("dup", "/")]));

        // 2. Register multi-level drill-in routes with ParentPath + BranchId, plus an unregistered ParentPath route.
        var routes = new RouteRegistry()
            .Map("/", static _ => new GuardedRoutePage("home"), new RouteOptions(BranchId: "home"))
            .Map("/locations", static _ => new GuardedRoutePage("locations"), new RouteOptions(BranchId: "locations"))
            .Map("/locations/{locId}", static p => new GuardedRoutePage("loc:" + p.GetString("locId")),
                new RouteOptions(ParentPath: "/locations", BranchId: "locations"))
            .Map("/locations/{locId}/employees/{empId}", static p => new GuardedRoutePage("emp:" + p.GetString("empId")),
                new RouteOptions(ParentPath: "/locations/{locId}", BranchId: "locations"))
            .Map("/orphan/{id}", static _ => new GuardedRoutePage("orphan"),
                new RouteOptions(ParentPath: "/does-not-exist/{id}", BranchId: "home"));

        // URL-encoding of special characters in ResolveParentPath.
        Assert.True(routes.TryMatch("/locations/new%20york%2Fny/employees/emp-9", out _, out RouteParams specialParams, out RouteOptions specialOpts));
        Assert.Equal("/locations/new%20york%2Fny", RouteRegistry.ResolveParentPath(specialOpts.ParentPath, specialParams));

        using var shell = new ShellNavigationController(
            routes,
            [
                new ShellBranch("home", "/"),
                new ShellBranch("locations", "/locations"),
            ]);

        Assert.Equal(0, shell.SelectedBranchIndex);

        // 3. Deep-link into /locations/loc-7/employees/emp-9 selects branch "locations" with Depth == 1.
        Assert.True(await shell.NavigateDeepLinkAsync("/locations/loc-7/employees/emp-9", NavTransitionKind.None));
        Assert.Equal(1, shell.SelectedBranchIndex);
        NavigationController locNav = shell.ActiveController;
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations/loc-7/employees/emp-9", locNav.CurrentPath);
        Assert.False(locNav.CanPop);
        Assert.True(locNav.CanNavigateBack);

        // 4. First NavigateBack animates Pop (upgrading None -> Auto!) to /locations/loc-7.
        Assert.True(locNav.NavigateBack());
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations/loc-7", locNav.CurrentPath);
        Assert.Equal(NavTransitionDirection.Pop, locNav.TransitionDirection);
        Assert.Equal(NavTransitionKind.Auto, locNav.ActiveTransitionKind);
        Assert.True(locNav.CanNavigateBack);

        // 5. Second NavigateBack falls back to /locations (root -> CanNavigateBack == false).
        Assert.True(locNav.NavigateBack());
        Assert.Equal(1, locNav.Depth);
        Assert.Equal("/locations", locNav.CurrentPath);
        Assert.False(locNav.CanNavigateBack);
        Assert.False(locNav.NavigateBack());

        // 6. Deep-linking into child when target branch is already on parent pushes smoothly onto stack!
        Assert.True(await shell.NavigateDeepLinkAsync("/locations/loc-42", NavTransitionKind.Auto));
        Assert.Equal(2, locNav.Depth);
        Assert.Equal("/locations/loc-42", locNav.CurrentPath);
        Assert.True(locNav.CanPop);

        // 7. Unregistered ParentPath yields HasValidParentFallback == false (CanNavigateBack == false, no crash).
        Assert.True(await shell.NavigateDeepLinkAsync("/orphan/99", NavTransitionKind.None));
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.False(shell.ActiveController.CanNavigateBack);
        Assert.False(shell.ActiveController.NavigateBack());
        Assert.False(await shell.NavigateDeepLinkAsync("/completely/unknown"));
    }

}
