using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 5B Slice C5a (<c>M12c.1</c>) tests for <see cref="NavigationHistorySynchronizer"/>,
/// <see cref="INavigationHistoryTransport"/>, <see cref="NavigationController.HasAnyDirtyGuard"/>,
/// and <see cref="ShellNavigationController.HasAnyDirtyGuard"/> (Must-Fail Matrix Rows #5, #6, #7).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW5aNavigationHistorySyncTests
{
    private sealed class StubRoutePage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "route"u8, selfId.Value, 1u);
    }

    private sealed class ConfigurableGuard(bool isDirty = false) : ICanDeactivate
    {
        public bool IsDirty { get; set; } = isDirty;
        public int PromptCount { get; private set; }
        public NavigationLeaveReason LastReason { get; private set; }
        public TaskCompletionSource<bool>? PendingPrompt { get; set; }
        public bool SyncAnswer { get; set; } = true;

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            PromptCount++;
            LastReason = reason;
            if (PendingPrompt is { } tcs)
            {
                return WaitAsync(tcs, cancellationToken);
            }

            return ValueTask.FromResult(SyncAnswer);
        }

        private static async ValueTask<bool> WaitAsync(TaskCompletionSource<bool> tcs, CancellationToken ct)
        {
            using CancellationTokenRegistration reg = ct.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetCanceled(), tcs);
            return await tcs.Task.ConfigureAwait(true);
        }
    }

    private sealed class InMemoryNavigationHistoryTransport : INavigationHistoryTransport
    {
        private readonly List<string> _stack = [];
        private int _index;

        public InMemoryNavigationHistoryTransport(string initialUrl = "/", bool emitPopStateSynchronouslyOnGo = true)
        {
            _stack.Add(initialUrl);
            _index = 0;
            EmitPopStateSynchronouslyOnGo = emitPopStateSynchronouslyOnGo;
        }

        public bool EmitPopStateSynchronouslyOnGo { get; set; }
        public List<string> Pushes { get; } = [];
        public List<string> Replaces { get; } = [];
        public List<int> GoDeltas { get; } = [];
        public List<bool> BeforeUnloadTransitions { get; } = [];
        public bool BeforeUnloadAttached { get; private set; }

        public string CurrentUrl => _stack[_index];
        public int CurrentIndex => _index;

        public event Action<string, int>? PopState;

        public void PushState(string url, string? title = null)
        {
            _ = title;
            if (_index + 1 < _stack.Count)
            {
                _stack.RemoveRange(_index + 1, _stack.Count - _index - 1);
            }

            _stack.Add(url);
            _index = _stack.Count - 1;
            Pushes.Add(url);
        }

        public void ReplaceState(string url, string? title = null)
        {
            _ = title;
            _stack[_index] = url;
            Replaces.Add(url);
        }

        public void Go(int delta)
        {
            GoDeltas.Add(delta);
            int target = Math.Clamp(_index + delta, 0, _stack.Count - 1);
            _index = target;
            if (EmitPopStateSynchronouslyOnGo)
            {
                PopState?.Invoke(_stack[_index], _index);
            }
        }

        public void SetBeforeUnloadAttached(bool attached)
        {
            BeforeUnloadAttached = attached;
            BeforeUnloadTransitions.Add(attached);
        }

        public void SimulateBrowserBack(int steps = 1)
        {
            _index = Math.Clamp(_index - steps, 0, _stack.Count - 1);
            PopState?.Invoke(_stack[_index], _index);
        }

        public void SimulateBrowserForward(int steps = 1)
        {
            _index = Math.Clamp(_index + steps, 0, _stack.Count - 1);
            PopState?.Invoke(_stack[_index], _index);
        }

        public void SimulatePopState(string url, int index)
        {
            PopState?.Invoke(url, index);
        }
    }

    private static RouteRegistry CreateTestRegistry()
    {
        var registry = new RouteRegistry();
        registry.Map("/", static _ => new StubRoutePage(), new RouteOptions(BranchId: "home"));
        registry.Map("/home/item/{id}", static _ => new StubRoutePage(), new RouteOptions(ParentPath: "/", BranchId: "home"));
        registry.Map("/home/item/{id}/edit", static _ => new StubRoutePage(), new RouteOptions(ParentPath: "/home/item/{id}", BranchId: "home"));
        registry.Map("/orders", static _ => new StubRoutePage(), new RouteOptions(BranchId: "orders"));
        registry.Map("/orders/{id}", static _ => new StubRoutePage(), new RouteOptions(ParentPath: "/orders", BranchId: "orders"));
        registry.Map("/orders/{id}/edit", static _ => new StubRoutePage(), new RouteOptions(ParentPath: "/orders/{id}", BranchId: "orders"));
        registry.Map("/settings", static _ => new StubRoutePage(), new RouteOptions(BranchId: "settings"));
        return registry;
    }

    // ───────────────────────────── Must-Fail Matrix Row #5 ─────────────────────────────
    [Fact]
    public async Task NavigationHistorySync_SingleAndShell_VersionTracking_And_SafeProgrammaticPop()
    {
        RouteRegistry registry = CreateTestRegistry();

        // 1. Single-stack: Push, Replace, Pop (proven in journal -> Go(-1)), NavigateBackFallback (-> ReplaceState, never Go(-1)),
        //    and out-of-range Pop (deep-linked/restored stack -> ReplaceState without leaking _pendingSuppressionCount).
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            nav.Push("/orders/42");
            Assert.Equal(["/orders", "/orders/42"], transport.Pushes);
            Assert.Equal(2, transport.CurrentIndex);

            // Replace -> ReplaceState (same index 2).
            nav.Replace("/orders/42/edit");
            Assert.Equal(["/orders/42/edit"], transport.Replaces);
            Assert.Equal(2, transport.CurrentIndex);

            // Programmatic Pop proven in journal -> Go(-1) back to /orders (index 1).
            Assert.True(nav.Pop());
            Assert.Equal([-1], transport.GoDeltas);
            Assert.Equal("/orders", transport.CurrentUrl);
            Assert.Equal(1, transport.CurrentIndex);

            // Deep-link reset to a child with ParentPath, then NavigateBack fallback -> MUST emit ReplaceState, NEVER Go(-1).
            nav.ResetTo("/orders/99");
            int goCountBeforeFallback = transport.GoDeltas.Count;
            Assert.True(nav.NavigateBack());
            Assert.Equal("/orders", nav.CurrentPath);
            Assert.Equal(goCountBeforeFallback, transport.GoDeltas.Count);
            Assert.Equal("/orders", transport.CurrentUrl);

            // Restored stack MUST immediately reconcile transport via ReplaceState (never PushState),
            // and subsequent Pop whose lower entries are NOT in the session journal MUST use ReplaceState without leaking suppression!
            int pushCountBeforeRestore = transport.Pushes.Count;
            Assert.True(nav.RestoreStack(["/", "/orders", "/orders/42"]));
            Assert.Equal("/orders/42", transport.CurrentUrl);
            Assert.Equal("/orders/42", sync.LastSyncedUrl);
            Assert.Equal(pushCountBeforeRestore, transport.Pushes.Count);
            int goCountBeforeOutOfRangePop = transport.GoDeltas.Count;
            Assert.True(nav.Pop());
            Assert.Equal("/orders", nav.CurrentPath);
            Assert.Equal(goCountBeforeOutOfRangePop, transport.GoDeltas.Count);
            Assert.Equal("/orders", transport.CurrentUrl);

            // Verify zero _pendingSuppressionCount leak: the very next real PopState MUST be processed!
            bool handled = await sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.True(handled);
            Assert.Equal("/", nav.CurrentPath);
        }

        // 2. Multi-branch shell: CommitDeepLink (no double-fire, emits PushState not ReplaceState),
        //    TrySelectBranchSync (no stale LastMutationKind, pushes deep active.CurrentPath).
        {
            ShellBranch[] branches =
            [
                new("home", "/"),
                new("orders", "/orders"),
                new("settings", "/settings"),
            ];
            using var shell = new ShellNavigationController(registry, branches);

            // Pre-populate orders branch with a ResetTo + Push so its LastMutationKind is Push and stack is deep,
            // and pre-populate settings branch with ResetTo so its LastMutationKind is Reset.
            shell.GetBranchController(1).Push("/orders/7", NavTransitionKind.None);
            shell.GetBranchController(2).ResetTo("/settings", NavTransitionKind.None);

            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(shell, transport);

            // TrySelectBranchSync to orders (deep path /orders/7) -> PushState("/orders/7"), NOT InitialPath "/orders"!
            Assert.True(shell.TrySelectBranchSync(1));
            Assert.Single(transport.Pushes);
            Assert.Equal("/orders/7", transport.Pushes[0]);
            Assert.Empty(transport.Replaces);

            // TrySelectBranchSync to settings whose stale LastMutationKind was Reset -> MUST still PushState("/settings")!
            Assert.True(shell.TrySelectBranchSync(2));
            Assert.Equal(2, transport.Pushes.Count);
            Assert.Equal("/settings", transport.Pushes[1]);
            Assert.Empty(transport.Replaces);

            // Cross-branch CommitDeepLink (settings -> home/item/5, which resets home branch):
            // MUST emit exactly ONE PushState("/home/item/5") (no double-fire, never ReplaceState!).
            Assert.True(await shell.NavigateDeepLinkAsync("/home/item/5"));
            Assert.Equal(3, transport.Pushes.Count);
            Assert.Equal("/home/item/5", transport.Pushes[2]);
            Assert.Empty(transport.Replaces);

            // Browser Back from /home/item/5 -> /settings -> /orders/7 (preserves orders branch stack!).
            transport.SimulateBrowserBack();
            Assert.Equal(2, shell.SelectedBranchIndex);
            Assert.Equal("/settings", shell.ActiveController.CurrentPath);

            transport.SimulateBrowserBack();
            Assert.Equal(1, shell.SelectedBranchIndex);
            Assert.Equal("/orders/7", shell.ActiveController.CurrentPath);
            Assert.Equal(2, shell.ActiveController.Depth);
        }

        // 3. Initial browser URL sync (SyncInitialBrowserUrl: true) + unmatched initial URL no-op.
        {
            using var navMatched = new NavigationController(registry, "/");
            var tMatched = new InMemoryNavigationHistoryTransport("/orders/42#details");
            using var syncMatched = new NavigationHistorySynchronizer(navMatched, tMatched);
            Assert.Equal("/orders/42", navMatched.CurrentPath);
            Assert.Empty(tMatched.Pushes);

            using var navUnmatched = new NavigationController(registry, "/");
            var tUnmatched = new InMemoryNavigationHistoryTransport("/does-not-exist");
            using var syncUnmatched = new NavigationHistorySynchronizer(navUnmatched, tUnmatched);
            Assert.Equal("/", navUnmatched.CurrentPath);
        }
    }

    // ───────────────────────────── Must-Fail Matrix Row #6 ─────────────────────────────
    [Fact]
    public async Task NavigationHistorySync_AsyncCanDeactivate_PopStateVetoAndBurstRollback()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("orders", "/orders"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var transport = new InMemoryNavigationHistoryTransport("/");
        using var sync = new NavigationHistorySynchronizer(shell, transport);

        // Build history: 0:"/" -> 1:"/home/item/1" -> 2:"/home/item/1/edit" -> 3:"/orders" -> 4:"/orders/42" -> 5:"/orders/42/edit"
        shell.ActiveController.Push("/home/item/1");
        shell.ActiveController.Push("/home/item/1/edit");
        Assert.True(shell.TrySelectBranchSync(1));
        shell.ActiveController.Push("/orders/42");
        shell.ActiveController.Push("/orders/42/edit");
        Assert.Equal(5, transport.CurrentIndex);
        Assert.Equal("/orders/42/edit", transport.CurrentUrl);

        // Register dirty async leave guard on /orders/42/edit.
        var prompt1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var guard = new ConfigurableGuard(isDirty: true) { PendingPrompt = prompt1 };
        shell.ActiveController.RegisterLeaveGuard(guard);
        Assert.True(sync.HasActiveDirtyGuard);

        // 1. Rapid double-Back burst while confirm dialog is open: 5 -> 4 -> 3!
        ValueTask<bool> firstPop = sync.HandlePopStateAsync("/orders/42", targetIndex: 4);
        Assert.False(firstPop.IsCompleted);
        Assert.True(sync.IsPopStateGuardPending);
        Assert.Equal(1, guard.PromptCount);
        Assert.Equal(NavigationLeaveReason.Back, guard.LastReason);

        // Second Back arrives while prompt1 is open: MUST NOT open duplicate prompt, MUST record latest index 3!
        ValueTask<bool> burstPop = sync.HandlePopStateAsync("/orders", targetIndex: 3);
        Assert.True(burstPop.IsCompletedSuccessfully);
        Assert.False(await burstPop);
        Assert.Equal(1, guard.PromptCount);

        // Veto prompt1 -> MUST roll browser forward by Go(+2) (5 - 3 = +2) with echo suppressed!
        int goBeforeVeto = transport.GoDeltas.Count;
        prompt1.SetResult(false);
        Assert.False(await firstPop);
        Assert.False(sync.IsPopStateGuardPending);
        Assert.Equal(goBeforeVeto + 1, transport.GoDeltas.Count);
        Assert.Equal(+2, transport.GoDeltas[^1]);
        Assert.Equal("/orders/42/edit", shell.ActiveController.CurrentPath);
        Assert.Equal(1, guard.PromptCount); // Zero re-entry loop!

        // 2. Confirm async leave guard across branch switch (while guard stays dirty on orders branch):
        //    Switch back to index 2 ("/home/item/1/edit" on home branch) and confirm -> MUST switch even though guard stays dirty!
        var prompt2 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        guard.PendingPrompt = prompt2;
        ValueTask<bool> branchBackPop = sync.HandlePopStateAsync("/home/item/1/edit", targetIndex: 2);
        Assert.False(branchBackPop.IsCompleted);
        prompt2.SetResult(true);
        Assert.True(await branchBackPop);
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal("/home/item/1/edit", shell.ActiveController.CurrentPath);

        // Because orders branch still has the dirty guard mounted, HasActiveDirtyGuard remains true!
        Assert.True(sync.HasActiveDirtyGuard);

        // 3. Unmatched popstate URL leaves route state untouched (Fork W2/B1).
        bool unmatched = await sync.HandlePopStateAsync("/completely-unknown-url", targetIndex: 99);
        Assert.False(unmatched);
        Assert.Equal("/home/item/1/edit", shell.ActiveController.CurrentPath);
    }

    // ───────────────────────────── Must-Fail Matrix Row #7 ─────────────────────────────
    [Fact]
    public async Task NavigationHistorySync_AllBranchBeforeUnload_And_CleanPopStateZeroGc()
    {
        RouteRegistry registry = CreateTestRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("orders", "/orders"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var transport = new InMemoryNavigationHistoryTransport("/");
        using var sync = new NavigationHistorySynchronizer(shell, transport);

        Assert.False(sync.HasActiveDirtyGuard);
        Assert.False(transport.BeforeUnloadAttached);

        // Register a dirty guard on branch 0 ("/"), then switch to clean branch 1 ("/orders")!
        var branch0Guard = new ConfigurableGuard(isDirty: true);
        shell.GetBranchController(0).RegisterLeaveGuard(branch0Guard);
        Assert.True(sync.SyncBeforeUnload());
        Assert.True(transport.BeforeUnloadAttached);

        // Switch to branch 1 (confirming leave while keeping branch 0 dirty under DisplayNone).
        Assert.True(await shell.TrySelectBranchAsync(1));
        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.True(shell.ActiveController.CanDeactivateNow);

        // Inactive branch 0 is still dirty -> HasActiveDirtyGuard MUST stay true & beforeunload MUST stay attached!
        Assert.True(sync.HasActiveDirtyGuard);
        Assert.True(sync.SyncBeforeUnload());
        Assert.True(transport.BeforeUnloadAttached);

        // Zero-GC check on steady-state SyncBeforeUnload (no state transition -> 0 B GC).
        ZeroGcAssert.AssertZeroAllocations(
            () => _ = sync.SyncBeforeUnload(),
            warmupIterations: 4,
            measuredIterations: 20,
            label: "NavigationHistorySynchronizer.SyncBeforeUnload");

        // Clean branch 0 guard -> beforeunload detaches immediately (bfcache-safe).
        branch0Guard.IsDirty = false;
        Assert.False(sync.HasActiveDirtyGuard);
        Assert.False(sync.SyncBeforeUnload());
        Assert.False(transport.BeforeUnloadAttached);

        // Clean #fragment popstate alternating between branch 0 ("/#top") and branch 1 ("/orders#list") -> 0 B GC!
        bool toggle = false;
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                toggle = !toggle;
                ValueTask<bool> vt = toggle
                    ? sync.HandlePopStateAsync("/#top", targetIndex: 0)
                    : sync.HandlePopStateAsync("/orders#list", targetIndex: 1);
                if (!vt.IsCompletedSuccessfully)
                {
                    throw new InvalidOperationException("Expected synchronous clean #fragment popstate commit.");
                }
            },
            warmupIterations: 4,
            measuredIterations: 20,
            label: "NavigationHistorySynchronizer.CleanFragmentPopState");
        Assert.True(shell.SelectedBranchIndex is 0 or 1);

        // Re-dirty and verify Dispose detaches beforeunload cleanly.
        branch0Guard.IsDirty = true;
        Assert.True(sync.SyncBeforeUnload());
        Assert.True(transport.BeforeUnloadAttached);

        sync.Dispose();
        Assert.False(transport.BeforeUnloadAttached);
    }

    // ───────────────────────────── Round 1 Review Regression Tests ─────────────────────────────
    [Fact]
    public async Task NavigationHistorySync_MultiStepBackPopState_PopsRangeAndGuardsIntermediateEntries()
    {
        RouteRegistry registry = CreateTestRegistry();

        // 1. Single-stack clean 2-step Back jump: ["/", "/orders", "/orders/42"] -> "/" MUST pop to Depth 1 (not Replace at Depth 3).
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            nav.Push("/orders/42");
            Assert.Equal(3, nav.Depth);

            bool moved = await sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.True(moved);
            Assert.Equal(1, nav.Depth);
            Assert.Equal("/", nav.CurrentPath);
            Assert.False(nav.CanPop);
        }

        // 2. Single-stack 2-step Back with dirty INTERMEDIATE entry ("/orders") and clean top ("/orders/42"):
        //    MUST await intermediate guard; veto rolls back Go(+2); confirm pops cleanly to Depth 1.
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            var middlePrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var middleGuard = new ConfigurableGuard(isDirty: true) { PendingPrompt = middlePrompt };
            nav.RegisterLeaveGuard(middleGuard);
            nav.Push("/orders/42");
            Assert.True(nav.CanDeactivateNow); // top is clean, middle is dirty!
            Assert.Equal(2, transport.CurrentIndex);

            // Veto 2-step Back jump to "/" (index 0): MUST prompt middleGuard and roll back Go(+2).
            ValueTask<bool> vetoJump = sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.False(vetoJump.IsCompleted);
            Assert.Equal(1, middleGuard.PromptCount);
            middlePrompt.SetResult(false);
            Assert.False(await vetoJump);
            Assert.Equal(3, nav.Depth);
            Assert.Equal("/orders/42", nav.CurrentPath);
            Assert.Equal(+2, transport.GoDeltas[^1]);

            // Confirm 2-step Back jump to "/" (index 0): pops cleanly to Depth 1.
            var confirmPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            middleGuard.PendingPrompt = confirmPrompt;
            ValueTask<bool> confirmJump = sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.False(confirmJump.IsCompleted);
            Assert.Equal(2, middleGuard.PromptCount);
            confirmPrompt.SetResult(true);
            Assert.True(await confirmJump);
            Assert.Equal(1, nav.Depth);
            Assert.Equal("/", nav.CurrentPath);
        }

        // 3. Cross-branch SelectBranchAndPop 2-step jump checks intermediate dirty guard on target branch and pops to Depth 1.
        {
            ShellBranch[] branches = [new("home", "/"), new("orders", "/orders")];
            using var shell = new ShellNavigationController(registry, branches, initialBranchIndex: 1);
            var transport = new InMemoryNavigationHistoryTransport("/orders");
            using var sync = new NavigationHistorySynchronizer(shell, transport);

            // Branch 1 stack: ["/orders", "/orders/42" (dirty), "/orders/42/edit" (clean)]
            shell.ActiveController.Push("/orders/42");
            var ordersMidPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var ordersMidGuard = new ConfigurableGuard(isDirty: true) { PendingPrompt = ordersMidPrompt };
            shell.ActiveController.RegisterLeaveGuard(ordersMidGuard);
            shell.ActiveController.Push("/orders/42/edit");
            Assert.True(shell.TrySelectBranchSync(0)); // index 3: "/" on branch 0

            // Multi-step Back jump directly to index 0 ("/orders" on branch 1): MUST guard ordersMidGuard and pop branch 1 to Depth 1!
            ValueTask<bool> crossPop = sync.HandlePopStateAsync("/orders", targetIndex: 0);
            Assert.False(crossPop.IsCompleted);
            Assert.Equal(1, ordersMidGuard.PromptCount);
            ordersMidPrompt.SetResult(true);
            Assert.True(await crossPop);
            Assert.Equal(1, shell.SelectedBranchIndex);
            Assert.Equal(1, shell.ActiveController.Depth);
            Assert.Equal("/orders", shell.ActiveController.CurrentPath);
        }
    }

    [Fact]
    public async Task NavigationHistorySync_BurstConfirm_StaleState_RestoreState_And_JournalCursor()
    {
        RouteRegistry registry = CreateTestRegistry();

        // 1. Back -> Forward returning to active route while confirm prompt is open:
        //    confirming MUST be a clean no-op preserving live component StableKey (never calling Replace!).
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            nav.Push("/orders/42");
            uint liveKey = nav.CurrentEntry!.StableKey;
            var prompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            nav.RegisterLeaveGuard(new ConfigurableGuard(isDirty: true) { PendingPrompt = prompt });

            ValueTask<bool> backTask = sync.HandlePopStateAsync("/orders", targetIndex: 1);
            Assert.False(backTask.IsCompleted);

            // User clicks Forward back to index 2 ("/orders/42") while dialog is open, then confirms!
            Assert.False(await sync.HandlePopStateAsync("/orders/42", targetIndex: 2));
            prompt.SetResult(true);
            Assert.False(await backTask);
            Assert.Equal("/orders/42", nav.CurrentPath);
            Assert.Equal(3, nav.Depth);
            Assert.Equal(liveKey, nav.CurrentEntry!.StableKey);
        }

        // 2. Burst during confirm landing on a dirty target branch needing reset guard:
        //    confirming active guard MUST await target branch reset guard; vetoing target rolls back cleanly.
        {
            ShellBranch[] branches = [new("home", "/"), new("orders", "/orders")];
            using var shell = new ShellNavigationController(registry, branches);
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(shell, transport);

            // Make orders branch dirty on /orders/42, then return to home/item/1 with dirty guard A.
            Assert.True(shell.TrySelectBranchSync(1));
            shell.ActiveController.Push("/orders/42");
            var targetPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var targetGuard = new ConfigurableGuard(isDirty: true);
            shell.ActiveController.RegisterLeaveGuard(targetGuard);

            Assert.True(await shell.TrySelectBranchAsync(0));
            targetGuard.PendingPrompt = targetPrompt;

            shell.ActiveController.Push("/home/item/1");
            var activePrompt = new TaskCompletionSource<bool>();
            var activeGuard = new ConfigurableGuard(isDirty: true) { PendingPrompt = activePrompt };
            shell.ActiveController.RegisterLeaveGuard(activeGuard);
            int committedBeforeBurst = transport.CurrentIndex;

            // Back to "/" opens activePrompt; while open, burst lands on "/orders/99" (resets dirty orders branch!).
            ValueTask<bool> burstTask = sync.HandlePopStateAsync("/", targetIndex: committedBeforeBurst - 1);
            Assert.False(burstTask.IsCompleted);
            Assert.False(await sync.HandlePopStateAsync("/orders/99", targetIndex: committedBeforeBurst - 2));

            // Confirm activePrompt -> MUST now await targetGuard instead of bypassing it!
            activePrompt.SetResult(true);
            Assert.False(burstTask.IsCompleted);
            Assert.Equal(2, targetGuard.PromptCount); // 1 from earlier TrySelectBranchAsync + 1 now

            // Veto targetGuard -> rolls browser back via Go(+2), neither branch mutates!
            targetPrompt.SetResult(false);
            Assert.False(await burstTask);
            Assert.Equal(0, shell.SelectedBranchIndex);
            Assert.Equal("/home/item/1", shell.ActiveController.CurrentPath);
            Assert.Equal("/orders/42", shell.GetBranchController(1).CurrentPath);
            Assert.Equal(+2, transport.GoDeltas[^1]);
        }

        // 3. Burst onto unmatched URL + confirm MUST return false and leave app route state intact.
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            var prompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            nav.RegisterLeaveGuard(new ConfigurableGuard(isDirty: true) { PendingPrompt = prompt });

            ValueTask<bool> backTask = sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.False(backTask.IsCompleted);
            Assert.False(await sync.HandlePopStateAsync("/unmatched-burst-url", targetIndex: 99));

            prompt.SetResult(true);
            Assert.False(await backTask);
            Assert.Equal("/orders", nav.CurrentPath);
            Assert.Equal(2, nav.Depth);
        }

        // 4. Concurrent programmatic Push during async guard await -> stale abort (no stale commit, no stale Go, no suppression leak).
        {
            using var nav = new NavigationController(registry, "/");
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(nav, transport);

            nav.Push("/orders");
            var prompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var guard = new ConfigurableGuard(isDirty: true) { PendingPrompt = prompt };
            nav.RegisterLeaveGuard(guard);

            ValueTask<bool> backTask = sync.HandlePopStateAsync("/", targetIndex: 0);
            Assert.False(backTask.IsCompleted);

            // Programmatic Push mutates stack during await!
            nav.Push("/orders/42");
            int goCountBeforeResolve = transport.GoDeltas.Count;
            prompt.SetResult(false);
            Assert.False(await backTask);
            Assert.Equal("/orders/42", nav.CurrentPath);
            Assert.Equal(goCountBeforeResolve, transport.GoDeltas.Count);

            // Zero _pendingSuppressionCount leak: next real clean popstate MUST be processed!
            guard.IsDirty = false;
            Assert.True(await sync.HandlePopStateAsync("/orders", targetIndex: 1));
            Assert.Equal("/orders", nav.CurrentPath);
        }

        // 5. ShellNavigationController.RestoreState reconciles transport via ReplaceState (never PushState).
        {
            ShellBranch[] branches = [new("home", "/"), new("orders", "/orders")];
            using var shell = new ShellNavigationController(registry, branches);
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(shell, transport);

            var restoredStacks = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["orders"] = ["/orders", "/orders/42"],
            };
            Assert.True(shell.RestoreState("orders", restoredStacks));
            Assert.Equal(1, shell.SelectedBranchIndex);
            Assert.Equal("/orders/42", transport.CurrentUrl);
            Assert.Equal("/orders/42", sync.LastSyncedUrl);
            Assert.Empty(transport.Pushes);
        }

        // 6. Mismatched external HistoryIndex matching an earlier in-session path MUST NOT truncate valid journal entries.
        {
            ShellBranch[] branches = [new("home", "/"), new("orders", "/orders")];
            using var shell = new ShellNavigationController(registry, branches);
            var transport = new InMemoryNavigationHistoryTransport("/");
            using var sync = new NavigationHistorySynchronizer(shell, transport);

            Assert.True(shell.TrySelectBranchSync(1)); // journal[1] = ("/orders", branch=1, idx=1)
            shell.ActiveController.Push("/orders/42"); // journal[2] = ("/orders/42", branch=1, idx=2)
            Assert.Equal(2, transport.CurrentIndex);

            // External pre-session index -1 matching "/" by path MUST NOT reset _journalCursor to 0!
            Assert.True(await sync.HandlePopStateAsync("/", targetIndex: -1));
            Assert.Equal(0, shell.SelectedBranchIndex);

            // Pushing on branch 0 appends after slot 2 without truncating journal[1..2].
            shell.ActiveController.Push("/home/item/1");

            // Returning via browser Back to exact in-session index 2 ("/orders/42") and popping MUST still prove journal[1] and emit Go(-1)!
            transport.SimulateBrowserBack();
            Assert.Equal(2, transport.CurrentIndex);
            Assert.Equal(1, shell.SelectedBranchIndex);
            int goBeforePop = transport.GoDeltas.Count;
            Assert.True(shell.ActiveController.Pop());
            Assert.Equal(goBeforePop + 1, transport.GoDeltas.Count);
            Assert.Equal(-1, transport.GoDeltas[^1]);
            Assert.Equal("/orders", transport.CurrentUrl);
        }
    }
}
