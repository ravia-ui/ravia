using Ravia.Bridge;
using Ravia.Navigation;
using Xunit;
using static Ravia.Tests.LaneCW4NavLinkAndUniversalLinksTestsSupport;

namespace Ravia.Controls.Tests;

/// <summary>
/// Wave 4B Slice C4 (<c>M11a.2</c>) tests: declarative <see cref="Link"/> &amp; <see cref="NavLink"/>,
/// <see cref="RouteTarget"/>, <see cref="NavLinkPathMatcher"/>, <see cref="DeepLinkRouteResolver"/>,
/// <see cref="UniversalLinkCoordinator"/>, <see cref="UniversalLinkExtensions.UseUniversalLinks(RaviaAppBuilder, ShellNavigationController, UniversalLinkOptions?)"/>,
/// <c>0 B</c> steady-state GC, and M4b showcase <c>VisualLinter</c> + AOT self-check.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW4NavLinkAndUniversalLinksTests
{
    // ───────────────────────────── Must-Fail #5 ─────────────────────────────
    [Fact]
    public void DeepLinkRouteResolver_ValidatesRawUriTraversalSchemesHostsAndFragments()
    {
        var opts = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
        };

        // Valid normalizations (HTTPS + #fragment strip, myapp://, myapp:///).
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/notes/42?mode=Edit#top"),
            opts,
            out string? httpsRoute,
            out DeepLinkRejectionReason httpsReason));
        Assert.Equal("/notes/42?mode=Edit", httpsRoute);
        Assert.Equal(DeepLinkRejectionReason.None, httpsReason);

        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("myapp://notes/42?mode=Edit#section"),
            opts,
            out string? customDoubleSlash,
            out _));
        Assert.Equal("/notes/42?mode=Edit", customDoubleSlash);

        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("myapp:///notes/42?mode=Edit"),
            opts,
            out string? customTripleSlash,
            out _));
        Assert.Equal("/notes/42?mode=Edit", customTripleSlash);

        // Raw OriginalString traversal & encoded separator attacks MUST be rejected!
        string[] traversalUris =
        [
            "https://app.example.com/notes/../admin",
            "https://app.example.com/notes/./admin",
            "https://app.example.com/notes/%2e%2e/admin",
            "https://app.example.com/notes/%2E%2E/admin",
            "https://app.example.com/notes/%2f/admin",
            "https://app.example.com/notes/%5c/admin",
            "https://app.example.com/notes\\admin",
            "myapp://../admin",
            "myapp://notes/../admin",
            "myapp:///notes/%2e%2e/admin",
        ];
        foreach (string raw in traversalUris)
        {
            Assert.False(
                DeepLinkRouteResolver.TryResolveRoutePath(new Uri(raw), opts, out string? badRoute, out DeepLinkRejectionReason reason),
                $"Expected traversal URI '{raw}' to be rejected, but resolved '{badRoute}'.");
            Assert.Equal(DeepLinkRejectionReason.PathTraversal, reason);
        }

        // Default options (null) reject cleartext http: and unsafe/reserved schemes.
        string[] unsafeDefaultUris =
        [
            "http://app.example.com/notes/42",
            "javascript:alert(1)",
            "vbscript:msgbox(1)",
            "data:text/html,hello",
            "file:///etc/passwd",
            "blob:https://app.example.com/123",
            "about:blank",
            "mailto:test@example.com",
            "tel:+15551234567",
            "sms:+15551234567",
            "ftp://app.example.com/file",
            "intent://scan/#Intent;end",
        ];
        foreach (string raw in unsafeDefaultUris)
        {
            Assert.False(
                DeepLinkRouteResolver.TryResolveRoutePath(new Uri(raw), options: null, out string? blocked, out DeepLinkRejectionReason reason),
                $"Expected unsafe URI '{raw}' to be rejected by default, but resolved '{blocked}'.");
            Assert.Equal(DeepLinkRejectionReason.DisallowedScheme, reason);
        }

        // Cleartext http: succeeds only when explicitly opted into AllowedSchemes.
        var allowHttp = new UniversalLinkOptions { AllowedSchemes = ["http"], AllowedHosts = ["localhost"] };
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("http://localhost/notes/42"),
            allowHttp,
            out string? httpOptIn,
            out _));
        Assert.Equal("/notes/42", httpOptIn);

        // Disallowed host rejected.
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://evil.example.com/notes/42"),
            opts,
            out string? blockedHost,
            out DeepLinkRejectionReason hostReason));
        Assert.Null(blockedHost);
        Assert.Equal(DeepLinkRejectionReason.DisallowedHost, hostReason);

        // Null & relative URIs rejected.
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(null, opts, out string? nullResolved, out DeepLinkRejectionReason nullReason));
        Assert.Null(nullResolved);
        Assert.Equal(DeepLinkRejectionReason.NullOrRelativeUri, nullReason);
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(new Uri("/notes/42", UriKind.Relative), opts, out string? relResolved, out DeepLinkRejectionReason relReason));
        Assert.Null(relResolved);
        Assert.Equal(DeepLinkRejectionReason.NullOrRelativeUri, relReason);

        // PathPrefixToStrip + TreatCustomSchemeHostAsFirstSegment=false.
        var prefixOpts = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
            PathPrefixToStrip = "/app",
            TreatCustomSchemeHostAsFirstSegment = false,
        };
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app/notes/42?mode=Edit"),
            prefixOpts,
            out string? stripped,
            out _));
        Assert.Equal("/notes/42?mode=Edit", stripped);
        Assert.True(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app"),
            prefixOpts,
            out string? strippedRoot,
            out _));
        Assert.Equal("/", strippedRoot);
        Assert.False(DeepLinkRouteResolver.TryResolveRoutePath(
            new Uri("https://app.example.com/app-other/notes"),
            prefixOpts,
            out string? mismatchRoute,
            out DeepLinkRejectionReason prefixReason));
        Assert.Null(mismatchRoute);
        Assert.Equal(DeepLinkRejectionReason.PrefixMismatch, prefixReason);
    }

    // ───────────────────────────── Must-Fail #6 ─────────────────────────────
    [Fact]
    public async Task UniversalLinkCoordinator_ConsumesColdAndWarmLinks_WithSerializedQueueAndCancelDrop()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
            new("settings", "/settings"),
        ];
        using var shell = new ShellNavigationController(registry, branches);

        var navigatedLog = new List<string>();
        var rejectedLog = new List<DeepLinkRejectionReason>();
        var options = new UniversalLinkOptions
        {
            AllowedSchemes = ["https", "myapp"],
            AllowedHosts = ["app.example.com"],
            Transition = NavTransitionKind.None,
            OnNavigated = (_, path) => navigatedLog.Add(path),
            OnRejected = (_, reason) => rejectedLog.Add(reason),
        };

        var deepLinks = new InMemoryDeepLinkService(new Uri("https://app.example.com/notes/42#cold"));
        var coordinator = new UniversalLinkCoordinator(shell, options);

        // 1. Cold-start InitialUri consumed once; second EnsureBound is idempotent no-op.
        Assert.True(coordinator.EnsureBound(deepLinks));
        Assert.False(coordinator.EnsureBound(deepLinks));
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Single(navigatedLog);
        Assert.Equal("/notes/42", navigatedLog[0]);

        // 2. Identical-path warm deep link while dirty is a dirty-safe no-op returning true (does NOT invoke guard!).
        var guard = new DeferredLeaveGuard();
        shell.ActiveController.RegisterLeaveGuard(guard);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/42#same"));
        Assert.Equal(0, guard.InvocationCount);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Equal(2, navigatedLog.Count);

        // 3. Burst during async leave guard: user clicks "Stay" (false) -> queued burst URI MUST be dropped!
        var cancelDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, DeepLinkRejectionReason>? prevOnRej = options.OnRejected;
        options.OnRejected = (uri, reason) =>
        {
            prevOnRej?.Invoke(uri, reason);
            if (reason == DeepLinkRejectionReason.CancelledByLeaveGuard)
            {
                cancelDone.TrySetResult(true);
            }
        };
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal(1, guard.InvocationCount);
        Assert.True(shell.IsTransitionPending);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/99")); // queued while pending
        guard.CompleteCurrent(allow: false); // user clicks "Stay"
        await cancelDone.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnRejected = prevOnRej;
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.Equal(1, guard.InvocationCount); // queued /notes/99 was dropped, NOT re-prompted!
        Assert.Contains(DeepLinkRejectionReason.CancelledByLeaveGuard, rejectedLog);

        // 4. Burst during async leave guard: user clicks "Leave" (true) -> /settings commits, then queued
        //    latest-wins /notes/99 dispatches next (and prompts the target branch's dirty /notes/42 guard!).
        Task waitThirdGuard = guard.WaitForInvocationAsync(3);
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal(2, guard.InvocationCount);
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/10")); // overwritten by latest-wins
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/99")); // latest wins!
        guard.CompleteCurrent(allow: true);
        await waitThirdGuard.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("settings", shell.ActiveBranch.Id);
        Assert.Equal(3, guard.InvocationCount);

        var notes99Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, string>? prevOnNav = options.OnNavigated;
        options.OnNavigated = (uri, path) =>
        {
            prevOnNav?.Invoke(uri, path);
            if (string.Equals(path, "/notes/99", StringComparison.Ordinal))
            {
                notes99Done.TrySetResult(true);
            }
        };
        guard.CompleteCurrent(allow: true);
        await notes99Done.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnNavigated = prevOnNav;
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.Equal("/notes/99", shell.ActiveController.CurrentPath);

        // 5. Unmatched route reports UnmatchedRoute without throwing.
        var unmatchedDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<Uri, DeepLinkRejectionReason>? prevUnmatchedOnRej = options.OnRejected;
        options.OnRejected = (uri, reason) =>
        {
            prevUnmatchedOnRej?.Invoke(uri, reason);
            if (reason == DeepLinkRejectionReason.UnmatchedRoute)
            {
                unmatchedDone.TrySetResult(true);
            }
        };
        deepLinks.SimulateUri(new Uri("https://app.example.com/does-not-exist"));
        await unmatchedDone.Task.WaitAsync(TimeSpan.FromSeconds(2));
        options.OnRejected = prevUnmatchedOnRej;
        Assert.Equal(DeepLinkRejectionReason.UnmatchedRoute, rejectedLog[^1]);

        // 6. Dispose unsubscribes so further warm URIs are ignored.
        coordinator.Dispose();
        deepLinks.SimulateUri(new Uri("myapp://settings"));
        Assert.Equal("/notes/99", shell.ActiveController.CurrentPath);

        // 7. Single-stack NavigationController coordinator works end-to-end too.
        using var singleNav = new NavigationController(registry, "/");
        var singleLinks = new InMemoryDeepLinkService(new Uri("myapp:///notes/42"));
        using var singleCoord = new UniversalLinkCoordinator(singleNav, options);
        Assert.True(singleCoord.EnsureBound(singleLinks));
        Assert.Equal("/notes/42", singleNav.CurrentPath);
        singleLinks.SimulateUri(new Uri("https://app.example.com/notes"));
        Assert.Equal("/notes", singleNav.CurrentPath);
    }

    // ───────────────────────────── Additional Edge-Case Coverage ─────────────────────────────
    [Fact]
    public async Task RouteTarget_And_TypedOverloads_CoverNullSafetyModifiersAndDeepLinkContracts()
    {
        // RouteTarget null-safety, #fragment strip, equality, hash-code, modifiers.
        RouteTarget def = default;
        Assert.Equal(string.Empty, def.Path);
        Assert.True(def.IsEmpty);
        Assert.Equal(NavTransitionKind.Auto, def.Transition);
        Assert.False(def.Replace);

        RouteTarget fromNull = (string?)null;
        Assert.Equal(def, fromNull);
        Assert.Equal(def.GetHashCode(), fromNull.GetHashCode());

        RouteTarget a = "/notes/42?mode=Edit#frag";
        RouteTarget b = new RouteTarget("/notes/42?mode=Edit", NavTransitionKind.CupertinoSlide, replace: true);
        RouteTarget aMod = a.WithTransition(NavTransitionKind.CupertinoSlide).WithReplace();
        Assert.True(aMod == b);
        Assert.False(aMod != b);
        Assert.Equal(b.GetHashCode(), aMod.GetHashCode());
        Assert.Equal("/notes/42?mode=Edit", aMod.ToString());
        Assert.True(aMod.Equals((object)b));
        Assert.False(aMod.Equals("not-a-target"));

        // NavigationController typed & deep-link overloads.
        RouteRegistry registry = CreateTestRegistry();
        using var nav = new NavigationController(registry, "/notes");
        Assert.True(nav.CanMatch("/notes/42#top"));
        Assert.False(nav.CanMatch("/unknown"));

        // Deep link from parent "/notes" -> pushes "/notes/42" (depth 2).
        Assert.True(await nav.NavigateDeepLinkAsync("/notes/42#section", NavTransitionKind.None));
        Assert.Equal("/notes/42", nav.CurrentPath);
        Assert.Equal(2, nav.Depth);

        // Same-path deep link while dirty -> no-op returning true (does not reset or prompt!).
        var guard = new DeferredLeaveGuard();
        nav.RegisterLeaveGuard(guard);
        Assert.True(await nav.NavigateDeepLinkAsync("/notes/42#other", NavTransitionKind.None));
        Assert.Equal(0, guard.InvocationCount);
        Assert.Equal(2, nav.Depth);

        // Deep link to unrelated route while dirty -> invokes guard; Cancel returns false, Allow resets stack.
        ValueTask<bool> resetTask = nav.NavigateDeepLinkAsync(new Uri("https://app.example.com/settings"), transition: NavTransitionKind.None);
        Assert.Equal(1, guard.InvocationCount);
        guard.CompleteCurrent(allow: false);
        Assert.False(await resetTask);
        Assert.Equal("/notes/42", nav.CurrentPath);

        ValueTask<bool> resetAllowed = nav.NavigateDeepLinkAsync(new RouteTarget("/settings", NavTransitionKind.None));
        Assert.Equal(2, guard.InvocationCount);
        guard.CompleteCurrent(allow: true);
        Assert.True(await resetAllowed);
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.Equal(1, nav.Depth);

        // Unknown path returns false (never throws).
        Assert.False(await nav.NavigateDeepLinkAsync("/missing/route"));
        Assert.False(await nav.NavigateDeepLinkAsync("   "));
        Assert.False(await nav.NavigateDeepLinkAsync(new Uri("http://app.example.com/notes/42")));

        // Typed Push / Replace / ResetTo / TryNavigateAsync / PushAsync<T>.
        nav.Push(new RouteTarget("/notes", NavTransitionKind.None));
        Assert.Equal("/notes", nav.CurrentPath);
        nav.Replace(new RouteTarget("/notes/10", NavTransitionKind.None));
        Assert.Equal("/notes/10", nav.CurrentPath);
        Assert.True(await nav.TryNavigateAsync(new RouteTarget("/notes/11", NavTransitionKind.None, replace: true)));
        Assert.Equal("/notes/11", nav.CurrentPath);
        Assert.True(await nav.TryNavigateAsync(new RouteTarget("/notes/12", NavTransitionKind.None)));
        Assert.Equal("/notes/12", nav.CurrentPath);
        Assert.False(await nav.TryNavigateAsync(new RouteTarget("/no-such-route")));

        Task<NavResult<int>> resultTask = nav.PushAsync<int>(new RouteTarget("/notes/99", NavTransitionKind.None));
        Assert.True(nav.Pop(99));
        NavResult<int> popRes = await resultTask;
        Assert.True(popRes.IsCompleted);
        Assert.Equal(99, popRes.Value);

        nav.Navigate(new RouteTarget("/settings", NavTransitionKind.None, replace: true));
        Assert.Equal("/settings", nav.CurrentPath);
        nav.ResetTo(new RouteTarget("/", NavTransitionKind.None));
        Assert.Equal("/", nav.CurrentPath);

        // ShellNavigationController typed overloads.
        using var shell = new ShellNavigationController(registry, [new("home", "/"), new("notes", "/notes")]);
        shell.Push(new RouteTarget("/home/item/1", NavTransitionKind.None));
        Assert.Equal("/home/item/1", shell.ActiveController.CurrentPath);
        shell.Replace(new RouteTarget("/home/item/2", NavTransitionKind.None));
        Assert.Equal("/home/item/2", shell.ActiveController.CurrentPath);
        Assert.True(await shell.TryNavigateAsync(new RouteTarget("/notes", NavTransitionKind.None), preserveBranchStack: true));
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.True(await shell.NavigateDeepLinkAsync(new RouteTarget("/notes/42", NavTransitionKind.None)));
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.True(await shell.NavigateDeepLinkAsync(new Uri("myapp://notes/42#frag"), transition: NavTransitionKind.None));
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
    }

    // ─────────────────────── R1 Review Regression Tests ───────────────────────
    [Fact]
    public async Task UniversalLinkCoordinator_ThrowingCallbackDoesNotWedge_AndDisposeCancelsInFlight()
    {
        RouteRegistry registry = CreateTestRegistry();
        using var nav = new NavigationController(registry, "/");
        bool throwFirst = true;
        int navigatedCount = 0;
        var deepLinks = new InMemoryDeepLinkService();
        using var coordinator = new UniversalLinkCoordinator(
            nav,
            new UniversalLinkOptions
            {
                AllowedSchemes = ["https"],
                AllowedHosts = ["app.example.com"],
                OnNavigated = (_, _) =>
                {
                    navigatedCount++;
                    if (throwFirst)
                    {
                        throwFirst = false;
                        throw new InvalidOperationException("Boom in callback");
                    }
                },
            });

        Assert.True(coordinator.EnsureBound(deepLinks));
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/1"));
        Assert.Equal("/notes/1", nav.CurrentPath);
        Assert.Equal(1, navigatedCount);

        // Subsequent URI must still dispatch even after first OnNavigated threw synchronously.
        deepLinks.SimulateUri(new Uri("https://app.example.com/notes/2"));
        Assert.Equal("/notes/2", nav.CurrentPath);
        Assert.Equal(2, navigatedCount);

        // Disposing mid-leave-guard cancels the token and suppresses late callbacks.
        var gateTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool tokenWasCancelled = false;
        int lateOutcomeCount = 0;
        var guard = new TokenObservingGuard(ct =>
        {
            ct.Register(() => tokenWasCancelled = true);
            return new ValueTask<bool>(gateTcs.Task);
        });
        nav.RegisterLeaveGuard(guard);
        try
        {
            var coordinator2 = new UniversalLinkCoordinator(
                nav,
                new UniversalLinkOptions
                {
                    AllowedSchemes = ["https"],
                    AllowedHosts = ["app.example.com"],
                    OnNavigated = (_, _) => lateOutcomeCount++,
                    OnRejected = (_, _) => lateOutcomeCount++,
                });
            ValueTask<bool> pending = coordinator2.HandleUriAsync(new Uri("https://app.example.com/notes/99"));
            Assert.False(pending.IsCompleted);
            coordinator2.Dispose();
            Assert.True(tokenWasCancelled);
            gateTcs.TrySetResult(true);
            _ = await pending;
            Assert.Equal(0, lateOutcomeCount);
        }
        finally
        {
            nav.UnregisterLeaveGuard(guard);
        }
    }

    private sealed class TokenObservingGuard(Func<CancellationToken, ValueTask<bool>> onCheck) : ICanDeactivate
    {
        public bool CanDeactivateNow => false;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default) =>
            onCheck(cancellationToken);
    }
}
