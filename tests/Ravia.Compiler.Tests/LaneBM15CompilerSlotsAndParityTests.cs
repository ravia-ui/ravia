using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Xunit;

namespace Ravia.Compiler.Tests;

[CollectionDefinition("LaneBM15NonParallel", DisableParallelization = true)]
public sealed class LaneBM15NonParallelCollection;

[Collection("LaneBM15NonParallel")]
public sealed class LaneBM15CompilerSlotsAndParityTests
{
    private static readonly SourceSpan DummySpan = new(0, 1, 1, 1);

    [Fact]
    public void B8a_MF1_EventSlotBoundary_65534Passes_65535EmitsRav003_AcrossCategories()
    {
        Assert.Equal((ushort)0, ElementNode.NoEventSlot);
        Assert.Equal((ushort)65534, ElementNode.MaxGeneratedEventSlot);
        Assert.Equal((ushort)65535, ElementNode.SimpleEventSlot);

        RazorNode[] prefix65533 = CreateRegularButtonPrefix(65533);
        RazorNode[] prefix65534 = CreateRegularButtonPrefix(65534);
        ComponentMetadataTable ctxTable = CreateContextCommandMetadataTable();

        (string Name, RazorNode Node, string ExpectedCaseFragment)[] categories =
        [
            ("Regular", BuildButtonClickNode(), "case 65534 when e.Kind == global::Ravia.UiEventKind.Click:"),
            ("Bind", BuildBindTextInputNode(), "case 65534 when e.Kind == global::Ravia.UiEventKind.Input:"),
            ("KeyedLambda", BuildKeyedLambdaButtonNode(), "case 65534 when e.Kind == global::Ravia.UiEventKind.Click:"),
            ("ContextCommand", BuildContextCommandNode(), "case 65534 when e.Kind == global::Ravia.UiEventKind.Click:"),
            ("Draggable", BuildDraggableClickNode(), "case 65534 when e.Kind == global::Ravia.UiEventKind.Click:"),
        ];

        for (int i = 0; i < categories.Length; i++)
        {
            (string name, RazorNode node, string expectedCase) = categories[i];

            RazorDocumentModel okDoc = BuildSlotBoundaryDoc(prefix65533, node);
            GeneratedRazorResult okRes = RazorCodeEmitter.Emit(okDoc, components: ctxTable);
            Assert.True(okRes.Diagnostics.IsEmpty, $"{name} at slot 65534 produced diagnostics.");
            Assert.NotNull(okRes.SourceText);
            Assert.Contains("case global::Ravia.ElementNode.SimpleEventSlot:", okRes.SourceText, StringComparison.Ordinal);
            Assert.Contains(expectedCase, okRes.SourceText, StringComparison.Ordinal);
            Assert.DoesNotContain("case 65535 when", okRes.SourceText, StringComparison.Ordinal);
            Assert.DoesNotContain("case 0 when", okRes.SourceText, StringComparison.Ordinal);

            RazorDocumentModel overDoc = BuildSlotBoundaryDoc(prefix65534, node);
            GeneratedRazorResult overRes = RazorCodeEmitter.Emit(overDoc, components: ctxTable);
            Assert.Null(overRes.SourceText);
            Assert.True(
                HasDiagnostic(overRes.Diagnostics, "RAV003", "65,534"),
                $"{name} at slot 65535 did not emit RAV003 mentioning 65,534.");
        }
    }

    [Fact]
    public void B8a_MF2_DropTargetSlotBoundary_65534Passes_65535EmitsRav003()
    {
        RazorNode[] prefix65533 = CreateRegularButtonPrefix(65533);
        RazorNode[] prefix65534 = CreateRegularButtonPrefix(65534);

        // 1. Drop-only <DropTarget> path.
        RazorNode dropOnly = BuildDropTargetNode(includeClick: false);
        GeneratedRazorResult okDropOnly = RazorCodeEmitter.Emit(BuildSlotBoundaryDoc(prefix65533, dropOnly));
        Assert.True(okDropOnly.Diagnostics.IsEmpty);
        Assert.NotNull(okDropOnly.SourceText);
        Assert.Contains("case 65534 when e.Kind == global::Ravia.UiEventKind.Drop:", okDropOnly.SourceText, StringComparison.Ordinal);
        Assert.DoesNotContain("case 65535 when", okDropOnly.SourceText, StringComparison.Ordinal);
        Assert.DoesNotContain("case 0 when", okDropOnly.SourceText, StringComparison.Ordinal);

        GeneratedRazorResult overDropOnly = RazorCodeEmitter.Emit(BuildSlotBoundaryDoc(prefix65534, dropOnly));
        Assert.Null(overDropOnly.SourceText);
        Assert.True(HasDiagnostic(overDropOnly.Diagnostics, "RAV003", "65,534"));

        // 2. Combined OnClick + OnDrop <DropTarget> path.
        RazorNode dropWithClick = BuildDropTargetNode(includeClick: true);
        GeneratedRazorResult okCombined = RazorCodeEmitter.Emit(BuildSlotBoundaryDoc(prefix65533, dropWithClick));
        Assert.True(okCombined.Diagnostics.IsEmpty);
        Assert.NotNull(okCombined.SourceText);
        Assert.Contains("case 65534 when e.Kind == global::Ravia.UiEventKind.Click:", okCombined.SourceText, StringComparison.Ordinal);
        Assert.Contains("case 65534 when e.Kind == global::Ravia.UiEventKind.Drop:", okCombined.SourceText, StringComparison.Ordinal);
        Assert.DoesNotContain("case 65535 when", okCombined.SourceText, StringComparison.Ordinal);
        Assert.DoesNotContain("case 0 when", okCombined.SourceText, StringComparison.Ordinal);

        GeneratedRazorResult overCombined = RazorCodeEmitter.Emit(BuildSlotBoundaryDoc(prefix65534, dropWithClick));
        Assert.Null(overCombined.SourceText);
        Assert.True(HasDiagnostic(overCombined.Diagnostics, "RAV003", "65,534"));
    }

    [Fact]
    public void B8a_MF3_MixedDispatchAndInheritsChains_RouteSimpleEventSlotOnceWithZeroGc()
    {
        const string supportCs = """
            using Ravia;
            namespace TestB8a;

            public readonly struct CtxPayload
            {
                public readonly UiCommand Trigger;
                public CtxPayload(UiCommand trigger) => Trigger = trigger;
            }

            public sealed class CtxPanel : RaviaComponent
            {
                public int ContextCommandCount { get; private set; }

                [Parameter]
                public RenderFragment<CtxPayload> Controls { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                {
                    _ = b.OpenCol(Style.Default);
                    if (Controls.HasValue)
                    {
                        var ctx = new CtxPayload(new UiCommand(selfId, slotId: 1));
                        Controls.Invoke(ref b, in ctx, itemKey: 1u);
                    }

                    b.CloseCol();
                }

                public override void DispatchEvent(int slotId, in UiEvent e)
                {
                    if (slotId == 1 && e.Kind == UiEventKind.Click)
                    {
                        ContextCommandCount++;
                        return;
                    }

                    base.DispatchEvent(slotId, in e);
                }
            }

            public abstract class HandwrittenBase : RaviaComponent
            {
                public int BaseDispatchSawSimple { get; protected set; }
                public int OnEventCount { get; protected set; }

                public override void DispatchEvent(int slotId, in UiEvent e)
                {
                    if (slotId == ElementNode.SimpleEventSlot)
                    {
                        BaseDispatchSawSimple++;
                    }

                    base.DispatchEvent(slotId, in e);
                }

                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click)
                    {
                        OnEventCount++;
                    }
                }
            }
            """;

        const string mixedPage = """
            @namespace TestB8a
            @using Ravia
            <Col>
                <Button OnClick="@HandleClick">Regular</Button>
                <TextInput @bind-Value="_boundText" />
                <Button OnClick="() => HandleKeyed(42)">Keyed</Button>
                <CtxPanel @ref="_ctxPanel">
                    <Controls Context="v">
                        <Button OnClick="@v.Trigger">Ctx</Button>
                    </Controls>
                </CtxPanel>
                <DropTarget TPayload="string" OnClick="@HandleDropClick" OnDrop="HandleDrop" />
                @SimpleSlotFragment
            </Col>
            @code {
                private static readonly RenderFragmentDelegate s_simple = static (object owner, scoped ref FrameBuilder b, ComponentId oid, uint scope) =>
                {
                    _ = owner;
                    uint k = scope == 0u ? 99u : RaviaKeys.Combine(scope, 99u);
                    _ = b.OpenButton(FrameBuilder.ButtonDefaultStyle, oid.Value, k, InteractionFlags.Clickable, ElementNode.SimpleEventSlot);
                    _ = b.Text(Style.Default, "Simple"u8);
                    b.CloseButton();
                };

                private CtxPanel? _ctxPanel;
                private string _boundText = string.Empty;
                public int Clicks { get; private set; }
                public int KeyedArg { get; private set; }
                public int KeyedCount { get; private set; }
                public int DropClicks { get; private set; }
                public string? LastDrop { get; private set; }
                public string BoundText => _boundText;
                public int ContextCalls => _ctxPanel?.ContextCommandCount ?? 0;
                public int SimpleClicks { get; private set; }
                [Parameter]
                public RenderFragment SimpleSlotFragment
                {
                    get => new(this, Id, s_simple);
                    set { _ = value; }
                }

                private void HandleClick() => Clicks++;
                private void HandleDropClick() => DropClicks++;
                private void HandleKeyed(int id)
                {
                    KeyedArg = id;
                    KeyedCount++;
                }

                private void HandleDrop(string payload) => LastDrop = payload;

                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click)
                    {
                        SimpleClicks++;
                    }
                }
            }
            """;

        const string zeroEventPage = """
            @namespace TestB8a
            @using Ravia
            <Col><Text>Zero events</Text></Col>
            @code {
                public int SimpleClicks { get; private set; }
                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click) SimpleClicks++;
                }
            }
            """;

        const string handwrittenDerived = """
            @namespace TestB8a
            @inherits HandwrittenBase
            @using Ravia
            <Button OnClick="@HandleChildClick">Derived</Button>
            @code {
                public int ChildClicks { get; private set; }
                private void HandleChildClick() => ChildClicks++;
            }
            """;

        const string raviaBase = """
            @namespace TestB8a
            @using Ravia
            <Button OnClick="@HandleBaseClick">Base</Button>
            @code {
                public int BaseClicks { get; private set; }
                public int SimpleClicks { get; private set; }
                private void HandleBaseClick() => BaseClicks++;
                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click) SimpleClicks++;
                }
            }
            """;

        const string raviaDerived = """
            @namespace TestB8a
            @inherits RaviaBasePage
            @using Ravia
            <Button OnClick="@HandleSubClick">Sub</Button>
            @code {
                public int SubClicks { get; private set; }
                private void HandleSubClick() => SubClicks++;
            }
            """;

        (byte[] dllBytes, ImmutableArray<SyntaxTree> genTrees) = CompileRazorBundle(
            "TestB8aMixed",
            "TestB8a",
            [
                ("MixedPage.ravia", mixedPage),
                ("ZeroEventPage.ravia", zeroEventPage),
                ("HandwrittenDerived.ravia", handwrittenDerived),
                ("RaviaBasePage.ravia", raviaBase),
                ("RaviaDerivedPage.ravia", raviaDerived),
            ],
            extraCs: [supportCs]);

        string mixedSrc = genTrees.Single(t => t.FilePath.EndsWith("MixedPage.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("case global::Ravia.ElementNode.SimpleEventSlot:", mixedSrc, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.Drop:", mixedSrc, StringComparison.Ordinal);
        Assert.Contains("TryGetActiveDragPayload<string>(out var __dp)", mixedSrc, StringComparison.Ordinal);

        string zeroEventSrc = genTrees.Single(t => t.FilePath.EndsWith("ZeroEventPage.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.DoesNotContain("public override void DispatchEvent(", zeroEventSrc, StringComparison.Ordinal);

        var alc = new AssemblyLoadContext("B8aMF3", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(dllBytes);
            Assembly asm = alc.LoadFromStream(ms);

            // 1. Mixed component: SimpleEventSlot + regular + @bind + keyed + context command + <DropTarget> + 0 B GC dispatch.
            Type mixedType = asm.GetType("TestB8a.MixedPage", throwOnError: true)!;
            var mixed = (RaviaComponent)Activator.CreateInstance(mixedType)!;
            var host = new ComponentHost();
            using var arena = new FrameArena();
            ComponentId mixedId = host.MountRoot(mixed);

            RenderFrame(host, arena, mixedId);

            ushort regularSlot = 0;
            uint regularKey = 0;
            ushort bindSlot = 0;
            uint bindKey = 0;
            ushort keyedSlot = 0;
            uint keyedKey = 0;
            ushort ctxSlot = 0;
            uint ctxKey = 0;
            ushort dropSlot = 0;
            uint dropKey = 0;
            uint simpleKey = 0;
            bool foundSimpleSlot = false;

            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                ElementNode n = nodes[i];
                if (n.ComponentId != mixedId.Value || n.EventSlotId == ElementNode.NoEventSlot)
                {
                    continue;
                }

                if (n.EventSlotId == ElementNode.SimpleEventSlot)
                {
                    foundSimpleSlot = true;
                    simpleKey = n.StableKey;
                }
                else if (regularSlot == 0)
                {
                    regularSlot = n.EventSlotId;
                    regularKey = n.StableKey;
                }
                else if (bindSlot == 0)
                {
                    bindSlot = n.EventSlotId;
                    bindKey = n.StableKey;
                }
                else if (keyedSlot == 0)
                {
                    keyedSlot = n.EventSlotId;
                    keyedKey = n.StableKey;
                }
                else if (ctxSlot == 0)
                {
                    ctxSlot = n.EventSlotId;
                    ctxKey = n.StableKey;
                }
                else if (dropSlot == 0)
                {
                    dropSlot = n.EventSlotId;
                    dropKey = n.StableKey;
                }
            }

            Assert.True(foundSimpleSlot && regularSlot > 0 && bindSlot > 0 && keyedSlot > 0 && ctxSlot > 0 && dropSlot > 0);
            Assert.True(dropSlot <= ElementNode.MaxGeneratedEventSlot);

            var simpleClick = new UiEvent(UiEventKind.Click, stableKey: simpleKey);
            var regularClick = new UiEvent(UiEventKind.Click, stableKey: regularKey);
            var keyedClick = new UiEvent(UiEventKind.Click, stableKey: keyedKey);
            var ctxClick = new UiEvent(UiEventKind.Click, stableKey: ctxKey);

            Assert.True(host.DispatchEvent(mixedId, ElementNode.SimpleEventSlot, in simpleClick));
            Assert.Equal(1, (int)mixedType.GetProperty("SimpleClicks")!.GetValue(mixed)!);
            Assert.Equal(0, (int)mixedType.GetProperty("Clicks")!.GetValue(mixed)!);

            Assert.True(host.DispatchEvent(mixedId, regularSlot, in regularClick));
            Assert.Equal(1, (int)mixedType.GetProperty("Clicks")!.GetValue(mixed)!);
            Assert.Equal(1, (int)mixedType.GetProperty("SimpleClicks")!.GetValue(mixed)!);

            Assert.True(host.TextInputStates.SetTextUtf8(mixedId, bindKey, "hello"u8, host));
            var textChanged = new UiEvent(UiEventKind.Input, stableKey: bindKey);
            Assert.True(host.DispatchEvent(mixedId, bindSlot, in textChanged));
            Assert.Equal("hello", (string)mixedType.GetProperty("BoundText")!.GetValue(mixed)!);

            Assert.True(host.DispatchEvent(mixedId, keyedSlot, in keyedClick));
            Assert.Equal(42, (int)mixedType.GetProperty("KeyedArg")!.GetValue(mixed)!);
            Assert.Equal(1, (int)mixedType.GetProperty("KeyedCount")!.GetValue(mixed)!);

            Assert.True(host.DispatchEvent(mixedId, ctxSlot, in ctxClick));
            Assert.Equal(1, (int)mixedType.GetProperty("ContextCalls")!.GetValue(mixed)!);

            var dropClickEv = new UiEvent(UiEventKind.Click, stableKey: dropKey);
            Assert.True(host.DispatchEvent(mixedId, dropSlot, in dropClickEv));
            Assert.Equal(1, (int)mixedType.GetProperty("DropClicks")!.GetValue(mixed)!);
            var dropEv = new UiEvent(UiEventKind.Drop, stableKey: dropKey);
            Assert.True(host.DispatchEvent(mixedId, dropSlot, in dropEv));
            Assert.Equal(1, (int)mixedType.GetProperty("SimpleClicks")!.GetValue(mixed)!);

            // Warmed 0 B GC dispatch loop across SimpleEventSlot + regular + keyed + context command.
            for (int w = 0; w < 4; w++)
            {
                _ = host.DispatchEvent(mixedId, ElementNode.SimpleEventSlot, in simpleClick);
                _ = host.DispatchEvent(mixedId, regularSlot, in regularClick);
                _ = host.DispatchEvent(mixedId, keyedSlot, in keyedClick);
                _ = host.DispatchEvent(mixedId, ctxSlot, in ctxClick);
            }

            long beforeGc = GC.GetAllocatedBytesForCurrentThread();
            for (int m = 0; m < 16; m++)
            {
                _ = host.DispatchEvent(mixedId, ElementNode.SimpleEventSlot, in simpleClick);
                _ = host.DispatchEvent(mixedId, regularSlot, in regularClick);
                _ = host.DispatchEvent(mixedId, keyedSlot, in keyedClick);
                _ = host.DispatchEvent(mixedId, ctxSlot, in ctxClick);
            }

            long deltaGc = GC.GetAllocatedBytesForCurrentThread() - beforeGc;
            Assert.Equal(0L, deltaGc);

            // 2. Zero-event component inherits RaviaComponent.DispatchEvent -> OnEvent fires once.
            Type zeroType = asm.GetType("TestB8a.ZeroEventPage", throwOnError: true)!;
            var zeroComp = (RaviaComponent)Activator.CreateInstance(zeroType)!;
            var zeroHost = new ComponentHost();
            ComponentId zeroId = zeroHost.MountRoot(zeroComp);
            var click1 = new UiEvent(UiEventKind.Click, stableKey: 1u);
            Assert.True(zeroHost.DispatchEvent(zeroId, ElementNode.SimpleEventSlot, in click1));
            Assert.Equal(1, (int)zeroType.GetProperty("SimpleClicks")!.GetValue(zeroComp)!);

            // 3. Handwritten @inherits base -> SimpleEventSlot invokes base + OnEvent exactly once.
            Type hwDerivedType = asm.GetType("TestB8a.HandwrittenDerived", throwOnError: true)!;
            var hwDerived = (RaviaComponent)Activator.CreateInstance(hwDerivedType)!;
            var hwHost = new ComponentHost();
            ComponentId hwId = hwHost.MountRoot(hwDerived);
            Assert.True(hwHost.DispatchEvent(hwId, ElementNode.SimpleEventSlot, in click1));
            Assert.Equal(1, (int)hwDerivedType.GetProperty("BaseDispatchSawSimple")!.GetValue(hwDerived)!);
            Assert.Equal(1, (int)hwDerivedType.GetProperty("OnEventCount")!.GetValue(hwDerived)!);
            Assert.True(hwHost.DispatchEvent(hwId, slotId: 1, in click1));
            Assert.Equal(1, (int)hwDerivedType.GetProperty("ChildClicks")!.GetValue(hwDerived)!);

            // 4. .ravia -> @inherits .ravia chain -> SimpleEventSlot invokes OnEvent exactly once (not twice).
            Type raviaDerivedType = asm.GetType("TestB8a.RaviaDerivedPage", throwOnError: true)!;
            var raviaDerivedComp = (RaviaComponent)Activator.CreateInstance(raviaDerivedType)!;
            var chainHost = new ComponentHost();
            ComponentId chainId = chainHost.MountRoot(raviaDerivedComp);
            Assert.True(chainHost.DispatchEvent(chainId, ElementNode.SimpleEventSlot, in click1));
            Assert.Equal(1, (int)raviaDerivedType.GetProperty("SimpleClicks")!.GetValue(raviaDerivedComp)!);
            Assert.True(chainHost.DispatchEvent(chainId, slotId: 1, in click1));
            Assert.Equal(1, (int)raviaDerivedType.GetProperty("SubClicks")!.GetValue(raviaDerivedComp)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B8a_MF4_GenericTypeParamChild_RenderFragmentT_And_KeyedLoopParity_ZeroGc()
    {
        const string modelCs = """
            namespace TestB8a;
            public readonly record struct RowItem(int Id, string Label);
            """;

        const string genericListMarkup = """
            @namespace TestB8a
            @typeparam T
            @using Ravia
            <Col>
                @if (Items is not null)
                {
                    @for (int i = 0; i < Items.Length; i++)
                    {
                        @ItemTemplate(Items[i])
                    }
                }
            </Col>
            @code {
                [Parameter] public T[]? Items { get; set; }
                [Parameter] public RenderFragment<T> ItemTemplate { get; set; }
            }
            """;

        const string parentRavia = """
            @namespace TestB8a
            @using Ravia
            <Col>
                @foreach (RowItem row in _rows)
                {
                    <Button @key="@row.Id" OnClick="() => SelectLoop(row.Id)">@row.Label</Button>
                }
                <GenericList Items="@_rows">
                    <ItemTemplate Context="item">
                        <Button @key="@item.Id" OnClick="() => SelectTemplate(item.Id)">@item.Label</Button>
                    </ItemTemplate>
                </GenericList>
            </Col>
            @code {
                private readonly RowItem[] _rows =
                [
                    new RowItem(11, "One"),
                    new RowItem(22, "Two"),
                    new RowItem(33, "Three"),
                ];
                public int LastLoopId { get; private set; }
                public int LastTemplateId { get; private set; }
                private void SelectLoop(int id) { LastLoopId = id; StateHasChanged(); }
                private void SelectTemplate(int id) { LastTemplateId = id; StateHasChanged(); }
            }
            """;

        (byte[] dllBytes, ImmutableArray<SyntaxTree> genTrees) = CompileRazorBundle(
            "TestB8aGenerics",
            "TestB8a",
            [
                ("GenericList.ravia", genericListMarkup),
                ("ParityParent.ravia", parentRavia),
            ],
            extraCs: [modelCs]);

        string parentSrc = genTrees.Single(t => t.FilePath.EndsWith("ParityParent.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("GenericList<global::TestB8a.RowItem>", parentSrc, StringComparison.Ordinal);

        var alc = new AssemblyLoadContext("B8aMF4", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(dllBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type parentType = asm.GetType("TestB8a.ParityParent", throwOnError: true)!;
            var parent = (RaviaComponent)Activator.CreateInstance(parentType)!;

            var host = new ComponentHost();
            using var arena = new FrameArena();
            ComponentId rootId = host.MountRoot(parent);
            RenderFrame(host, arena, rootId);

            var buttonTargets = new List<(ushort SlotId, uint StableKey)>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].ComponentId == rootId.Value && nodes[i].EventSlotId > 0)
                {
                    buttonTargets.Add((nodes[i].EventSlotId, nodes[i].StableKey));
                }
            }

            // 3 direct @foreach buttons + 3 GenericList<RowItem> RenderFragment<RowItem> buttons.
            Assert.Equal(6, buttonTargets.Count);
            Assert.Equal(6, buttonTargets.Select(t => t.StableKey).Distinct().Count());
            Assert.All(buttonTargets, t => Assert.True(t.StableKey != 0u));

            // Click each direct loop button and verify exact ID dispatch.
            int[] expectedIds = [11, 22, 33];
            for (int i = 0; i < 3; i++)
            {
                var ev = new UiEvent(UiEventKind.Click, stableKey: buttonTargets[i].StableKey);
                Assert.True(host.DispatchEvent(rootId, buttonTargets[i].SlotId, in ev));
                Assert.Equal(expectedIds[i], (int)parentType.GetProperty("LastLoopId")!.GetValue(parent)!);
            }

            // Click each generic RenderFragment<T> button and verify exact ID dispatch.
            for (int i = 0; i < 3; i++)
            {
                var ev = new UiEvent(UiEventKind.Click, stableKey: buttonTargets[3 + i].StableKey);
                Assert.True(host.DispatchEvent(rootId, buttonTargets[3 + i].SlotId, in ev));
                Assert.Equal(expectedIds[i], (int)parentType.GetProperty("LastTemplateId")!.GetValue(parent)!);
            }

            // Warmed steady-state render + dispatch must allocate 0 bytes.
            var loopClick = new UiEvent(UiEventKind.Click, stableKey: buttonTargets[0].StableKey);
            var tmplClick = new UiEvent(UiEventKind.Click, stableKey: buttonTargets[3].StableKey);
            for (int w = 0; w < 4; w++)
            {
                _ = host.DispatchEvent(rootId, buttonTargets[0].SlotId, in loopClick);
                _ = host.DispatchEvent(rootId, buttonTargets[3].SlotId, in tmplClick);
                RenderFrame(host, arena, rootId);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int m = 0; m < 10; m++)
            {
                _ = host.DispatchEvent(rootId, buttonTargets[0].SlotId, in loopClick);
                _ = host.DispatchEvent(rootId, buttonTargets[3].SlotId, in tmplClick);
                RenderFrame(host, arena, rootId);
            }

            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, delta);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B8a_MF5_DebugHotReloadHygiene_And_RegistryInvalidation()
    {
        const string markup = """
            @namespace TestB8a
            @using Ravia
            <Col Class="p-4 gap-2">
                <Button OnClick="@HandleClick" Class="px-3 py-1 bg-[#1D4ED8] text-white">Count @_count</Button>
                @foreach (int id in _ids)
                {
                    <Button @key="@id" OnClick="() => Select(id)" Class="px-2 py-1">@id</Button>
                }
            </Col>
            @code {
                private readonly int[] _ids = [1, 2];
                private int _count;
                private int _selected;
                private void HandleClick() { _count++; StateHasChanged(); }
                private void Select(int id) { _selected = id; StateHasChanged(); }
                protected override void OnEvent(in UiEvent e) { _ = e; }
            }
            """;

        (byte[] dllBytes, ImmutableArray<SyntaxTree> genTrees) = CompileRazorBundle(
            "TestB8aHotReload",
            "TestB8a",
            [("HotReloadCard.ravia", markup)]);

        string generated = genTrees.Single(t => t.FilePath.EndsWith("HotReloadCard.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("private static global::Ravia.Style Style_N", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly global::Ravia.Style", generated, StringComparison.Ordinal);

        string dispatchSection = generated
            .Split("public override void DispatchEvent(")[1]
            .Split("private static global::Ravia.Style")[0];
        Assert.Contains("case global::Ravia.ElementNode.SimpleEventSlot:", dispatchSection, StringComparison.Ordinal);
        Assert.Contains("base.DispatchEvent(slotId, in e);", dispatchSection, StringComparison.Ordinal);
        Assert.DoesNotContain("=>", dispatchSection, StringComparison.Ordinal);

        var alc = new AssemblyLoadContext("B8aMF5", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(dllBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type cardType = asm.GetType("TestB8a.HotReloadCard", throwOnError: true)!;

            // Zero compiler-synthesized closure classes (Hot Reload rude-edit hygiene).
            Type[] closureTypes = asm.GetTypes()
                .Where(t => t.Name.Contains("<>c__DisplayClass", StringComparison.Ordinal))
                .ToArray();
            Assert.Empty(closureTypes);

            var card = (RaviaComponent)Activator.CreateInstance(cardType)!;
            var host = new ComponentHost();
            using var arena = new FrameArena();
            int wakeups = 0;
            RaviaHotReloadRegistry.Register(host, () => wakeups++);
            try
            {
                ComponentId rootId = host.MountRoot(card);
                RenderFrame(host, arena, rootId);
                Assert.False(host.HasDirtyComponents);

                long countBefore = RaviaHotReloadRegistry.UpdateCount;
                RaviaHotReloadRegistry.NotifyHotReload([cardType]);
                Assert.True(RaviaHotReloadRegistry.UpdateCount > countBefore);
                Assert.Equal(1, wakeups);
                Assert.True(host.HasDirtyComponents);
                RenderFrame(host, arena, rootId);
                Assert.False(host.HasDirtyComponents);

                if (MetadataUpdater.IsSupported)
                {
                    RaviaHotReloadHandler.UpdateApplication([cardType]);
                    Assert.Equal(2, wakeups);
                    Assert.True(host.HasDirtyComponents);
                }
            }
            finally
            {
                RaviaHotReloadRegistry.Unregister(host);
            }
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B8a_MF6_CrossAssemblyComponentMetadataIdentity_ExternAlias_Equality_And_RemountStaleId()
    {
        const string acmeCs = """
            using Ravia;
            namespace Shared.Ui;

            public sealed class Badge : RaviaComponent
            {
                public int ClickCount { get; private set; }

                [Parameter]
                public RenderFragment AcmeSlot { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                {
                    _ = b.OpenButton(FrameBuilder.ButtonDefaultStyle, selfId.Value, 1u, InteractionFlags.Clickable, eventSlotId: 1);
                    _ = b.Text(Style.Default, "Acme"u8);
                    b.CloseButton();
                }

                public override void DispatchEvent(int slotId, in UiEvent e)
                {
                    if (slotId == 1 && e.Kind == UiEventKind.Click)
                    {
                        ClickCount++;
                        return;
                    }

                    base.DispatchEvent(slotId, in e);
                }
            }

            public sealed class GenericBadge<T> : RaviaComponent
            {
                [Parameter]
                public T? Value { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public sealed class LocalOnly
            {
                public int NotAComponent { get; set; }
            }
            """;

        const string contosoCs = """
            using Ravia;
            namespace Shared.Ui;

            public sealed class Badge : RaviaComponent
            {
                [Parameter]
                public RenderFragment ContosoSlot { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public sealed class GenericBadge<T> : RaviaComponent
            {
                [Parameter]
                public T? Value { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        byte[] acmeBytes = CompileCSharpAssembly("Acme.Ui", acmeCs);
        byte[] contosoBytes = CompileCSharpAssembly("Contoso.Ui", contosoCs);

        MetadataReference acmeGlobalRef = MetadataReference.CreateFromImage(acmeBytes);
        MetadataReference contosoGlobalRef = MetadataReference.CreateFromImage(contosoBytes);

        // 1. Global references: both Acme.Ui and Contoso.Ui Shared.Ui.Badge preserved with distinct AssemblyName.
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation();
        CSharpCompilation appGlobalComp = CSharpCompilation.Create(
            assemblyName: "App",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeGlobalRef, contosoGlobalRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        ComponentMetadataTable globalTable = ComponentMetadataTable.Build(appGlobalComp, []);
        Assert.Equal("App", globalTable.CurrentAssemblyName);

        ComponentDescriptor[] globalBadges = GetDescriptors(globalTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Equal(2, globalBadges.Length);
        Assert.Equal(["Acme.Ui", "Contoso.Ui"], globalBadges.Select(d => d.AssemblyName).ToArray());
        Assert.True(globalBadges[0].TryGetFragment("AcmeSlot", out _));
        Assert.False(globalBadges[0].TryGetFragment("ContosoSlot", out _));
        Assert.True(globalBadges[1].TryGetFragment("ContosoSlot", out _));
        Assert.False(globalBadges[1].TryGetFragment("AcmeSlot", out _));

        // TryResolveSelf must NOT return a foreign descriptor when CurrentAssemblyName is non-empty.
        Assert.False(globalTable.TryResolveSelf("Shared.Ui", "Badge", arity: 0, out _));

        // Ambiguous foreign same-arity matches return false WITHOUT false RAV047 generic ambiguity.
        var sharedUsings = new EquatableArray<string>(ImmutableArray.Create("Shared.Ui"));
        Assert.False(globalTable.TryResolveComponent("Badge", "App", sharedUsings, passedAttributeNames: null, out _, out bool isAmbig0));
        Assert.False(isAmbig0);
        Assert.False(globalTable.TryResolveComponent("GenericBadge", "App", sharedUsings, passedAttributeNames: ["T"], out _, out bool isAmbig1));
        Assert.False(isAmbig1);

        // 2. Extern-alias references: ReferencedAssemblySymbols scanning still discovers both assemblies.
        MetadataReference acmeAliasRef = MetadataReference.CreateFromImage(
            acmeBytes,
            new MetadataReferenceProperties(aliases: ImmutableArray.Create("AcmeAlias")));
        MetadataReference contosoAliasRef = MetadataReference.CreateFromImage(
            contosoBytes,
            new MetadataReferenceProperties(aliases: ImmutableArray.Create("ContosoAlias")));

        CSharpCompilation appExternComp = CSharpCompilation.Create(
            assemblyName: "AppExtern",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeAliasRef, contosoAliasRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        ComponentMetadataTable externTable = ComponentMetadataTable.Build(appExternComp, []);
        ComponentDescriptor[] externBadges = GetDescriptors(externTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Equal(2, externBadges.Length);
        Assert.Equal(["Acme.Ui", "Contoso.Ui"], externBadges.Select(d => d.AssemblyName).ToArray());
        Assert.All(externBadges, b => Assert.True(b.IsExternAliasOnly));

        // 2a. Extern-alias-only reference without any global Badge must NOT resolve via unqualified TryResolveComponent.
        CSharpCompilation contosoOnlyExternComp = CSharpCompilation.Create(
            assemblyName: "AppContosoExternOnly",
            syntaxTrees: [],
            references: baseComp.References.Concat([contosoAliasRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable contosoOnlyExternTable = ComponentMetadataTable.Build(contosoOnlyExternComp, []);
        ComponentDescriptor[] contosoOnlyEntries = GetDescriptors(contosoOnlyExternTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Single(contosoOnlyEntries);
        Assert.True(contosoOnlyEntries[0].IsExternAliasOnly);
        Assert.False(contosoOnlyExternTable.TryResolveComponent("Badge", "AppContosoExternOnly", sharedUsings, out _));

        // 2b. Acme.Ui global + Contoso.Ui extern alias: <Badge> resolves unambiguously to Acme.Ui while Contoso.Ui stays in Components.
        CSharpCompilation mixedAliasComp = CSharpCompilation.Create(
            assemblyName: "AppMixedAlias",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeGlobalRef, contosoAliasRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable mixedAliasTable = ComponentMetadataTable.Build(mixedAliasComp, []);
        ComponentDescriptor[] mixedAliasBadges = GetDescriptors(mixedAliasTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Equal(2, mixedAliasBadges.Length);
        Assert.False(mixedAliasBadges[0].IsExternAliasOnly);
        Assert.True(mixedAliasBadges[1].IsExternAliasOnly);
        Assert.True(mixedAliasTable.TryResolveComponent("Badge", "AppMixedAlias", sharedUsings, out ComponentDescriptor mixedResolved));
        Assert.Equal("Acme.Ui", mixedResolved.AssemblyName);

        // 2c. Inaccessible foreign internal RaviaComponent is excluded from Components and never blocks global public resolution.
        const string contosoInternalCs = """
            using Ravia;
            namespace Shared.Ui;

            internal sealed class Badge : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;
        MetadataReference contosoInternalRef = MetadataReference.CreateFromImage(
            CompileCSharpAssembly("Contoso.Internal.Ui", contosoInternalCs));
        CSharpCompilation internalFilterComp = CSharpCompilation.Create(
            assemblyName: "AppInternalFilter",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeGlobalRef, contosoInternalRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable internalFilterTable = ComponentMetadataTable.Build(internalFilterComp, []);
        ComponentDescriptor[] accessibleBadges = GetDescriptors(internalFilterTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Single(accessibleBadges);
        Assert.Equal("Acme.Ui", accessibleBadges[0].AssemblyName);
        Assert.True(internalFilterTable.TryResolveComponent("Badge", "AppInternalFilter", sharedUsings, out ComponentDescriptor publicBadge));
        Assert.Equal("Acme.Ui", publicBadge.AssemblyName);

        // 2d. Multi-arity cross-assembly scoring: all candidates of an ambiguous arity participate in T* and generic-only param matching.
        const string acmeWidgetsCs = """
            using Ravia;
            namespace Shared.Ui;

            public sealed class Widget : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public sealed class Widget<T> : RaviaComponent
            {
                [Parameter] public T? Foo { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;
        const string contosoWidgetsCs = """
            using Ravia;
            namespace Shared.Ui;

            public sealed class Widget<TItem> : RaviaComponent
            {
                [Parameter] public TItem? Bar { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;
        MetadataReference acmeWidgetsRef = MetadataReference.CreateFromImage(CompileCSharpAssembly("Acme.Widgets", acmeWidgetsCs));
        MetadataReference contosoWidgetsRef = MetadataReference.CreateFromImage(CompileCSharpAssembly("Contoso.Widgets", contosoWidgetsCs));
        CSharpCompilation multiArityComp = CSharpCompilation.Create(
            assemblyName: "AppMultiArity",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeWidgetsRef, contosoWidgetsRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable multiArityTable = ComponentMetadataTable.Build(multiArityComp, []);

        // <Widget TItem="string" /> matches arity-1 Contoso.Widgets.Widget<TItem> (ambiguous arity 1) -> must NOT fall back to arity-0 Acme.Widgets.Widget!
        Assert.False(multiArityTable.TryResolveComponent("Widget", "AppMultiArity", sharedUsings, ["TItem"], out _, out bool isAmbigTItem, out bool isCrossAmbigTItem));
        Assert.False(isAmbigTItem);
        Assert.True(isCrossAmbigTItem);

        // <Widget Bar="@x" /> matches generic-only param on Contoso.Widgets.Widget<TItem> (ambiguous arity 1) -> must NOT fall back to arity-0!
        Assert.False(multiArityTable.TryResolveComponent("Widget", "AppMultiArity", sharedUsings, ["Bar"], out _, out bool isAmbigBar, out bool isCrossAmbigBar));
        Assert.False(isAmbigBar);
        Assert.True(isCrossAmbigBar);

        // <Widget /> with no generic-only attrs still resolves unambiguously to arity-0 Acme.Widgets.Widget.
        Assert.True(multiArityTable.TryResolveComponent("Widget", "AppMultiArity", sharedUsings, passedAttributeNames: null, out ComponentDescriptor arity0Widget, out bool isAmbigArity0, out bool isCrossAmbigArity0));
        Assert.False(isAmbigArity0);
        Assert.False(isCrossAmbigArity0);
        Assert.Equal(0, arity0Widget.Arity);
        Assert.Equal("Acme.Widgets", arity0Widget.AssemblyName);

        // 2d-emit. Code emission must ALSO reject cross-assembly ambiguity with RAV003 instead of falling back to a non-generic
        //          Widget that happens to accept a string TItem parameter!
        const string acmeCompatibleWidgetCs = """
            using Ravia;
            namespace Shared.Ui;

            public sealed class Widget : RaviaComponent
            {
                [Parameter] public string? TItem { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public sealed class Widget<TItem> : RaviaComponent
            {
                [Parameter] public TItem? Value { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;
        MetadataReference acmeCompatWidgetRef = MetadataReference.CreateFromImage(
            CompileCSharpAssembly("Acme.CompatWidgets", acmeCompatibleWidgetCs));
        CSharpCompilation emitAmbigComp = CSharpCompilation.Create(
            assemblyName: "AppEmitAmbig",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeCompatWidgetRef, contosoWidgetsRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable emitAmbigTable = ComponentMetadataTable.Build(emitAmbigComp, []);

        const string ambigMarkup = """
            @namespace AppEmitAmbig
            @using Ravia
            @using Shared.Ui

            <Widget TItem="int" />
            """;
        RazorDocumentModel ambigDoc = RazorParser.Parse("/AppEmitAmbig/AmbigPage.ravia", ambigMarkup, "AppEmitAmbig", "/AppEmitAmbig");
        GeneratedRazorResult ambigEmit = RazorCodeEmitter.Emit(ambigDoc, components: emitAmbigTable);
        Assert.Null(ambigEmit.SourceText);
        Assert.True(HasDiagnostic(ambigEmit.Diagnostics, "RAV003", "Ambiguous component reference"));

        const string qualifiedAmbigMarkup = """
            @namespace AppEmitAmbig
            @using Ravia

            <Shared.Ui.Widget TItem="int" />
            """;
        RazorDocumentModel qualifiedAmbigDoc = RazorParser.Parse("/AppEmitAmbig/QualifiedAmbigPage.ravia", qualifiedAmbigMarkup, "AppEmitAmbig", "/AppEmitAmbig");
        GeneratedRazorResult qualifiedAmbigEmit = RazorCodeEmitter.Emit(qualifiedAmbigDoc, components: emitAmbigTable);
        Assert.Null(qualifiedAmbigEmit.SourceText);
        Assert.True(HasDiagnostic(qualifiedAmbigEmit.Diagnostics, "RAV003", "Ambiguous component reference"));

        // 2e. Cross-assembly collision in currentNamespace or an earlier @using must NOT fall through to outer/later namespaces!
        const string fallbackBadgesCs = """
            using Ravia;
            namespace Shared
            {
                public sealed class Badge : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
            }
            namespace Other.Ui
            {
                public sealed class Badge : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
            }
            """;
        MetadataReference fallbackBadgesRef = MetadataReference.CreateFromImage(
            CompileCSharpAssembly("Fallback.Ui", fallbackBadgesCs));
        CSharpCompilation fallthroughComp = CSharpCompilation.Create(
            assemblyName: "AppFallthroughGuard",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeGlobalRef, contosoGlobalRef, fallbackBadgesRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable fallthroughTable = ComponentMetadataTable.Build(fallthroughComp, []);
        var otherUsings = new EquatableArray<string>(ImmutableArray.Create("Other.Ui"));
        Assert.False(fallthroughTable.TryResolveComponent(
            "Badge",
            currentNamespace: "Shared.Ui",
            usings: otherUsings,
            passedAttributeNames: null,
            out _,
            out bool isAmbigInnerCollision));
        Assert.False(isAmbigInnerCollision);

        var sharedThenOtherUsings = new EquatableArray<string>(ImmutableArray.Create("Shared.Ui", "Other.Ui"));
        Assert.False(fallthroughTable.TryResolveComponent(
            "Badge",
            currentNamespace: "Unrelated.App",
            usings: sharedThenOtherUsings,
            passedAttributeNames: null,
            out _,
            out bool isAmbigUsingCollision));
        Assert.False(isAmbigUsingCollision);

        // Meanwhile when Shared.Ui is extern-alias-only, unqualified lookup still falls through cleanly to Other.Ui.Badge.
        CSharpCompilation externFallthroughComp = CSharpCompilation.Create(
            assemblyName: "AppExternFallthrough",
            syntaxTrees: [],
            references: baseComp.References.Concat([acmeAliasRef, contosoAliasRef, fallbackBadgesRef]),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        ComponentMetadataTable externFallthroughTable = ComponentMetadataTable.Build(externFallthroughComp, []);
        Assert.True(externFallthroughTable.TryResolveComponent(
            "Badge",
            currentNamespace: "Shared.Ui",
            usings: otherUsings,
            out ComponentDescriptor outerFallbackBadge));
        Assert.Equal("Fallback.Ui", outerFallbackBadge.AssemblyName);
        Assert.Equal("Shared", outerFallbackBadge.Namespace);

        // 3. Current-assembly Shared.Ui.Badge override + compilation.Assembly-scoped knownRaviaPartials check.
        RazorDocumentModel localBadgeDoc = RazorParser.Parse(
            "Badge.ravia",
            """
            @namespace Shared.Ui
            @using Ravia
            <Box />
            @code {
                [Parameter] public RenderFragment LocalSlot { get; set; }
            }
            """,
            "Shared.Ui",
            "/proj");
        RazorDocumentModel localOnlyDoc = RazorParser.Parse(
            "LocalOnly.ravia",
            """
            @namespace Shared.Ui
            @using Ravia
            <Box />
            """,
            "Shared.Ui",
            "/proj");

        ComponentMetadataTable overrideTable = ComponentMetadataTable.Build(appGlobalComp, [localBadgeDoc, localOnlyDoc]);
        ComponentDescriptor[] allBadges = GetDescriptors(overrideTable, "Shared.Ui", "Badge", arity: 0);
        Assert.Equal(3, allBadges.Length);
        Assert.Equal(["Acme.Ui", "App", "Contoso.Ui"], allBadges.Select(d => d.AssemblyName).ToArray());

        Assert.True(overrideTable.TryResolveSelf("Shared.Ui", "Badge", arity: 0, out ComponentDescriptor selfBadge));
        Assert.Equal("App", selfBadge.AssemblyName);
        Assert.True(selfBadge.TryGetFragment("LocalSlot", out _));

        Assert.True(overrideTable.TryResolveComponent("Badge", "Shared.Ui", EquatableArray<string>.Empty, out ComponentDescriptor resolvedBadge));
        Assert.Equal("App", resolvedBadge.AssemblyName);
        Assert.True(resolvedBadge.TryGetFragment("LocalSlot", out _));

        // Foreign non-RaviaComponent Acme.Ui Shared.Ui.LocalOnly must NOT be misclassified via knownRaviaPartials!
        ComponentDescriptor[] localOnlyEntries = GetDescriptors(overrideTable, "Shared.Ui", "LocalOnly", arity: 0);
        Assert.Single(localOnlyEntries);
        Assert.Equal("App", localOnlyEntries[0].AssemblyName);

        // 4. Incremental value equality across AssemblyName & CurrentAssemblyName (plus default struct safety).
        ComponentMetadataTable globalTableCopy = ComponentMetadataTable.Build(appGlobalComp, []);
        Assert.True(globalTable.Equals(globalTableCopy));
        Assert.Equal(globalTable.GetHashCode(), globalTableCopy.GetHashCode());

        var differentCurrentAsm = new ComponentMetadataTable(globalTable.Components, "OtherApp");
        Assert.False(globalTable.Equals(differentCurrentAsm));

        Assert.False(globalBadges[0].Equals(new ComponentDescriptor(
            globalBadges[0].Namespace,
            globalBadges[0].Name,
            globalBadges[0].HasStyleOverrideParameter,
            globalBadges[0].Fragments,
            assemblyName: "Other.Ui")));
        Assert.False(globalBadges[0].Equals(new ComponentDescriptor(
            globalBadges[0].Namespace,
            globalBadges[0].Name,
            globalBadges[0].HasStyleOverrideParameter,
            globalBadges[0].Fragments,
            assemblyName: globalBadges[0].AssemblyName,
            isExternAliasOnly: true)));

        ComponentMetadataTable defaultTable = default;
        Assert.True(ComponentMetadataTable.Empty.Equals(defaultTable));
        Assert.Equal(ComponentMetadataTable.Empty.GetHashCode(), defaultTable.GetHashCode());

        // 5. Remount stale-ID rejection on Acme.Ui Shared.Ui.Badge.
        var alc = new AssemblyLoadContext("B8aMF6Remount", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(acmeBytes);
            Assembly acmeAsm = alc.LoadFromStream(ms);
            Type badgeType = acmeAsm.GetType("Shared.Ui.Badge", throwOnError: true)!;
            var first = (RaviaComponent)Activator.CreateInstance(badgeType)!;
            var second = (RaviaComponent)Activator.CreateInstance(badgeType)!;
            PropertyInfo clickProp = badgeType.GetProperty("ClickCount")!;

            var host = new ComponentHost();
            ComponentId firstId = host.MountRoot(first);
            var click = new UiEvent(UiEventKind.Click, stableKey: 1u);
            Assert.True(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(first)!);

            host.Clear();
            ComponentId secondId = host.MountRoot(second);
            Assert.NotEqual(firstId, secondId);
            Assert.False(host.DispatchEvent(firstId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(first)!);
            Assert.Equal(0, (int)clickProp.GetValue(second)!);
            Assert.True(host.DispatchEvent(secondId, slotId: 1, in click));
            Assert.Equal(1, (int)clickProp.GetValue(second)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void B8a_MF7_LaneBShowcasePage_CompilesCleanly_And_RoutesMixedGeneratedAndSimpleEvents()
    {
        string repoRoot = FindRepoRoot();
        string raviaPath = Path.Combine(repoRoot, "samples", "Ravia.Samples.M15", "LaneB", "LaneBShowcasePage.ravia");
        string codeBehindPath = Path.Combine(repoRoot, "samples", "Ravia.Samples.M15", "LaneB", "LaneBShowcasePage.ravia.cs");
        string raviaText = File.ReadAllText(raviaPath);
        string codeBehindText = File.ReadAllText(codeBehindPath);

        (byte[] dllBytes, ImmutableArray<SyntaxTree> genTrees) = CompileRazorBundle(
            "Ravia.Samples.M15.LaneBProbe",
            "Ravia.Samples.M15.LaneB",
            [("LaneBShowcasePage.ravia", raviaText)],
            extraCs:
            [
                "global using System;\nglobal using System.Collections.Generic;\nglobal using Ravia;",
                codeBehindText,
            ],
            treatWarningsAsErrors: true);

        string generated = genTrees.Single(t => t.FilePath.EndsWith("LaneBShowcasePage.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        Assert.Contains("case global::Ravia.ElementNode.SimpleEventSlot:", generated, StringComparison.Ordinal);
        Assert.Contains("base.DispatchEvent(slotId, in e);", generated, StringComparison.Ordinal);

        var alc = new AssemblyLoadContext("B8aMF7Showcase", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(dllBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type pageType = asm.GetType("Ravia.Samples.M15.LaneB.LaneBShowcasePage", throwOnError: true)!;
            var page = (RaviaComponent)Activator.CreateInstance(pageType)!;

            var host = new ComponentHost();
            using var arena = new FrameArena();
            ComponentId rootId = host.MountRoot(page);
            RenderFrame(host, arena, rootId);

            var ownedButtons = new List<(ushort SlotId, uint StableKey)>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].ComponentId == rootId.Value && nodes[i].EventSlotId != ElementNode.NoEventSlot)
                {
                    ownedButtons.Add((nodes[i].EventSlotId, nodes[i].StableKey));
                }
            }

            // 1 markup OnClick + 1 SimpleEventSlot + 3 keyed @foreach + 3 generic RenderFragment<T> = 8 interactive buttons.
            Assert.Equal(8, ownedButtons.Count);
            Assert.Equal(8, ownedButtons.Select(b => b.StableKey).Distinct().Count());

            (ushort SlotId, uint StableKey) simpleBtn = Assert.Single(ownedButtons, b => b.SlotId == ElementNode.SimpleEventSlot);
            (ushort SlotId, uint StableKey) markupBtn = ownedButtons[0];
            Assert.NotEqual(ElementNode.SimpleEventSlot, markupBtn.SlotId);

            // Click generated markup OnClick button.
            var markupEv = new UiEvent(UiEventKind.Click, stableKey: markupBtn.StableKey);
            Assert.True(host.DispatchEvent(rootId, markupBtn.SlotId, in markupEv));
            Assert.Equal(1, (int)pageType.GetProperty("MarkupClicks")!.GetValue(page)!);
            Assert.Equal(0, (int)pageType.GetProperty("SimpleClicks")!.GetValue(page)!);

            // Click SimpleEventSlot button -> OnEvent fires exactly once.
            var simpleEv = new UiEvent(UiEventKind.Click, stableKey: simpleBtn.StableKey);
            Assert.True(host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in simpleEv));
            Assert.Equal(1, (int)pageType.GetProperty("SimpleClicks")!.GetValue(page)!);
            Assert.Equal(1, (int)pageType.GetProperty("MarkupClicks")!.GetValue(page)!);

            // Click second keyed loop button (Beta -> 202) and third generic child button (Gamma -> 303).
            (ushort SlotId, uint StableKey)[] nonSimple = ownedButtons.Where(b => b.SlotId != ElementNode.SimpleEventSlot).ToArray();
            var betaLoopEv = new UiEvent(UiEventKind.Click, stableKey: nonSimple[2].StableKey);
            Assert.True(host.DispatchEvent(rootId, nonSimple[2].SlotId, in betaLoopEv));
            Assert.Equal(202, (int)pageType.GetProperty("SelectedItemId")!.GetValue(page)!);

            var gammaGenericEv = new UiEvent(UiEventKind.Click, stableKey: nonSimple[6].StableKey);
            Assert.True(host.DispatchEvent(rootId, nonSimple[6].SlotId, in gammaGenericEv));
            Assert.Equal(303, (int)pageType.GetProperty("SelectedItemId")!.GetValue(page)!);
            Assert.Equal(1, (int)pageType.GetProperty("GenericClicks")!.GetValue(page)!);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static void RenderFrame(ComponentHost host, FrameArena arena, ComponentId rootId)
    {
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    private static ComponentDescriptor[] GetDescriptors(ComponentMetadataTable table, string ns, string name, int arity)
    {
        var result = new List<ComponentDescriptor>(2);
        for (int i = 0; i < table.Components.Length; i++)
        {
            ComponentDescriptor d = table.Components[i];
            if (d.Arity == arity &&
                string.Equals(d.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(d.Name, name, StringComparison.Ordinal))
            {
                result.Add(d);
            }
        }

        return result.ToArray();
    }

    private static byte[] CompileCSharpAssembly(string assemblyName, string source)
    {
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation();
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            source,
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));
        CSharpCompilation comp = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [tree],
            references: baseComp.References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        EmitResult emitResult = comp.Emit(peStream);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));
        return peStream.ToArray();
    }

    private static (byte[] DllBytes, ImmutableArray<SyntaxTree> GeneratedTrees) CompileRazorBundle(
        string assemblyName,
        string rootNamespace,
        (string Path, string Content)[] raviaFiles,
        string[]? extraCs = null,
        bool treatWarningsAsErrors = false)
    {
        CSharpCompilation baseComp = RazorParserTests.CreateBaseCompilation();
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        SyntaxTree[] syntaxTrees = extraCs is null
            ? []
            : extraCs.Select(code => CSharpSyntaxTree.ParseText(code, parseOptions)).ToArray();

        CSharpCompilationOptions options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithNullableContextOptions(NullableContextOptions.Enable)
            .WithGeneralDiagnosticOption(treatWarningsAsErrors ? ReportDiagnostic.Error : ReportDiagnostic.Default);

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: syntaxTrees,
            references: baseComp.References,
            options: options);

        ImmutableArray<AdditionalText> additionalTexts = raviaFiles
            .Select(f => (AdditionalText)new RazorParserTests.InMemoryAdditionalText(f.Path, f.Content))
            .ToImmutableArray();

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts,
            parseOptions: parseOptions,
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider(rootNamespace, "/proj"));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var peStream = new MemoryStream();
        EmitResult emitResult = outputCompilation.Emit(peStream);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));

        return (peStream.ToArray(), driver.GetRunResult().GeneratedTrees);
    }

    private static string FindRepoRoot()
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

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx ancestor directory.");
    }

    private static bool HasDiagnostic(EquatableArray<RazorDiagnosticInfo> diags, string id, string messageContains)
    {
        for (int i = 0; i < diags.Length; i++)
        {
            if (string.Equals(diags[i].Id, id, StringComparison.Ordinal) &&
                diags[i].Arg0.Contains(messageContains, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static RazorNode[] CreateRegularButtonPrefix(int count)
    {
        var nodes = new RazorNode[count];
        RazorNode btn = BuildButtonClickNode();
        Array.Fill(nodes, btn);
        return nodes;
    }

    private static ComponentMetadataTable CreateContextCommandMetadataTable()
    {
        var ctxHost = new ComponentDescriptor(
            @namespace: "TestB8a",
            name: "CtxHost",
            hasStyleOverrideParameter: false,
            fragments: new EquatableArray<FragmentSlotDescriptor>(ImmutableArray.Create(
                new FragmentSlotDescriptor("Controls", isTyped: true, contextTypeName: "global::TestB8a.Ctx"))),
            assemblyName: "TestB8a");
        return new ComponentMetadataTable(
            new EquatableArray<ComponentDescriptor>(ImmutableArray.Create(ctxHost)),
            currentAssemblyName: "TestB8a");
    }

    private static RazorDocumentModel BuildSlotBoundaryDoc(RazorNode[] prefixNodes, RazorNode finalNode)
    {
        ImmutableArray<RazorNode>.Builder children = ImmutableArray.CreateBuilder<RazorNode>(prefixNodes.Length + 1);
        children.AddRange(prefixNodes);
        children.Add(finalNode);

        var root = new RazorElementNode(
            "Col",
            IsSelfClosing: false,
            EquatableArray<RazorAttributeNode>.Empty,
            new EquatableArray<RazorNode>(children.MoveToImmutable()),
            DummySpan);

        return new RazorDocumentModel(
            FilePath: "Boundary.ravia",
            HintName: "Boundary.ravia.g.cs",
            ComponentName: "Boundary",
            Namespace: "TestB8a",
            Usings: new EquatableArray<string>(ImmutableArray.Create("Ravia")),
            RootNodes: new EquatableArray<RazorNode>(ImmutableArray.Create<RazorNode>(root)),
            CodeBlocks: new EquatableArray<RazorCodeBlock>(ImmutableArray.Create(
                new RazorCodeBlock(
                    """
                    private string _text = string.Empty;
                    private string _card = "card";
                    private void Handle() { }
                    private void Select(int id) { _ = id; }
                    private void HandleDrop(string payload) { _ = payload; }
                    """,
                    StartLine: 1))),
            Diagnostics: EquatableArray<RazorDiagnosticInfo>.Empty);
    }

    private static RazorElementNode BuildButtonClickNode() =>
        new(
            "Button",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("OnClick", RazorAttributeValueKind.Literal, "Handle", DummySpan))),
            EquatableArray<RazorNode>.Empty,
            DummySpan);

    private static RazorElementNode BuildBindTextInputNode() =>
        new(
            "TextInput",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("@bind-Value", RazorAttributeValueKind.Literal, "_text", DummySpan))),
            EquatableArray<RazorNode>.Empty,
            DummySpan);

    private static RazorElementNode BuildKeyedLambdaButtonNode() =>
        new(
            "Button",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("OnClick", RazorAttributeValueKind.Literal, "() => Select(1)", DummySpan))),
            EquatableArray<RazorNode>.Empty,
            DummySpan);

    private static RazorElementNode BuildContextCommandNode()
    {
        var innerBtn = new RazorElementNode(
            "Button",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("OnClick", RazorAttributeValueKind.Expression, "v.Run", DummySpan))),
            EquatableArray<RazorNode>.Empty,
            DummySpan);
        var controls = new RazorElementNode(
            "Controls",
            IsSelfClosing: false,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("Context", RazorAttributeValueKind.Literal, "v", DummySpan))),
            new EquatableArray<RazorNode>(ImmutableArray.Create<RazorNode>(innerBtn)),
            DummySpan);
        return new RazorElementNode(
            "CtxHost",
            IsSelfClosing: false,
            EquatableArray<RazorAttributeNode>.Empty,
            new EquatableArray<RazorNode>(ImmutableArray.Create<RazorNode>(controls)),
            DummySpan);
    }

    private static RazorElementNode BuildDraggableClickNode() =>
        new(
            "Draggable",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(ImmutableArray.Create(
                new RazorAttributeNode("Payload", RazorAttributeValueKind.Expression, "_card", DummySpan),
                new RazorAttributeNode("OnClick", RazorAttributeValueKind.Literal, "Handle", DummySpan))),
            EquatableArray<RazorNode>.Empty,
            DummySpan);

    private static RazorElementNode BuildDropTargetNode(bool includeClick)
    {
        ImmutableArray<RazorAttributeNode>.Builder attrs = ImmutableArray.CreateBuilder<RazorAttributeNode>(includeClick ? 3 : 2);
        attrs.Add(new RazorAttributeNode("TPayload", RazorAttributeValueKind.Literal, "string", DummySpan));
        attrs.Add(new RazorAttributeNode("OnDrop", RazorAttributeValueKind.Literal, "HandleDrop", DummySpan));
        if (includeClick)
        {
            attrs.Add(new RazorAttributeNode("OnClick", RazorAttributeValueKind.Literal, "Handle", DummySpan));
        }

        return new RazorElementNode(
            "DropTarget",
            IsSelfClosing: true,
            new EquatableArray<RazorAttributeNode>(attrs.MoveToImmutable()),
            EquatableArray<RazorNode>.Empty,
            DummySpan);
    }
}
