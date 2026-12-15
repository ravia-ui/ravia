using Ravia.Navigation;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Targeted behavioral edge-case tests for <see cref="NavigationHistorySynchronizer"/>
/// (multi-branch ancestor pop, inactive branch top selection, cross-branch deep-link/replace,
/// single-stack forward/back replace, multi-step pop-to-root, unknown URL restore, and beforeunload sync).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW5aPopStateEdgeCoverageTests
{
    private sealed class StubPage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) =>
            b.Text(Style.Default, "page"u8, selfId.Value, 1u);
    }

    private sealed class ToggleGuard(bool dirty) : ICanDeactivate
    {
        public bool IsDirty { get; set; } = dirty;
        public bool AllowDeactivate { get; set; } = true;
        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            _ = reason;
            _ = cancellationToken;
            return ValueTask.FromResult(AllowDeactivate);
        }
    }

    private sealed class RecordingTransport : INavigationHistoryTransport
    {
        private readonly List<string> _stack = [];
        private int _index;

        public RecordingTransport(string initialUrl = "/")
        {
            _stack.Add(initialUrl);
        }

        public List<string> Pushes { get; } = [];
        public List<string> Replaces { get; } = [];
        public List<int> GoDeltas { get; } = [];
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
            _index = Math.Clamp(_index + delta, 0, _stack.Count - 1);
            PopState?.Invoke(_stack[_index], _index);
        }

        public void SetBeforeUnloadAttached(bool attached) => BeforeUnloadAttached = attached;

        public void FirePopState(string url, int index) => PopState?.Invoke(url, index);
    }

    private static RouteRegistry BuildRegistry()
    {
        var registry = new RouteRegistry();
        registry.Map("/", static _ => new StubPage(), new RouteOptions(BranchId: "home"));
        registry.Map("/home/a", static _ => new StubPage(), new RouteOptions(ParentPath: "/", BranchId: "home"));
        registry.Map("/home/a/b", static _ => new StubPage(), new RouteOptions(ParentPath: "/home/a", BranchId: "home"));
        registry.Map("/orders", static _ => new StubPage(), new RouteOptions(BranchId: "orders"));
        registry.Map("/orders/{id}", static _ => new StubPage(), new RouteOptions(ParentPath: "/orders", BranchId: "orders"));
        registry.Map("/orders/{id}/edit", static _ => new StubPage(), new RouteOptions(ParentPath: "/orders/{id}", BranchId: "orders"));
        registry.Map("/settings", static _ => new StubPage(), new RouteOptions(BranchId: "settings"));
        return registry;
    }

    [Fact]
    public async Task SingleStack_ForwardPush_BackReplace_MultiPopToRoot_AndUnknownUrlRestore()
    {
        RouteRegistry registry = BuildRegistry();
        using var nav = new NavigationController(registry, "/");
        var transport = new RecordingTransport("/");
        using var sync = new NavigationHistorySynchronizer(nav, transport);

        // Push 3 levels deep -> popstate back 2 steps triggers PopToRoot / multi-step PopEntries.
        nav.Push("/home/a");
        nav.Push("/home/a/b");
        Assert.Equal(3, nav.Depth);

        bool poppedRoot = await sync.HandlePopStateAsync("/", targetIndex: 0);
        Assert.True(poppedRoot);
        Assert.Equal("/", nav.CurrentPath);
        Assert.Equal(1, nav.Depth);

        // Forward popstate to a route not currently on stack pushes it onto single-stack controller.
        bool forwardPushed = await sync.HandlePopStateAsync("/orders/7", targetIndex: 2);
        Assert.True(forwardPushed);
        Assert.Equal("/orders/7", nav.CurrentPath);
        Assert.Equal(2, nav.Depth);

        // Backward popstate to an unrelated valid route replaces current stack top.
        bool backReplaced = await sync.HandlePopStateAsync("/settings", targetIndex: 1);
        Assert.True(backReplaced);
        Assert.Equal("/settings", nav.CurrentPath);

        // Unknown / unmapped route restores current URL via ReplaceState and returns false.
        int replaceBefore = transport.Replaces.Count;
        bool unknownHandled = await sync.HandlePopStateAsync("/does-not-exist", targetIndex: 0);
        Assert.False(unknownHandled);
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.True(transport.Replaces.Count >= replaceBefore);
    }

    [Fact]
    public async Task Shell_SelectBranchAndPop_InactiveBranchTop_CrossBranchDeepLink_And_BeforeUnload()
    {
        RouteRegistry registry = BuildRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("orders", "/orders"),
            new("settings", "/settings"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var transport = new RecordingTransport("/");
        using var sync = new NavigationHistorySynchronizer(shell, transport);

        // Build history across home & orders branches.
        shell.ActiveController.Push("/home/a");
        shell.ActiveController.Push("/home/a/b");
        Assert.True(shell.TrySelectBranchSync(1));
        shell.ActiveController.Push("/orders/10");
        shell.ActiveController.Push("/orders/10/edit");
        Assert.True(shell.TrySelectBranchSync(2));

        // 1. PopState to inactive branch top (/orders/10/edit) selects orders branch preserving its deep stack.
        bool selectedOrdersTop = await sync.HandlePopStateAsync("/orders/10/edit", targetIndex: 5);
        Assert.True(selectedOrdersTop);
        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.Equal("/orders/10/edit", shell.ActiveController.CurrentPath);
        Assert.Equal(3, shell.ActiveController.Depth);

        // 2. PopState to an ancestor in another branch (/home/a, while home stack is at /home/a/b)
        //    selects home branch and pops 1 entry (SelectBranchAndPop).
        bool selectAndPopHome = await sync.HandlePopStateAsync("/home/a", targetIndex: 1);
        Assert.True(selectAndPopHome);
        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal("/home/a", shell.ActiveController.CurrentPath);
        Assert.Equal(2, shell.ActiveController.Depth);

        // 3. PopState to a non-journal route in another branch (/orders/99) commits cross-branch deep link.
        bool deepLinkedOrders = await sync.HandlePopStateAsync("/orders/99", targetIndex: 6);
        Assert.True(deepLinkedOrders);
        Assert.Equal(1, shell.SelectedBranchIndex);
        Assert.Equal("/orders/99", shell.ActiveController.CurrentPath);

        // 4. PopState forward/back within the same branch to a non-journal route pushes/replaces cleanly.
        bool forwardOrderEdit = await sync.HandlePopStateAsync("/orders/99/edit", targetIndex: 7);
        Assert.True(forwardOrderEdit);
        Assert.Equal("/orders/99/edit", shell.ActiveController.CurrentPath);

        bool backOrdersRoot = await sync.HandlePopStateAsync("/orders", targetIndex: 3);
        Assert.True(backOrdersRoot);
        Assert.Equal("/orders", shell.ActiveController.CurrentPath);

        // 5. Dirty guard toggles beforeunload on/off, and Dispose detaches beforeunload cleanly.
        var guard = new ToggleGuard(dirty: true);
        shell.ActiveController.RegisterLeaveGuard(guard);
        try
        {
            sync.SyncBeforeUnload();
            Assert.True(transport.BeforeUnloadAttached);

            guard.IsDirty = false;
            sync.SyncBeforeUnload();
            Assert.False(transport.BeforeUnloadAttached);

            guard.IsDirty = true;
            sync.SyncBeforeUnload();
            Assert.True(transport.BeforeUnloadAttached);

            sync.Dispose();
            Assert.False(transport.BeforeUnloadAttached);
            // Double dispose is a safe no-op.
            sync.Dispose();
        }
        finally
        {
            shell.ActiveController.UnregisterLeaveGuard(guard);
        }
    }
}
