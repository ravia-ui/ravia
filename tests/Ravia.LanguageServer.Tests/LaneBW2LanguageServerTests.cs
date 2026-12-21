using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LaneBW2LanguageServerTests
{
    [Fact]
    public async Task LspProjection_GenericsInheritsRefBindAfterAndRtlCompletions()
    {
        const string baseCs = """
            using System;
            using Ravia;

            namespace DemoB2
            {
                public sealed record Product(int Id, string Title);

                public abstract class SelectableBase<T> : RaviaComponent
                    where T : IEquatable<T>
                {
                    /// <summary>Currently selected item.</summary>
                    [Parameter]
                    public T? Selected { get; set; }

                    [Parameter]
                    public RaviaCallback<T> SelectedChanged { get; set; }

                    [Parameter]
                    public RaviaCallback<T> OnPicked { get; set; }

                    [Parameter]
                    public bool HasSelection { get; set; } = true;
                }
            }
            """;

        const string pickerRavia = """
            @namespace DemoB2
            @using System
            @using Ravia
            @typeparam TItem where TItem : IEquatable<TItem>
            @inherits SelectableBase<TItem>

            <Col Class="gap-1 ps-4 border-s-4">
                @if (Items is not null)
                {
                    @for (int i = 0; i < Items.Length; i++)
                    {
                        @if (ItemTemplate.HasValue)
                        {
                            @ItemTemplate(Items[i])
                        }
                    }
                }
            </Col>

            @code {
                [Parameter] public TItem[]? Items { get; set; }
                [Parameter] public RenderFragment<TItem> ItemTemplate { get; set; }
            }
            """;

        // 1. Pass-1 projection (with ComponentMetadataTable.Empty / no metadata yet) MUST emit @typeparam, where, and @inherits with mapped spans!
        RazorDocumentModel pickerParsed = RazorParser.Parse("/proj/GenericPicker.ravia", pickerRavia, "DemoB2", "/proj");
        ProjectedDocument pass1 = VirtualCSharpProjector.Project(pickerParsed, pickerRavia, components: ComponentMetadataTable.Empty);
        Assert.Contains("public partial class GenericPicker<TItem> : SelectableBase<TItem>", pass1.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("where TItem : IEquatable<TItem>", pass1.ProjectedCode, StringComparison.Ordinal);
        Assert.True(pass1.SpanMap.Mappings.Count > 0);

        const string pageRavia = """
            @namespace DemoB2
            @using Ravia

            <Col Class="dir-rtl ps-4 ms-auto rounded-s-lg border-t-2 border-s-4 border-8">
                <GenericPicker @ref="_picker" Items="@_products" @bind-Selected="_current" @bind-Selected:event="OnPicked" @bind-Selected:after="OnPickedAfter">
                    <ItemTemplate Context="p">
                        <Text>@p.Title</Text>
                    </ItemTemplate>
                </GenericPicker>
                <GenericPicker TItem="string" Items="@_names" />
            </Col>

            @code {
                private GenericPicker<Product>? _picker;
                private Product[] _products = [new Product(1, "Alpha")];
                private Product? _current;
                private string[] _names = ["one", "two"];

                private void OnPickedAfter() { }
            }
            """;

        var peerRavia = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/GenericPicker.ravia"] = pickerRavia,
        };
        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/SelectableBase.cs"] = baseCs,
        };

        var store = new DocumentStore();
        string pageUri = PositionMapper.FilePathToUri("/proj/HostPage.ravia");
        OpenDocument doc = store.Upsert(pageUri, 1, pageRavia);

        using var workspace = new DirectCompilationWorkspace(inMemoryCsFiles: csFiles, inMemoryPeerRaviaFiles: peerRavia);

        // 2. Diagnostics: ZERO Roslyn errors (no CS0305 on GenericPicker, @ref, @bind:after, @bind:event, or ItemTemplate Context="p"!)
        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        Assert.DoesNotContain(diags, d => d.Severity == 1);

        // Verify projected code emitted concrete typeof(GenericPicker<Product>) and typeof(GenericPicker<string>) without CS0305.
        SemanticSnapshot? snap = await workspace.GetSemanticSnapshotAsync(doc, ct: CancellationToken.None);
        Assert.NotNull(snap);
        Assert.Contains("typeof(GenericPicker<", snap!.Projected.ProjectedCode, StringComparison.Ordinal);

        // 3. <ItemTemplate Context="p"> IntelliSense: typing "@p." suggests Product.Title and Product.Id!
        string ctxCompText = pageRavia.Replace("@p.Title", "@p.", StringComparison.Ordinal);
        OpenDocument ctxCompDoc = store.Upsert(pageUri, 2, ctxCompText);
        int dotPos = ctxCompText.IndexOf("@p.", StringComparison.Ordinal) + 3;
        LspCompletionList memberComp = await CompletionHandler.HandleAsync(
            ctxCompDoc,
            ctxCompDoc.Positions.GetPosition(dotPos),
            workspace,
            CancellationToken.None);
        Assert.Contains(memberComp.Items, i => i.Label == "Title");
        Assert.Contains(memberComp.Items, i => i.Label == "Id");

        // Restore valid doc for hover & semantic tokens.
        doc = store.Upsert(pageUri, 3, pageRavia);

        // 4. Hover on @p.Title and OnPickedAfter and RTL token `ps-4`
        int titleOffset = pageRavia.IndexOf("p.Title", StringComparison.Ordinal) + 2;
        LspHover? titleHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(titleOffset), workspace, CancellationToken.None);
        Assert.NotNull(titleHover);
        Assert.Contains("Title", titleHover!.Contents.Value, StringComparison.Ordinal);

        int psOffset = pageRavia.IndexOf("ps-4", StringComparison.Ordinal) + 1;
        LspHover? psHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(psOffset), workspace, CancellationToken.None);
        Assert.NotNull(psHover);
        Assert.Contains("ps-4", psHover!.Contents.Value, StringComparison.Ordinal);

        // 5. Semantic tokens on GenericPicker.ravia (with @typeparam + @inherits) and HostPage.ravia
        string pickerUri = PositionMapper.FilePathToUri("/proj/GenericPicker.ravia");
        OpenDocument pickerDoc = store.Upsert(pickerUri, 1, pickerRavia);
        SemanticTokensResult pickerTokens = await SemanticTokensHandler.HandleAsync(pickerDoc, workspace, CancellationToken.None);
        Assert.NotEmpty(pickerTokens.Data);
        Assert.Equal(0, pickerTokens.Data.Length % 5);

        SemanticTokensResult pageTokens = await SemanticTokensHandler.HandleAsync(doc, workspace, CancellationToken.None);
        Assert.NotEmpty(pageTokens.Data);
        Assert.Equal(0, pageTokens.Data.Length % 5);

        // 6. Directive completions include @typeparam and @inherits
        const string dirText = "@";
        OpenDocument dirDoc = store.Upsert(PositionMapper.FilePathToUri("/proj/DirProbe.ravia"), 1, dirText);
        LspCompletionList dirItems = await CompletionHandler.HandleAsync(dirDoc, dirDoc.Positions.GetPosition(1), workspace, CancellationToken.None);
        Assert.Contains(dirItems.Items, i => i.Label == "typeparam");
        Assert.Contains(dirItems.Items, i => i.Label == "inherits");

        // 7. Attribute completions on <GenericPicker  /> resolve generic type params + inherited [Parameter]s via backtick arity + BaseType walk!
        const string attrText = """
            @namespace DemoB2
            @using Ravia
            <GenericPicker  />
            """;
        OpenDocument attrDoc = store.Upsert(PositionMapper.FilePathToUri("/proj/AttrProbe.ravia"), 1, attrText);
        int attrPos = attrText.IndexOf("<GenericPicker ", StringComparison.Ordinal) + "<GenericPicker ".Length;
        LspCompletionList attrItems = await CompletionHandler.HandleAsync(attrDoc, attrDoc.Positions.GetPosition(attrPos), workspace, CancellationToken.None);
        Assert.Contains(attrItems.Items, i => i.Label == "TItem" && i.Kind == LspCompletionItemKind.TypeParameter);
        Assert.Contains(attrItems.Items, i => i.Label == "Items");
        Assert.Contains(attrItems.Items, i => i.Label == "Selected");
        Assert.Contains(attrItems.Items, i => i.Label == "HasSelection");
        Assert.Contains(attrItems.Items, i => i.Label == "@ref");
        Assert.Contains(attrItems.Items, i => i.Label == "@bind-Selected");
        Assert.Contains(attrItems.Items, i => i.Label == "@bind-Selected:after");
        Assert.Contains(attrItems.Items, i => i.Label == "@bind-Selected:event");

        // 8. Tailwind Class completions: ps-4, ms-auto, rounded-s-lg, border-t-2 (Value), border-8 (Value), border-s-4 (Value), dir-rtl, md:dir-rtl;
        //    exclude dir-* under hover: and md:hover:!
        async Task<LspCompletionList> CompleteClassPrefix(string classPrefix)
        {
            string src = $"<Box Class=\"{classPrefix}\" />";
            OpenDocument cdoc = store.Upsert(PositionMapper.FilePathToUri("/proj/ClassProbe.ravia"), 1, src);
            int pos = src.IndexOf(classPrefix, StringComparison.Ordinal) + classPrefix.Length;
            return await CompletionHandler.HandleAsync(cdoc, cdoc.Positions.GetPosition(pos), workspace, CancellationToken.None);
        }

        LspCompletionList psList = await CompleteClassPrefix("ps-");
        Assert.Contains(psList.Items, i => i.Label == "ps-4");

        LspCompletionList msList = await CompleteClassPrefix("ms-");
        Assert.Contains(msList.Items, i => i.Label == "ms-auto");

        LspCompletionList roundedList = await CompleteClassPrefix("rounded-s-");
        Assert.Contains(roundedList.Items, i => i.Label == "rounded-s-lg");

        LspCompletionList borderList = await CompleteClassPrefix("border-");
        Assert.Contains(borderList.Items, i => i.Label == "border-t-2" && i.Kind == LspCompletionItemKind.Value);
        Assert.Contains(borderList.Items, i => i.Label == "border-s-4" && i.Kind == LspCompletionItemKind.Value);
        Assert.Contains(borderList.Items, i => i.Label == "border-8" && i.Kind == LspCompletionItemKind.Value);

        LspCompletionList dirList = await CompleteClassPrefix("dir-");
        Assert.Contains(dirList.Items, i => i.Label == "dir-rtl");

        LspCompletionList mdDirList = await CompleteClassPrefix("md:dir-");
        Assert.Contains(mdDirList.Items, i => i.Label == "md:dir-rtl");

        LspCompletionList hoverDirList = await CompleteClassPrefix("hover:dir-");
        Assert.DoesNotContain(hoverDirList.Items, i => i.Label.Contains("dir-rtl", StringComparison.Ordinal));

        LspCompletionList mdHoverDirList = await CompleteClassPrefix("md:hover:dir-");
        Assert.DoesNotContain(mdHoverDirList.Items, i => i.Label.Contains("dir-rtl", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Round1ReviewRegressions_LspGenericHelperInference_HoverDocs_AndMultiArityCompletions()
    {
        const string extraCs = """
            using System;
            using Ravia;

            namespace DemoB2Reg
            {
                public sealed record ItemModel(int Id, string Label);

                public sealed class PageVm
                {
                    public ItemModel[] Items { get; } = [new ItemModel(1, "One")];
                }

                public sealed class DualComp : RaviaComponent
                {
                    [Parameter] public string? NonGenericTitle { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }

                public sealed class DualComp<TItem> : RaviaComponent
                {
                    [Parameter] public TItem[]? GenericItems { get; set; }
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
            }
            """;

        const string dataTagRavia = """
            @namespace DemoB2Reg
            @using Ravia
            @typeparam T
            <Box><Text>tag</Text></Box>
            @code {
                [Parameter] public T? Value { get; set; }
            }
            """;

        const string pickerRavia = """
            @namespace DemoB2Reg
            @using System
            @using Ravia
            @typeparam TItem where TItem : IEquatable<TItem>
            <Col />
            @code {
                [Parameter] public TItem[]? Items { get; set; }
                [Parameter] public RenderFragment<TItem> ItemTemplate { get; set; }
            }
            """;

        const string hostRavia = """
            @namespace DemoB2Reg
            @using Ravia

            <Col Class="border-s-4 mx-auto">
                <DataTag Value="@GetIntValue()" />
                @foreach (var item in _vm.Items)
                {
                    <DataTag Value="@item" />
                }
                <VmPicker Items="@_vm.Items">
                    <ItemTemplate Context="p">
                        <Text>@p.Label</Text>
                    </ItemTemplate>
                </VmPicker>
                <DataTag />
            </Col>

            @code {
                private readonly PageVm _vm = new();
                private static int GetIntValue() => 42;
            }
            """;

        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/Extra.cs"] = extraCs,
        };
        var peerRavia = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/DataTag.ravia"] = dataTagRavia,
            ["/proj/VmPicker.ravia"] = pickerRavia,
        };

        var store = new DocumentStore();
        string hostUri = PositionMapper.FilePathToUri("/proj/RegHost.ravia");
        OpenDocument doc = store.Upsert(hostUri, 1, hostRavia);
        using var workspace = new DirectCompilationWorkspace(inMemoryCsFiles: csFiles, inMemoryPeerRaviaFiles: peerRavia);

        // 1. ZERO spurious Roslyn CS0029/CS0311 errors on <DataTag Value="@GetIntValue()" />, @foreach, _vm.Items, or incomplete <DataTag />!
        //    Also ZERO Ravia diagnostics on the valid Option 1B <DataTag Value="@GetIntValue()" /> & @foreach <DataTag Value="@item" /> lines!
        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        Assert.DoesNotContain(diags, d => d.Source != "ravia" && d.Severity == 1);
        Assert.DoesNotContain(diags, d => d.Range.Start.Line <= 8 && d.Severity == 1);

        // 2. <ItemTemplate Context="p"> on Items="@_vm.Items" infers exact ItemModel via local generic helper -> "@p." suggests Label & Id!
        string compText = hostRavia.Replace("@p.Label", "@p.", StringComparison.Ordinal);
        OpenDocument compDoc = store.Upsert(hostUri, 2, compText);
        int dotPos = compText.IndexOf("@p.", StringComparison.Ordinal) + 3;
        LspCompletionList memberComp = await CompletionHandler.HandleAsync(compDoc, compDoc.Positions.GetPosition(dotPos), workspace, CancellationToken.None);
        Assert.Contains(memberComp.Items, i => i.Label == "Label");
        Assert.Contains(memberComp.Items, i => i.Label == "Id");

        // 3. Hover on `border-s-4` returns per-side Q12.4 border documentation (not shadowed by generic border-*), and `mx-auto` returns auto margin doc!
        doc = store.Upsert(hostUri, 3, hostRavia);
        int borderPos = hostRavia.IndexOf("border-s-4", StringComparison.Ordinal) + 2;
        LspHover? borderHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(borderPos), workspace, CancellationToken.None);
        Assert.NotNull(borderHover);
        Assert.Contains("Per-side Q12.4", borderHover!.Contents.Value, StringComparison.Ordinal);

        int mxAutoPos = hostRavia.IndexOf("mx-auto", StringComparison.Ordinal) + 2;
        LspHover? mxAutoHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, doc.Positions.GetPosition(mxAutoPos), workspace, CancellationToken.None);
        Assert.NotNull(mxAutoHover);
        Assert.Contains("auto margin", mxAutoHover!.Contents.Value, StringComparison.Ordinal);

        // 4. Multi-arity component completion: <DualComp  /> offers BOTH DualComp (arity 0) and DualComp<TItem> (arity 1) attributes!
        const string dualText = """
            @namespace DemoB2Reg
            @using Ravia
            <DualComp  />
            """;
        OpenDocument dualDoc = store.Upsert(PositionMapper.FilePathToUri("/proj/DualProbe.ravia"), 1, dualText);
        int dualPos = dualText.IndexOf("<DualComp ", StringComparison.Ordinal) + "<DualComp ".Length;
        LspCompletionList dualItems = await CompletionHandler.HandleAsync(dualDoc, dualDoc.Positions.GetPosition(dualPos), workspace, CancellationToken.None);
        Assert.Contains(dualItems.Items, i => i.Label == "NonGenericTitle");
        Assert.Contains(dualItems.Items, i => i.Label == "TItem" && i.Kind == LspCompletionItemKind.TypeParameter);
        Assert.Contains(dualItems.Items, i => i.Label == "GenericItems");
    }

    [Fact]
    public async Task LspCompletion_ExcludesExternAliasOnlyComponentsAndFragmentSlots()
    {
        const string aliasOnlyCs = """
            using Ravia;
            namespace External.Aliased;

            public sealed class SecretAliasCard : RaviaComponent
            {
                [Parameter]
                public RenderFragment SecretAliasSlot { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        const string visibleCs = """
            using Ravia;
            namespace DemoAliasFilter;

            public sealed class VisibleGlobalCard : RaviaComponent
            {
                [Parameter]
                public RenderFragment VisibleGlobalSlot { get; set; }

                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        string coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        MetadataReference[] baseRefs =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(Path.Combine(coreDir, "System.Runtime.dll")),
            MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
        ];

        CSharpCompilation aliasComp = CSharpCompilation.Create(
            assemblyName: "AliasOnlyLib",
            syntaxTrees: [CSharpSyntaxTree.ParseText(aliasOnlyCs)],
            references: baseRefs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithNullableContextOptions(NullableContextOptions.Enable));
        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = aliasComp.Emit(ms);
        Assert.True(emit.Success);

        MetadataReference aliasOnlyRef = MetadataReference.CreateFromImage(
            ms.ToArray(),
            properties: new MetadataReferenceProperties(
                MetadataImageKind.Assembly,
                aliases: ImmutableArray.Create("SecretAlias")));

        const string visibleProbeRavia = """
            @namespace DemoAliasFilter
            @using Ravia
            @using External.Aliased

            <Col><V
            """;

        const string secretProbeRavia = """
            @namespace DemoAliasFilter
            @using Ravia
            @using External.Aliased

            <Col><S
            """;

        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/Visible.cs"] = visibleCs,
        };
        var store = new DocumentStore();
        string pageUri = PositionMapper.FilePathToUri("/proj/AliasPage.ravia");
        OpenDocument visibleDoc = store.Upsert(pageUri, 1, visibleProbeRavia);
        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [aliasOnlyRef],
            inMemoryCsFiles: csFiles);

        SemanticSnapshot? snap = await workspace.GetSemanticSnapshotAsync(visibleDoc, ct: CancellationToken.None);
        Assert.NotNull(snap);
        bool hasAliasOnlyInTable = false;
        for (int i = 0; i < snap!.ComponentMetadata.Components.Length; i++)
        {
            ComponentDescriptor desc = snap.ComponentMetadata.Components[i];
            if (desc.Name == "SecretAliasCard" && desc.IsExternAliasOnly)
            {
                hasAliasOnlyInTable = true;
                break;
            }
        }

        Assert.True(hasAliasOnlyInTable);

        LspCompletionList visibleList = await CompletionHandler.HandleAsync(
            visibleDoc,
            visibleDoc.Positions.GetPosition(visibleProbeRavia.Length),
            workspace,
            CancellationToken.None);

        Assert.Contains(visibleList.Items, i => i.Label == "VisibleGlobalCard");
        Assert.Contains(visibleList.Items, i => i.Label == "VisibleGlobalSlot");

        OpenDocument secretDoc = store.Upsert(pageUri, 2, secretProbeRavia);
        LspCompletionList secretList = await CompletionHandler.HandleAsync(
            secretDoc,
            secretDoc.Positions.GetPosition(secretProbeRavia.Length),
            workspace,
            CancellationToken.None);

        Assert.DoesNotContain(secretList.Items, i => i.Label == "SecretAliasCard");
        Assert.DoesNotContain(secretList.Items, i => i.Label == "SecretAliasSlot");
    }
}
