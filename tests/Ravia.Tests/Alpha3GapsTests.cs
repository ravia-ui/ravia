using System.Xml.Linq;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Alpha3GapsTests
{
    // ── Must-Fail #1 (G11): Custom font retains family across weights 300..800 ────────────────

    [Fact]
    public void CustomFont_RetainsFamilyAcrossNon400Weights_InRaviaGpuContext()
    {
        string repoRoot = LocateRepoRoot();
        string fontPath = Path.Combine(repoRoot, "samples", "Ravia.Samples.M4b", "assets", "fonts", "RaviaDisplay.ttf");
        Assert.True(File.Exists(fontPath), $"Missing test font: {fontPath}");

        using var gpu = new RaviaGpuContext();
        gpu.SyncRegisteredFontsIfNeeded();
        int failedBefore = gpu.FailedFontSyncCount;

        const string family = "Alpha3TestCustomFont";
        Assert.True(RaviaFontRegistry.RegisterFile(family, fontPath));
        ushort familyId = RaviaFontRegistry.TryGetId(family);
        Assert.NotEqual((ushort)0, familyId);

        gpu.SyncRegisteredFontsIfNeeded();
        Assert.Equal(failedBefore, gpu.FailedFontSyncCount);

        // Compare measured widths of the custom font against system sans across weights 300..800.
        // Before G11, weights != 400 collapsed custom fonts back to system sans widths.
        static float MeasureWidth(RaviaGpuContext ctx, ushort fid, ushort weight)
        {
            using var arena = new FrameArena();
            FrameBuilder b = arena.BeginFrame(800f, 200f, 2f);
            Style root = Style.Default with { Direction = FlexDirection.Column, AlignItems = AlignItems.FlexStart };
            _ = b.OpenCol(in root, 1u, 1u);
            Style textStyle = Style.Default with
            {
                FontSize = 36f,
                FontWeight = weight,
                Flags = StyleFlags.TextNoWrap,
            };
            NodeExt ext = new() { FontFamilyId = fid };
            uint idx = b.Text(in textStyle, in ext, "Preferences 2025"u8, 1u, 2u);
            b.CloseCol();
            ctx.ComputeLayout(arena);
            return arena.ActiveLayoutBoxes[(int)idx].Width;
        }

        float customW400 = MeasureWidth(gpu, familyId, 400);
        float customW700 = MeasureWidth(gpu, familyId, 700);
        Assert.True(customW400 > 10f);
        Assert.True(customW700 > 10f);

        // When host has a distinct OS sans font, custom font at 500/600/700 must remain distinct from OS sans.
        float sysW400 = MeasureWidth(gpu, 0, 400);
        if (MathF.Abs(customW400 - sysW400) > 2f)
        {
            foreach (ushort weight in new ushort[] { 300, 500, 600, 700, 800 })
            {
                float customW = MeasureWidth(gpu, familyId, weight);
                float sysW = MeasureWidth(gpu, 0, weight);
                Assert.True(
                    MathF.Abs(customW - sysW) > 2f,
                    $"Weight {weight} collapsed custom font width ({customW}) to system sans ({sysW}).");
            }
        }

        // Variable TTF (OS/2 weight=400, fvar wght) must retain family AND widen from w=400 -> w=700.
        const string macVariableFont = "/System/Library/Fonts/NewYork.ttf";
        if (File.Exists(macVariableFont))
        {
            const string varFamily = "Alpha3TestVariableFont";
            Assert.True(RaviaFontRegistry.RegisterFile(varFamily, macVariableFont));
            ushort varId = RaviaFontRegistry.TryGetId(varFamily);
            Assert.NotEqual((ushort)0, varId);
            gpu.SyncRegisteredFontsIfNeeded();

            float varW400 = MeasureWidth(gpu, varId, 400);
            float varW700 = MeasureWidth(gpu, varId, 700);
            Assert.True(
                varW700 > varW400,
                $"Expected variable TTF width(700)={varW700} > width(400)={varW400}.");
            Assert.True(
                MathF.Abs(varW700 - MeasureWidth(gpu, 0, 700)) > 2f,
                "Variable TTF at weight 700 collapsed to system sans width.");
        }
    }

    // ── Must-Fail #2 (G12): Horizontal <Virtualize EnsureVisibleIndex> Frame-1, Growth & 0 B GC ─

    [Fact]
    public void HorizontalVirtualize_EnsureVisibleIndex_Frame1_Growth_ManualScroll_AxisGuard_ZeroGc()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 140);

        // 1. Frame-1 initial mount targeting off-viewport index 25.
        var root = new EnsureVisibleFilmstripComponent(itemCount: 100)
        {
            SelectedIndex = 25,
            MarginPx = 48f,
        };
        var scene = new ComponentScene<EnsureVisibleFilmstripComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 140f, 1f));

        FrameStepResult f1 = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, f1.Kind);
        AssertItemVisibleInHorizontalViewport(arena, root, targetIndex: 25, vpLeft: 0f, vpRight: 400f);

        // 2. Manual scroll away while SelectedIndex is unchanged must NOT snap back.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 10u, 0f, 0f, scene.Host);
        _ = loop.StepIfDirty();
        Assert.True(GetScrollX(scene.Host, scene.RootId, 10u) < 5f, "Manual scroll away must not snap back.");

        // 3. Bumping EnsureVisibleKey re-reveals the same SelectedIndex.
        root.EnsureVisibleKey++;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        AssertItemVisibleInHorizontalViewport(arena, root, targetIndex: 25, vpLeft: 0f, vpRight: 400f);

        // 4. Same-frame dynamic growth (0 -> 100) targeting index 95.
        root.ItemCount = 0;
        root.SelectedIndex = -1;
        root.TriggerDirty();
        _ = loop.StepIfDirty();

        root.ItemCount = 100;
        root.SelectedIndex = 95;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        AssertItemVisibleInHorizontalViewport(arena, root, targetIndex: 95, vpLeft: 0f, vpRight: 400f);

        // 5. Stepping forward & backward across off-viewport boundaries at 0 B steady-state GC.
        root.SelectedIndex = 0;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        AssertItemVisibleInHorizontalViewport(arena, root, targetIndex: 0, vpLeft: 0f, vpRight: 400f);

        // Warm one step so internal tables are fully sized before measuring steady-state GC.
        root.SelectedIndex = 1;
        root.TriggerDirty();
        _ = loop.StepIfDirty();

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int idx = 2; idx <= 25; idx++)
        {
            root.SelectedIndex = idx;
            root.TriggerDirty();
            _ = loop.StepIfDirty();
            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
        AssertItemVisibleInHorizontalViewport(arena, root, targetIndex: 25, vpLeft: 0f, vpRight: 400f);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // 6. Axis mismatch (Horizontal <Virtualize> inside Vertical <ScrollView>) must not spin settle loop.
        root.ScrollAxis = ScrollDirection.Vertical;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        root.SelectedIndex = 40;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.False(scene.HasPendingPostLayoutSettle);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
    }

    // ── Must-Fail #3 (G12): RaviaScrollController commands, non-zero offset math & 0 B GC ─────

    [Fact]
    public void ScrollController_AllCommands_NonZeroOffsetEnsureVisible_Detach_ZeroGc()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(400, 140);

        var scrollCtrl = new RaviaScrollController();
        // Pre-mount command queued before Frame 1 attach must apply on Frame 1 settle.
        scrollCtrl.ScrollTo(x: 320f);
        Assert.False(scrollCtrl.IsAttached);

        var root = new ControllerScrollComponent(scrollCtrl, itemCount: 30);
        var scene = new ComponentScene<ControllerScrollComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 140f, 1f));

        _ = loop.StepIfDirty();
        Assert.True(scrollCtrl.IsAttached);
        Assert.InRange(scrollCtrl.OffsetX, 319f, 321f);
        Assert.InRange(scrollCtrl.ViewportWidth, 399f, 401f);
        Assert.True(scrollCtrl.ContentWidth > 2_000f);
        Assert.True(scrollCtrl.MaxOffsetX > 1_600f);

        // ScrollBy & ScrollToEnd & ScrollToStart.
        scrollCtrl.ScrollBy(280f, 0f);
        _ = loop.StepIfDirty();
        Assert.InRange(scrollCtrl.OffsetX, 599f, 601f);

        // At non-zero OffsetX (~600), EnsureTestIdVisible for an off-viewport tile to the right (index 15 -> x ~= 15*108 = 1620)
        // must NOT double-subtract OffsetX; tile-15 must land inside [0, 400] with margin 24.
        scrollCtrl.EnsureTestIdVisible("tile-15", marginPx: 24f);
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        Assert.True(scrollCtrl.OffsetX > 1_200f, $"Expected OffsetX > 1200 after EnsureTestIdVisible(tile-15), got {scrollCtrl.OffsetX}.");
        LayoutBox tile15 = arena.ActiveLayoutBoxes[(int)root.NodeIndices[15]];
        Assert.True(tile15.X >= 0f && tile15.X + tile15.Width <= 400.5f, $"tile-15 out of viewport: X={tile15.X}, W={tile15.Width}");

        // EnsureKeyVisible from non-zero OffsetX (~1300) scrolling left to tile 3 (key = 1003).
        scrollCtrl.EnsureKeyVisible(1003u, marginPx: 16f);
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        LayoutBox tile3 = arena.ActiveLayoutBoxes[(int)root.NodeIndices[3]];
        Assert.True(tile3.X >= 15f && tile3.X + tile3.Width <= 400.5f, $"tile-3 out of viewport: X={tile3.X}, W={tile3.Width}");

        // EnsureRectVisible & ScrollToEnd & ScrollToStart.
        scrollCtrl.EnsureRectVisible(x: 2_000f, y: 0f, width: 100f, height: 80f, marginPx: 10f);
        _ = loop.StepIfDirty();
        Assert.True(scrollCtrl.OffsetX > 1_650f);

        scrollCtrl.ScrollToEnd();
        _ = loop.StepIfDirty();
        Assert.InRange(scrollCtrl.OffsetX, scrollCtrl.MaxOffsetX - 1f, scrollCtrl.MaxOffsetX + 1f);

        scrollCtrl.ScrollToStart();
        _ = loop.StepIfDirty();
        Assert.InRange(scrollCtrl.OffsetX, 0f, 0.5f);

        // Steady-state 0 B GC across controller operations.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            scrollCtrl.EnsureTestIdVisible("tile-15", marginPx: 24f);
            _ = loop.StepIfDirty();
            scrollCtrl.EnsureKeyVisible(1003u, marginPx: 16f);
            _ = loop.StepIfDirty();
        }, warmupIterations: 2, measuredIterations: 6, label: "Alpha3_ScrollControllerEnsureVisible");
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // Detach cleanly when scroll state table clears.
        scene.Host.ScrollStates.Clear();
        Assert.False(scrollCtrl.IsAttached);
    }

    [Fact]
    public void VerticalScrollController_AndVerticalVirtualizeEnsureVisible_EdgeCasesAndMetrics()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(300, 200);

        var ctrl = new RaviaScrollController();
        // No-op / invalid calls must be safely ignored.
        ctrl.ScrollTo(x: null, y: null);
        ctrl.EnsureTestIdVisible(string.Empty);
        ctrl.EnsureKeyVisible(0u);
        Assert.Equal(0f, ctrl.OffsetY);
        Assert.Equal(0f, ctrl.ViewportWidth);
        Assert.Equal(0f, ctrl.ViewportHeight);
        Assert.Equal(0f, ctrl.ContentWidth);
        Assert.Equal(0f, ctrl.ContentHeight);
        Assert.Equal(0f, ctrl.MaxOffsetY);

        var root = new VerticalControllerHarnessComponent(ctrl);
        var scene = new ComponentScene<VerticalControllerHarnessComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(300f, 200f, 1f));

        _ = loop.StepIfDirty();
        Assert.True(ctrl.IsAttached);
        Assert.True(ctrl.ViewportWidth > 200f);
        Assert.True(ctrl.ViewportHeight > 150f);
        Assert.True(ctrl.ContentWidth > 0f);
        Assert.True(ctrl.ContentHeight > 1_000f);
        Assert.True(ctrl.MaxOffsetY > 800f);

        // Vertical ScrollTo, ScrollBy, EnsureRectVisible, EnsureTestIdVisible, EnsureKeyVisible, ScrollToEnd/Start.
        ctrl.ScrollTo(y: 300f);
        _ = loop.StepIfDirty();
        Assert.InRange(ctrl.OffsetY, 299f, 301f);

        ctrl.ScrollBy(0f, 120f);
        _ = loop.StepIfDirty();
        Assert.InRange(ctrl.OffsetY, 419f, 421f);

        ctrl.EnsureRectVisible(0f, 1_100f, 280f, 60f, marginPx: 12f);
        _ = loop.StepIfDirty();
        Assert.True(ctrl.OffsetY > 950f);

        ctrl.EnsureTestIdVisible("row-18", marginPx: 10f);
        _ = loop.StepIfDirty();
        Assert.True(ctrl.OffsetY > 1_200f);

        ctrl.EnsureKeyVisible(2002u, marginPx: 10f);
        _ = loop.StepIfDirty();
        Assert.True(ctrl.OffsetY < 200f);

        // Missing TestId and missing key must be silent no-ops, AND still clamp offset if content shrank on the same frame.
        ctrl.ScrollToEnd();
        _ = loop.StepIfDirty();
        float maxBeforeShrink = ctrl.MaxOffsetY;
        Assert.True(ctrl.OffsetY > 500f);

        root.FirstRowCount = 4;
        ctrl.EnsureTestIdVisible("does-not-exist", marginPx: 10f);
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(ctrl.MaxOffsetY < maxBeforeShrink);
        Assert.InRange(ctrl.OffsetY, 0f, ctrl.MaxOffsetY + 0.5f);

        root.FirstRowCount = 20;
        root.TriggerDirty();
        _ = loop.StepIfDirty();

        float beforeMiss = ctrl.OffsetY;
        ctrl.EnsureKeyVisible(999_999u, marginPx: 10f);
        _ = loop.StepIfDirty();
        Assert.Equal(beforeMiss, ctrl.OffsetY);

        // Execute non-zero ScrollTo(y: 300f) on first scroll view, then rebind controller to second scroll view:
        // consumed command must NOT replay onto second scroll view (which must remain at offset 0).
        ctrl.ScrollTo(y: 300f);
        _ = loop.StepIfDirty();
        Assert.InRange(ctrl.OffsetY, 299f, 301f);

        root.AttachToSecond = true;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.True(ctrl.IsAttached);
        Assert.InRange(ctrl.OffsetY, 0f, 0.5f);

        // Detach controller via null.
        root.DetachAll = true;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        Assert.False(ctrl.IsAttached);

        // Vertical <Virtualize EnsureVisibleIndex> jump and settle.
        root.VirtualSelectedIndex = 24;
        root.TriggerDirty();
        _ = loop.StepIfDirty();
        if (loop.IsDirty)
        {
            _ = loop.StepIfDirty();
        }

        Assert.True(
            root.LastVirtualWindow.StartIndex <= 24 && root.LastVirtualWindow.EndIndex > 24,
            $"Expected index 24 inside vertical window [{root.LastVirtualWindow.StartIndex}, {root.LastVirtualWindow.EndIndex}).");
    }

    // ── Must-Fail #5 (G13): <Switch> custom geometry, colors, off-border & 0 B GC ─────────────

    [Fact]
    public void Switch_CustomTrackSizeColorsBorder_AndNarrowClamp_ZeroOverflow_ZeroGc()
    {
        using RaviaTestHost<SwitchStyleHarnessComponent> host = RaviaTestHost.Create(
            new SwitchStyleHarnessComponent(),
            new RaviaTestHostOptions { LogicalWidth = 320f, LogicalHeight = 160f });
        _ = host.Pump();

        static (Style Track, LayoutBox Box, Style Thumb) FindSwitchNodes(FrameArena arena)
        {
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 0x5357_5443u && nodes[i].FirstChildIndex != ElementNode.NoneIndex)
                {
                    uint trackIdx = nodes[i].FirstChildIndex;
                    uint thumbIdx = nodes[(int)trackIdx].FirstChildIndex;
                    if (thumbIdx != ElementNode.NoneIndex)
                    {
                        return (nodes[(int)trackIdx].Style, boxes[(int)trackIdx], nodes[(int)thumbIdx].Style);
                    }
                }
            }

            throw new InvalidOperationException("Switch track node not found.");
        }

        // Off state: 44x26 track, TrackOffColor, 1px TrackOffBorderColor, custom ThumbColor.
        (Style offTrack, LayoutBox offBox, Style offThumb) = FindSwitchNodes(host.Arena);
        Assert.InRange(offBox.Width, 43.5f, 44.5f);
        Assert.InRange(offBox.Height, 25.5f, 26.5f);
        Assert.Equal(1f, offTrack.BorderWidth);
        Assert.Equal(ColorToken.FromHexRgba(0x18171B29u), offTrack.Background);
        Assert.Equal(ColorToken.FromHexRgba(0x18171B80u), offTrack.BorderColor);
        Assert.Equal(ColorToken.FromHexRgba(0xFFFFFFFFu), offThumb.Background);
        host.AssertNoVisualIssues();

        // On state: switches to TrackOnColor without off-border once transition settles.
        host.Root.Toggle();
        _ = host.Pump();
        _ = host.AdvanceTime(0.5f);
        (Style onTrack, LayoutBox onBox, _) = FindSwitchNodes(host.Arena);
        Assert.InRange(onBox.Width, 43.5f, 44.5f);
        Assert.InRange(onBox.Height, 25.5f, 26.5f);
        Assert.Equal(ColorToken.FromHexRgba(0x18171BFFu), onTrack.Background);
        Assert.Equal(0f, onTrack.BorderWidth);
        host.AssertNoVisualIssues();

        // Narrow clamp: TrackWidth=20 < TrackHeight=36 must clamp track width to 36 without ChildOverflow.
        host.Root.NarrowClampTest = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        (_, LayoutBox clampedBox, _) = FindSwitchNodes(host.Arena);
        Assert.InRange(clampedBox.Width, 35.5f, 36.5f);
        Assert.InRange(clampedBox.Height, 35.5f, 36.5f);
        host.AssertNoVisualIssues();

        // Steady-state 0 B GC check after animation settles.
        _ = host.AdvanceTime(1.0f);
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.Root.NotifyChanged();
            _ = host.Pump();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    // ── Must-Fail #6 (G13): <SegmentedControl> pill radius, border-0, compact height & 0 B GC ─

    [Fact]
    public void SegmentedControl_PillRadius_BorderZero_CompactHeight_CustomColors_ZeroGc()
    {
        using RaviaTestHost<SegmentedStyleHarnessComponent> host = RaviaTestHost.Create(
            new SegmentedStyleHarnessComponent(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 400f,
                LogicalHeight = 160f,
                InitialPalette = ThemePalettes.Light,
            });
        _ = host.Pump();

        // Find sliding pill box inside track and verify rounded-full (999f) radius propagated.
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        bool foundPillThumb = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            Style s = nodes[i].Style;
            if (s.Position == PositionMode.Absolute &&
                s.BorderRadius.TopLeft >= 999f &&
                s.Background == ColorToken.FromHexRgba(0xFFFFFFFFu))
            {
                foundPillThumb = true;
                break;
            }
        }

        Assert.True(foundPillThumb, "Expected sliding pill thumb to inherit rounded-full (999f) radius and custom ThumbColor.");
        host.AssertNoVisualIssues();

        // Compact height (26 pt via Height alone, without explicit MinHeight) must render <= 26.5 pt and not overflow.
        host.Root.CompactHeight = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        LayoutBox compactTrackBox = default;
        ReadOnlySpan<ElementNode> compactNodes = host.Arena.ActiveNodes;
        for (int i = 0; i < compactNodes.Length; i++)
        {
            if (compactNodes[i].StableKey == 0x5345_4754u)
            {
                compactTrackBox = host.Arena.ActiveLayoutBoxes[i];
                break;
            }
        }

        Assert.InRange(compactTrackBox.Height, 25.5f, 26.5f);
        host.AssertNoVisualIssues();

        // Steady-state 0 B GC check.
        _ = host.AdvanceTime(1.0f);
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.Root.NotifyChanged();
            _ = host.Pump();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    // ── Must-Fail #7 (G9): Default macOS Application menu spec ────────────────────────────────

    [Fact]
    public void MacOsMenuBar_BuildDefaultAppMenuSpec_ProducesStandardItemsAndFallbackTitle()
    {
        MacOsDefaultAppMenuItemSpec[] items = MacOsMenuBar.BuildDefaultAppMenuSpec("Perfect Timeline");
        Assert.Equal(5, items.Length);
        Assert.Equal("Hide Perfect Timeline", items[0].Title);
        Assert.Equal("hide:", items[0].SelectorName);
        Assert.Equal("h", items[0].KeyEquivalent);
        Assert.Equal(MacOsMenuBuilder.NsEventModifierFlagCommand, items[0].ModifierMask);

        Assert.Equal("Hide Others", items[1].Title);
        Assert.Equal("hideOtherApplications:", items[1].SelectorName);
        Assert.Equal(
            MacOsMenuBuilder.NsEventModifierFlagCommand | MacOsMenuBuilder.NsEventModifierFlagOption,
            items[1].ModifierMask);

        Assert.Equal("Show All", items[2].Title);
        Assert.Equal("unhideAllApplications:", items[2].SelectorName);

        Assert.True(items[3].IsSeparator);

        Assert.Equal("Quit Perfect Timeline", items[4].Title);
        Assert.Equal("q", items[4].KeyEquivalent);
        Assert.True(items[4].IsQuitAction);

        MacOsDefaultAppMenuItemSpec[] fallback = MacOsMenuBar.BuildDefaultAppMenuSpec("   ");
        Assert.Equal("Hide Ravia App", fallback[0].Title);
        Assert.Equal("Quit Ravia App", fallback[4].Title);

        // SmokeCheckMode and populated pre-existing mainMenu must skip default menu installation,
        // while a nil mainMenu or an AppKit-synthesized empty Application submenu stub must install it.
        Assert.True(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 0, existingAppSubmenuItemCount: 0));
        Assert.True(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 1, existingAppSubmenuItemCount: 0));
        Assert.False(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: true, existingMainMenu: 0, existingAppSubmenuItemCount: 0));
        Assert.False(Ravia.Host.MacOS.MacOsWindowBackend.ShouldInstallDefaultAppMenu(
            smokeCheckMode: false, existingMainMenu: 1, existingAppSubmenuItemCount: 5));
    }

    // ── Must-Fail #8 (G10 & Release 0.1.0-alpha.3): Build scripts & version parity ────────────

    [Fact]
    public void Alpha3ReleaseSync_CargoDeployTargetAndVersionParity_MatchLockedPlan()
    {
        string repoRoot = LocateRepoRoot();

        string cargoScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh"));
        Assert.Contains("MACOSX_DEPLOYMENT_TARGET=\"${MACOSX_DEPLOYMENT_TARGET:-13.0}\"", cargoScript, StringComparison.Ordinal);

        string makefile = File.ReadAllText(Path.Combine(repoRoot, "Makefile"));
        Assert.Contains("MACOSX_DEPLOYMENT_TARGET ?= 13.0", makefile, StringComparison.Ordinal);

        string verifyScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh"));
        Assert.Contains("LC_DYLD_CHAINED_FIXUPS", verifyScript, StringComparison.Ordinal);

        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal("0.1.0-alpha.5", buildProps.Descendants("Version").First().Value.Trim());

        string appProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains("0.1.0-alpha.5", appProps, StringComparison.Ordinal);

        string publishWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));
        Assert.Contains("default: \"0.1.0-alpha.5\"", publishWorkflow, StringComparison.Ordinal);

        string[] templateFiles =
        [
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-app", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib", "RaviaComponentLib.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Abstractions", "RaviaNativePlugin.Abstractions.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Apple", "RaviaNativePlugin.Apple.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Android", "RaviaNativePlugin.Android.csproj"),
        ];
        foreach (string rel in templateFiles)
        {
            string text = File.ReadAllText(Path.Combine(repoRoot, rel));
            Assert.Contains("0.1.0-alpha.5", text, StringComparison.Ordinal);
        }
    }

    // ── Helpers & Test Components ─────────────────────────────────────────────────────────────

    private static float GetScrollX(ComponentHost host, ComponentId ownerId, uint stableKey)
    {
        _ = host.ScrollStates.TryGetMetrics(ownerId, stableKey, out float offX, out _, out _, out _, out _, out _);
        return offX;
    }

    private static void AssertItemVisibleInHorizontalViewport(
        FrameArena arena,
        EnsureVisibleFilmstripComponent root,
        int targetIndex,
        float vpLeft,
        float vpRight)
    {
        Assert.True(
            targetIndex >= root.LastWindow.StartIndex && targetIndex < root.LastWindow.EndIndex,
            $"Target index {targetIndex} not in virtualized window [{root.LastWindow.StartIndex}, {root.LastWindow.EndIndex}).");
        uint nodeIdx = root.RenderedItemNodeIndices[targetIndex];
        Assert.NotEqual(ElementNode.NoneIndex, nodeIdx);
        LayoutBox box = arena.ActiveLayoutBoxes[(int)nodeIdx];
        Assert.True(
            box.X >= vpLeft - 1f && box.X + box.Width <= vpRight + 1f,
            $"Target item {targetIndex} box [{box.X}, {box.X + box.Width}] outside viewport [{vpLeft}, {vpRight}].");
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx.");
    }

    private sealed class HeadlessTestRenderer(RaviaGpuContext gpu, RaviaHeadlessRenderer headless) : IFrameRenderer
    {
        private ThemePalette _palette = ThemePalettes.Light;

        public void Resize(uint physicalWidth, uint physicalHeight) =>
            headless.Resize(physicalWidth, physicalHeight);

        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            headless.RenderFrame(gpu, arena, in _palette);

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            cachedFrameGeneration = 1;
            return headless.RenderFrame(gpu, arena, in palette);
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class EnsureVisibleFilmstripComponent : RaviaComponent
    {
        public int ItemCount { get; set; }
        public int SelectedIndex { get; set; } = -1;
        public float MarginPx { get; set; } = 48f;
        public int EnsureVisibleKey { get; set; }
        public ScrollDirection ScrollAxis { get; set; } = ScrollDirection.Horizontal;
        public VirtualizeWindow LastWindow { get; private set; }
        public uint[] RenderedItemNodeIndices { get; } = new uint[256];

        public EnsureVisibleFilmstripComponent(int itemCount) => ItemCount = itemCount;

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Array.Fill(RenderedItemNodeIndices, ElementNode.NoneIndex);

            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapColumn = 8f,
            };
            _ = b.OpenScrollView(in scrollStyle, ScrollAxis, showScrollbar: true, selfId.Value, 10u);

            VirtualizeWindow win = b.BeginVirtualize(
                selfId.Value,
                20u,
                ItemCount,
                estimatedItemSize: 144f,
                overscan: 2,
                resetKey: 0,
                orientation: Orientation.Horizontal,
                ensureVisibleIndex: SelectedIndex,
                ensureVisibleMargin: MarginPx,
                ensureVisibleKey: EnsureVisibleKey);
            LastWindow = win;

            Style tileStyle = Style.Default with
            {
                Width = Dimension.Px(144f),
                Height = Dimension.Px(96f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                uint wrapIdx = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
                if ((uint)i < (uint)RenderedItemNodeIndices.Length)
                {
                    RenderedItemNodeIndices[i] = wrapIdx;
                }

                _ = b.Box(in tileStyle, selfId.Value, (uint)(1000 + i));
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in win);
            b.CloseScrollView();
        }
    }

    private sealed class ControllerScrollComponent : RaviaComponent
    {
        private readonly RaviaScrollController _controller;
        private readonly int _itemCount;
        private readonly string[] _testIds;

        public uint[] NodeIndices { get; }

        public ControllerScrollComponent(RaviaScrollController controller, int itemCount)
        {
            _controller = controller;
            _itemCount = itemCount;
            NodeIndices = new uint[itemCount];
            _testIds = new string[itemCount];
            for (int i = 0; i < itemCount; i++)
            {
                _testIds[i] = $"tile-{i}";
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapColumn = 8f,
            };
            _ = b.OpenScrollView(
                in scrollStyle,
                ScrollDirection.Horizontal,
                showScrollbar: true,
                selfId.Value,
                10u,
                InteractionFlags.Scrollable,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: _controller);

            Style tileStyle = Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(80f),
                FlexShrink = 0f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            for (int i = 0; i < _itemCount; i++)
            {
                uint key = (uint)(1000 + i);
                uint idx = b.Box(in tileStyle, selfId.Value, key);
                b.SetTestId(idx, selfId.Value, key, _testIds[i]);
                NodeIndices[i] = idx;
            }

            b.CloseScrollView();
        }
    }

    private sealed class SwitchStyleHarnessComponent : RaviaComponent
    {
        private bool _value;
        public bool NarrowClampTest { get; set; }

        public void Toggle()
        {
            _value = !_value;
            StateHasChanged();
        }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(16f, 16f, 16f, 16f),
                Background = ColorToken.FromHexRgba(0xFAF8F5FFu),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 1u, 0u, sw);
            }

            sw.Value = _value;
            sw.TrackWidth = NarrowClampTest ? 20f : 44f;
            sw.TrackHeight = NarrowClampTest ? 36f : 26f;
            sw.TrackOnColor = ColorToken.FromHexRgba(0x18171BFFu);
            sw.TrackOffColor = ColorToken.FromHexRgba(0x18171B29u);
            sw.TrackOffBorderColor = ColorToken.FromHexRgba(0x18171B80u);
            sw.ThumbColor = ColorToken.FromHexRgba(0xFFFFFFFFu);
            sw.AriaLabel = "Map tiles";
            b.RenderChild(sw, swId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class SegmentedStyleHarnessComponent : RaviaComponent
    {
        private static readonly SegmentOption[] OptionsList =
        [
            new("small", "Small"),
            new("auto", "Automatic"),
            new("feature", "Feature"),
        ];

        public bool CompactHeight { get; set; }
        public bool HideUnderDisplayNone { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(16f, 16f, 16f, 16f),
                Background = ColorToken.FromHexRgba(0xFAF8F5FFu),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);

            Style wrapperStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Flags = HideUnderDisplayNone ? StyleFlags.DisplayNone : StyleFlags.None,
            };
            _ = b.OpenBox(in wrapperStyle, selfId.Value, 2u);

            if (!b.TryGetChild(selfId, 1u, 0u, out SegmentedControl? seg, out ComponentId segId))
            {
                seg = new SegmentedControl();
                segId = b.MountChild(selfId, 1u, 0u, seg);
            }

            StyleOverride style = StyleOverride.Empty
                .WithBorderRadius(Corners.All(999f))
                .WithBorderWidth(0f)
                .WithBackground(ColorToken.FromHexRgba(0x18171B0Du));
            if (CompactHeight)
            {
                style = style.WithHeight(Dimension.Px(26f));
            }

            seg.Options = OptionsList;
            seg.SelectedValue = "auto";
            seg.Style = style;
            seg.ThumbColor = ColorToken.FromHexRgba(0xFFFFFFFFu);
            seg.ActiveTextColor = ColorToken.FromHexRgba(0x18171BFFu);
            seg.InactiveTextColor = ColorToken.FromHexRgba(0x4A4850FFu);
            b.RenderChild(seg, segId, paramsChanged: true);

            b.CloseBox();
            b.CloseCol();
        }
    }

    [Fact]
    public async Task G14_LayoutSettleWaiter_UnderDisplayNone_SettlesWithoutInfiniteDirtySpin()
    {
        var harness = new SegmentedStyleHarnessComponent();
        using RaviaTestHost host = RaviaTestHost.Create(
            harness,
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 200f });

        // 1. Visible mount settles normally.
        await host.WaitForSettledAsync();

        // 2. Occlude under DisplayMode.None (same as NavHost KeepInactiveRoutesMounted back-stack).
        harness.HideUnderDisplayNone = true;
        harness.NotifyChanged();
        await host.WaitForSettledAsync();
        host.AssertSteadyStateZeroGc(warmupFrames: 2, measuredFrames: 10, label: "G14_DisplayNone_Idle");

        // 3. Reveal again (NavHost Pop) settles cleanly with zero visual issues.
        harness.HideUnderDisplayNone = false;
        harness.NotifyChanged();
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues();
    }

    private sealed class VerticalControllerHarnessComponent(RaviaScrollController controller) : RaviaComponent
    {
        public bool AttachToSecond { get; set; }
        public bool DetachAll { get; set; }
        public int FirstRowCount { get; set; } = 20;
        public int VirtualSelectedIndex { get; set; } = -1;
        public VirtualizeWindow LastVirtualWindow { get; private set; }

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);

            RaviaScrollController? firstCtrl = DetachAll || AttachToSecond ? null : controller;
            RaviaScrollController? secondCtrl = !DetachAll && AttachToSecond ? controller : null;

            Style firstScroll = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
            };
            _ = b.OpenScrollView(
                in firstScroll,
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                stableKey: 40u,
                InteractionFlags.Scrollable,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: firstCtrl);

            Style rowStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(72f),
                FlexShrink = 0f,
            };
            for (int i = 0; i < FirstRowCount; i++)
            {
                uint key = (uint)(2000 + i);
                uint idx = b.Box(in rowStyle, selfId.Value, key);
                b.SetTestId(idx, selfId.Value, key, $"row-{i}");
            }

            b.CloseScrollView();

            Style secondScroll = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(40f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(
                in secondScroll,
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                stableKey: 41u,
                InteractionFlags.Scrollable,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: secondCtrl);

            VirtualizeWindow win = b.BeginVirtualize(
                selfId.Value,
                stableKey: 42u,
                itemCount: 40,
                estimatedItemSize: 40f,
                overscan: 2,
                resetKey: 0,
                orientation: Orientation.Vertical,
                ensureVisibleIndex: VirtualSelectedIndex,
                ensureVisibleMargin: 8f,
                ensureVisibleKey: 0);
            LastVirtualWindow = win;

            Style itemStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(40f),
                FlexShrink = 0f,
            };
            for (int i = win.StartIndex; i < win.EndIndex; i++)
            {
                _ = b.BeginVirtualizeItem(win.SlotIndex, i, win.Orientation);
                _ = b.Box(in itemStyle, selfId.Value, (uint)(3000 + i));
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in win);
            b.CloseScrollView();
            b.CloseCol();
        }
    }

    // ── G15: ScrollbarVisibility (Always / Auto / Never) ────────────────────────────────────

    [Fact]
    public void ScrollbarVisibility_AlwaysAutoNever_HoldFadeHoverAndZeroGcIdle()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 160);
        var scrollCtrl = new RaviaScrollController();
        var root = new ScrollbarVisibilityHarnessComponent(scrollCtrl) { Visibility = ScrollbarVisibility.Auto };
        var scene = new ComponentScene<ScrollbarVisibilityHarnessComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(320f, 160f, 1f));
        ComponentHost host = scene.Host;
        ComponentId rootId = scene.RootId;
        const uint scrollKey = 701u;

        void RenderAndLayout()
        {
            _ = loop.StepIfDirty();
            if (loop.IsDirty)
            {
                _ = loop.StepIfDirty();
            }
        }

        bool HasThumbNode()
        {
            uint vKey = ScrollStateTable.GetVerticalThumbKey(scrollKey);
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].ComponentId == rootId.Value && nodes[i].StableKey == vKey)
                {
                    return true;
                }
            }

            return false;
        }

        // 1. Auto starts cleanly hidden at rest with 0% idle CPU.
        RenderAndLayout();
        Assert.Equal(0f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.False(host.ScrollStates.HasActiveAnimations);
        Assert.False(loop.HasActiveAnimations);
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        Assert.False(HasThumbNode());

        // 2. Scrolling reveals the thumb immediately at opacity 1.0 and arms hold+fade.
        bool scrolled = host.ScrollStates.ApplyWheelDelta(
            rootId.Value,
            scrollKey,
            deltaX: 0f,
            deltaY: -60f,
            ScrollPhase.Changed,
            precise: true,
            host,
            out _);
        Assert.True(scrolled);
        Assert.Equal(1f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.True(host.ScrollStates.HasActiveAnimations);
        Assert.True(loop.HasActiveAnimations);
        RenderAndLayout();
        Assert.True(HasThumbNode());

        // Ending the gesture starts the hold countdown (stays visible during 0.85 s hold).
        _ = host.ScrollStates.ApplyWheelDelta(
            rootId.Value,
            scrollKey,
            deltaX: 0f,
            deltaY: 0f,
            ScrollPhase.Ended,
            precise: true,
            host,
            out _);
        for (int i = 0; i < 20; i++)
        {
            _ = host.StepControlAnimations(0.02f);
        }

        Assert.Equal(1f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.True(host.ScrollStates.HasActiveAnimations);

        // Hovering the thumb keeps it solidly visible until pointer leaves.
        uint vThumbKey = ScrollStateTable.GetVerticalThumbKey(scrollKey);
        host.ScrollStates.UpdateHoveredThumb(rootId.Value, vThumbKey, host);
        for (int i = 0; i < 30; i++)
        {
            _ = host.StepControlAnimations(0.05f);
        }

        Assert.Equal(1f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        host.ScrollStates.UpdateHoveredThumb(0u, 0u, host);

        // Stepping past hold (0.85 s) enters smooth fade (0 < opacity < 1).
        for (int i = 0; i < 20; i++)
        {
            _ = host.StepControlAnimations(0.05f); // 1.0 s total -> 0.15 s into 0.25 s fade
        }

        float midFade = host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey);
        Assert.InRange(midFade, 0.05f, 0.95f);
        RenderAndLayout();
        Assert.True(HasThumbNode());

        // Measure steady-state fade + idle step at 0 B GC.
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 15; i++)
        {
            _ = host.StepControlAnimations(0.02f);
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.Equal(0f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.False(host.ScrollStates.HasActiveAnimations);
        RenderAndLayout();
        Assert.False(HasThumbNode());
        Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);

        // 3. Programmatic RaviaScrollController scroll also reveals Auto thumb and respects ReducedMotion.
        host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        scrollCtrl.ScrollTo(y: 120f);
        RenderAndLayout();
        Assert.Equal(1f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.True(HasThumbNode());
        for (int i = 0; i < 18; i++)
        {
            _ = host.StepControlAnimations(0.05f); // 0.90 s -> past 0.85 s hold, snaps straight to 0 under ReducedMotion
        }

        Assert.Equal(0f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.False(host.ScrollStates.HasActiveAnimations);

        // 4. Switching to Always shows thumb permanently with 0 active animations.
        root.Visibility = ScrollbarVisibility.Always;
        host.MarkComponentDirty(rootId);
        RenderAndLayout();
        Assert.Equal(1f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.False(host.ScrollStates.HasActiveAnimations);
        Assert.True(HasThumbNode());

        // 5. Switching to Never hides thumb permanently.
        root.Visibility = ScrollbarVisibility.Never;
        host.MarkComponentDirty(rootId);
        RenderAndLayout();
        Assert.Equal(0f, host.ScrollStates.GetScrollbarOpacity(rootId, scrollKey));
        Assert.False(host.ScrollStates.HasActiveAnimations);
        Assert.False(HasThumbNode());
    }

    private sealed class ScrollbarVisibilityHarnessComponent(RaviaScrollController controller) : RaviaComponent
    {
        public ScrollbarVisibility Visibility { get; set; } = ScrollbarVisibility.Always;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(
                in scrollStyle,
                ScrollDirection.Vertical,
                showScrollbar: true,
                selfId.Value,
                stableKey: 701u,
                InteractionFlags.Scrollable,
                ElementNode.NoEventSlot,
                scrollToEndKey: 0,
                enablePullToRefresh: false,
                isRefreshing: false,
                pullToRefreshThreshold: ScrollStateTable.DefaultPullToRefreshThresholdPx,
                hasEndReachedHandler: false,
                endReachedThreshold: ScrollStateTable.DefaultEndReachedThresholdPx,
                controller: controller,
                scrollbarVisibility: Visibility);

            Style rowStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(48f),
                FlexShrink = 0f,
            };
            for (int i = 0; i < 16; i++)
            {
                _ = b.Box(in rowStyle, selfId.Value, (uint)(7000 + i));
            }

            b.CloseScrollView();
        }
    }

    // ── G16: <Image Gapless="true"> & TryGetNaturalSize (0 B GC) ─────────────────────────────

    [Fact]
    public void Image_GaplessRetainsPreviousHandleWhileDecoding_AndTryGetNaturalSizeZeroGc()
    {
        var gate = new ManualResetEventSlim(initialState: false);
        var decoder = new GatedFakeImageDecoder(gate);
        using var cache = new ImageCacheManager(decoder);
        using var arena = new FrameArena();

        var srcA = ImageSource.FromBytes("gapless://a", new byte[] { 1, 2, 3, 4 });
        var srcB = ImageSource.FromBytes("gapless://b", new byte[] { 5, 6, 7, 8 });
        var srcC = ImageSource.FromBytes("gapless://c", new byte[] { 9, 10, 11, 12 });
        var srcFail = ImageSource.FromBytes("gapless://fail", new byte[] { 0 });

        var root = new GaplessImageHarnessComponent { Source = srcA, Gapless = true };
        var scene = new ComponentScene<GaplessImageHarnessComponent>(root);
        scene.AttachPlatformServices(textMetrics: null, clipboard: null, images: cache);
        ComponentHost host = scene.Host;
        ViewportMetrics vp = ViewportMetrics.FromLogical(320f, 200f, 1f);

        void RenderPass()
        {
            FrameBuilder b = arena.BeginFrame(vp.LogicalWidth, vp.LogicalHeight, vp.DpiScale);
            scene.Render(ref b, vp);
        }

        // 1. Decode srcA (allow gate immediately).
        gate.Set();
        RenderPass();
        SpinWait.SpinUntil(() => cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true), 2_000);
        RenderPass();
        ImageHandle handleA = arena.ActiveNodes[0].ImageHandle;
        Assert.True(handleA.IsValid);

        // Verify TryGetNaturalSize returns unscaled natural dimensions at 0 B GC.
        Assert.True(root.QueryNaturalSize(in srcA, out uint natW, out uint natH));
        Assert.Equal(640u, natW);
        Assert.Equal(480u, natH);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = cache.TryGetNaturalSize(in srcA, out _, out _);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore);

        // 2. Block decoder, switch to srcB: Gapless=true must keep handleA visible (zero blank flash).
        gate.Reset();
        root.Source = srcB;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        // 3. Rapid scrub srcB -> srcC while srcB is still blocked: still retains handleA!
        root.Source = srcC;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        // Unblock decoder: once srcC finishes, handle atomically flips to srcC's new handle.
        gate.Set();
        SpinWait.SpinUntil(() =>
        {
            cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
            return cache.TryLookupCurrent(in srcC, 512).Status == ImageLoadStatus.Ready;
        }, 2_000);
        RenderPass();
        ImageHandle handleC = arena.ActiveNodes[0].ImageHandle;
        Assert.True(handleC.IsValid);
        Assert.NotEqual(handleA, handleC);

        // 4. Switching to a failing source clears PreviousHandle so fallback/placeholder shows.
        root.Source = srcFail;
        root.TriggerDirty();
        RenderPass();
        SpinWait.SpinUntil(() =>
        {
            cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
            return cache.TryLookupCurrent(in srcFail, 512).Status == ImageLoadStatus.Failed;
        }, 2_000);
        RenderPass();
        Assert.False(arena.ActiveNodes[0].ImageHandle.IsValid);

        // 5. With Gapless=false, switching from a ready source to a loading source clears handle immediately.
        root.Source = srcA;
        root.Gapless = false;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        gate.Reset();
        var srcD = ImageSource.FromBytes("gapless://d", new byte[] { 13, 14, 15, 16 });
        root.Source = srcD;
        root.TriggerDirty();
        RenderPass();
        Assert.False(arena.ActiveNodes[0].ImageHandle.IsValid);
        gate.Set();
    }

    private sealed class GaplessImageHarnessComponent : RaviaComponent
    {
        public ImageSource Source { get; set; } = ImageSource.None;
        public bool Gapless { get; set; }

        public void TriggerDirty() => StateHasChanged();

        public bool QueryNaturalSize(in ImageSource source, out uint width, out uint height) =>
            TryGetImageNaturalSize(in source, out width, out height);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style imgStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
            };
            ImageSource src = Source;
            _ = b.Image(
                in imgStyle,
                in src,
                componentId: selfId.Value,
                stableKey: 801u,
                gapless: Gapless);
        }
    }

    private sealed class GatedFakeImageDecoder(ManualResetEventSlim gate) : IImageDecoderBackend
    {
        private uint _nextId = 1;

        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            gate.Wait();
            if (encodedBytes.Length == 1 && encodedBytes[0] == 0)
            {
                decodedPtr = 0;
                metadata = default;
                return false;
            }

            decodedPtr = (nint)Interlocked.Increment(ref _nextId);
            metadata = new DecodedImageMetadata(640, 480, 320, 240);
            return true;
        }

        public bool TryDecodeOffThreadFit(ReadOnlySpan<byte> encodedBytes, uint targetWidthPx, uint targetHeightPx, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata) =>
            TryDecodeOffThread(encodedBytes, maxTargetPx, out decodedPtr, out metadata);

        public bool TryRasterizeSvgOffThread(ReadOnlySpan<byte> utf8Svg, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public bool TryRasterizeSvgOffThreadFit(ReadOnlySpan<byte> utf8Svg, uint targetWidthPx, uint targetHeightPx, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = new ImageHandle((uint)decodedPtr, 1u);
            return true;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public void ReleaseImage(ImageHandle handle)
        {
        }

        public int DrainEvictedImages(Span<ImageHandle> destination) => 0;
    }
}
