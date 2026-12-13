using System.Collections.Immutable;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LaneBW4TypedRouterLspTests
{
    private static readonly Lazy<MetadataReference> NavigationStubRef = new(BuildNavigationStubReference);

    [Fact]
    public async Task Lsp_PageDirective_ProjectsCompletesHoversSelfRoutesQuickFixesAndPeerRefreshes()
    {
        const string modeCs = """
            namespace DemoRoutes;
            public enum NoteMode { Preview = 0, Edit = 1 }
            """;

        // Case-insensitive `{noteId:int}` -> `NoteId` MUST NOT trigger false CS1061 in VirtualCSharpProjector!
        const string detailRavia = """
            @namespace DemoRoutes
            @using Ravia.Navigation
            @page "/notes/{noteId:int}/{Mode:NoteMode}"
            @attribute [RouteOptions(ParentPath = "/notes", BranchId = "notes")]

            <Col>
                <Text>@($"{NoteId}:{Mode}:{Tag}")</Text>
                <Button OnClick="GoSelf"><Text>Self</Text></Button>
            </Col>

            @code {
                [CascadingParameter] public INavigator? Navigator { get; set; }
                [Parameter] public int NoteId { get; set; }
                [Parameter] public NoteMode Mode { get; set; }
                [Parameter, SupplyParameterFromQuery] public string? Tag { get; set; }

                private void GoSelf()
                {
                    Navigator?.Push(Routes.DetailPage(NoteId, Mode, tag: Tag));
                }
            }
            """;

        const string indexRavia = """
            @namespace DemoRoutes
            @using Ravia.Navigation
            @page "/notes"

            <Col>
                <Button OnClick="GoTypo"><Text>Typo</Text></Button>
            </Col>

            @code {
                [CascadingParameter] public INavigator? Navigator { get; set; }
                private void GoTypo() => Navigator?.Push("/notess");
            }
            """;

        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/NoteMode.cs"] = modeCs,
        };
        var peerFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/proj/IndexPage.ravia"] = indexRavia,
            ["/proj/DetailPage.ravia"] = detailRavia,
        };

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: csFiles,
            inMemoryPeerRaviaFiles: peerFiles);

        var store = new DocumentStore();
        string detailUri = PositionMapper.FilePathToUri("/proj/DetailPage.ravia");
        string indexUri = PositionMapper.FilePathToUri("/proj/IndexPage.ravia");
        OpenDocument detailDoc = store.Upsert(detailUri, 1, detailRavia);
        OpenDocument indexDoc = store.Upsert(indexUri, 1, indexRavia);

        // 1. VirtualCSharpProjector + Diagnostics on case-insensitive `{noteId:int}` + self-calling `Routes.DetailPage(...)`:
        //    ZERO CS1061, ZERO CS0246, ZERO CS0117!
        List<LspDiagnostic> detailDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(detailDoc, workspace, CancellationToken.None);
        Assert.DoesNotContain(detailDiags, d => d.Severity == 1);

        // 2. Verify EmitOpenPageRoutesPartial omits accessibility modifier on `static partial class Routes` (no CS0262).
        SemanticSnapshot? detailSnap = await workspace.GetSemanticSnapshotAsync(detailDoc, ct: CancellationToken.None);
        Assert.NotNull(detailSnap);
        RouteCompilationModel singleModel = RouteDiscovery.Discover(
            detailSnap!.SemanticModel.Compilation,
            EquatableArray<PageComponentInput>.FromList(new List<PageComponentInput> { PageComponentInput.FromDocument(detailDoc.Parsed) }),
            explicitRoutesNamespace: null,
            rootNamespace: "DemoRoutes",
            CancellationToken.None,
            forOpenPagePartialSynthesis: true);
        string? partialRoutes = RaviaRouteEmitter.EmitOpenPageRoutesPartial(singleModel);
        Assert.NotNull(partialRoutes);
        Assert.Contains("\nstatic partial class Routes\n", partialRoutes!, StringComparison.Ordinal);
        Assert.DoesNotContain("public static partial class Routes", partialRoutes!, StringComparison.Ordinal);
        Assert.DoesNotContain("internal static partial class Routes", partialRoutes!, StringComparison.Ordinal);

        // 3. Completion: `@pa` -> `page`, `{N` -> `NoteId`, `{NoteId:i` -> `int` + `NoteMode`, `Routes.` -> `DetailPage` & `IndexPage`!
        const string dirText = "@pa\n<Col />\n";
        OpenDocument dirDoc = store.Upsert(PositionMapper.FilePathToUri("/proj/DirTest.ravia"), 1, dirText);
        LspCompletionList dirComp = await CompletionHandler.HandleAsync(dirDoc, dirDoc.Positions.GetPosition(3), workspace, CancellationToken.None);
        Assert.Contains(dirComp.Items, i => i.Label == "page");

        string paramCompText = detailRavia.Replace("{noteId:int}", "{No", StringComparison.Ordinal);
        OpenDocument paramCompDoc = store.Upsert(detailUri, 2, paramCompText);
        int paramOffset = paramCompText.IndexOf("{No", StringComparison.Ordinal) + 3;
        LspCompletionList paramComp = await CompletionHandler.HandleAsync(paramCompDoc, paramCompDoc.Positions.GetPosition(paramOffset), workspace, CancellationToken.None);
        Assert.Contains(paramComp.Items, i => i.Label == "NoteId");

        string constraintCompText = detailRavia.Replace("{Mode:NoteMode}", "{Mode:", StringComparison.Ordinal);
        OpenDocument constraintCompDoc = store.Upsert(detailUri, 3, constraintCompText);
        int constraintOffset = constraintCompText.IndexOf("{Mode:", StringComparison.Ordinal) + 6;
        LspCompletionList constraintComp = await CompletionHandler.HandleAsync(constraintCompDoc, constraintCompDoc.Positions.GetPosition(constraintOffset), workspace, CancellationToken.None);
        Assert.Contains(constraintComp.Items, i => i.Label == "int");
        Assert.Contains(constraintComp.Items, i => i.Label == "NoteMode");

        string routesCompText = detailRavia.Replace("Routes.DetailPage(NoteId, Mode, tag: Tag)", "Routes.", StringComparison.Ordinal);
        OpenDocument routesCompDoc = store.Upsert(detailUri, 4, routesCompText);
        int routesOffset = routesCompText.IndexOf("Routes.", StringComparison.Ordinal) + 7;
        LspCompletionList routesComp = await CompletionHandler.HandleAsync(routesCompDoc, routesCompDoc.Positions.GetPosition(routesOffset), workspace, CancellationToken.None);
        Assert.Contains(routesComp.Items, i => i.Label == "DetailPage");
        Assert.Contains(routesComp.Items, i => i.Label == "IndexPage");

        // Restore valid DetailPage for hover & Go-to-Definition.
        detailDoc = store.Upsert(detailUri, 5, detailRavia);

        // 4. Hover on `{noteId:int}` & `{Mode:NoteMode}` runs BEFORE Step 3 and returns rich route markdown!
        int noteIdHoverOff = detailRavia.IndexOf("noteId", StringComparison.Ordinal) + 2;
        LspHover? paramHover = await NavigationAndHoverHandler.HandleHoverAsync(detailDoc, detailDoc.Positions.GetPosition(noteIdHoverOff), workspace, CancellationToken.None);
        Assert.NotNull(paramHover);
        Assert.Contains("Normalized `RouteRegistry` pattern", paramHover!.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("NoteId", paramHover.Contents.Value, StringComparison.Ordinal);

        int constraintHoverOff = detailRavia.IndexOf(":int", StringComparison.Ordinal) + 2;
        LspHover? constraintHover = await NavigationAndHoverHandler.HandleHoverAsync(detailDoc, detailDoc.Positions.GetPosition(constraintHoverOff), workspace, CancellationToken.None);
        Assert.NotNull(constraintHover);
        Assert.Contains("Route constraint `:int`", constraintHover!.Contents.Value, StringComparison.Ordinal);

        // Case-insensitive Go-to-Definition from `{noteId}` -> `[Parameter] public int NoteId`!
        LspLocation? defLoc = await NavigationAndHoverHandler.HandleDefinitionAsync(detailDoc, detailDoc.Positions.GetPosition(noteIdHoverOff), workspace, CancellationToken.None);
        Assert.NotNull(defLoc);
        Assert.Equal(detailUri, defLoc.Value.Uri);

        // 5. Live RAV061 diagnostic on typo `"/notess"` in IndexPage + CodeActionHandler quick fix preserving quotes!
        List<LspDiagnostic> indexDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(indexDoc, workspace, CancellationToken.None);
        LspDiagnostic rav061 = Assert.Single(indexDiags, d => d.Code == "RAV061");
        Assert.Contains("did you mean '/notes'", rav061.Message, StringComparison.Ordinal);

        List<LspCodeAction> fixes = CodeActionHandler.Handle(indexDoc, new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = indexUri },
            Range = rav061.Range,
            Context = new CodeActionContext { Diagnostics = new List<LspDiagnostic> { rav061 } },
        });
        LspCodeAction quickFix = Assert.Single(fixes);
        Assert.Equal("\"/notes\"", quickFix.Edit!.Changes![indexUri][0].NewText);

        // 6. RaviaLspServer cross-tab peer refresh: editing `@page` in Tab A re-publishes diagnostics for open Tab B!
        await VerifyCrossTabPeerRefreshAsync();
    }

    [Fact]
    public async Task Lsp_DiConstructorAndRouteOptionsInRavia_NoDoubleCount_AndVerbatimQueryQuickFix()
    {
        const string svcCs = """
            namespace DiLspApp;
            public interface IMySvc { string Label { get; } }
            public enum ViewKind { Compact = 0, Full = 1 }
            """;
        const string parentRavia = """
            @namespace DiLspApp
            @page "/di-home"
            <Col><Text>Home</Text></Col>
            """;
        const string childRavia = """
            @namespace DiLspApp
            @using Ravia.Navigation
            @page "/di-home/{Id:int}/{Kind:ViewKind}"
            @attribute [RouteOptions(ParentPath = "/di-home", BranchId = "di")]

            <Col><Text>@($"{Id}:{_svc.Label}")</Text></Col>

            @code {
                private readonly IMySvc _svc;
                public DiChildPage(IMySvc svc) => _svc = svc;

                [CascadingParameter] public INavigator? Nav { get; set; }
                [Parameter] public int Id { get; set; }
                [Parameter] public ViewKind Kind { get; set; }

                private void GoValid() => Nav?.Push("/di-home/7/Full");
                private void GoInvalidEnum() => Nav?.Push("/di-home/7/NoSuchKind");
            }
            """;

        var csFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/diproj/Services.cs"] = svcCs,
        };
        var peerFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["/diproj/DiHomePage.ravia"] = parentRavia,
            ["/diproj/DiChildPage.ravia"] = childRavia,
        };

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: new[] { NavigationStubRef.Value },
            inMemoryCsFiles: csFiles,
            inMemoryPeerRaviaFiles: peerFiles);

        var store = new DocumentStore();
        string childUri = PositionMapper.FilePathToUri("/diproj/DiChildPage.ravia");
        OpenDocument childDoc = store.Upsert(childUri, 1, childRavia);

        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(childDoc, workspace, CancellationToken.None);

        // Zero double-counted RAV031 (ctor) or duplicate [RouteOptions] RAV061, and valid `/di-home/7/Full` passes!
        Assert.DoesNotContain(diags, d => d.Code == "RAV031");
        Assert.DoesNotContain(diags, d => d.Message.Contains("duplicate default '[RouteOptions]'", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(diags, d => d.Message.Contains("/di-home/7/Full", StringComparison.Ordinal));
        // Unqualified enum constraint `ViewKind` IS resolved and flags `/di-home/7/NoSuchKind`!
        Assert.Contains(diags, d => d.Code == "RAV061" && d.Message.Contains("/di-home/7/NoSuchKind", StringComparison.Ordinal));

        // CodeActionHandler preserves verbatim `@"..."`, `"..."`, and `?query#fragment` tail on RAV061 quick fixes!
        Assert.Equal("@\"/notes?tag=a#top\"", CodeActionHandler.FormatRouteQuickFixReplacement("@\"/notess?tag=a#top\"", "/notes"));
        Assert.Equal("\"/notes?mode=Edit\"", CodeActionHandler.FormatRouteQuickFixReplacement("\"/notess?mode=Edit\"", "/notes"));
        Assert.Equal("/notes?k=1", CodeActionHandler.FormatRouteQuickFixReplacement("/notess?k=1", "/notes"));

        // MsBuildRoslynWorkspace.CollectProjectPeerDocs merges disk peer files + live unsaved open tab overrides!
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-mspeer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string pA = Path.Combine(tempDir, "PeerA.ravia");
            string pB = Path.Combine(tempDir, "PeerB.ravia");
            File.WriteAllText(pA, "@namespace PeerNs\n@page \"/disk-route\"\n<Col />\n");
            File.WriteAllText(pB, "@namespace PeerNs\n@page \"/peer-b\"\n<Col />\n");
            OpenDocument openB = store.Upsert(PositionMapper.FilePathToUri(pB), 1, File.ReadAllText(pB));
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(pB);
            var liveOpen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [pA] = "@namespace PeerNs\n@page \"/live-unsaved-route\"\n<Col />\n",
            };
            List<RazorDocumentModel> mergedPeers = MsBuildRoslynWorkspace.CollectProjectPeerDocs(
                loaded: null,
                openDocument: openB,
                effectiveParsed: openB.Parsed,
                info: info,
                evaluatedRootNs: "PeerNs",
                liveOpenTexts: liveOpen);
            Assert.Contains(mergedPeers, d => d.Pages.Length == 1 && d.Pages[0].RawTemplate == "/live-unsaved-route");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task OpenParentPageExcluded_EmitOpenPageRoutesPartial_RestoresParentAndInvalidatedChildWithoutDuplicates()
    {
        const string parentPath = "/proj/ParentPage.ravia";
        const string childPath = "/proj/ChildPage.ravia";
        const string siblingPath = "/proj/SiblingPage.ravia";

        const string parentRavia = """
            @namespace ParentChildApp
            @page "/typed-routes"
            @using Ravia.Navigation
            <Col><Text>@SelfUrl</Text><Text>@ChildUrl</Text><Text>@SiblingUrl</Text></Col>
            @code {
                private string SelfUrl => Routes.ParentPage();
                private string ChildUrl => Routes.ChildPage(42);
                private string SiblingUrl => Routes.SiblingPage();
            }
            """;
        const string childRavia = """
            @namespace ParentChildApp
            @page "/typed-routes/notes/{NoteId:int}"
            @attribute [RouteOptions(ParentPath = "/typed-routes")]
            <Col><Text>@NoteId</Text></Col>
            @code {
                [Parameter] public int NoteId { get; set; }
            }
            """;
        const string siblingRavia = """
            @namespace ParentChildApp
            @page "/sibling"
            <Col><Text>Sibling</Text></Col>
            """;

        // 1. Simulate MsBuildRoslynWorkspace pre-compilation where active ParentPage.ravia was excluded from
        //    AdditionalDocuments: generator emits Routes.SiblingPage() but invalidates ChildPage (ParentPath="/typed-routes").
        RazorDocumentModel parsedParent = RazorParser.Parse(parentPath, parentRavia, "ParentChildApp", "/proj");
        RazorDocumentModel parsedChild = RazorParser.Parse(childPath, childRavia, "ParentChildApp", "/proj");
        RazorDocumentModel parsedSibling = RazorParser.Parse(siblingPath, siblingRavia, "ParentChildApp", "/proj");
        ProjectedDocument projectedParent = VirtualCSharpProjector.Project(parsedParent, parentRavia);

        var references = new List<MetadataReference>();
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string name = Path.GetFileName(dll);
                if (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    references.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        references.Add(MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location));
        references.Add(NavigationStubRef.Value);

        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview);
        CSharpCompilation baseComp = CSharpCompilation.Create(
            "ParentChildApp",
            new[] { CSharpSyntaxTree.ParseText(projectedParent.ProjectedCode, parseOpts, path: parentPath + ".ide.g.cs") },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        // Only ChildPage + SiblingPage remain in AdditionalDocuments (ParentPage excluded, matching MsBuildRoslynWorkspace).
        var additionalTexts = ImmutableArray.Create<AdditionalText>(
            new SimpleAdditionalText(childPath, childRavia),
            new SimpleAdditionalText(siblingPath, siblingRavia));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { new RaviaRazorGenerator().AsSourceGenerator() },
            additionalTexts: additionalTexts,
            parseOptions: parseOpts);
        driver = driver.RunGeneratorsAndUpdateCompilation(baseComp, out Compilation preComp, out _);

        INamedTypeSymbol? existingRoutes = preComp.GetTypeByMetadataName("ParentChildApp.Routes");
        Assert.NotNull(existingRoutes);
        Assert.Contains(existingRoutes!.GetMembers("SiblingPage"), s => s is IMethodSymbol);
        Assert.DoesNotContain(existingRoutes.GetMembers("ParentPage"), s => s is IMethodSymbol);
        Assert.DoesNotContain(existingRoutes.GetMembers("ChildPage"), s => s is IMethodSymbol);

        // 2. Discover across all project PageComponentInputs and emit missing Routes.* partial.
        var pageInputs = EquatableArray<PageComponentInput>.FromList(new List<PageComponentInput>
        {
            PageComponentInput.FromDocument(parsedParent),
            PageComponentInput.FromDocument(parsedChild),
            PageComponentInput.FromDocument(parsedSibling),
        });
        RouteCompilationModel openRouteModel = RouteDiscovery.Discover(
            preComp,
            pageInputs,
            explicitRoutesNamespace: null,
            rootNamespace: "ParentChildApp",
            CancellationToken.None,
            forOpenPagePartialSynthesis: true);

        string? partialSrc = RaviaRouteEmitter.EmitOpenPageRoutesPartial(openRouteModel, existingRoutes);
        Assert.NotNull(partialSrc);
        Assert.Contains("static string ParentPage(", partialSrc!, StringComparison.Ordinal);
        Assert.Contains("static string ChildPage(", partialSrc!, StringComparison.Ordinal);
        Assert.DoesNotContain("static string SiblingPage(", partialSrc!, StringComparison.Ordinal);

        // 3. Merge __RaviaIdeOpenPageRoutes.g.cs into preComp: ZERO CS0111, ZERO CS0117, ZERO CS0262!
        //    (CS0534 on `.ide.g.cs` is expected because VirtualCSharpProjector omits `Render(...)` and DiagnosticsHandler suppresses it.)
        Compilation mergedComp = preComp.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(partialSrc!, parseOpts, path: "__RaviaIdeOpenPageRoutes.g.cs"));
        ImmutableArray<Diagnostic> errors = mergedComp.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS0534")
            .ToImmutableArray();
        Assert.Empty(errors);

        // 4. Verify SyncOpenMarkupAdditionalDocuments updates existing peer tabs and adds new unsaved peer tabs
        //    while keeping the active open document excluded.
        using var adhoc = new AdhocWorkspace();
        Project proj = adhoc.AddProject("ParentChildApp", LanguageNames.CSharp);
        proj = proj.AddAdditionalDocument("ChildPage.ravia", SourceText.From(childRavia), filePath: childPath).Project;
        var liveOpen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [parentPath] = parentRavia + "\n",
            [childPath] = childRavia.Replace("NoteId", "NoteId", StringComparison.Ordinal) + "\n<!-- edited -->",
            ["/proj/UnsavedPeer.ravia"] = "@namespace ParentChildApp\n@page \"/unsaved\"\n<Col />\n",
        };
        Project synced = MsBuildRoslynWorkspace.SyncOpenMarkupAdditionalDocuments(proj, parentPath, "/proj", liveOpen);
        Assert.DoesNotContain(synced.AdditionalDocuments, d => string.Equals(d.FilePath, parentPath, StringComparison.OrdinalIgnoreCase));
        TextDocument? updatedChild = synced.AdditionalDocuments.FirstOrDefault(d => string.Equals(d.FilePath, childPath, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(updatedChild);
        SourceText updatedChildText = await updatedChild!.GetTextAsync();
        Assert.Contains("<!-- edited -->", updatedChildText.ToString(), StringComparison.Ordinal);
        Assert.Contains(synced.AdditionalDocuments, d => string.Equals(d.FilePath, "/proj/UnsavedPeer.ravia", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class SimpleAdditionalText : AdditionalText
    {
        private readonly SourceText _text;
        public SimpleAdditionalText(string path, string content)
        {
            Path = path;
            _text = SourceText.From(content);
        }
        public override string Path { get; }
        public override SourceText? GetText(CancellationToken cancellationToken = default) => _text;
    }

    private static async Task VerifyCrossTabPeerRefreshAsync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-lsp-w4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string tabAPath = Path.Combine(tempDir, "TabA.ravia");
            string tabBPath = Path.Combine(tempDir, "TabB.ravia");
            string tabAUri = PositionMapper.FilePathToUri(tabAPath);
            string tabBUri = PositionMapper.FilePathToUri(tabBPath);

            const string tabAInitial = "@namespace PeerApp\n@page \"/alpha\"\n<Col />\n";
            const string tabAEdited = "@namespace PeerApp\n@page \"/beta\"\n<Col />\n";
            const string tabBText = """
                @namespace PeerApp
                @using Ravia.Navigation
                @page "/caller"
                <Col />
                @code {
                    [CascadingParameter] public INavigator? Nav { get; set; }
                    private void Go() => Nav?.Push("/alpha");
                }
                """;

            File.WriteAllText(tabAPath, tabAInitial);
            File.WriteAllText(tabBPath, tabBText);

            using var clientToServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, clientToServer.ClientSafePipeHandle);
            using var serverOut = new AnonymousPipeServerStream(PipeDirection.Out);
            using var clientFromServer = new AnonymousPipeClientStream(PipeDirection.In, serverOut.ClientSafePipeHandle);

            using var workspace = new DirectCompilationWorkspace(extraReferences: new[] { NavigationStubRef.Value });
            var serverTransport = new LspTransport(serverIn, serverOut);
            var clientTransport = new LspTransport(clientFromServer, clientToServer);
            using var server = new RaviaLspServer(serverTransport, workspace);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Task<int> serverTask = Task.Run(() => server.RunAsync(cts.Token));

            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = tabAUri, languageId = "ravia", version = 1, text = tabAInitial } },
            });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = tabBUri, languageId = "ravia", version = 1, text = tabBText } },
            });

            // Wait for initial Tab B diagnostics (no RAV061 while Tab A declares `/alpha`), then edit Tab A -> `/beta`.
            bool sawInitialTabB = false;
            while (!sawInitialTabB)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (string.Equals(msg!.Method, "textDocument/publishDiagnostics", StringComparison.Ordinal) &&
                    msg.Params.HasValue &&
                    string.Equals(msg.Params.Value.GetProperty("uri").GetString(), tabBUri, StringComparison.Ordinal))
                {
                    sawInitialTabB = true;
                }
            }

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didChange",
                @params = new
                {
                    textDocument = new { uri = tabAUri, version = 2 },
                    contentChanges = new[] { new { text = tabAEdited } },
                },
            });

            // Confirm RaviaLspServer automatically re-scheduled Tab B and published RAV061 on `/alpha`!
            bool sawRefreshedTabBRav061 = false;
            while (!sawRefreshedTabBRav061)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (string.Equals(msg!.Method, "textDocument/publishDiagnostics", StringComparison.Ordinal) &&
                    msg.Params.HasValue &&
                    string.Equals(msg.Params.Value.GetProperty("uri").GetString(), tabBUri, StringComparison.Ordinal) &&
                    msg.Params.Value.ToString().Contains("RAV061", StringComparison.Ordinal))
                {
                    sawRefreshedTabBRav061 = true;
                }
            }

            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 2, method = "shutdown" });
            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", method = "exit" });
            int code = await serverTask;
            Assert.Equal(0, code);
            Assert.True(sawRefreshedTabBRav061);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static void WriteLspMessage(Stream stream, object payload)
    {
        string json = JsonSerializer.Serialize(payload);
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        stream.Write(header, 0, header.Length);
        stream.Write(body, 0, body.Length);
    }

    private static MetadataReference BuildNavigationStubReference()
    {
        const string stubCode = """
            #nullable enable
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Ravia.Navigation
            {
                public enum NavTransitionKind { Auto = 0, None = 1 }
                public readonly record struct RouteOptions(string? ParentPath = null, string? BranchId = null);
                public readonly struct RouteParam
                {
                    public readonly string Name;
                    public readonly string Value;
                    public RouteParam(string name, string value) { Name = name; Value = value; }
                }
                public readonly struct RouteParams
                {
                    public ReadOnlySpan<RouteParam> Span => ReadOnlySpan<RouteParam>.Empty;
                    public bool TryGetString(string name, out string value) { value = string.Empty; return false; }
                }
                public interface IRouteModule { void RegisterRoutes(RouteRegistry registry); }
                public sealed class RouteRegistry
                {
                    public RouteRegistry Map(string pattern, Func<RouteParams, Ravia.RaviaComponent> factory, RouteOptions options = default) => this;
                    public RouteRegistry Map(string pattern, Func<RouteParams, IServiceProvider, Ravia.RaviaComponent> factory, RouteOptions options = default) => this;
                    public RouteRegistry MapModule(IRouteModule module) => this;
                }
                public interface INavigator
                {
                    void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto);
                    void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto);
                }
                public sealed class NavigationController : INavigator
                {
                    public NavigationController(RouteRegistry registry, string? initialPath = null) { }
                    public void Push(string path, NavTransitionKind transition = NavTransitionKind.Auto) { }
                    public void Replace(string path, NavTransitionKind transition = NavTransitionKind.Auto) { }
                    public void ResetTo(string path, NavTransitionKind transition = NavTransitionKind.None) { }
                }
                public readonly record struct ShellBranch(string Id, string InitialPath);
                public sealed class ShellNavigationController
                {
                    public ValueTask<bool> NavigateDeepLinkAsync(string path, NavTransitionKind transition = NavTransitionKind.Auto, CancellationToken ct = default) => ValueTask.FromResult(true);
                }
            }
            """;

        var refs = new List<MetadataReference>();
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fn = Path.GetFileName(dll);
                if (fn.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || fn.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    refs.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        refs.Add(MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location));

        var comp = CSharpCompilation.Create(
            "Ravia.Navigation",
            new[] { CSharpSyntaxTree.ParseText(stubCode, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)) },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var res = comp.Emit(ms);
        Assert.True(res.Success, string.Join("\n", res.Diagnostics));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }
}
