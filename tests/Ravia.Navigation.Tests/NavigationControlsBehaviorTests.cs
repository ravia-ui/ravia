using System.Runtime.InteropServices;
using System.Text;
using Ravia.Tests;
using Xunit;

namespace Ravia.Navigation.Tests;

/// <summary>
/// Pure <c>ManagedOnly</c> behavioral tests directly mounting and rendering <see cref="NavLink"/>,
/// <see cref="NavHost"/>, and <see cref="ShellNavHost"/> on <see cref="ComponentHost"/> + <see cref="FrameArena"/>
/// without <c>Ravia.Controls</c>, <c>Ravia.Gpu</c>, <c>Ravia.Host</c>, or native engine builds.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class NavigationControlsBehaviorTests
{
    private static readonly ColorToken CustomActiveBg = ColorToken.FromRgba(0x22, 0x66, 0xCC, 0xFF);
    private static readonly ColorToken CustomInactiveBg = ColorToken.FromRgba(0x11, 0x11, 0x11, 0xFF);

    [Fact]
    public void NavLink_ActiveStyle_ExactPrefixQueryMatching_ClickAndZeroGc()
    {
        RouteRegistry registry = CreateRegistry();
        using var nav = new NavigationController(registry, initialPath: "/");
        var root = new NavLinkProbeScene(nav);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        _ = host.MountRoot(root);

        RenderFrame(host, arena);

        // On "/": Home (Exact + custom ActiveStyle) is active; Notes (Prefix + default active) and Query are inactive.
        Assert.Equal(CustomActiveBg, FindLinkNode(arena, root.HomeId).Style.Background);
        Assert.Equal(ColorToken.Transparent, FindLinkNode(arena, root.NotesId).Style.Background);
        Assert.Equal((ushort)500, FindLinkNode(arena, root.NotesId).Style.FontWeight);
        Assert.False(root.LastQueryActiveFlag);
        Assert.True(HasSelectedState(host, arena, root.HomeId));
        Assert.False(HasSelectedState(host, arena, root.NotesId));
        Assert.Equal(AccessibilityRole.Link, GetRole(host, arena, root.HomeId));
        Assert.Equal(ElementNode.NoEventSlot, FindLinkNode(arena, root.DisabledId).EventSlotId);
        Assert.True(host.AccessibilityMetadata.IsNodeDisabled(FindLinkNodeIndex(arena, root.DisabledId)));

        // Clicking Notes NavLink pushes "/notes" through NavigationController.
        ElementNode notesNode = FindLinkNode(arena, root.NotesId);
        Assert.NotEqual(ElementNode.NoEventSlot, notesNode.EventSlotId);
        var click = new UiEvent(UiEventKind.Click, 0, notesNode.StableKey);
        Assert.True(host.DispatchEvent(root.NotesId, notesNode.EventSlotId, in click));
        Assert.Equal("/notes", nav.CurrentPath);

        RenderFrame(host, arena);

        Assert.Equal(CustomInactiveBg, FindLinkNode(arena, root.HomeId).Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeBackground), FindLinkNode(arena, root.NotesId).Style.Background);
        Assert.Equal((ushort)600, FindLinkNode(arena, root.NotesId).Style.FontWeight);
        Assert.False(HasSelectedState(host, arena, root.HomeId));
        Assert.True(HasSelectedState(host, arena, root.NotesId));

        // Navigating to "/notes?filter=aot" activates query NavLink and flips ActiveContent.
        nav.Replace("/notes?filter=aot", NavTransitionKind.None);
        RenderFrame(host, arena);
        Assert.True(root.LastQueryActiveFlag);
        Assert.True(HasSelectedState(host, arena, root.QueryId));

        // Segment-boundary check: "/notes-archive" must not match "/notes" prefix.
        nav.Replace("/notes-archive", NavTransitionKind.None);
        RenderFrame(host, arena);
        Assert.Equal(ColorToken.Transparent, FindLinkNode(arena, root.NotesId).Style.Background);
        Assert.False(HasSelectedState(host, arena, root.NotesId));

        // Steady-state NavLink re-render allocates 0 B on the managed heap and actually executes NavLink.Render.
        int queryRendersBefore = root.QueryRenderCount;
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                host.MarkComponentDirty(root.NotesId);
                host.MarkComponentDirty(root.QueryId);
                RenderFrame(host, arena);
            },
            label: "NavLink steady-state render");
        Assert.True(root.QueryRenderCount >= queryRendersBefore + 13);
        Assert.Equal(2, host.LastFrameMemoHitCount);
    }

    [Fact]
    public void NavHost_MountsActiveRoute_PreservesInactiveWithDisplayNone_HandlesBackAndZeroGc()
    {
        RouteRegistry registry = CreateRegistry();
        using var nav = new NavigationController(registry, initialPath: "/");
        var root = new NavHostProbeScene(nav);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        _ = host.MountRoot(root);

        RenderFrame(host, arena);

        ProbePage homePage = Assert.Single(root.ObservedPages);
        Assert.Equal("/", homePage.Path);
        Assert.Same(nav, homePage.CascadedNavigator);
        Assert.False(host.CanHandleBack());

        // Pushing "/notes/42" mounts detail route and preserves "/" under DisplayNone.
        nav.Push("/notes/42", NavTransitionKind.None);
        RenderFrame(host, arena);

        Assert.Equal(2, root.ObservedPages.Count);
        ProbePage detailPage = root.ObservedPages[1];
        Assert.Equal("/notes/42", detailPage.Path);
        Assert.Same(nav, detailPage.CascadedNavigator);
        Assert.Equal(1, CountNodesWithFlag(arena, StyleFlags.DisplayNone));
        Assert.True(host.CanHandleBack());

        // Back pops "/notes/42" and restores the preserved "/" instance without re-mounting.
        Assert.True(host.TryHandleBack());
        Assert.Equal("/", nav.CurrentPath);
        RenderFrame(host, arena);
        Assert.Equal(0, CountNodesWithFlag(arena, StyleFlags.DisplayNone));
        Assert.Equal(2, root.ObservedPages.Count);

        Assert.True(root.NavHostId.IsValid);
        Assert.True(homePage.MountedId.IsValid);
        int homeRendersBefore = homePage.RenderCount;
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                host.MarkComponentDirty(root.NavHostId);
                host.MarkComponentDirty(homePage.MountedId);
                RenderFrame(host, arena);
            },
            label: "NavHost steady-state render");
        Assert.True(homePage.RenderCount >= homeRendersBefore + 13);
        Assert.Equal(0, host.LastFrameMemoHitCount);
    }

    [Fact]
    public void ShellNavHost_SwitchesBranches_HidesInactiveBranchWithDisplayNone_PreservesStacksAndZeroGc()
    {
        RouteRegistry registry = CreateRegistry();
        ShellBranch[] branches =
        [
            new("home", "/"),
            new("notes", "/notes"),
        ];
        using var shell = new ShellNavigationController(registry, branches);
        var root = new ShellNavHostProbeScene(shell);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        _ = host.MountRoot(root);

        RenderFrame(host, arena);

        // One inactive branch container carries DisplayNone; active branch cascades ShellNavigationController.
        Assert.Equal(1, CountNodesWithFlag(arena, StyleFlags.DisplayNone));
        Assert.Same(shell, root.LastCascadedShell);
        Assert.False(host.CanHandleBack());

        // Push onto branch 0 ("home"), then switch to branch 1 ("notes"): branch 0 stays hidden and does not handle Back.
        shell.ActiveController.Push("/notes/42", NavTransitionKind.None);
        RenderFrame(host, arena);
        Assert.True(host.CanHandleBack());
        Assert.Equal(2, CountNodesWithFlag(arena, StyleFlags.DisplayNone));

        Assert.True(shell.TrySelectBranchSync(1));
        RenderFrame(host, arena);
        Assert.Equal("notes", shell.ActiveBranch.Id);
        Assert.False(host.CanHandleBack());

        // Switching back to branch 0 restores its "/notes/42" drill-in stack and Back capability.
        Assert.True(shell.TrySelectBranchSync(0));
        RenderFrame(host, arena);
        Assert.Equal("/notes/42", shell.ActiveController.CurrentPath);
        Assert.True(host.CanHandleBack());

        Assert.True(root.ShellHostId.IsValid);
        ProbePage activeBranchPage = Assert.Single(root.ObservedPages, static p => p.Path == "/notes/42");
        Assert.True(activeBranchPage.MountedId.IsValid);
        int activeRendersBefore = activeBranchPage.RenderCount;
        ZeroGcTestHelper.AssertZeroAllocations(
            () =>
            {
                host.MarkComponentDirty(root.ShellHostId);
                host.MarkComponentDirty(activeBranchPage.MountedId);
                RenderFrame(host, arena);
            },
            label: "ShellNavHost steady-state render");
        Assert.True(activeBranchPage.RenderCount >= activeRendersBefore + 13);
    }

    private static RouteRegistry CreateRegistry() =>
        new RouteRegistry()
            .Map("/", static _ => new ProbePage("/"))
            .Map("/notes", static _ => new ProbePage("/notes"))
            .Map("/notes/{id}", static p => new ProbePage($"/notes/{p.GetString("id")}"))
            .Map("/notes-archive", static _ => new ProbePage("/notes-archive"));

    private static void RenderFrame(ComponentHost host, FrameArena arena)
    {
        InteractionSnapshot interaction = default;
        host.BeginRenderFrame();
        FrameBuilder builder = arena.BeginFrame(960f, 640f, 1f, in interaction, host);
        host.RenderRoot(ref builder, host.RootId);
        host.PruneUnvisitedChildren();
        PopulateSyntheticLayoutBoxes(arena);
    }

    private static void PopulateSyntheticLayoutBoxes(FrameArena arena)
    {
        ReadOnlySpan<LayoutBox> ro = arena.ActiveLayoutBoxes;
        if (ro.IsEmpty)
        {
            return;
        }

        Span<LayoutBox> boxes = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(ro), ro.Length);
        var synthetic = new LayoutBox(0f, 0f, 120f, 32f, 120f, 32f);
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = synthetic;
        }
    }

    private static uint FindLinkNodeIndex(FrameArena arena, ComponentId ownerId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == ownerId.Value && nodes[i].Kind == ElementKind.Container)
            {
                return (uint)i;
            }
        }

        Assert.Fail($"No container node found for NavLink component {ownerId.Value}.");
        return ElementNode.NoneIndex;
    }

    private static ElementNode FindLinkNode(FrameArena arena, ComponentId ownerId) =>
        arena.ActiveNodes[(int)FindLinkNodeIndex(arena, ownerId)];

    private static AccessibilityRole GetRole(ComponentHost host, FrameArena arena, ComponentId ownerId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == ownerId.Value && nodes[i].Kind == ElementKind.Container)
            {
                Assert.True(host.AccessibilityMetadata.TryGetNodeMetadata((uint)i, out NodeMetadataSnapshot meta));
                Assert.True(meta.HasRoleOverride);
                return meta.RoleOverride;
            }
        }

        Assert.Fail($"No metadata node found for NavLink component {ownerId.Value}.");
        return default;
    }

    private static bool HasSelectedState(ComponentHost host, FrameArena arena, ComponentId ownerId)
    {
        InteractionSnapshot interaction = default;
        AccessibilityTree tree = AccessibilityTreeBuilder.Build(arena, host, in interaction);
        for (int i = 0; i < tree.Nodes.Length; i++)
        {
            if (tree.Nodes[i].ComponentId == ownerId.Value)
            {
                return (tree.Nodes[i].States & AccessibilityStates.Selected) != 0;
            }
        }

        Assert.Fail($"No accessibility node found for NavLink component {ownerId.Value}.");
        return false;
    }

    private static int CountNodesWithFlag(FrameArena arena, StyleFlags flag)
    {
        int count = 0;
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if ((node.Style.Flags & flag) != 0)
            {
                count++;
            }
        }

        return count;
    }

    private sealed class NavLinkProbeScene(NavigationController nav) : RaviaComponent
    {
        private NavLink? _home;
        private NavLink? _notes;
        private NavLink? _query;
        private NavLink? _disabled;

        public ComponentId HomeId { get; private set; }
        public ComponentId NotesId { get; private set; }
        public ComponentId QueryId { get; private set; }
        public ComponentId DisabledId { get; private set; }
        public bool LastQueryActiveFlag { get; private set; }
        public int QueryRenderCount { get; private set; }

        private void OnRenderQuery(scoped ref FrameBuilder b, in bool isActive)
        {
            QueryRenderCount++;
            LastQueryActiveFlag = isActive;
            Style s = Style.Default;
            _ = b.Text(in s, isActive ? "AOT Active"u8 : "AOT Idle"u8);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style rootStyle = Style.Default with { Direction = FlexDirection.Row };
            _ = b.OpenBox(in rootStyle);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out _home, out ComponentId homeId))
            {
                _home = new NavLink
                {
                    To = "/",
                    Text = "Home",
                    Exact = true,
                    Navigator = nav,
                    Style = StyleOverride.Empty.WithBackground(CustomInactiveBg),
                    ActiveStyle = StyleOverride.Empty.WithBackground(CustomActiveBg),
                };
                homeId = b.MountChild(b.OwnerId, 1u, 1u, _home);
            }

            HomeId = homeId;
            b.RenderChild(_home, homeId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 2u, 2u, out _notes, out ComponentId notesId))
            {
                _notes = new NavLink
                {
                    To = "/notes",
                    Text = "Notes",
                    Match = NavLinkMatch.Prefix,
                    Navigator = nav,
                };
                notesId = b.MountChild(b.OwnerId, 2u, 2u, _notes);
            }

            NotesId = notesId;
            b.RenderChild(_notes, notesId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 3u, 3u, out _query, out ComponentId queryId))
            {
                _query = new NavLink
                {
                    To = "/notes?filter=aot",
                    AriaLabel = "AOT Filter",
                    Navigator = nav,
                    ActiveContent = new RenderFragment<bool>(
                        this,
                        b.OwnerId,
                        static (object owner, scoped ref FrameBuilder fb, ComponentId _, uint _, in bool active) =>
                            ((NavLinkProbeScene)owner).OnRenderQuery(ref fb, in active)),
                };
                queryId = b.MountChild(b.OwnerId, 3u, 3u, _query);
            }

            QueryId = queryId;
            b.RenderChild(_query, queryId, paramsChanged: false);

            if (!b.TryGetChild(b.OwnerId, 4u, 4u, out _disabled, out ComponentId disabledId))
            {
                _disabled = new NavLink
                {
                    To = "/notes",
                    Text = "Disabled",
                    Disabled = true,
                    Navigator = nav,
                };
                disabledId = b.MountChild(b.OwnerId, 4u, 4u, _disabled);
            }

            DisabledId = disabledId;
            b.RenderChild(_disabled, disabledId, paramsChanged: false);

            b.CloseBox();
        }
    }

    private sealed class NavHostProbeScene(NavigationController nav) : RaviaComponent
    {
        private NavHost? _navHost;
        public ComponentId NavHostId { get; private set; }
        public List<ProbePage> ObservedPages { get; } = [];

        public override void Render(scoped ref FrameBuilder b)
        {
            using CascadingValueScope<List<ProbePage>> scope = b.PushCascadingValue(
                b.OwnerId,
                99u,
                0u,
                ObservedPages,
                name: null,
                isFixed: true);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out _navHost, out ComponentId hostId))
            {
                _navHost = new NavHost { Controller = nav };
                hostId = b.MountChild(b.OwnerId, 1u, 1u, _navHost);
            }

            NavHostId = hostId;
            b.RenderChild(_navHost, hostId, paramsChanged: false);
        }
    }

    private sealed class ShellNavHostProbeScene(ShellNavigationController shell) : RaviaComponent
    {
        private ShellNavHost? _shellHost;
        public ComponentId ShellHostId { get; private set; }
        public List<ProbePage> ObservedPages { get; } = [];
        public ShellNavigationController? LastCascadedShell { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            using CascadingValueScope<List<ProbePage>> pageScope = b.PushCascadingValue(
                b.OwnerId,
                99u,
                0u,
                ObservedPages,
                name: null,
                isFixed: true);
            using CascadingValueScope<ShellNavHostProbeScene> sceneScope = b.PushCascadingValue(
                b.OwnerId,
                100u,
                0u,
                this,
                name: null,
                isFixed: true);

            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out _shellHost, out ComponentId hostId))
            {
                _shellHost = new ShellNavHost { Controller = shell };
                hostId = b.MountChild(b.OwnerId, 1u, 1u, _shellHost);
            }

            ShellHostId = hostId;
            b.RenderChild(_shellHost, hostId, paramsChanged: false);
        }

        internal void RecordShell(ShellNavigationController? cascaded) => LastCascadedShell = cascaded;
    }

    private sealed class ProbePage(string path) : RaviaComponent
    {
        private readonly byte[] _pathUtf8 = Encoding.UTF8.GetBytes(path);
        private bool _recorded;
        public string Path { get; } = path;
        public ComponentId MountedId { get; private set; }
        public int RenderCount { get; private set; }
        public INavigator? CascadedNavigator { get; private set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            _ = b.TryReadCascadingValue(name: null, out INavigator? nav);
            CascadedNavigator = nav;
            if (!_recorded && b.TryReadCascadingValue(name: null, out List<ProbePage>? sink) && sink is not null)
            {
                sink.Add(this);
                _recorded = true;
            }

            if (b.TryReadCascadingValue(name: null, out ShellNavHostProbeScene? scene) &&
                scene is not null &&
                b.TryReadCascadingValue(name: null, out ShellNavigationController? shell))
            {
                scene.RecordShell(shell);
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            MountedId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default;
            _ = b.Text(in s, _pathUtf8);
        }
    }
}
