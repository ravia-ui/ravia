using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Ravia.Bridge;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Blocking serial <c>B8c</c> (<c>M15b.3</c>) runtime tests covering migrated template compilation
/// against the live 1-arg runtime (<c>B8c-MF2b</c>), M16 Probe #3 cache-invalidation seams post-cutover
/// (<c>B8c-MF5</c>), end-to-end 1-arg component authoring (<c>B8c-MF6</c>), and <c>0 B</c> steady-state
/// managed GC across 1-arg render, fragments, interaction, <see cref="CanvasScope"/>, and memoization (<c>B8c-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneBM15RenderCutoverAndCacheTests
{
    private readonly struct ProbeMarker(uint scopeId) : IEquatable<ProbeMarker>
    {
        public readonly uint ScopeId = scopeId;
        public bool Equals(ProbeMarker other) => ScopeId == other.ScopeId;
        public override bool Equals(object? obj) => obj is ProbeMarker other && Equals(other);
        public override int GetHashCode() => (int)ScopeId;
    }

    private readonly struct TodoRow(uint id)
    {
        public readonly uint Id = id;
    }

    private sealed class CounterComponent : RaviaComponent
    {
        public int Count { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try { _ = b.Button($"Count: {Count}"); }
            finally { b.CloseCol(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                Count++;
                StateHasChanged();
            }
        }
    }

    private sealed class StepperComponent : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;

        public int Value { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenRow(Style.Default);
            try
            {
                _ = b.Button("Decrease"u8, key: DownKey);
                _ = b.Button($"Increase ({Value})", key: UpKey);
            }
            finally { b.CloseRow(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == DownKey)
            {
                Value--;
                StateHasChanged();
            }
            else if (e.StableKey == UpKey)
            {
                Value++;
                StateHasChanged();
            }
        }
    }

    private sealed class ToggleComponent : RaviaComponent
    {
        public bool IsOn { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            InteractionState state = b.GetInteraction();
            Style s = Style.Default with
            {
                Background = ColorToken.FromTheme(IsOn ? ThemeColorId.Accent : state.IsHovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            };
            _ = b.OpenButton(in s, b.OwnerId.Value, 1u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            try { _ = b.Text(Style.Default, IsOn ? "On"u8 : "Off"u8); }
            finally { b.CloseButton(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == 1u)
            {
                IsOn = !IsOn;
                StateHasChanged();
            }
        }
    }

    private sealed class MemoizedChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint LastObservedMarker { get; private set; }
        public bool LastLargeBreakpoint { get; private set; }
        public ComponentId LastOwnerId { get; private set; }
        public bool ReadTheme { get; set; } = true;
        public bool ReadBreakpoint { get; set; } = true;
        public bool ReadCascading { get; set; } = true;
        public RenderFragment ChildContent { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            LastOwnerId = b.OwnerId;

            if (ReadBreakpoint)
            {
                LastLargeBreakpoint = b.IsBreakpointActive(ResponsiveBreakpoints.Lg);
            }

            if (ReadCascading && b.TryReadCascadingValue(name: null, out ProbeMarker marker))
            {
                LastObservedMarker = marker.ScopeId;
            }

            Style style = Style.Default with
            {
                Background = ReadTheme
                    ? ColorToken.FromTheme(ThemeColorId.Surface)
                    : ColorToken.FromRgba(30, 41, 59, 255),
                Width = Dimension.Px(120f),
                Height = Dimension.Px(36f),
            };
            _ = b.OpenCol(in style);
            try
            {
                ChildContent.Invoke(ref b);
                _ = b.Button("MemoChild"u8, key: 1u);
            }
            finally { b.CloseCol(); }
        }
    }

    private sealed class MemoProbeParent : RaviaComponent
    {
        public const uint ForwardedButtonKey = 77u;
        public const uint ForwardedScopeKey = 13u;

        private static readonly RenderFragmentDelegate s_forwardedThunk = RenderForwardedContent;

        public uint MarkerScopeId { get; set; } = 1u;
        public int ForwardedThunkCallCount { get; private set; }
        public MemoizedChildComponent? Child { get; private set; }
        public ComponentId ChildId { get; private set; }
        public ComponentId OwnerBeforeChild { get; private set; }
        public ComponentId OwnerAfterChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            OwnerBeforeChild = selfId;
            _ = b.OpenCol(Style.Default);
            try
            {
                var marker = new ProbeMarker(MarkerScopeId);
                using (b.PushCascadingValue(selfId, callSiteId: 1u, stableKey: 1u, in marker))
                {
                    if (!b.TryGetChild(selfId, 1u, 1u, out MemoizedChildComponent? child, out ComponentId childId))
                    {
                        child = new MemoizedChildComponent();
                        childId = b.MountChild(selfId, 1u, 1u, child);
                    }

                    child.ChildContent = new RenderFragment(this, selfId, s_forwardedThunk, scopeKey: ForwardedScopeKey);
                    Child = child;
                    ChildId = childId;
                    b.RenderChild(child, childId, paramsChanged: false);
                }

                OwnerAfterChild = b.OwnerId;
                _ = b.Button("ParentBtn"u8, key: 2u);
            }
            finally { b.CloseCol(); }
        }

        private static void RenderForwardedContent(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = ownerId;
            _ = scopeKey;
            var parent = (MemoProbeParent)owner;
            parent.ForwardedThunkCallCount++;
            _ = b.Button("Forwarded"u8, key: ForwardedButtonKey);
        }
    }

    private sealed class ForwardedCardComponent : RaviaComponent
    {
        public const uint CardButtonKey = 1u;
        public RenderFragment ChildContent { get; set; }
        public int CardClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try
            {
                ChildContent.Invoke(ref b);
                _ = b.Button("Card"u8, key: CardButtonKey);
            }
            finally { b.CloseCol(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == CardButtonKey)
            {
                CardClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class OneArgWorkbenchScene : RaviaComponent
    {
        private const uint CanvasKey = 50u;
        private const uint ItemActionKey = 7u;
        private const uint ListScopeKey = 19u;

        private static readonly RenderFragmentDelegate s_cardContent = RenderCardContent;
        private static readonly RenderFragmentDelegate<TodoRow> s_rowThunk = RenderRow;
        private static readonly RenderFragmentDelegate s_faultingThunk = RenderFaulting;
        private static readonly RenderFragmentDelegate<Exception> s_fallbackThunk = RenderFallback;

        public TodoRow[] Rows { get; set; } = [new(101u), new(102u)];
        public bool TriggerFault { get; set; }
        public int ParentRowClicks { get; private set; }
        public uint LastClickedRowEffectiveKey { get; private set; }
        public int CanvasClicks { get; private set; }
        public ComponentId OwnerAfterErrorBoundary { get; private set; }
        public StepperComponent? FirstStepper { get; private set; }
        public StepperComponent? SecondStepper { get; private set; }
        public ComponentId FirstStepperId { get; private set; }
        public ComponentId SecondStepperId { get; private set; }
        public ForwardedCardComponent? Card { get; private set; }
        public ComponentId CardId { get; private set; }
        public ToggleComponent? Toggle { get; private set; }
        public ComponentId ToggleId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default);
            try
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out StepperComponent? s1, out ComponentId s1Id))
                {
                    s1 = new StepperComponent();
                    s1Id = b.MountChild(selfId, 1u, 1u, s1);
                }

                if (!b.TryGetChild(selfId, 1u, 2u, out StepperComponent? s2, out ComponentId s2Id))
                {
                    s2 = new StepperComponent();
                    s2Id = b.MountChild(selfId, 1u, 2u, s2);
                }

                if (!b.TryGetChild(selfId, 2u, 1u, out ToggleComponent? toggle, out ComponentId toggleId))
                {
                    toggle = new ToggleComponent();
                    toggleId = b.MountChild(selfId, 2u, 1u, toggle);
                }

                if (!b.TryGetChild(selfId, 3u, 1u, out ForwardedCardComponent? card, out ComponentId cardId))
                {
                    card = new ForwardedCardComponent();
                    cardId = b.MountChild(selfId, 3u, 1u, card);
                }

                if (!b.TryGetChild(selfId, 4u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
                {
                    eb = new ErrorBoundary();
                    ebId = b.MountChild(selfId, 4u, 1u, eb);
                }

                FirstStepper = s1;
                SecondStepper = s2;
                FirstStepperId = s1Id;
                SecondStepperId = s2Id;
                Toggle = toggle;
                ToggleId = toggleId;
                Card = card;
                CardId = cardId;

                b.RenderChild(s1, s1Id, paramsChanged: false);
                b.RenderChild(s2, s2Id, paramsChanged: false);
                b.RenderChild(toggle, toggleId, paramsChanged: false);

                card.ChildContent = new RenderFragment(this, selfId, s_cardContent, scopeKey: ListScopeKey);
                b.RenderChild(card, cardId, paramsChanged: true, forceRender: true);

                eb.ChildContent = new RenderFragment(this, selfId, s_faultingThunk, scopeKey: 99u);
                eb.ErrorContent = new RenderFragment<Exception>(this, selfId, s_fallbackThunk, scopeKey: 100u);
                b.RenderChild(eb, ebId, paramsChanged: true, forceRender: true);
                OwnerAfterErrorBoundary = b.OwnerId;

                _ = b.GetInteraction(CanvasKey);
                Style canvasStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
                CanvasScope c = b.Canvas(in canvasStyle, InteractionMode.Click, key: CanvasKey);
                try
                {
                    if (c.IsOpen && c.RemainingBudget.CanFit(commands: 1u))
                    {
                        c.FillRect(0f, 0f, 120f, 40f, ColorToken.FromTheme(ThemeColorId.Accent));
                    }
                }
                finally { c.Dispose(); }
            }
            finally { b.CloseCol(); }
        }

        private static void RenderCardContent(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            var scene = (OneArgWorkbenchScene)owner;
            var rowFragment = new RenderFragment<TodoRow>(scene, ownerId, s_rowThunk, scopeKey);
            TodoRow[] rows = scene.Rows;
            for (int i = 0; i < rows.Length; i++)
            {
                rowFragment.Invoke(ref b, in rows[i], itemKey: rows[i].Id);
            }
        }

        private static void RenderRow(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in TodoRow row)
        {
            _ = owner;
            _ = ownerId;
            _ = scopeKey;
            _ = b.Button($"Row #{row.Id}", key: ItemActionKey);
        }

        private static void RenderFaulting(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = ownerId;
            _ = scopeKey;
            var scene = (OneArgWorkbenchScene)owner;
            if (scene.TriggerFault)
            {
                throw new InvalidOperationException("B8c injected fault");
            }

            _ = b.Text(Style.Default, "Healthy"u8);
        }

        private static void RenderFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in Exception ex)
        {
            _ = owner;
            _ = ownerId;
            _ = scopeKey;
            _ = ex;
            _ = b.Text(Style.Default, "Recovered"u8);
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == CanvasKey)
            {
                CanvasClicks++;
                StateHasChanged();
                return;
            }

            ParentRowClicks++;
            LastClickedRowEffectiveKey = e.StableKey;
            StateHasChanged();
        }
    }

    [Fact]
    public void B8c_MF2b_MigratedTemplateTests_CompileCleanlyAgainstOneArgRuntime()
    {
        string repoRoot = LocateRepoRoot();
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        MetadataReference[] refs = CollectLiveMetadataReferences();

        // 1. Compile ravia-lib template test (`InfoBannerTests.cs`) paired with theme + 1-arg InfoBanner stub.
        string libThemePath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib", "Theme", "RaviaComponentLibTheme.cs");
        string libTestPath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib.Tests", "InfoBannerTests.cs");
        const string infoBannerStub = """
            using Ravia;
            namespace RaviaComponentLib.Components;
            public sealed class InfoBanner : RaviaComponent
            {
                [Parameter] public string Title { get; set; } = string.Empty;
                [Parameter] public string Subtitle { get; set; } = string.Empty;
                [Parameter] public bool ShowBadge { get; set; }
                public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default);
            }
            """;
        SyntaxTree[] libTrees =
        [
            CSharpSyntaxTree.ParseText(File.ReadAllText(libThemePath), parseOptions, path: libThemePath),
            CSharpSyntaxTree.ParseText(infoBannerStub, parseOptions, path: "InfoBanner.stub.cs"),
            CSharpSyntaxTree.ParseText(File.ReadAllText(libTestPath), parseOptions, path: libTestPath),
        ];
        AssertCompilesCleanly("TemplateLibTestsCheck", libTrees, refs);

        // 2. Compile ravia-plugin template test (`PluginIdentTests.cs`) paired with Abstractions files.
        string pluginAbsDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Abstractions");
        string pluginTestPath = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Tests", "PluginIdentTests.cs");
        SyntaxTree[] pluginTrees =
        [
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "IPluginIdentService.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "InMemoryPluginIdentService.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pluginAbsDir, "PluginIdentExtensions.cs")), parseOptions),
            CSharpSyntaxTree.ParseText(File.ReadAllText(pluginTestPath), parseOptions, path: pluginTestPath),
        ];
        AssertCompilesCleanly("TemplatePluginTestsCheck", pluginTrees, refs);
    }

    [Fact]
    public void B8c_MF5_M16Probe3_CacheInvalidationSeams_SurviveOneArgCutover()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new MemoProbeParent { MarkerScopeId = 10u };
        ComponentId rootId = host.MountRoot(parent);
        InteractionSnapshot emptySnap = default;

        void RenderFrame(float width)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(width, 400f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: cold render (width=480 < Lg=1024).
        RenderFrame(480f);
        Assert.NotNull(parent.Child);
        Assert.Equal(1, parent.Child!.RenderCount);
        Assert.Equal(1, parent.ForwardedThunkCallCount);
        Assert.Equal(rootId, parent.OwnerBeforeChild);
        Assert.Equal(rootId, parent.OwnerAfterChild);
        Assert.Equal(parent.ChildId, parent.Child.LastOwnerId);
        Assert.Equal(10u, parent.Child.LastObservedMarker);
        Assert.False(parent.Child.LastLargeBreakpoint);

        // Frame 2: clean parent re-render at same breakpoint (480 -> 520, proving ReadsBreakpoint without ReadsViewportSize)
        // hits child memoization cache without re-invoking Child.Render OR forwarded fragment thunk,
        // while preserving BOTH ChildId and parent-authored forwarded-fragment rootId/resolved key on copied nodes.
        host.MarkComponentDirty(rootId);
        RenderFrame(520f);
        Assert.Equal(1, parent.Child.RenderCount);
        Assert.Equal(1, parent.ForwardedThunkCallCount);
        Assert.Equal(rootId, parent.OwnerAfterChild);
        uint expectedForwardedKey = RaviaKeys.Combine(MemoProbeParent.ForwardedScopeKey, MemoProbeParent.ForwardedButtonKey);
        bool foundCopiedChildButton = false;
        bool foundCopiedForwardedButton = false;
        for (uint i = 0; i < arena.NodeCount; i++)
        {
            ElementNode n = arena.ActiveNodes[(int)i];
            if (n.ComponentId == parent.ChildId.Value && n.StableKey == 1u && n.EventSlotId == ElementNode.SimpleEventSlot)
            {
                foundCopiedChildButton = true;
            }

            if (n.ComponentId == rootId.Value && n.StableKey == expectedForwardedKey && n.EventSlotId == ElementNode.SimpleEventSlot)
            {
                foundCopiedForwardedButton = true;
            }
        }

        Assert.True(foundCopiedChildButton);
        Assert.True(foundCopiedForwardedButton);

        // Frame 3: NotifyThemeChanged() attributes a theme-driven child re-render to MemoizationMissReason.ThemeEpoch
        // (while O(1) theme swaps without dirtying keep clean children cached).
        host.SetDiagnosticsAttached(true);
        RenderFrame(520f);
        host.ResetMemoProfilingCounters();
        int rendersBeforeTheme = parent.Child.RenderCount;
        host.NotifyThemeChanged();
        host.MarkComponentDirty(parent.ChildId);
        RenderFrame(520f);
        Assert.Equal(rendersBeforeTheme + 1, parent.Child.RenderCount);
        var misses = new MemoizationMissRecord[8];
        int missCount = host.CopyMemoMissRecords(misses, 0L, out _);
        Assert.True(missCount >= 1);
        Assert.Equal(MemoizationMissReason.ThemeEpoch, misses[missCount - 1].Reason);

        // Frame 4: crossing ResponsiveBreakpoints.Lg (520 -> 1024) invalidates via CachedBreakpointEpoch.
        host.MarkComponentDirty(rootId);
        RenderFrame(1024f);
        Assert.Equal(rendersBeforeTheme + 2, parent.Child.RenderCount);
        Assert.True(parent.Child.LastLargeBreakpoint);

        // Frame 5: cascading marker value change (10 -> 20) invalidates cached child.
        parent.MarkerScopeId = 20u;
        host.MarkComponentDirty(rootId);
        RenderFrame(1024f);
        Assert.Equal(rendersBeforeTheme + 3, parent.Child.RenderCount);
        Assert.Equal(20u, parent.Child.LastObservedMarker);
    }

    [Fact]
    public void B8c_MF6_EndToEndOneArgAuthoring_CounterStepperToggleFragmentsCanvasAndOwnerlessFailFast()
    {
        // 1. Ownerless call to 1-arg Counter throws InvalidOperationException before writing a button node.
        using (var rawArena = new FrameArena())
        {
            var counter = new CounterComponent();
            FrameBuilder rawB = rawArena.BeginFrame(300f, 120f, 1f);
            bool threw = false;
            try { counter.Render(ref rawB); }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw);
            // Only the outer OpenCol node was emitted; b.Button threw before emitting a node.
            Assert.Equal(1u, rawB.NodeCount);
        }

        // 2. Mounted 1-arg workbench covering dual Stepper, Toggle, forwarded + repeated RenderFragment<T>,
        //    reorder, ErrorBoundary rollback, and interactive CanvasScope.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new OneArgWorkbenchScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot emptySnap = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();
        Assert.Equal(rootId, scene.OwnerAfterErrorBoundary);

        // Click Up on 2nd Stepper only -> First stays 0, Second increments once.
        var upClick = new UiEvent(UiEventKind.Click, stableKey: StepperComponent.UpKey);
        Assert.True(host.DispatchEvent(scene.SecondStepperId, ElementNode.SimpleEventSlot, in upClick));
        Assert.Equal(0, scene.FirstStepper!.Value);
        Assert.Equal(1, scene.SecondStepper!.Value);

        // Click Toggle -> flips to On.
        var toggleClick = new UiEvent(UiEventKind.Click, stableKey: 1u);
        Assert.True(host.DispatchEvent(scene.ToggleId, ElementNode.SimpleEventSlot, in toggleClick));
        Assert.True(scene.Toggle!.IsOn);

        // Click forwarded Card's own button -> routes to Card, NOT parent.
        var cardClick = new UiEvent(UiEventKind.Click, stableKey: ForwardedCardComponent.CardButtonKey);
        Assert.True(host.DispatchEvent(scene.CardId, ElementNode.SimpleEventSlot, in cardClick));
        Assert.Equal(1, scene.Card!.CardClicks);
        Assert.Equal(0, scene.ParentRowClicks);

        // Click repeated row 102 -> routes to parent with resolved scope+item+local key.
        uint expectedRow102Key = RaviaKeys.Combine(RaviaKeys.Combine(19u, 102u), 7u);
        var row102Click = new UiEvent(UiEventKind.Click, stableKey: expectedRow102Key);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in row102Click));
        Assert.Equal(1, scene.ParentRowClicks);
        Assert.Equal(expectedRow102Key, scene.LastClickedRowEffectiveKey);

        // Reorder [101, 102] -> [102, 101] preserves exact effective key for 102.
        scene.Rows = [new(102u), new(101u)];
        host.MarkComponentDirty(rootId);
        RenderOnce();
        bool foundRow102AfterReorder = false;
        for (uint i = 0; i < arena.NodeCount; i++)
        {
            ElementNode n = arena.ActiveNodes[(int)i];
            if (n.ComponentId == rootId.Value && n.StableKey == expectedRow102Key)
            {
                foundRow102AfterReorder = true;
                break;
            }
        }

        Assert.True(foundRow102AfterReorder);

        // ErrorBoundary rollback restores parent OwnerId cleanly for the following CanvasScope.
        scene.TriggerFault = true;
        host.MarkComponentDirty(rootId);
        RenderOnce();
        Assert.Equal(rootId, scene.OwnerAfterErrorBoundary);

        var canvasClick = new UiEvent(UiEventKind.Click, stableKey: 50u);
        Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in canvasClick));
        Assert.Equal(1, scene.CanvasClicks);
    }

    [Fact]
    public void B8c_MF8_SteadyStateOneArgRender_Fragments_Interaction_Canvas_Memoization_ZeroBytesGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new OneArgWorkbenchScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot emptySnap = default;
        var canvasClick = new UiEvent(UiEventKind.Click, stableKey: 50u);

        void RenderAndDispatch()
        {
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(640f, 480f, 1f, in emptySnap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            _ = host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in canvasClick);
        }

        // Warm up JIT + arena + host tables.
        for (int i = 0; i < 5; i++)
        {
            RenderAndDispatch();
        }

        long hitsBefore = host.MemoizedSubtreeHitCount;
        int clicksBefore = scene.CanvasClicks;

        ZeroGcAssert.AssertZeroAllocations(
            RenderAndDispatch,
            warmupIterations: 3,
            measuredIterations: 25,
            label: "B8cOneArgSteadyState");

        Assert.True(host.MemoizedSubtreeHitCount - hitsBefore >= 25L);
        Assert.True(scene.CanvasClicks - clicksBefore >= 25);
    }

    private static MetadataReference[] CollectLiveMetadataReferences()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string p in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(p))
                {
                    paths.Add(p);
                }
            }
        }

        Assembly[] required =
        [
            typeof(RaviaComponent).Assembly,
            typeof(RaviaTestHost).Assembly,
            typeof(IClipboard).Assembly,
            typeof(RaviaAppBuilder).Assembly,
            typeof(FactAttribute).Assembly,
            typeof(Assert).Assembly,
        ];
        foreach (Assembly asm in required)
        {
            if (!string.IsNullOrEmpty(asm.Location) && File.Exists(asm.Location))
            {
                paths.Add(asm.Location);
            }
        }

        return paths.Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
    }

    private static void AssertCompilesCleanly(string assemblyName, SyntaxTree[] trees, MetadataReference[] refs)
    {
        const string implicitUsings = """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Threading;
            global using System.Threading.Tasks;
            """;
        SyntaxTree[] allTrees = new SyntaxTree[trees.Length + 1];
        allTrees[0] = CSharpSyntaxTree.ParseText(
            implicitUsings,
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            path: "GlobalUsings.g.cs");
        Array.Copy(trees, 0, allTrees, 1, trees.Length);

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: allTrees,
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable)
                .WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        using var ms = new MemoryStream();
        EmitResult emitResult = compilation.Emit(ms);
        Assert.True(
            emitResult.Success,
            $"Template compilation '{assemblyName}' failed:{Environment.NewLine}" +
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(static d => d.ToString())));
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx ancestor directory.");
    }
}
