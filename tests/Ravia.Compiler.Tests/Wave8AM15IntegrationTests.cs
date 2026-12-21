using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// Post-merge Wave 8A (<c>A8a + B8a + C8a</c>) cross-lane integration tests proving a real
/// <c>Ravia.Compiler</c>-generated <c>.ravia</c> parent hosting a handwritten
/// <see cref="FrameBuilder.GetInteraction"/> / <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/>
/// child, forwarded &amp; repeated <see cref="RenderFragment{TContext}"/> templates, mixed generated +
/// <see cref="ElementNode.SimpleEventSlot"/> dispatch, duplicate-target hygiene, and <c>0 B</c> steady-state GC.
/// </summary>
[Collection("LaneBM15NonParallel")]
public sealed class Wave8AM15IntegrationTests
{
    [Fact]
    public void Wave8A_GeneratedParent_HandwrittenChild_RepeatedFragment_MixedEvents_And_ZeroGc()
    {
        const string handwrittenChildSource = """
            #nullable enable
            using Ravia;

            namespace Wave8A.Integration;

            public readonly struct IntegrationItem
            {
                public readonly int Id;
                public readonly string Label;

                public IntegrationItem(int id, string label)
                {
                    Id = id;
                    Label = label;
                }
            }

            public sealed class HandwrittenCard : RaviaComponent
            {
                public const uint HeaderKey = 1u;
                public const uint FooterKey = 2u;

                [Parameter]
                public RenderFragment ChildContent { get; set; }

                [Parameter]
                public RenderFragment<IntegrationItem> ItemTemplate { get; set; }

                [Parameter]
                public IntegrationItem[] Items { get; set; } = [];

                public int HeaderClicks { get; private set; }
                public int FooterClicks { get; private set; }
                public ComponentId OwnerBeforeFragments { get; private set; }
                public ComponentId OwnerAfterFragments { get; private set; }
                public InteractionState LastHeaderInteraction { get; private set; }
                public bool DuplicateTargetFound { get; private set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
                {
                    _ = selfId;
                    OwnerBeforeFragments = b.OwnerId;
                    LastHeaderInteraction = b.GetInteraction(HeaderKey);

                    _ = b.OpenCol(Style.Default with { GapRow = 6f });
                    try
                    {
                        _ = b.Button($"Card Header ({HeaderClicks})", key: HeaderKey);
                        ChildContent.Invoke(ref b);

                        IntegrationItem[] items = Items;
                        for (int i = 0; i < items.Length; i++)
                        {
                            ItemTemplate.Invoke(ref b, in items[i], itemKey: (uint)items[i].Id);
                        }

                        OwnerAfterFragments = b.OwnerId;
                        _ = b.Button("Card Footer"u8, key: FooterKey);
                        DuplicateTargetFound = b.TryFindDuplicateTarget(out _);
                    }
                    finally
                    {
                        b.CloseCol();
                    }
                }

                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind != UiEventKind.Click)
                    {
                        return;
                    }

                    if (e.StableKey == HeaderKey)
                    {
                        HeaderClicks++;
                        StateHasChanged();
                    }
                    else if (e.StableKey == FooterKey)
                    {
                        FooterClicks++;
                        StateHasChanged();
                    }
                }
            }
            """;

        const string generatedParentMarkup = """
            @namespace Wave8A.Integration
            @using Ravia

            <Col Class="p-4 gap-2">
                <Button OnClick="@HandleParentMarkupClick">Parent Markup (@ParentMarkupClicks)</Button>
                <HandwrittenCard @ref="CardRef" Items="@Items">
                    <ChildContent>
                        <Button OnClick="@HandleFragmentSave">Fragment Save</Button>
                        @ParentSimpleSlotFragment
                    </ChildContent>
                    <ItemTemplate Context="item">
                        <Button OnClick="() => SelectItem(item.Id)">@item.Label</Button>
                    </ItemTemplate>
                </HandwrittenCard>
            </Col>

            @code {
                public const uint ParentSimpleButtonKey = 0x5738_4101u;
                private static readonly RenderFragmentDelegate s_renderParentSimple = RenderParentSimple;

                public HandwrittenCard? CardRef { get; private set; }
                public IntegrationItem[] Items { get; } =
                [
                    new IntegrationItem(101, "Alpha"),
                    new IntegrationItem(102, "Beta"),
                ];

                public int ParentMarkupClicks { get; private set; }
                public int FragmentSaveClicks { get; private set; }
                public int ParentSimpleClicks { get; private set; }
                public int LastSelectedItemId { get; private set; }
                public ComponentId LastFragmentObservedOwner { get; private set; }

                [Parameter]
                public RenderFragment ParentSimpleSlotFragment
                {
                    get => new(this, Id, s_renderParentSimple, scopeKey: 0x5738_0010u);
                    set { _ = value; }
                }

                private static void RenderParentSimple(
                    object ownerObj,
                    scoped ref FrameBuilder b,
                    ComponentId ownerId,
                    uint scopeKey)
                {
                    _ = ownerId;
                    _ = scopeKey;
                    var self = (GeneratedParent)ownerObj;
                    self.LastFragmentObservedOwner = b.OwnerId;
                    _ = b.Button($"Parent Simple ({self.ParentSimpleClicks})", key: ParentSimpleButtonKey);
                }

                private void HandleParentMarkupClick()
                {
                    ParentMarkupClicks++;
                    StateHasChanged();
                }

                private void HandleFragmentSave()
                {
                    FragmentSaveClicks++;
                    StateHasChanged();
                }

                private void SelectItem(int id)
                {
                    LastSelectedItemId = id;
                    StateHasChanged();
                }

                protected override void OnEvent(in UiEvent e)
                {
                    if (e.Kind == UiEventKind.Click)
                    {
                        ParentSimpleClicks++;
                        StateHasChanged();
                    }
                }
            }
            """;

        byte[] peBytes = CompileIntegrationAssembly(handwrittenChildSource, generatedParentMarkup);
        var alc = new AssemblyLoadContext("Wave8AM15Integration", isCollectible: true);
        try
        {
            using var ms = new MemoryStream(peBytes);
            Assembly asm = alc.LoadFromStream(ms);
            Type parentType = asm.GetType("Wave8A.Integration.GeneratedParent", throwOnError: true)!;
            var parent = (RaviaComponent)Activator.CreateInstance(parentType)!;

            var host = new ComponentHost();
            using var arena = new FrameArena();
            ComponentId parentId = host.MountRoot(parent);

            InteractionSnapshot emptySnap = default;
            FrameBuilder f1 = arena.BeginFrame(800f, 600f, 1f, in emptySnap, host);
            host.RenderRoot(ref f1, parentId);
            Assert.False(DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _));

            var cardObj = (RaviaComponent)parentType.GetProperty("CardRef")!.GetValue(parent)!;
            Type cardType = cardObj.GetType();
            ComponentId cardId = cardObj.Id;

            Assert.True(cardId.IsValid);
            Assert.NotEqual(parentId, cardId);
            Assert.Equal(cardId, (ComponentId)cardType.GetProperty("OwnerBeforeFragments")!.GetValue(cardObj)!);
            Assert.Equal(cardId, (ComponentId)cardType.GetProperty("OwnerAfterFragments")!.GetValue(cardObj)!);
            Assert.False((bool)cardType.GetProperty("DuplicateTargetFound")!.GetValue(cardObj)!);
            Assert.Equal(parentId, (ComponentId)parentType.GetProperty("LastFragmentObservedOwner")!.GetValue(parent)!);

            // Collect emitted clickable buttons from the active arena.
            var parentButtons = new List<ElementNode>();
            var cardButtons = new List<ElementNode>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                ElementNode n = nodes[i];
                if ((n.InteractionFlags & InteractionFlags.Clickable) == 0 || n.EventSlotId == ElementNode.NoEventSlot)
                {
                    continue;
                }

                if (n.ComponentId == parentId.Value)
                {
                    parentButtons.Add(n);
                }
                else if (n.ComponentId == cardId.Value)
                {
                    cardButtons.Add(n);
                }
            }

            // Parent owns: 1 markup button + 1 plain fragment Save button + 1 simple-slot fragment button + 2 repeated item buttons = 5.
            Assert.Equal(5, parentButtons.Count);
            // HandwrittenCard owns: 1 Header b.Button + 1 Footer b.Button = 2.
            Assert.Equal(2, cardButtons.Count);

            // Verify handwritten child GetInteraction sees hover on HeaderKey (1u) on Frame 2.
            host.BeginRenderFrame();
            host.MarkComponentDirty(cardId);
            var hoverHeaderSnap = new InteractionSnapshot(
                hoveredComponentId: cardId.Value,
                hoveredStableKey: 1u);
            FrameBuilder f2 = arena.BeginFrame(800f, 600f, 1f, in hoverHeaderSnap, host);
            host.RenderRoot(ref f2, parentId);
            var headerState = (InteractionState)cardType.GetProperty("LastHeaderInteraction")!.GetValue(cardObj)!;
            Assert.True(headerState.IsHovered);
            Assert.False(headerState.IsPressed);

            // Dispatch clicks across ALL mixed routes:
            // 1) Parent markup button (generated slot)
            ElementNode parentMarkupBtn = parentButtons[0];
            Assert.NotEqual(ElementNode.SimpleEventSlot, parentMarkupBtn.EventSlotId);
            var eMarkup = new UiEvent(UiEventKind.Click, stableKey: parentMarkupBtn.StableKey);
            Assert.True(host.DispatchEvent(parentId, parentMarkupBtn.EventSlotId, in eMarkup));
            Assert.Equal(1, (int)parentType.GetProperty("ParentMarkupClicks")!.GetValue(parent)!);

            // 2) Handwritten child Header & Footer b.Buttons (SimpleEventSlot)
            foreach (ElementNode cardBtn in cardButtons)
            {
                Assert.Equal(ElementNode.SimpleEventSlot, cardBtn.EventSlotId);
                var eCard = new UiEvent(UiEventKind.Click, stableKey: cardBtn.StableKey);
                Assert.True(host.DispatchEvent(cardId, cardBtn.EventSlotId, in eCard));
            }

            Assert.Equal(1, (int)cardType.GetProperty("HeaderClicks")!.GetValue(cardObj)!);
            Assert.Equal(1, (int)cardType.GetProperty("FooterClicks")!.GetValue(cardObj)!);

            // 3) Parent plain fragment Save button (generated slot)
            ElementNode fragSaveBtn = parentButtons[1];
            Assert.NotEqual(ElementNode.SimpleEventSlot, fragSaveBtn.EventSlotId);
            var eFragSave = new UiEvent(UiEventKind.Click, stableKey: fragSaveBtn.StableKey);
            Assert.True(host.DispatchEvent(parentId, fragSaveBtn.EventSlotId, in eFragSave));
            Assert.Equal(1, (int)parentType.GetProperty("FragmentSaveClicks")!.GetValue(parent)!);

            // 4) Parent handwritten b.Button inside plain fragment (SimpleEventSlot forwarded via generated DispatchEvent!)
            ElementNode parentSimpleBtn = parentButtons[2];
            Assert.Equal(ElementNode.SimpleEventSlot, parentSimpleBtn.EventSlotId);
            var eParentSimple = new UiEvent(UiEventKind.Click, stableKey: parentSimpleBtn.StableKey);
            Assert.True(host.DispatchEvent(parentId, parentSimpleBtn.EventSlotId, in eParentSimple));
            Assert.Equal(1, (int)parentType.GetProperty("ParentSimpleClicks")!.GetValue(parent)!);

            // 5) Repeated generic RenderFragment<IntegrationItem> buttons (101 & 102 keyed lambdas)
            ElementNode item101Btn = parentButtons[3];
            ElementNode item102Btn = parentButtons[4];
            Assert.NotEqual(item101Btn.StableKey, item102Btn.StableKey);
            var eItem101 = new UiEvent(UiEventKind.Click, stableKey: item101Btn.StableKey);
            var eItem102 = new UiEvent(UiEventKind.Click, stableKey: item102Btn.StableKey);
            Assert.True(host.DispatchEvent(parentId, item101Btn.EventSlotId, in eItem101));
            Assert.Equal(101, (int)parentType.GetProperty("LastSelectedItemId")!.GetValue(parent)!);
            Assert.True(host.DispatchEvent(parentId, item102Btn.EventSlotId, in eItem102));
            Assert.Equal(102, (int)parentType.GetProperty("LastSelectedItemId")!.GetValue(parent)!);

            // 6) Warmed steady-state 0 B managed GC across combined render + mixed dispatch + duplicate scan!
            ElementNode headerBtn = cardButtons[0];
            var eHeader = new UiEvent(UiEventKind.Click, stableKey: headerBtn.StableKey);
            for (int w = 0; w < 8; w++)
            {
                host.BeginRenderFrame();
                FrameBuilder warm = arena.BeginFrame(800f, 600f, 1f, in hoverHeaderSnap, host);
                host.RenderRoot(ref warm, parentId);
                _ = host.DispatchEvent(parentId, parentMarkupBtn.EventSlotId, in eMarkup);
                _ = host.DispatchEvent(parentId, parentSimpleBtn.EventSlotId, in eParentSimple);
                _ = host.DispatchEvent(cardId, headerBtn.EventSlotId, in eHeader);
                _ = host.DispatchEvent(parentId, item102Btn.EventSlotId, in eItem102);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in hoverHeaderSnap, host);
                host.RenderRoot(ref b, parentId);
                _ = DuplicateTargetDiagnostics.TryFind(arena.ActiveNodes, out _);
                _ = host.DispatchEvent(parentId, parentMarkupBtn.EventSlotId, in eMarkup);
                _ = host.DispatchEvent(parentId, parentSimpleBtn.EventSlotId, in eParentSimple);
                _ = host.DispatchEvent(cardId, headerBtn.EventSlotId, in eHeader);
                _ = host.DispatchEvent(parentId, item102Btn.EventSlotId, in eItem102);
            }

            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, delta);
        }
        finally
        {
            alc.Unload();
        }
    }

    private static byte[] CompileIntegrationAssembly(string csharpSource, string parentMarkup)
    {
        CSharpCompilation baseCompilation = RazorParserTests.CreateBaseCompilation();
        SyntaxTree csTree = CSharpSyntaxTree.ParseText(
            csharpSource,
            CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            path: "/proj/HandwrittenCard.cs");
        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "Wave8AIntegrationAssembly",
            syntaxTrees: [csTree],
            references: baseCompilation.References,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable)
                .WithGeneralDiagnosticOption(ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: [new RazorParserTests.InMemoryAdditionalText("GeneratedParent.ravia", parentMarkup)],
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new RazorParserTests.TestAnalyzerConfigOptionsProvider("Wave8A.Integration", "/proj"));

        driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out var genDiags);
        Assert.Empty(genDiags.Where(d => d.Severity == DiagnosticSeverity.Error));

        using var peStream = new MemoryStream();
        EmitResult emitResult = outputCompilation.Emit(peStream);
        Assert.True(
            emitResult.Success,
            string.Join(Environment.NewLine, emitResult.Diagnostics.Select(d => d.ToString())));
        return peStream.ToArray();
    }
}
