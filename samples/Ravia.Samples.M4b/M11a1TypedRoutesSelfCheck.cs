using Microsoft.Extensions.DependencyInjection;
using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying compile-time <c>@page</c> routing:
/// <c>UseGeneratedRoutes()</c>, strongly-typed <c>Routes.*</c> builders, Constructor DI + <c>@inject</c>,
/// <c>int</c>/<c>Guid?</c>/<c>bool</c>/enum/<c>ISpanParsable&lt;T&gt;</c> binding, graceful malformed deep-link
/// fallback, <c>[RouteOptions(ParentPath, BranchId)]</c> back fallback, and <c>0 B</c> steady-state GC.
/// </summary>
public static class M11a1TypedRoutesSelfCheck
{
    /// <summary>Runs the M11a.1 compile-time typed router NativeAOT self-check.</summary>
    public static void RunAotSelfCheck()
    {
        // 1. Verify strongly-typed Routes.* URL formatting, escaping, ISO/lowercase bool, and interned 0 B fast path.
        string bareIndex = Routes.M11a1TypedRoutesPage();
        if (!string.Equals(bareIndex, "/typed-routes", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.1 AOT check failed: unexpected bare index path '{bareIndex}'.");
        }

        string filteredIndex = Routes.M11a1TypedRoutesPage(filter: "c# & aot");
        if (!string.Equals(filteredIndex, "/typed-routes?filter=c%23%20%26%20aot", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.1 AOT check failed: unexpected filtered index path '{filteredIndex}'.");
        }

        Guid revGuid = new("11111111-2222-3333-4444-555555555555");
        string detailPath = Routes.M11a1NoteInspectorPage(
            noteId: 42,
            revisionId: revGuid,
            tag: "c# & aot",
            viewMode: M11a1NoteViewMode.Edit,
            highlight: true,
            code: new M11a1ShortCode('N', 77));
        if (!string.Equals(
                detailPath,
                "/typed-routes/notes/42/revisions/11111111-2222-3333-4444-555555555555?code=N-77&highlight=true&tag=c%23%20%26%20aot&mode=Edit",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.1 AOT check failed: unexpected detail path '{detailPath}'.");
        }

        // 2. Register routes via zero-reflection UseGeneratedRoutes() + verify Constructor DI, @inject, and parameter binding.
        RouteRegistry registry = new RouteRegistry()
            .MapModule(new DemoRouteModule())
            .UseGeneratedRoutes();

        var services = new ServiceCollection();
        services.AddSingleton<IAppInfoService, AppInfoService>();
        using ServiceProvider sp = services.BuildServiceProvider();

        using var shell = new ShellNavigationController(registry, DemoRouteModule.CreateBranches());
        ValueTask<bool> deepLinkTask = shell.NavigateDeepLinkAsync(detailPath, NavTransitionKind.None);
        if (!deepLinkTask.IsCompletedSuccessfully || !deepLinkTask.Result)
        {
            throw new InvalidOperationException("M11a.1 AOT check failed: NavigateDeepLinkAsync did not route to typed-routes branch.");
        }

        if (!string.Equals(shell.ActiveBranch.Id, "typed-routes", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M11a.1 AOT check failed: expected active branch 'typed-routes', got '{shell.ActiveBranch.Id}'.");
        }

        // 3. Mount NavHost in headless FrameArena + ComponentHost to verify Constructor DI + @inject + bound properties.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.ConfigureServices(sp);
        var navHost = new NavHost { Controller = shell.ActiveController };
        ComponentId rootId = host.MountRoot(navHost);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1024f, 680f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        M11a1NoteInspectorPage.LastInitializedInstance = null;
        try
        {
            RenderOnce();

            // Assert every bound property and DI service on the live mounted M11a1NoteInspectorPage!
            M11a1NoteInspectorPage? mountedInspector = M11a1NoteInspectorPage.LastInitializedInstance;
            if (mountedInspector is null)
            {
                throw new InvalidOperationException("M11a.1 AOT check failed: M11a1NoteInspectorPage was not mounted by NavHost.");
            }

            if (mountedInspector.NoteId != 42 ||
                mountedInspector.RevisionId != revGuid ||
                !string.Equals(mountedInspector.Tag, "c# & aot", StringComparison.Ordinal) ||
                mountedInspector.ViewMode != M11a1NoteViewMode.Edit ||
                !mountedInspector.Highlight ||
                mountedInspector.Code != new M11a1ShortCode('N', 77) ||
                string.IsNullOrEmpty(mountedInspector.CtorAppName) ||
                string.IsNullOrEmpty(mountedInspector.InjectedRuntimeMode))
            {
                throw new InvalidOperationException(
                    $"M11a.1 AOT check failed: bound properties mismatch (NoteId={mountedInspector.NoteId}, Rev={mountedInspector.RevisionId}, Tag={mountedInspector.Tag}, Mode={mountedInspector.ViewMode}, Highlight={mountedInspector.Highlight}, Code={mountedInspector.Code}).");
            }

            if (!registry.TryMatch(detailPath, out _, out RouteParams matchedParams, out RouteOptions matchedOpts) ||
                !string.Equals(matchedOpts.ParentPath, "/typed-routes", StringComparison.Ordinal) ||
                !string.Equals(matchedOpts.BranchId, "typed-routes", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("M11a.1 AOT check failed: RouteOptions metadata did not match expected ParentPath/BranchId.");
            }

            // 4. Verify ParentPath fallback back navigation when deep-linked directly at stack depth 1,
            //    and assert 0 B steady-state GC on the mounted M11a1TypedRoutesPage branch root!
            shell.ActiveController.ResetTo(detailPath, NavTransitionKind.None);
            if (!shell.ActiveController.CanNavigateBack || !shell.ActiveController.NavigateBack() ||
                !string.Equals(shell.ActiveController.CurrentPath, "/typed-routes", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("M11a.1 AOT check failed: ParentPath fallback did not navigate back to '/typed-routes'.");
            }

            for (int w = 0; w < 4; w++)
            {
                RenderOnce();
            }

            long indexBeforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int m = 0; m < 10; m++)
            {
                RenderOnce();
            }

            long indexDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - indexBeforeBytes;
            if (indexDeltaBytes != 0)
            {
                throw new InvalidOperationException($"M11a.1 AOT check failed: steady-state M11a1TypedRoutesPage render allocated {indexDeltaBytes} B (expected 0 B).");
            }

            // 5. Verify graceful fallback (no exception) on malformed runtime deep link (simulating external runtime URL).
            M11a1NoteInspectorPage.LastInitializedInstance = null;
            string malformedDeepLink = string.Concat("/typed-routes/notes/", "not-an-int?mode=Bogus&highlight=nope&code=BAD");
            shell.ActiveController.Push(malformedDeepLink, NavTransitionKind.None);
            RenderOnce();

            M11a1NoteInspectorPage? fallbackInspector = M11a1NoteInspectorPage.LastInitializedInstance;
            if (fallbackInspector is null ||
                fallbackInspector.NoteId != 0 ||
                fallbackInspector.ViewMode != M11a1NoteViewMode.Preview ||
                fallbackInspector.Highlight ||
                fallbackInspector.Code is not null)
            {
                throw new InvalidOperationException("M11a.1 AOT check failed: malformed deep link did not gracefully preserve defaults.");
            }

            // 6. Re-navigate to valid detail page and verify 0 B steady-state GC on render + parameterless Routes.*().
            shell.ActiveController.ResetTo(detailPath, NavTransitionKind.None);
            for (int w = 0; w < 4; w++)
            {
                RenderOnce();
                _ = Routes.M11a1TypedRoutesPage();
                _ = matchedParams.TryGetString("NoteId", out string _);
            }

            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int m = 0; m < 10; m++)
            {
                RenderOnce();
                _ = Routes.M11a1TypedRoutesPage();
                _ = matchedParams.TryGetString("NoteId", out string _);
            }

            long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            if (deltaBytes != 0)
            {
                throw new InvalidOperationException($"M11a.1 AOT check failed: steady-state mounted @page render allocated {deltaBytes} B (expected 0 B).");
            }
        }
        finally
        {
            M11a1NoteInspectorPage.LastInitializedInstance = null;
        }
    }
}
