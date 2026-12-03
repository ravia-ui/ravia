using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4a1LanguageServerTests
{
    [Fact]
    public void Projector_ProjectsM4a1ConstructsWithBidirectionalSpanMaps()
    {
        const string source = """
            @namespace M4Lsp
            @using Ravia

            <CascadingValue TValue="string" Value="@_theme" Name="AppTheme">
                <LayoutBox Context="panelBounds" Class="p-2 @(_a ? "bg-accent" : "bg-surface") @(_b ? "md:flex" : "hidden")" Style="@_dynStyle">
                    <Text>@panelBounds.Width</Text>
                    <TextInput @bind-Value="_search" @bind-Value:event="OnInput" />
                    <ToggleSwitch @bind-Checked="_enabled" />
                    <Button OnClick="() => SelectItem(_id)">Pick</Button>
                    <Button OnClick="e => SelectItemWithEvent(_id, e)">PickEv</Button>
                </LayoutBox>
            </CascadingValue>

            @code {
                private string _theme = "dark";
                private bool _a;
                private bool _b;
                private StyleOverride _dynStyle;
                private string _search = string.Empty;
                private bool _enabled;
                private int _id = 1;
                private void SelectItem(int id) { }
                private void SelectItemWithEvent(int id, in UiEvent e) { }
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/tmp/M4Lsp/App.ravia", source, "M4Lsp", "/tmp/M4Lsp");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains("global::Ravia.LayoutBox panelBounds = default;", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("__RaviaStyleCheck(_dynStyle);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_ = (_a);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_ = (_b);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("(global::System.Action)(() => SelectItem(_id));", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("(global::System.Action<global::Ravia.UiEvent>)(e => SelectItemWithEvent(_id, e));", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains(".CheckedChanged;", projected.ProjectedCode, StringComparison.Ordinal);

        foreach (string tok in new[] { "_theme", "panelBounds", "_dynStyle", "_search", "_enabled", "SelectItem" })
        {
            int idx = source.IndexOf(tok, StringComparison.Ordinal);
            Assert.True(idx >= 0);
            Assert.True(projected.SpanMap.TryMapRaviaToProjected(idx, out int projIdx), $"Failed mapping '{tok}'.");
            Assert.Equal(tok, projected.ProjectedCode.Substring(projIdx, tok.Length));
        }
    }

    [Fact]
    public async Task Completions_IncludeM4a1PrimitivesBreakpointsUtilitiesAndBindAttrs()
    {
        const string extraCs = """
            namespace M4Lsp
            {
                public sealed class ToggleSwitch : Ravia.RaviaComponent
                {
                    [Ravia.Parameter] public Ravia.StyleOverride Style { get; set; }
                    [Ravia.Parameter] public bool Checked { get; set; }
                    [Ravia.Parameter] public Ravia.RaviaCallback<bool> CheckedChanged { get; set; }
                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }
            }
            """;

        string root = Path.Combine(Path.GetTempPath(), "ravia_m4_lsp_tests");
        string appPath = Path.Combine(root, "App.ravia");
        var workspace = new DirectCompilationWorkspace(
            [MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location)],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [appPath + ".cs"] = extraCs },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var store = new DocumentStore();
        OpenDocument MakeDoc(int version, string text)
        {
            string uri = PositionMapper.FilePathToUri(appPath);
            OpenDocument rawDoc = store.Upsert(uri, version, text);
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4Lsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4Lsp",
                ProjectDirectory = root,
            };
        }

        // 1. Tag completions include CascadingValue and LayoutBox.
        OpenDocument tagDoc = MakeDoc(1, "<La");
        LspCompletionList tagList = await CompletionHandler.HandleAsync(tagDoc, new LspPosition(0, 3), workspace, CancellationToken.None);
        Assert.Contains(tagList.Items, i => i.Label == "LayoutBox");

        OpenDocument cascDoc = MakeDoc(2, "<Cas");
        LspCompletionList cascList = await CompletionHandler.HandleAsync(cascDoc, new LspPosition(0, 4), workspace, CancellationToken.None);
        Assert.Contains(cascList.Items, i => i.Label == "CascadingValue");

        // 2. Tailwind completions include sm:/md:/lg:/xl:, stacked md:hover:, and hidden/flex/block.
        OpenDocument bpDoc = MakeDoc(3, "<Box Class=\"m\" />");
        LspCompletionList bpList = await CompletionHandler.HandleAsync(bpDoc, new LspPosition(0, 13), workspace, CancellationToken.None);
        Assert.Contains(bpList.Items, i => i.Label == "md:");

        OpenDocument stackedDoc = MakeDoc(4, "<Box Class=\"md:h\" />");
        LspCompletionList stackedList = await CompletionHandler.HandleAsync(stackedDoc, new LspPosition(0, 16), workspace, CancellationToken.None);
        Assert.Contains(stackedList.Items, i => i.Label == "md:hover:");
        Assert.Contains(stackedList.Items, i => i.Label == "md:hidden");

        // 3. Custom component attribute completions include @bind-Checked, including after hyphen (`@bind-C`),
        //    and Tailwind completions still work AFTER `@bind-Value="..."` on the same tag.
        OpenDocument bindDoc = MakeDoc(5, "<ToggleSwitch @b />");
        LspCompletionList bindList = await CompletionHandler.HandleAsync(bindDoc, new LspPosition(0, 16), workspace, CancellationToken.None);
        Assert.Contains(bindList.Items, i => i.Label == "@bind-Checked");

        OpenDocument bindHyphenDoc = MakeDoc(6, "<ToggleSwitch @bind-C />");
        LspCompletionList bindHyphenList = await CompletionHandler.HandleAsync(bindHyphenDoc, new LspPosition(0, 21), workspace, CancellationToken.None);
        Assert.Contains(bindHyphenList.Items, i => i.Label == "@bind-Checked");

        OpenDocument afterBindDoc = MakeDoc(7, "<TextInput @bind-Value=\"_q\" Class=\"md:f\" />");
        LspCompletionList afterBindList = await CompletionHandler.HandleAsync(afterBindDoc, new LspPosition(0, 39), workspace, CancellationToken.None);
        Assert.Contains(afterBindList.Items, i => i.Label == "md:flex");

        CursorContext bindValCtx = IncompleteCursorScanner.Detect("<ToggleSwitch @bind-Checked=\"_en\" />", 32);
        Assert.Equal(CursorContextKind.CSharpExpression, bindValCtx.Kind);

        // 4. VirtualCSharpProjector omits `: global::Ravia.RaviaComponent` when partial class has a custom base class.
        const string customBaseCs = """
            namespace M4Lsp
            {
                public abstract class BaseView : Ravia.RaviaComponent { }
                public partial class DerivedView : BaseView { }
            }
            """;
        string derivedPath = Path.Combine(root, "DerivedView.ravia");
        string derivedRavia = "@namespace M4Lsp\n@using Ravia\n<Box />\n";
        RazorDocumentModel derivedParsed = RazorParser.Parse(derivedPath, derivedRavia, "M4Lsp", root);
        Compilation compWithBase = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "LspBaseTest",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(customBaseCs)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            ]);
        ComponentMetadataTable table = ComponentMetadataTable.Build(compWithBase, [derivedParsed], CancellationToken.None);
        ProjectedDocument derivedProj = VirtualCSharpProjector.Project(derivedParsed, derivedRavia, components: table);
        Assert.Contains("public partial class DerivedView\n", derivedProj.ProjectedCode.Replace("\r\n", "\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("public partial class DerivedView : global::Ravia.RaviaComponent", derivedProj.ProjectedCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompletionsAndHover_IncludeM4a2MotionAndVisualEffectUtilities()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_m4a2_lsp_tests");
        string appPath = Path.Combine(root, "Motion.ravia");
        var workspace = new DirectCompilationWorkspace(
            [MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location)],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var store = new DocumentStore();
        OpenDocument MakeDoc(int version, string text)
        {
            string uri = PositionMapper.FilePathToUri(appPath);
            OpenDocument rawDoc = store.Upsert(uri, version, text);
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4Lsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4Lsp",
                ProjectDirectory = root,
            };
        }

        OpenDocument transDoc = MakeDoc(1, "<Box Class=\"tr\" />");
        LspCompletionList transList = await CompletionHandler.HandleAsync(transDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(transList.Items, i => i.Label == "transition-colors");
        Assert.Contains(transList.Items, i => i.Label == "transition-all");
        Assert.Contains(transList.Items, i => i.Label == "translate-x-4");

        OpenDocument animDoc = MakeDoc(2, "<Box Class=\"an\" />");
        LspCompletionList animList = await CompletionHandler.HandleAsync(animDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(animList.Items, i => i.Label == "animate-spin");
        Assert.Contains(animList.Items, i => i.Label == "animate-pulse");

        OpenDocument durDoc = MakeDoc(3, "<Box Class=\"du\" />");
        LspCompletionList durList = await CompletionHandler.HandleAsync(durDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(durList.Items, i => i.Label == "duration-150");

        OpenDocument easeDoc = MakeDoc(4, "<Box Class=\"ea\" />");
        LspCompletionList easeList = await CompletionHandler.HandleAsync(easeDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(easeList.Items, i => i.Label == "ease-out");
        Assert.Contains(easeList.Items, i => i.Label == "ease-spring");

        OpenDocument opDoc = MakeDoc(5, "<Box Class=\"op\" />");
        LspCompletionList opList = await CompletionHandler.HandleAsync(opDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(opList.Items, i => i.Label == "opacity-50");

        OpenDocument scaleDoc = MakeDoc(6, "<Box Class=\"sc\" />");
        LspCompletionList scaleList = await CompletionHandler.HandleAsync(scaleDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(scaleList.Items, i => i.Label == "scale-95");

        OpenDocument originDoc = MakeDoc(7, "<Box Class=\"or\" />");
        LspCompletionList originList = await CompletionHandler.HandleAsync(originDoc, new LspPosition(0, 14), workspace, CancellationToken.None);
        Assert.Contains(originList.Items, i => i.Label == "origin-center");

        // Hover descriptions for motion tokens.
        OpenDocument hoverDoc = MakeDoc(8, "<Box Class=\"transition-colors animate-spin opacity-50 scale-95 origin-center duration-150 ease-spring\" />");
        LspHover? hoverTrans = await NavigationAndHoverHandler.HandleHoverAsync(hoverDoc, new LspPosition(0, 15), workspace, CancellationToken.None);
        Assert.NotNull(hoverTrans);
        Assert.Contains("TransitionProperty.Colors", hoverTrans!.Contents.Value, StringComparison.Ordinal);

        LspHover? hoverSpin = await NavigationAndHoverHandler.HandleHoverAsync(hoverDoc, new LspPosition(0, 34), workspace, CancellationToken.None);
        Assert.NotNull(hoverSpin);
        Assert.Contains("PresetAnimation.Spin", hoverSpin!.Contents.Value, StringComparison.Ordinal);

        // Variant-prefixed completions must keep visual-effect utilities (hover:translate-x-4)
        // while excluding base-only motion directives (hover:transition-colors, sm:animate-spin).
        OpenDocument hoverTrDoc = MakeDoc(9, "<Box Class=\"hover:tr\" />");
        LspCompletionList hoverTrList = await CompletionHandler.HandleAsync(hoverTrDoc, new LspPosition(0, 20), workspace, CancellationToken.None);
        Assert.Contains(hoverTrList.Items, i => i.Label == "hover:translate-x-4");
        Assert.DoesNotContain(hoverTrList.Items, i => i.Label == "hover:transition-colors");

        OpenDocument smAnimDoc = MakeDoc(10, "<Box Class=\"sm:an\" />");
        LspCompletionList smAnimList = await CompletionHandler.HandleAsync(smAnimDoc, new LspPosition(0, 17), workspace, CancellationToken.None);
        Assert.DoesNotContain(smAnimList.Items, i => i.Label == "sm:animate-spin");
    }

    [Fact]
    public async Task M4b1_GridRippleIconTextAreaAndAnimatedPresenceCallback_CompleteHoverAndProject()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_m4b1_lsp_tests");
        string appPath = Path.Combine(root, "M4b1.ravia");
        var workspace = new DirectCompilationWorkspace(
            [MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location)],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var store = new DocumentStore();
        OpenDocument MakeDoc(int version, string text)
        {
            string uri = PositionMapper.FilePathToUri(appPath);
            OpenDocument rawDoc = store.Upsert(uri, version, text);
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4Lsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4Lsp",
                ProjectDirectory = root,
            };
        }

        // 1. Tag completions include Icon and TextArea.
        OpenDocument tagDoc = MakeDoc(11, "<Ic");
        LspCompletionList iconTags = await CompletionHandler.HandleAsync(tagDoc, new LspPosition(0, 3), workspace, CancellationToken.None);
        Assert.Contains(iconTags.Items, i => i.Label == "Icon");

        OpenDocument taTagDoc = MakeDoc(12, "<TextA");
        LspCompletionList taTags = await CompletionHandler.HandleAsync(taTagDoc, new LspPosition(0, 6), workspace, CancellationToken.None);
        Assert.Contains(taTags.Items, i => i.Label == "TextArea");

        // 2. Grid and ripple Tailwind completions (and ripple excluded under hover: prefix).
        OpenDocument gridDoc = MakeDoc(13, "<Box Class=\"grid-\" />");
        LspCompletionList gridList = await CompletionHandler.HandleAsync(gridDoc, new LspPosition(0, 17), workspace, CancellationToken.None);
        Assert.Contains(gridList.Items, i => i.Label == "grid-cols-3");
        Assert.Contains(gridList.Items, i => i.Label == "grid-auto-fit-md");

        OpenDocument rippleDoc = MakeDoc(14, "<Box Class=\"rip\" />");
        LspCompletionList rippleList = await CompletionHandler.HandleAsync(rippleDoc, new LspPosition(0, 15), workspace, CancellationToken.None);
        Assert.Contains(rippleList.Items, i => i.Label == "ripple");
        Assert.Contains(rippleList.Items, i => i.Label == "ripple-accent");

        OpenDocument hoverRippleDoc = MakeDoc(15, "<Box Class=\"hover:rip\" />");
        LspCompletionList hoverRippleList = await CompletionHandler.HandleAsync(hoverRippleDoc, new LspPosition(0, 21), workspace, CancellationToken.None);
        Assert.DoesNotContain(hoverRippleList.Items, i => i.Label == "hover:ripple");

        // 3. Hover descriptions for grid-cols-3 and ripple.
        OpenDocument hoverDoc = MakeDoc(16, "<Box Class=\"grid-cols-3 col-span-2 ripple\" />");
        LspHover? hoverGrid = await NavigationAndHoverHandler.HandleHoverAsync(hoverDoc, new LspPosition(0, 15), workspace, CancellationToken.None);
        Assert.NotNull(hoverGrid);
        Assert.Contains("CSS Grid", hoverGrid!.Contents.Value, StringComparison.Ordinal);

        LspHover? hoverRipple = await NavigationAndHoverHandler.HandleHoverAsync(hoverDoc, new LspPosition(0, 37), workspace, CancellationToken.None);
        Assert.NotNull(hoverRipple);
        Assert.Contains("SDF tap ripple", hoverRipple!.Contents.Value, StringComparison.Ordinal);

        // 4. Virtual C# projection for <Icon Name="Search" />, <TextArea @bind-Value="_notes" />, and <AnimatedPresence OnExitComplete="HandleClosed">.
        const string projSrc = """
            @namespace Demo
            @using Ravia
            <Col>
                <Icon Name="Search" />
                <Icon Name="RaviaIcon.Folder" />
                <TextArea @bind-Value="_notes" />
                <AnimatedPresence Visible="@_open" OnExitComplete="HandleClosed">
                    <Text>Hi</Text>
                </AnimatedPresence>
            </Col>
            @code {
                private bool _open = true;
                private string _notes = "";
                private void HandleClosed() { }
            }
            """;
        RazorDocumentModel doc = RazorParser.Parse(Path.Combine(root, "Demo.ravia"), projSrc, "Demo", root);
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "M4b1ProjTest",
            [],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location),
            ]);
        ComponentMetadataTable meta = ComponentMetadataTable.Build(compilation, [doc], CancellationToken.None);
        ProjectedDocument projected = VirtualCSharpProjector.Project(doc, projSrc, components: meta);
        Assert.Contains("global::Ravia.RaviaIcon.Search", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.RaviaIcon.Folder", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("_notes = __bv", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("__RaviaBind((global::System.Action)HandleClosed);", projected.ProjectedCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task M4b2a_ScrollViewRefreshAndPagingAttributes_CompleteAndProject()
    {
        string root = Path.Combine(Path.GetTempPath(), "ravia_m4b2a_lsp_tests");
        string appPath = Path.Combine(root, "M4b2a.ravia");
        var workspace = new DirectCompilationWorkspace(
            [MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location)],
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var store = new DocumentStore();
        OpenDocument MakeDoc(int version, string text)
        {
            string uri = PositionMapper.FilePathToUri(appPath);
            OpenDocument rawDoc = store.Upsert(uri, version, text);
            RazorDocumentModel parsedDoc = RazorParser.Parse(appPath, text, "M4Lsp", root);
            return new OpenDocument
            {
                Uri = rawDoc.Uri,
                FilePath = rawDoc.FilePath,
                Version = version,
                Text = text,
                Positions = rawDoc.Positions,
                Parsed = parsedDoc,
                Projected = VirtualCSharpProjector.Project(parsedDoc, text),
                RootNamespace = "M4Lsp",
                ProjectDirectory = root,
            };
        }

        OpenDocument attrDoc = MakeDoc(1, "<ScrollView  />");
        LspCompletionList attrs = await CompletionHandler.HandleAsync(attrDoc, new LspPosition(0, 12), workspace, CancellationToken.None);
        Assert.Contains(attrs.Items, i => i.Label == "IsRefreshing");
        Assert.Contains(attrs.Items, i => i.Label == "PullToRefreshThreshold");
        Assert.Contains(attrs.Items, i => i.Label == "EndReachedThreshold");
        Assert.Contains(attrs.Items, i => i.Label == "OnRefresh");
        Assert.Contains(attrs.Items, i => i.Label == "OnEndReached");

        const string projSrc = """
            @namespace Demo
            @using Ravia
            <ScrollView IsRefreshing="@_busy" OnRefresh="HandleRefresh" OnEndReached="HandleEnd">
                <Text>Row</Text>
            </ScrollView>
            @code {
                private bool _busy;
                private void HandleRefresh() { }
                private void HandleEnd() { }
            }
            """;
        RazorDocumentModel doc = RazorParser.Parse(Path.Combine(root, "Scroll.ravia"), projSrc, "Demo", root);
        ProjectedDocument projected = VirtualCSharpProjector.Project(doc, projSrc);
        Assert.Contains("__RaviaBind(HandleRefresh);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("__RaviaBind(HandleEnd);", projected.ProjectedCode, StringComparison.Ordinal);
    }
}
