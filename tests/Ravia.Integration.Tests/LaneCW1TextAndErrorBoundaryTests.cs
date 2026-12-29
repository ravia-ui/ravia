using Ravia.Cli;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW1TextAndErrorBoundaryTests
{

    [Fact]
    public async Task ErrorBoundary_Nested_DefaultTouchRetry_SyncRecoverGuard_AndM6d1ShowcaseLint()
    {
        // 1. Nested ErrorBoundaries under InputModality.Touch: inner default fallback passes VisualLinter (44x44 pt) and recovers via Retry click.
        var nested = new NestedErrorBoundaryHarness { InnerShouldThrow = true };
        using (RaviaTestHost<NestedErrorBoundaryHarness> host = RaviaTestHost.Create(
            nested,
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            }))
        {
            Assert.Equal(0, nested.OuterErrorCount);
            Assert.Equal(1, nested.InnerErrorCount);
            host.AssertNoVisualIssues();

            await host.SetThemeAsync(RaviaThemeMode.Light);
            host.AssertNoVisualIssues();
            Assert.Equal(1, nested.InnerErrorCount); // OnError must NOT re-fire on theme/steady-state frames!

            // Clear fault and click the default "Retry" button.
            nested.InnerShouldThrow = false;
            UiElementRef? retryBtn = await host.FindByRoleAsync(AccessibilityRole.Button, "Retry");
            Assert.NotNull(retryBtn);
            await host.TapAsync(retryBtn!);
            Assert.NotNull(await host.FindByKeyAsync("inner-healthy-text"));
            host.AssertNoVisualIssues();
        }

        // 2. Synchronous OnError -> Recover() infinite-loop guard trips MaximumErrorCount and rethrows deterministically,
        //    while a 1-shot synchronous OnError -> Recover() succeeds in-frame and leaves HasDirtyComponents == false!
        var infiniteRecover = new SyncRecoverLoopHarness { MaximumErrorCount = 3 };
        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            using RaviaTestHost<SyncRecoverLoopHarness> _ = RaviaTestHost.Create(infiniteRecover);
        });
        Assert.Contains("Sync loop fault", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, infiniteRecover.OnErrorCalls);

        var oneShotRecover = new SyncRecoverLoopHarness { MaximumErrorCount = 3, MaxFailuresBeforeSuccess = 1 };
        using (RaviaTestHost<SyncRecoverLoopHarness> oneShotHost = RaviaTestHost.Create(oneShotRecover))
        {
            Assert.Equal(1, oneShotRecover.OnErrorCalls);
            Assert.False(oneShotHost.ComponentHost.HasDirtyComponents);
        }

        // 3. Programmatic HandleException via cascaded ErrorBoundary (including >256-byte ZWJ-straddling exception message clamping).
        var cascaded = new CascadedHandleExceptionHarness();
        using (RaviaTestHost<CascadedHandleExceptionHarness> host = RaviaTestHost.Create(cascaded))
        {
            Assert.NotNull(cascaded.CapturedBoundary);
            string longZwjMsg = new string('E', 245) + "e" + new string('\u0301', 40) + "TAIL"; // >32-char combining cluster straddling 256-byte cap!
            cascaded.CapturedBoundary!.HandleException(new InvalidOperationException(longZwjMsg));
            _ = host.StepFrame();
            Assert.True(cascaded.CapturedBoundary.HasError);
            UiElementRef? clampedMsgNode = await host.FindByTextAsync(new string('E', 245));
            Assert.NotNull(clampedMsgNode);
            cascaded.CapturedBoundary.Recover();
            _ = host.StepFrame();
            Assert.False(cascaded.CapturedBoundary.HasError);
        }

        // 3b. Standalone FrameBuilder (ComponentHost == null) repairs FrameArena checkpoint cleanly when ChildContent throws.
        VerifyStandaloneArenaRollback();

        // 4. End-to-end M6d1TextAndError preview in Ravia.Samples.M4b (phone/tablet/desktop x light/dark, --fail-on-lint).
        string m4bDll = BuiltFixtures.Get("M4b").AssemblyPath;
        string tempOut = Path.Combine(Path.GetTempPath(), "ravia-m6d1-preview-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitCode = await RaviaCliApp.RunAsync(
                ["preview", "--assembly", m4bDll, "--filter", "M6d1TextAndError", "--out", tempOut, "--fail-on-lint"],
                stdout,
                stderr);
            Assert.True(exitCode == 0, $"M6d1TextAndError preview failed lint (exit {exitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.Contains("Rendered 6 preview artifact(s)", stdout.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempOut))
            {
                Directory.Delete(tempOut, recursive: true);
            }
        }
    }

    private static void VerifyStandaloneArenaRollback()
    {
        using var standaloneArena = new FrameArena();
        var standaloneEb = new ErrorBoundary();
        var standaloneId = new ComponentId(1, 1);
        standaloneEb.ChildContent = new RenderFragment(standaloneEb, standaloneId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
        {
            Style leaked = Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) };
            VisualEffect fx = VisualEffect.Identity with { Opacity = 0.5f };
            fb.AttachVisualEffect(ref leaked, in fx);
            _ = fb.OpenBox(in leaked, ownerId.Value, 77u);
            throw new InvalidOperationException("Standalone arena fault");
        });

        FrameBuilder builder = standaloneArena.BeginFrame(400f, 300f, 1f);
        Style rootBox = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
        _ = builder.OpenBox(in rootBox, 99u, 1u);
        builder.RenderOwned(standaloneEb, standaloneId);
        builder.CloseBox();

        Assert.True(standaloneEb.HasError);
        Assert.IsType<InvalidOperationException>(standaloneEb.CurrentException);
        Assert.Equal("Standalone arena fault", standaloneEb.CurrentException!.Message);
        Assert.Equal(1u, standaloneArena.ActiveNodes[0].ChildCount);
        Assert.Equal(1u, standaloneArena.ActiveNodes[1].ChildCount);
    }

    private sealed class NestedErrorBoundaryHarness : RaviaComponent
    {
        public bool InnerShouldThrow { get; set; }
        public int OuterErrorCount { get; private set; }
        public int InnerErrorCount { get; private set; }
        private int _tick;

        public void ForceTick()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? outer, out ComponentId outerId))
            {
                outer = new ErrorBoundary();
                outerId = b.MountChild(selfId, 1u, 1u, outer);
            }

            outer.OnError = new RaviaCallback<Exception>(this, static (owner, _) => ((NestedErrorBoundaryHarness)owner).OuterErrorCount++);
            outer.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (NestedErrorBoundaryHarness)owner;
                if (!fb.TryGetChild(ownerId, 2u, 2u, out ErrorBoundary? inner, out ComponentId innerId))
                {
                    inner = new ErrorBoundary();
                    innerId = fb.MountChild(ownerId, 2u, 2u, inner);
                }

                inner.OnError = new RaviaCallback<Exception>(self, static (o, _) => ((NestedErrorBoundaryHarness)o).InnerErrorCount++);
                inner.ChildContent = new RenderFragment(self, ownerId, static (object o, scoped ref FrameBuilder ib, ComponentId innerOwner, uint _) =>
                {
                    var s = (NestedErrorBoundaryHarness)o;
                    if (s.InnerShouldThrow)
                    {
                        throw new InvalidOperationException("Inner widget fault");
                    }

                    Style ok = Style.Default with
                    {
                        FontSize = 14f,
                        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    };
                    uint idx = ib.Text(in ok, $"Inner healthy #{s._tick}", innerOwner.Value, 10u);
                    ib.SetTestId(idx, innerOwner.Value, 10u, "inner-healthy-text");
                });

                fb.RenderChild(inner, innerId, paramsChanged: true);
            });

            b.RenderChild(outer, outerId, paramsChanged: true);
            b.CloseBox();
        }
    }

    private sealed class SyncRecoverLoopHarness : RaviaComponent
    {
        public int MaximumErrorCount { get; set; } = 3;
        public int MaxFailuresBeforeSuccess { get; set; } = int.MaxValue;
        public int OnErrorCalls { get; private set; }
        private int _attempts;
        private ErrorBoundary? _eb;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 1u, 1u, eb);
            }

            _eb = eb;
            eb.MaximumErrorCount = MaximumErrorCount;
            eb.OnError = new RaviaCallback<Exception>(this, static (owner, _) =>
            {
                var self = (SyncRecoverLoopHarness)owner;
                self.OnErrorCalls++;
                self._eb?.Recover();
            });
            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (SyncRecoverLoopHarness)owner;
                self._attempts++;
                if (self._attempts <= self.MaxFailuresBeforeSuccess)
                {
                    throw new InvalidOperationException("Sync loop fault");
                }

                _ = fb.Text(Style.Default with { FontSize = 13f }, "Recovered synchronously"u8, ownerId.Value, 9u);
            });

            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }

    private sealed class CascadedHandleExceptionHarness : RaviaComponent
    {
        public ErrorBoundary? CapturedBoundary { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 1u, 1u, eb);
            }

            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                if (fb.TryReadCascadingValue(name: null, out ErrorBoundary? cascaded))
                {
                    ((CascadedHandleExceptionHarness)owner).CapturedBoundary = cascaded;
                }

                _ = fb.Text(Style.Default with { FontSize = 14f }, "Cascaded child"u8, ownerId.Value, 5u);
            });

            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }
}
