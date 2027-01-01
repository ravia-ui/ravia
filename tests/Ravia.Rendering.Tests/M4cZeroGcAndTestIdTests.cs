using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4cZeroGcAndTestIdTests
{
    private sealed class MemoizedChild : RaviaComponent
    {
        public string? ChildTestId { get; set; } = "memo-child";

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style box = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint idx = b.OpenBox(in box, selfId.Value, 10u, InteractionFlags.Clickable, 1);
            b.SetTestId(idx, selfId.Value, 10u, ChildTestId);
            Style txt = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in txt, "Memoized"u8);
            b.CloseBox();
        }
    }

    private sealed class ZeroGcHarnessRoot : RaviaComponent
    {
        public bool ShowExtra { get; set; }
        public string? RootTestId { get; set; } = "root-card";
        public string? DynamicChildTestId { get; set; } = "memo-child";
        public int TickCounter { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootIdx = b.OpenBox(in root, selfId.Value, 1u);
            b.SetTestId(rootIdx, selfId.Value, 1u, RootTestId);

            if (ShowExtra)
            {
                Style extra = Style.Default with
                {
                    Width = Dimension.Px(100f),
                    Height = Dimension.Px(20f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                uint exIdx = b.Box(in extra, selfId.Value, 2u);
                b.SetTestId(exIdx, selfId.Value, 2u, "extra-banner");
            }

            if (!b.TryGetChild(selfId, 1u, 0u, out MemoizedChild? child, out ComponentId childId))
            {
                child = new MemoizedChild();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            bool changed = !string.Equals(child.ChildTestId, DynamicChildTestId, StringComparison.Ordinal);
            child.ChildTestId = DynamicChildTestId;
            b.RenderChild(child, childId, paramsChanged: changed);

            Style label = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in label, $"Ticks: {TickCounter}");

            b.CloseBox();
        }
    }

    [Fact]
    public async Task TestId_SupportsMemoizationRebasingClearingAndPruning_WithZeroGc()
    {
        using RaviaTestHost<ZeroGcHarnessRoot> host = RaviaTestHost.Create(new ZeroGcHarnessRoot());

        UiElementRef? memo = await host.FindByKeyAsync("memo-child");
        Assert.NotNull(memo);
        Assert.True(host.ComponentHost.AccessibilityMetadata.TryGetTestIdForNode(memo.NodeIndex, out string? foundId));
        Assert.Equal("memo-child", foundId);
        Assert.True(host.ComponentHost.AccessibilityMetadata.TryGetNodeMetadata(memo.NodeIndex, out NodeMetadataSnapshot meta));
        Assert.Equal("memo-child", meta.TestId);

        // Insert sibling before memoized child -> triggers arena node index rebasing without re-rendering MemoizedChild.
        host.Root.ShowExtra = true;
        host.Root.NotifyChanged();
        _ = host.Pump();

        UiElementRef? extra = await host.FindByKeyAsync("extra-banner");
        UiElementRef? memoAfterRebase = await host.FindByKeyAsync("memo-child");
        Assert.NotNull(extra);
        Assert.NotNull(memoAfterRebase);
        Assert.NotEqual(memo.NodeIndex, memoAfterRebase.NodeIndex);

        // Clearing TestId removes lookup cleanly (slot.TestId is null -> TryGetTestIdForNode returns false).
        host.Root.RootTestId = null;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.Null(await host.FindByKeyAsync("root-card"));

        // Removing extra banner prunes unvisited TestId slot cleanly.
        host.Root.ShowExtra = false;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.Null(await host.FindByKeyAsync("extra-banner"));

        // Steady-state layout-only 0 B GC gate + 0 idle renders gate.
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 30, label: "LayoutOnlyTestId");
        host.AssertIdleZeroRenders(idleChecks: 5);
    }

    [Fact]
    public async Task SteadyStateZeroGc_PassesOnGpuEnabledAndPostResizePaths_AndDetectsAllocations()
    {
        using RaviaTestHost<ZeroGcHarnessRoot> host = RaviaTestHost.Create(
            new ZeroGcHarnessRoot(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            });

        // Steady-state GPU frames with unmanaged readback slab allocate 0 B.
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "GpuEnabled");

        // Resize viewport -> recreates RaviaHeadlessRenderer & readback slab -> still 0 B GC afterwards!
        await host.SetViewportAsync(400f, 240f, dpiScale: 2f);
        RgbaImage shot = await host.CaptureScreenshotAsync();
        Assert.Equal(800, shot.Width);
        Assert.Equal(480, shot.Height);

        // Force collection of the prior disposed RaviaHeadlessRenderer so RaviaGpuContext._primaryRenderer
        // weak-handle reuse is deterministically verified to allocate 0 B even on the very next frame!
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        host.AssertSteadyStateZeroGc(warmupFrames: 0, measuredFrames: 15, label: "PostResizeGpu");

        // Custom zero-GC actions pass for StepFrame(), Pump(), AdvanceTime(), and O(1) SetTheme() directly!
        host.AssertZeroGc(static h =>
        {
            var typed = (RaviaTestHost<ZeroGcHarnessRoot>)h;
            typed.Root.TickCounter++;
            typed.Root.NotifyChanged();
            _ = typed.StepFrame();
            _ = typed.Pump();
            _ = typed.AdvanceTime(0.016f);
            ThemePalette palette = (typed.Root.TickCounter & 1) == 0 ? ThemePalettes.Dark : ThemePalettes.Light;
            _ = typed.SetTheme(in palette);
        }, warmupFrames: 3, measuredFrames: 20, label: "HostSyncHelpersZeroGc");

        // Intentional managed allocation MUST fail AssertZeroGc with RaviaAssertionException.
        var ex = Assert.Throws<RaviaAssertionException>(() =>
            host.AssertZeroGc(static _ => { GC.KeepAlive(new byte[64]); }, warmupFrames: 1, measuredFrames: 5, label: "AllocatingLoop"));
        Assert.Contains("AllocatingLoop", ex.Message, StringComparison.Ordinal);
        Assert.Contains("expected 0 B", ex.Message, StringComparison.Ordinal);

        // Static ZeroGcAssert helpers work standalone.
        long measured = ZeroGcAssert.MeasureAllocatedBytes(static () => GC.KeepAlive(new byte[128]));
        Assert.True(measured >= 128);
        ZeroGcAssert.AssertZeroAllocations(static () => { _ = MathF.Sin(0.5f); }, warmupIterations: 2, measuredIterations: 10);
        Assert.Throws<RaviaAssertionException>(() =>
            ZeroGcAssert.AssertZeroAllocations(static () => GC.KeepAlive(new byte[64]), warmupIterations: 1, measuredIterations: 3));
    }
}
