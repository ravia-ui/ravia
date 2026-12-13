using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets for the M11a.2 declarative Link, NavLink &amp; Universal Links guide.</summary>
public static class LaneCW4Snippets
{
    public static readonly StyleOverride ActiveNavPill = StyleOverride.None
        .WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground))
        .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText))
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BadgeBorder))
        .WithBorderWidth(1f)
        .WithFontWeight(600);

    public static RaviaAppBuilder ConfigureUniversalLinks(
        RaviaAppBuilder builder,
        ShellNavigationController shell)
    {
        return builder.UseUniversalLinks(
            shell,
            new UniversalLinkOptions
            {
                AllowedSchemes = ["https", "myapp"],
                AllowedHosts = ["app.raviaui.dev"],
                PathPrefixToStrip = "/app",
            });
    }

    public static async ValueTask<bool> NavigateWithRouteTargetAsync(
        NavigationController navigator,
        ShellNavigationController shell)
    {
        RouteTarget detail = Routes.LaneBW4NotePage(
            noteId: 42,
            mode: LaneBW4ViewMode.Detail,
            flagged: true);

        navigator.Push(detail.WithTransition(NavTransitionKind.CupertinoSlide));
        _ = await navigator.TryNavigateAsync(detail.WithReplace());

        var universalUri = new Uri("https://app.raviaui.dev/learn-notes/42?mode=Detail#top");
        var options = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.raviaui.dev"],
        };
        return await shell.NavigateDeepLinkAsync(universalUri, options);
    }

    public static bool MatchNavLink(string currentPath)
    {
        bool exactMatch = NavLinkPathMatcher.IsMatch(currentPath, "/learn-notes", NavLinkMatch.Exact);
        bool queryMatch = NavLinkPathMatcher.IsMatch(currentPath, "/learn-notes?mode=Detail", NavLinkMatch.Prefix);
        return exactMatch || queryMatch;
    }

    public static UniversalLinkCoordinator CreateStandaloneCoordinator(
        ShellNavigationController shell,
        InMemoryDeepLinkService deepLinks)
    {
        var coordinator = new UniversalLinkCoordinator(
            shell,
            new UniversalLinkOptions
            {
                AllowedSchemes = ["https", "myapp"],
                AllowedHosts = ["app.raviaui.dev"],
            });
        _ = coordinator.EnsureBound(deepLinks);
        return coordinator;
    }
}
