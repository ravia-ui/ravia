using Ravia.Bridge;
using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying M11a.2 <see cref="Link"/>, <see cref="NavLink"/>,
/// <see cref="RouteTarget"/>, <see cref="NavLinkPathMatcher"/>, <see cref="DeepLinkRouteResolver"/>,
/// <see cref="UniversalLinkCoordinator"/>, and <c>0 B</c> steady-state GC.
/// </summary>
public static class M11a2LinksAndUniversalLinksSelfCheck
{
    /// <summary>Runs the M11a.2 declarative links &amp; universal links NativeAOT self-check.</summary>
    public static void RunAotSelfCheck()
    {
        // 1. RouteTarget implicit conversion, null-safety, and #fragment stripping.
        RouteTarget emptyTarget = default;
        if (emptyTarget.Path.Length != 0 || !emptyTarget.IsEmpty)
        {
            throw new InvalidOperationException("M11a.2 AOT check failed: default(RouteTarget) must yield empty path.");
        }

        RouteTarget target = Routes.M11a2LinksAndUniversalLinksPage(filter: "aot");
        RouteTarget withFrag = "/links-and-universal-links?filter=aot#section-1";
        if (!string.Equals(target.Path, "/links-and-universal-links?filter=aot", StringComparison.Ordinal) ||
            !string.Equals(withFrag.Path, target.Path, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.2 AOT check failed: RouteTarget mismatch ('{target.Path}' vs '{withFrag.Path}').");
        }

        // 2. NavLinkPathMatcher exact, prefix, segment-boundary, and query-aware matching.
        if (!NavLinkPathMatcher.IsMatch("/typed-routes/notes/42", "/typed-routes", NavLinkMatch.Prefix) ||
            NavLinkPathMatcher.IsMatch("/typed-routes-archive", "/typed-routes", NavLinkMatch.Prefix) ||
            NavLinkPathMatcher.IsMatch("/typed-routes/notes/42", "/typed-routes", NavLinkMatch.Exact) ||
            !NavLinkPathMatcher.IsMatch("/links-and-universal-links?filter=aot", "/links-and-universal-links?filter=aot", NavLinkMatch.Prefix) ||
            NavLinkPathMatcher.IsMatch("/links-and-universal-links?filter=other", "/links-and-universal-links?filter=aot", NavLinkMatch.Prefix))
        {
            throw new InvalidOperationException("M11a.2 AOT check failed: NavLinkPathMatcher contract failed.");
        }

        // 3. DeepLinkRouteResolver traversal rejection, scheme defaults, and normalization.
        var ulOptions = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.raviaui.dev"],
        };

        if (DeepLinkRouteResolver.TryResolveRoutePath(new Uri("https://app.raviaui.dev/notes/../admin"), ulOptions, out string? ignoredTrav, out DeepLinkRejectionReason travReason) ||
            travReason != DeepLinkRejectionReason.PathTraversal)
        {
            _ = ignoredTrav;
            throw new InvalidOperationException($"M11a.2 AOT check failed: traversal URI must be rejected (reason={travReason}).");
        }

        if (DeepLinkRouteResolver.TryResolveRoutePath(new Uri("http://app.raviaui.dev/links-and-universal-links"), options: null, out string? ignoredHttp, out DeepLinkRejectionReason httpReason) ||
            httpReason != DeepLinkRejectionReason.DisallowedScheme)
        {
            _ = ignoredHttp;
            throw new InvalidOperationException($"M11a.2 AOT check failed: cleartext http must be rejected by default (reason={httpReason}).");
        }

        if (!DeepLinkRouteResolver.TryResolveRoutePath(new Uri("myapp://typed-routes/notes/42?mode=Edit#top"), ulOptions, out string? customPath, out _) ||
            !string.Equals(customPath, "/typed-routes/notes/42?mode=Edit", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.2 AOT check failed: unexpected custom-scheme path '{customPath}'.");
        }

        // 4. UniversalLinkCoordinator cold-start + warm links into ShellNavigationController.
        RouteRegistry registry = new RouteRegistry()
            .MapModule(new DemoRouteModule())
            .UseGeneratedRoutes();
        using var shell = new ShellNavigationController(registry, DemoRouteModule.CreateBranches());
        var deepLinks = new InMemoryDeepLinkService(new Uri("https://app.raviaui.dev/links-and-universal-links?filter=aot#cold"));
        using var coordinator = new UniversalLinkCoordinator(shell, ulOptions);

        if (!coordinator.EnsureBound(deepLinks))
        {
            throw new InvalidOperationException("M11a.2 AOT check failed: coordinator.EnsureBound returned false.");
        }

        if (!string.Equals(shell.ActiveBranch.Id, "links", StringComparison.Ordinal) ||
            !string.Equals(shell.ActiveController.CurrentPath, "/links-and-universal-links?filter=aot", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.2 AOT check failed: cold-start universal link landed on '{shell.ActiveBranch.Id}' / '{shell.ActiveController.CurrentPath}'.");
        }

        deepLinks.SimulateUri(new Uri("myapp:///links-and-universal-links?filter=universal"));
        if (!string.Equals(shell.ActiveController.CurrentPath, "/links-and-universal-links?filter=universal", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.2 AOT check failed: warm universal link landed on '{shell.ActiveController.CurrentPath}'.");
        }

        // 5. Render mounted M11a2LinksAndUniversalLinksPage inside a 2-branch ShellNavHost at 0 B steady-state GC.
        using var renderShell = new ShellNavigationController(
            registry,
            [
                new ShellBranch("links", "/links-and-universal-links?filter=universal"),
                new ShellBranch("typed-routes", "/typed-routes"),
            ]);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var shellNavHost = new ShellNavHost { Controller = renderShell };
        ComponentId rootId = host.MountRoot(shellNavHost);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1024f, 680f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        for (int w = 0; w < 4; w++)
        {
            RenderOnce();
            _ = NavLinkPathMatcher.IsMatch(renderShell.ActiveController.CurrentPath, "/links-and-universal-links?filter=universal", NavLinkMatch.Exact);
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 10; m++)
        {
            RenderOnce();
            _ = NavLinkPathMatcher.IsMatch(renderShell.ActiveController.CurrentPath, "/links-and-universal-links?filter=universal", NavLinkMatch.Exact);
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        if (deltaBytes != 0)
        {
            throw new InvalidOperationException($"M11a.2 AOT check failed: steady-state Link/NavLink page render allocated {deltaBytes} B (expected 0 B).");
        }
    }
}
