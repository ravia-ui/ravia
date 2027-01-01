using Ravia.Navigation;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCW4NavLinkAndUniversalLinksTests</c> cases, used by more than one suite.</summary>
internal static class LaneCW4NavLinkAndUniversalLinksTestsSupport
{
    // ───────────────────────────── Helpers & Test Scenes ─────────────────────────────
    internal static RouteRegistry CreateTestRegistry() =>
        new RouteRegistry()
            .Map("/", static () => new StubRoutePage("Home"), new RouteOptions(BranchId: "home"))
            .Map("/home/item/{id}", static p => new StubRoutePage($"Item {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/", BranchId: "home"))
            .Map("/notes", static () => new StubRoutePage("Notes"), new RouteOptions(BranchId: "notes"))
            .Map("/notes/{id}", static p => new StubRoutePage($"Note {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/notes", BranchId: "notes"))
            .Map("/notes-archive", static () => new StubRoutePage("Notes Archive"), new RouteOptions(BranchId: "notes"))
            .Map("/settings", static () => new StubRoutePage("Settings"), new RouteOptions(BranchId: "settings"));

    internal sealed class StubRoutePage(string title) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style box = Style.Default with { Padding = Edges.All(16f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in box);
            Style text = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in text, $"{title}");
            b.CloseBox();
        }
    }

    internal sealed class DeferredLeaveGuard : ICanDeactivate
    {
        private readonly Lock _sync = new();
        private TaskCompletionSource<bool>? _tcs;
        private int _waitTarget;
        private TaskCompletionSource<bool>? _waiter;

        public int InvocationCount { get; private set; }

        public bool CanDeactivateNow => false;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            TaskCompletionSource<bool> tcs;
            TaskCompletionSource<bool>? toRelease = null;
            lock (_sync)
            {
                InvocationCount++;
                tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _tcs = tcs;
                if (_waiter is not null && InvocationCount >= _waitTarget)
                {
                    toRelease = _waiter;
                    _waiter = null;
                }
            }

            toRelease?.TrySetResult(true);
            return new ValueTask<bool>(tcs.Task);
        }

        public Task WaitForInvocationAsync(int targetCount)
        {
            lock (_sync)
            {
                if (InvocationCount >= targetCount)
                {
                    return Task.CompletedTask;
                }

                _waitTarget = targetCount;
                _waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                return _waiter.Task;
            }
        }

        public void CompleteCurrent(bool allow)
        {
            TaskCompletionSource<bool>? current;
            lock (_sync)
            {
                current = _tcs;
            }

            current?.TrySetResult(allow);
        }
    }
}
