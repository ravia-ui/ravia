using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

/// <summary>
/// Regression tests for Wave <c>9E</c> Cluster 2 IDE fixes (<c>M10</c>, <c>M11</c>, <c>M12</c>,
/// <c>M13</c>, <c>M14</c>, <c>L1</c>).
/// </summary>
public sealed class LaneBM16ReviewCluster2IdeTests
{
    private static readonly MetadataReference RaviaCoreRef =
        MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location);

    private static LspPosition PosOf(string text, int offset) => new PositionMapper(text).GetPosition(offset);

    private static string ApplyEdits(string text, IReadOnlyList<LspTextEdit> edits)
    {
        var mapper = new PositionMapper(text);
        var spans = edits
            .Select(e => (Start: mapper.GetOffset(e.Range.Start), End: mapper.GetOffset(e.Range.End), e.NewText))
            .OrderByDescending(x => x.Start)
            .ToList();
        string result = text;
        foreach ((int start, int end, string newText) in spans)
        {
            result = result.Substring(0, start) + newText + result.Substring(end);
        }

        return result;
    }

    private static List<MetadataReference> CollectBclRefs()
    {
        var refs = new List<MetadataReference> { RaviaCoreRef };
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fn = Path.GetFileName(dll);
                if (fn.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    fn.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    refs.Add(MetadataReference.CreateFromFile(dll));
                }
            }
        }

        return refs;
    }

    private static MetadataReference CompileBinaryRef(string assemblyName, string source)
    {
        CSharpCompilation comp = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            CollectBclRefs(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }

    [Fact]
    public async Task M10_ExcludedOpenStylesheet_DoesNotPollutePeersOrRename_AndSupportsWildcardsAndBackslashes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m10-excl-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles\Default*.ravia.css" Exclude="Styles\DefaultLegacy.ravia.css" />
                  </ItemGroup>
                </Project>
                """);

            string defaultPath = Path.Combine(stylesDir, "Default.ravia.css");
            string legacyPath = Path.Combine(stylesDir, "DefaultLegacy.ravia.css");
            string excludedPath = Path.Combine(stylesDir, "Scratch.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string legacyCss = ".surface { padding: 2px; }\n";
            const string excludedCss = "Button { bogus-prop: 1px; }\n";
            const string homeMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultPath, defaultCss);
            File.WriteAllText(legacyPath, legacyCss);
            File.WriteAllText(excludedPath, excludedCss);
            File.WriteAllText(homePath, homeMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeMarkup);
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultPath), 1, defaultCss);
            OpenDocument excludedDoc = store.Upsert(PositionMapper.FilePathToUri(excludedPath), 1, excludedCss);

            workspace.AttachOpenDocumentProvider(() =>
                store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase));

            // 1. Opening excluded Scratch.ravia.css (which lacks .surface) MUST NOT cause false RAV096 on Home.ravia!
            List<LspDiagnostic> homeDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(homeDoc, workspace, CancellationToken.None);
            Assert.DoesNotContain(homeDiags, d => d.Code == "RAV096");

            // 2. Excluded Scratch.ravia.css itself still gets local diagnostics (RAV091 on bogus-prop).
            List<LspDiagnostic> excludedDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(excludedDoc, workspace, CancellationToken.None);
            Assert.Contains(excludedDiags, d => d.Code == "RAV091");

            // 3. Cross-file rename on .surface skips excluded Scratch.ravia.css and wildcard-excluded DefaultLegacy.ravia.css!
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri },
                    Position = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2),
                    NewName = "cardSurface",
                },
                workspace,
                store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase),
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(legacyPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M11_GeneratedDefinitions_TrackLiveThemeLineShifts_InheritedStyleTokens_AndReservedNames()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m11-defs-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>DemoApp</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string themePath = Path.Combine(tempDir, "ravia.theme.css");
            string glassPath = Path.Combine(stylesDir, "Glass.ravia.css");
            string reservedSysPath = Path.Combine(stylesDir, "CurrentVersion.ravia.css");
            string pagePath = Path.Combine(tempDir, "Home.ravia");

            const string diskTheme = "@theme {\n    --color-brand: #2563EB;\n    --spacing-toolbar: 16px;\n}\n";
            const string liveShiftedTheme = "\n\n\n\n\n@theme {\n    --color-brand: #2563EB;\n    --spacing-toolbar: 16px;\n}\n";
            const string glassCss = "@theme { --spacing-control: 10px; }\nButton { padding: var(--spacing-control); }\n";
            const string reservedSysCss = "Button { padding: 4px; }\n";
            const string pageMarkup = """
                <Box />
                @code {
                    private ColorToken _c = RaviaThemeTokens.Brand;
                    private ushort _slot = RaviaThemeTokens.BrandSlot;
                    private float _inherited = RaviaStyleTokens.Glass.Spacing.Toolbar;
                    private DesignSystemId _reserved = DesignSystems.CurrentVersion2;
                }
                """;

            File.WriteAllText(themePath, diskTheme);
            File.WriteAllText(glassPath, glassCss);
            File.WriteAllText(reservedSysPath, reservedSysCss);
            File.WriteAllText(pagePath, pageMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageMarkup);
            _ = store.Upsert(PositionMapper.FilePathToUri(themePath), 2, liveShiftedTheme);
            workspace.AttachOpenDocumentProvider(() =>
                store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase));

            // 1. Live unsaved line shift in ravia.theme.css reflected in RaviaThemeTokens.Brand & BrandSlot (line 6, 0-based!)
            int brandOff = pageMarkup.IndexOf("RaviaThemeTokens.Brand;", StringComparison.Ordinal) + "RaviaThemeTokens.".Length + 2;
            List<LspLocation> brandDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, PosOf(pageMarkup, brandOff), workspace, CancellationToken.None);
            LspLocation brandLoc = Assert.Single(brandDefs);
            Assert.Equal(PositionMapper.FilePathToUri(themePath), brandLoc.Uri);
            Assert.Equal(6, brandLoc.Range.Start.Line);

            int slotOff = pageMarkup.IndexOf("RaviaThemeTokens.BrandSlot;", StringComparison.Ordinal) + "RaviaThemeTokens.".Length + 2;
            List<LspLocation> slotDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, PosOf(pageMarkup, slotOff), workspace, CancellationToken.None);
            LspLocation slotLoc = Assert.Single(slotDefs);
            Assert.Equal(PositionMapper.FilePathToUri(themePath), slotLoc.Uri);
            Assert.Equal(6, slotLoc.Range.Start.Line);

            // 2. Inherited RaviaStyleTokens.Glass.Spacing.Toolbar resolves to live shifted root ravia.theme.css line 7!
            int toolbarOff = pageMarkup.IndexOf("RaviaStyleTokens.Glass.Spacing.Toolbar;", StringComparison.Ordinal) + "RaviaStyleTokens.Glass.Spacing.".Length + 2;
            List<LspLocation> toolbarDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, PosOf(pageMarkup, toolbarOff), workspace, CancellationToken.None);
            LspLocation toolbarLoc = Assert.Single(toolbarDefs);
            Assert.Equal(PositionMapper.FilePathToUri(themePath), toolbarLoc.Uri);
            Assert.Equal(7, toolbarLoc.Range.Start.Line);

            // 3. Reserved-name collision DesignSystems.CurrentVersion2 resolves to Styles/CurrentVersion.ravia.css!
            int reservedOff = pageMarkup.IndexOf("DesignSystems.CurrentVersion2;", StringComparison.Ordinal) + "DesignSystems.".Length + 2;
            List<LspLocation> reservedDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, PosOf(pageMarkup, reservedOff), workspace, CancellationToken.None);
            LspLocation reservedLoc = Assert.Single(reservedDefs);
            Assert.Equal(PositionMapper.FilePathToUri(reservedSysPath), reservedLoc.Uri);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M12_ProjectReferencedSourceControlLibrary_NavigatesToSource_WhileBinaryReturnsEmpty()
    {
        const string sourceLibPath = "/virtual/SourceLib/Gauge.cs";
        const string sourceLibCs = """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("SourceLib")]
            [assembly: RaviaStyleManifest("SourceLib/Gauge", parts: "needle")]
            namespace SourceLib;

            [RaviaStyleTarget("SourceLib/Gauge")]
            [RaviaStylePart("needle")]
            public sealed class Gauge : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        CSharpCompilation sourceLibComp = CSharpCompilation.Create(
            "SourceLib",
            [CSharpSyntaxTree.ParseText(sourceLibCs, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), path: sourceLibPath)],
            CollectBclRefs(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        MetadataReference projectSourceRef = sourceLibComp.ToMetadataReference();

        MetadataReference binaryFixtureRef = CompileBinaryRef("Ravia.M16.FixtureLib", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter", parts: "fill")]
            namespace Acme.BinaryControls;
            [RaviaStyleTarget("Acme/Meter")]
            [RaviaStylePart("fill")]
            public sealed class AcmeMeter : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string root = "/virtual/m12-src-ref";
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        const string glassCss = """
            SourceLib/Gauge { @part needle { width: 4px; } }
            Acme/Meter { @part fill { width: 8px; } }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, projectSourceRef, binaryFixtureRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [glassPath] = glassCss });

        var store = new DocumentStore();
        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassPath), 1, glassCss);

        // 1. Source project reference (CompilationReference) navigates to C# source for both Target & @part!
        int srcTargetOff = glassCss.IndexOf("SourceLib/Gauge", StringComparison.Ordinal) + 10;
        List<LspLocation> srcTargetDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, PosOf(glassCss, srcTargetOff), workspace, CancellationToken.None);
        Assert.Contains(srcTargetDefs, l => l.Uri == PositionMapper.FilePathToUri(sourceLibPath));

        int srcPartOff = glassCss.IndexOf("@part needle", StringComparison.Ordinal) + "@part ".Length + 2;
        List<LspLocation> srcPartDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, PosOf(glassCss, srcPartOff), workspace, CancellationToken.None);
        Assert.Contains(srcPartDefs, l => l.Uri == PositionMapper.FilePathToUri(sourceLibPath));

        // 2. Binary-only PortableExecutableReference still returns empty [] cleanly!
        int binTargetOff = glassCss.IndexOf("Acme/Meter", StringComparison.Ordinal) + 6;
        Assert.Empty(await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, PosOf(glassCss, binTargetOff), workspace, CancellationToken.None));

        int binPartOff = glassCss.IndexOf("@part fill", StringComparison.Ordinal) + "@part ".Length + 1;
        Assert.Empty(await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, PosOf(glassCss, binPartOff), workspace, CancellationToken.None));
    }

    [Fact]
    public async Task M13_Completions_NeverProposeInvalidKeywordsColorVarAliasesSiblingTokensOrAmbiguousBareTargets()
    {
        MetadataReference acmeRef = CompileBinaryRef("Acme.Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            """);
        MetadataReference betaRef = CompileBinaryRef("Beta.Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Beta")]
            [assembly: RaviaStyleManifest("Beta/Meter")]
            """);

        string root = "/virtual/m13-completions";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        string compactPath = Path.Combine(root, "Styles", "Compact.ravia.css");

        const string themeCss = """
            @theme {
                --color-brand: #3b82f6;
                --color-alias: ;
                --color-alias2: var(--);
                --spacing-root: 8px;
                --spacing-alias: var(--);
            }
            @theme dark {
                --color-brand: var(--);
            }
            """;
        const string glassCss = """
            @theme {
                --spacing-glass-only: 14px;
            }
            Button { padding: var(--spacing-glass-only); }
            """;
        const string compactCss = """
            Button {
                align-items: ;
                justify-content: ;
                padding: var(--);
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, acmeRef, betaRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [glassPath] = glassCss,
                [compactPath] = compactCss,
            },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [themePath] = themeCss,
            });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        OpenDocument compactDoc = store.Upsert(PositionMapper.FilePathToUri(compactPath), 1, compactCss);

        // 1. align-items & justify-content: no invalid baseline/between/around/evenly; every offered keyword parses with 0 diagnostics!
        LspCompletionList alignList = await CompletionHandler.HandleAsync(
            compactDoc,
            PosOf(compactCss, compactCss.IndexOf("align-items: ", StringComparison.Ordinal) + "align-items: ".Length),
            workspace,
            CancellationToken.None);
        Assert.DoesNotContain(alignList.Items, i => i.Label == "baseline");
        foreach (LspCompletionItem item in alignList.Items)
        {
            ParsedStylesheetDocument parsed = ComponentStyleParser.Parse(new StylesheetSourceFile(compactPath, "Compact", $"Button {{ align-items: {item.Label}; }}\n"));
            Assert.Empty(parsed.Diagnostics.AsImmutableArray());
        }

        LspCompletionList justifyList = await CompletionHandler.HandleAsync(
            compactDoc,
            PosOf(compactCss, compactCss.IndexOf("justify-content: ", StringComparison.Ordinal) + "justify-content: ".Length),
            workspace,
            CancellationToken.None);
        Assert.DoesNotContain(justifyList.Items, i => i.Label is "between" or "around" or "evenly");
        foreach (LspCompletionItem item in justifyList.Items)
        {
            ParsedStylesheetDocument parsed = ComponentStyleParser.Parse(new StylesheetSourceFile(compactPath, "Compact", $"Button {{ justify-content: {item.Label}; }}\n"));
            Assert.Empty(parsed.Diagnostics.AsImmutableArray());
        }

        // 2. Root theme color declarations never offer var(--color-...) aliases (light or dark)!
        LspCompletionList colorValList = await CompletionHandler.HandleAsync(
            themeDoc,
            PosOf(themeCss, themeCss.IndexOf("--color-alias: ", StringComparison.Ordinal) + "--color-alias: ".Length),
            workspace,
            CancellationToken.None);
        Assert.DoesNotContain(colorValList.Items, i => i.Label.Contains("var(--color-", StringComparison.Ordinal));

        LspCompletionList colorVarLightList = await CompletionHandler.HandleAsync(
            themeDoc,
            PosOf(themeCss, themeCss.IndexOf("--color-alias2: var(--", StringComparison.Ordinal) + "--color-alias2: var(--".Length),
            workspace,
            CancellationToken.None);
        Assert.Empty(colorVarLightList.Items);

        LspCompletionList colorVarDarkList = await CompletionHandler.HandleAsync(
            themeDoc,
            PosOf(themeCss, themeCss.IndexOf("--color-brand: var(--", StringComparison.Ordinal) + "--color-brand: var(--".Length),
            workspace,
            CancellationToken.None);
        Assert.Empty(colorVarDarkList.Items);

        // 3. System-only --spacing-glass-only MUST NOT leak into Compact.ravia.css or ravia.theme.css!
        LspCompletionList compactVars = await CompletionHandler.HandleAsync(
            compactDoc,
            PosOf(compactCss, compactCss.IndexOf("padding: var(--", StringComparison.Ordinal) + "padding: var(--".Length),
            workspace,
            CancellationToken.None);
        Assert.Contains(compactVars.Items, i => i.Label == "--spacing-root");
        Assert.DoesNotContain(compactVars.Items, i => i.Label == "--spacing-glass-only");

        LspCompletionList themeSpacingVars = await CompletionHandler.HandleAsync(
            themeDoc,
            PosOf(themeCss, themeCss.IndexOf("--spacing-alias: var(--", StringComparison.Ordinal) + "--spacing-alias: var(--".Length),
            workspace,
            CancellationToken.None);
        Assert.Contains(themeSpacingVars.Items, i => i.Label == "--spacing-root");
        Assert.DoesNotContain(themeSpacingVars.Items, i => i.Label == "--spacing-glass-only");

        // 4. Ambiguous bare library component 'Meter' is NOT offered when Acme/Meter & Beta/Meter both exist!
        string selProbe = "Me";
        OpenDocument selDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(root, "Styles", "Probe.ravia.css")), 1, selProbe);
        LspCompletionList selList = await CompletionHandler.HandleAsync(selDoc, PosOf(selProbe, selProbe.Length), workspace, CancellationToken.None);
        Assert.DoesNotContain(selList.Items, i => i.Label == "Meter");

        string emptyProbe = string.Empty;
        OpenDocument emptySelDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(root, "Styles", "ProbeEmpty.ravia.css")), 1, emptyProbe);
        LspCompletionList allSelList = await CompletionHandler.HandleAsync(emptySelDoc, PosOf(emptyProbe, 0), workspace, CancellationToken.None);
        Assert.Contains(allSelList.Items, i => i.Label == "Acme/Meter");
        Assert.Contains(allSelList.Items, i => i.Label == "Beta/Meter");
        Assert.DoesNotContain(allSelList.Items, i => i.Label == "Meter");
    }

    [Fact]
    public async Task M14_QuickFixes_PreservePrefixedApplyUtilities_AndFixUnknownPropertyAndTargetTypos()
    {
        string root = "/virtual/m14-quickfixes";
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        const string brokenCss = """
            Button {
                @apply hover:bg-acccent sm:hover:bg-acccent;
                pading: 8px;
            }
            Buton { padding: 4px; }
            Buton.primary { padding: 6px; }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [glassPath] = brokenCss });

        var store = new DocumentStore();
        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassPath), 1, brokenCss);
        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(glassDoc, workspace, CancellationToken.None);

        List<LspCodeAction> actions = CodeActionHandler.Handle(glassDoc, new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = glassDoc.Uri },
            Range = new LspRange(new LspPosition(0, 0), new LspPosition(5, 0)),
            Context = new CodeActionContext { Diagnostics = diags },
        });

        Assert.True(actions.Count >= 5, $"Expected quick fixes for prefixed @apply, unknown property, and target typos, got {actions.Count}.");

        var allEdits = new List<LspTextEdit>();
        foreach (LspCodeAction action in actions)
        {
            allEdits.AddRange(action.Edit!.Changes[glassDoc.Uri]);
        }

        string fixedCss = ApplyEdits(brokenCss, allEdits);
        Assert.Contains("@apply hover:bg-accent sm:hover:bg-accent;", fixedCss, StringComparison.Ordinal);
        Assert.Contains("padding: 8px;", fixedCss, StringComparison.Ordinal);
        Assert.Contains("Button { padding: 4px; }", fixedCss, StringComparison.Ordinal);
        Assert.Contains("Button.primary { padding: 6px; }", fixedCss, StringComparison.Ordinal);

        // Re-parse and re-resolve fixed CSS -> ZERO diagnostics!
        OpenDocument fixedDoc = store.Upsert(PositionMapper.FilePathToUri(glassPath), 2, fixedCss);
        workspace.AttachOpenDocumentProvider(() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [glassPath] = fixedCss });
        List<LspDiagnostic> fixedDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(fixedDoc, workspace, CancellationToken.None);
        Assert.Empty(fixedDiags);
    }

    [Fact]
    public async Task L1_ThemeCssDiagnostics_TwoReservedColors_SurfaceAsTwoDistinctDiagnostics()
    {
        string root = "/virtual/l1-theme-diags";
        string themePath = Path.Combine(root, "ravia.theme.css");
        const string themeCss = """
            @theme {
                --color-white: #ffffff;
                --color-black: #000000;
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(themeDoc, workspace, CancellationToken.None);

        Assert.Equal(2, diags.Count);
        Assert.Contains(diags, d => d.Message.Contains("white", StringComparison.Ordinal) && d.Range.Start.Line == 1);
        Assert.Contains(diags, d => d.Message.Contains("black", StringComparison.Ordinal) && d.Range.Start.Line == 2);
    }

    [Fact]
    public async Task M10_ExcludedStylesheetAndExcludedPage_CannotDriveEditsToIncludedFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m10-reverse-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles/Default.ravia.css" />
                    <AdditionalFiles Remove="Excluded.ravia" />
                  </ItemGroup>
                </Project>
                """);

            string defaultPath = Path.Combine(stylesDir, "Default.ravia.css");
            string scratchPath = Path.Combine(stylesDir, "Scratch.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");
            string excludedPagePath = Path.Combine(tempDir, "Excluded.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string scratchCss = ".surface { padding: 4px; }\n";
            const string homeMarkup = "<Box Class=\"surface\" />\n";
            const string excludedMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultPath, defaultCss);
            File.WriteAllText(scratchPath, scratchCss);
            File.WriteAllText(homePath, homeMarkup);
            File.WriteAllText(excludedPagePath, excludedMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            _ = store.Upsert(PositionMapper.FilePathToUri(defaultPath), 1, defaultCss);
            OpenDocument scratchDoc = store.Upsert(PositionMapper.FilePathToUri(scratchPath), 1, scratchCss);
            _ = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeMarkup);
            OpenDocument excludedPageDoc = store.Upsert(PositionMapper.FilePathToUri(excludedPagePath), 1, excludedMarkup);

            workspace.AttachOpenDocumentProvider(() =>
                store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase));
            var openDocs = store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase);

            // 1. Initiating prepareRename / rename from excluded Scratch.ravia.css MUST NOT mutate Default.ravia.css or Home.ravia!
            LspPosition scratchPos = PosOf(scratchCss, scratchCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(scratchDoc, scratchPos, workspace, CancellationToken.None));
            LspRequestException scratchEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                scratchDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = scratchDoc.Uri }, Position = scratchPos, NewName = "cardSurface" },
                workspace,
                openDocs,
                CancellationToken.None));
            Assert.Equal(-32602, scratchEx.ErrorCode);

            // 2. Initiating prepareRename / rename from excluded Excluded.ravia MUST NOT mutate Default.ravia.css or Home.ravia!
            LspPosition excludedPagePos = PosOf(excludedMarkup, excludedMarkup.IndexOf("surface", StringComparison.Ordinal) + 2);
            Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(excludedPageDoc, excludedPagePos, workspace, CancellationToken.None));
            LspRequestException pageEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                excludedPageDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = excludedPageDoc.Uri }, Position = excludedPagePos, NewName = "cardSurface" },
                workspace,
                openDocs,
                CancellationToken.None));
            Assert.Equal(-32602, pageEx.ErrorCode);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M15_StylesheetMembership_MatchesRaviaCompilerPropsDistinctItemGroups()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m15-groups-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(tempDir, "App.csproj");
            string defaultPath = Path.Combine(stylesDir, "Default.ravia.css");
            string glassPath = Path.Combine(stylesDir, "Glass.ravia.css");
            string keptPath = Path.Combine(stylesDir, "Kept.ravia.css");
            string removedPath = Path.Combine(stylesDir, "Removed.ravia.css");

            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Styles/Glass.ravia.css" />
                    <RaviaStylesheet Remove="Styles/Kept.ravia.css" Condition="false" />
                    <RaviaStylesheet Remove="Styles/Removed.ravia.css" />
                  </ItemGroup>
                </Project>
                """);

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string glassCss = ".surface { padding: 12px; }\n";
            const string keptCss = ".surface { padding: 10px; }\n";
            const string removedCss = ".surface { padding: 2px; }\n";

            File.WriteAllText(defaultPath, defaultCss);
            File.WriteAllText(glassPath, glassCss);
            File.WriteAllText(keptPath, keptCss);
            File.WriteAllText(removedPath, removedCss);

            ProjectItemMembership membership = StylesheetProjectItemFilter.EvaluateStylesheetMembership(csprojPath, tempDir);
            Assert.True(membership.IsIncluded(defaultPath));
            Assert.True(membership.IsIncluded(glassPath));
            Assert.True(membership.IsIncluded(keptPath));
            Assert.False(membership.IsIncluded(removedPath));

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultPath), 1, defaultCss);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams
                {
                    TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri },
                    Position = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2),
                    NewName = "panel",
                },
                workspace,
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultPath] = defaultCss },
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(glassPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(keptPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(removedPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task L10_AmbiguousQualifiedTarget_ExcludedFromTopLevelAndAliasCompletions()
    {
        MetadataReference acmeRefA = CompileBinaryRef("Acme.ControlsA", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            [assembly: RaviaStyleManifest("Acme/Badge")]
            """);
        MetadataReference acmeRefB = CompileBinaryRef("Acme.ControlsB", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            """);

        string root = "/virtual/l10-ambig-qualified";
        string topLevelPath = Path.Combine(root, "Styles", "TopLevel.ravia.css");
        string aliasPath = Path.Combine(root, "Styles", "Alias.ravia.css");

        const string topLevelText = "Acme/";
        const string emptyText = "";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, acmeRefA, acmeRefB],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [topLevelPath] = emptyText,
                [aliasPath] = topLevelText,
            });

        var store = new DocumentStore();
        OpenDocument emptyDoc = store.Upsert(PositionMapper.FilePathToUri(topLevelPath), 1, emptyText);
        OpenDocument aliasDoc = store.Upsert(PositionMapper.FilePathToUri(aliasPath), 1, topLevelText);

        // 1. Top-level completion must NOT offer ambiguous Acme/Meter (or bare Meter), while offering Acme/Badge!
        LspCompletionList topList = await CompletionHandler.HandleAsync(emptyDoc, PosOf(emptyText, 0), workspace, CancellationToken.None);
        Assert.DoesNotContain(topList.Items, i => i.Label == "Acme/Meter");
        Assert.DoesNotContain(topList.Items, i => i.Label == "Meter");
        Assert.Contains(topList.Items, i => i.Label == "Acme/Badge");

        // 2. Alias member completion (`Acme/|`) must NOT offer ambiguous Meter, while offering Badge!
        LspCompletionList aliasList = await CompletionHandler.HandleAsync(aliasDoc, PosOf(topLevelText, topLevelText.Length), workspace, CancellationToken.None);
        Assert.DoesNotContain(aliasList.Items, i => i.Label == "Meter");
        Assert.Contains(aliasList.Items, i => i.Label == "Badge");
    }

    [Fact]
    public void H8_ProjectDiscovery_SkipsExternalSymlinkAndSurvivesTwoAncestorBackLinks()
    {
        string baseTemp = Path.Combine(Path.GetTempPath(), "ravia-h8-discovery-" + Guid.NewGuid().ToString("N"));
        string projDir = Path.Combine(baseTemp, "App");
        string externalDir = Path.Combine(baseTemp, "ExternalSibling");
        string extLink = Path.Combine(projDir, "LinkedExternal");
        string loopA = Path.Combine(projDir, "Pages", "LoopA");
        string loopB = Path.Combine(projDir, "Pages", "LoopB");
        try
        {
            string pagesDir = Path.Combine(projDir, "Pages");
            Directory.CreateDirectory(pagesDir);
            Directory.CreateDirectory(externalDir);

            File.WriteAllText(Path.Combine(projDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string localCsPath = Path.Combine(projDir, "LocalHelper.cs");
            string localHomePath = Path.Combine(pagesDir, "Home.ravia");
            File.WriteAllText(localCsPath, "namespace App; public static class LocalHelper { }\n");
            File.WriteAllText(localHomePath, "<Box />\n");

            File.WriteAllText(Path.Combine(externalDir, "ExternalSecret.cs"), "namespace External; public static class ExternalSecret { }\n");
            File.WriteAllText(Path.Combine(externalDir, "_Imports.ravia"), "@using External.Controls\n");
            File.WriteAllText(Path.Combine(externalDir, "ExternalWidget.ravia"), "<Box />\n");

            try
            {
                Directory.CreateSymbolicLink(extLink, externalDir);
                Directory.CreateSymbolicLink(loopA, projDir);
                Directory.CreateSymbolicLink(loopB, projDir);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            ProjectDiscovery.Invalidate();
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(localHomePath);

            Assert.Contains(info.SiblingCSharpFiles, p => p.EndsWith("LocalHelper.cs", StringComparison.Ordinal));
            Assert.DoesNotContain(info.SiblingCSharpFiles, p => p.Contains("ExternalSecret.cs", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(info.ImportsFiles, p => p.Contains("LinkedExternal", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(info.ImportsFiles, p => p.Contains("ExternalSibling", StringComparison.OrdinalIgnoreCase));
            Assert.False(info.PeerRaviaFilesByComponent.ContainsKey("ExternalWidget"));
            Assert.True(info.PeerRaviaFilesByComponent.ContainsKey("Home"));
            Assert.DoesNotContain(info.SiblingCSharpFiles, p => p.Contains("LoopA", StringComparison.OrdinalIgnoreCase) || p.Contains("LoopB", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(loopA)) Directory.Delete(loopA);
            if (Directory.Exists(loopB)) Directory.Delete(loopB);
            if (Directory.Exists(extLink)) Directory.Delete(extLink);
            if (Directory.Exists(baseTemp)) Directory.Delete(baseTemp, recursive: true);
        }
    }

    [Fact]
    public void M32_SyncOpenMarkupAdditionalDocuments_DoesNotReaddExcludedThemeFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m32-theme-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string csprojPath = Path.Combine(tempDir, "App.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" />
                    <AdditionalFiles Remove="ravia.theme.json" />
                  </ItemGroup>
                </Project>
                """);

            string activePagePath = Path.Combine(tempDir, "Active.ravia");
            string includedPagePath = Path.Combine(tempDir, "Home.ravia");
            string excludedThemeCssPath = Path.Combine(tempDir, "ravia.theme.css");
            string excludedThemeJsonPath = Path.Combine(tempDir, "ravia.theme.json");

            File.WriteAllText(activePagePath, "<Box />\n");
            File.WriteAllText(includedPagePath, "<Box />\n");
            File.WriteAllText(excludedThemeCssPath, "@theme { --color-brand: #3b82f6; }\n");
            File.WriteAllText(excludedThemeJsonPath, "{ \"colors\": { \"brand\": \"#3b82f6\" } }\n");

            using var adhoc = new AdhocWorkspace();
            ProjectId projId = ProjectId.CreateNewId();
            Project project = adhoc.AddProject(ProjectInfo.Create(
                projId,
                VersionStamp.Create(),
                "App",
                "App",
                LanguageNames.CSharp,
                filePath: csprojPath));

            var liveOpenTexts = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [activePagePath] = "<Box />\n",
                [includedPagePath] = "<Box />\n",
                [excludedThemeCssPath] = "@theme { --color-brand: #ef4444; }\n",
                [excludedThemeJsonPath] = "{ \"colors\": { \"brand\": \"#ef4444\" } }\n",
            };

            Project synced = MsBuildRoslynWorkspace.SyncOpenMarkupAdditionalDocuments(
                project,
                activePagePath,
                tempDir,
                liveOpenTexts);

            Assert.DoesNotContain(synced.AdditionalDocuments, d =>
                string.Equals(d.FilePath, excludedThemeCssPath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(synced.AdditionalDocuments, d =>
                string.Equals(d.FilePath, excludedThemeJsonPath, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(synced.AdditionalDocuments, d =>
                string.Equals(d.FilePath, includedPagePath, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M40_AdditionalDocuments_UpdateExistingOnCaseInsensitiveFs_AndExcludeOnlyExactCaseMatch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m40-adddocs-" + Guid.NewGuid().ToString("N"));
        try
        {
            string pagesDir = Path.Combine(tempDir, "Pages");
            Directory.CreateDirectory(pagesDir);

            string csprojPath = Path.Combine(tempDir, "App.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string activePath = Path.Combine(tempDir, "Active.ravia");
            string upperExistingPath = Path.Combine(pagesDir, "Home.ravia");
            string lowerAliasPath = Path.Combine(pagesDir, "home.ravia");
            File.WriteAllText(activePath, "<Box />\n");
            File.WriteAllText(upperExistingPath, "<Box Class=\"old\" />\n");

            // (a) SyncOpenMarkupAdditionalDocuments with a differently-cased URI for an existing file:
            // on a case-insensitive FS, it updates the existing AdditionalDocument without creating a duplicate!
            using (var adhoc = new AdhocWorkspace())
            {
                ProjectId projId = ProjectId.CreateNewId();
                DocumentId upperDocId = DocumentId.CreateNewId(projId);
                Project project = adhoc.AddProject(ProjectInfo.Create(
                    projId,
                    VersionStamp.Create(),
                    "App",
                    "App",
                    LanguageNames.CSharp,
                    filePath: csprojPath)
                    .WithAdditionalDocuments(
                    [
                        DocumentInfo.Create(
                            upperDocId,
                            "Home.ravia",
                            loader: TextLoader.From(TextAndVersion.Create(SourceText.From("<Box Class=\"old\" />\n"), VersionStamp.Create())),
                            filePath: upperExistingPath),
                    ]));

                var liveOpenTexts = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
                {
                    [lowerAliasPath] = "<Box Class=\"updated\" />\n",
                };

                Project synced = MsBuildRoslynWorkspace.SyncOpenMarkupAdditionalDocuments(
                    project,
                    activePath,
                    tempDir,
                    liveOpenTexts);

                bool isCaseInsensitiveFs = File.Exists(lowerAliasPath);
                if (isCaseInsensitiveFs)
                {
                    TextDocument singleDoc = Assert.Single(synced.AdditionalDocuments);
                    Assert.Equal(upperDocId, singleDoc.Id);
                    SourceText updatedText = await singleDoc.GetTextAsync();
                    Assert.Equal("<Box Class=\"updated\" />\n", updatedText.ToString());
                }
                else
                {
                    Assert.Equal(2, synced.AdditionalDocuments.Count());
                }
            }

            // (b) ExcludeOpenMarkupFromAdditionalDocuments with two genuinely distinct case paths
            // removes ONLY the opened path, NEVER both case-distinct entries!
            using (var adhoc = new AdhocWorkspace())
            {
                ProjectId projId = ProjectId.CreateNewId();
                string distinctUpper = Path.Combine(pagesDir, "UnsavedDistinct.ravia");
                string distinctLower = Path.Combine(pagesDir, "unsaveddistinct.ravia");

                Project project = adhoc.AddProject(ProjectInfo.Create(
                    projId,
                    VersionStamp.Create(),
                    "App",
                    "App",
                    LanguageNames.CSharp,
                    filePath: csprojPath)
                    .WithAdditionalDocuments(
                    [
                        DocumentInfo.Create(
                            DocumentId.CreateNewId(projId),
                            "UnsavedDistinct.ravia",
                            loader: TextLoader.From(TextAndVersion.Create(SourceText.From("<Box />"), VersionStamp.Create())),
                            filePath: distinctUpper),
                        DocumentInfo.Create(
                            DocumentId.CreateNewId(projId),
                            "unsaveddistinct.ravia",
                            loader: TextLoader.From(TextAndVersion.Create(SourceText.From("<Col />"), VersionStamp.Create())),
                            filePath: distinctLower),
                    ]));

                Project filtered = MsBuildProjectLoader.ExcludeOpenMarkupFromAdditionalDocuments(project, distinctUpper);
                TextDocument remaining = Assert.Single(filtered.AdditionalDocuments);
                Assert.Equal(distinctLower, remaining.FilePath);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void M37_ProjectDiscovery_ExplicitSiblingAssetGlobWithLink_DiscoversAssetsWhileSkippingSymlinks()
    {
        string baseTemp = Path.Combine(Path.GetTempPath(), "ravia-m37-sibling-assets-" + Guid.NewGuid().ToString("N"));
        string sharedAssetsDir = Path.Combine(baseTemp, "SharedApp", "Assets");
        string sharedIconsDir = Path.Combine(sharedAssetsDir, "icons");
        string webAppDir = Path.Combine(baseTemp, "WebApp");
        string outsideSecretDir = Path.Combine(baseTemp, "OutsideSecret");
        string linkedSecretDir = Path.Combine(sharedAssetsDir, "LinkedSecret");
        try
        {
            Directory.CreateDirectory(sharedIconsDir);
            Directory.CreateDirectory(webAppDir);
            Directory.CreateDirectory(outsideSecretDir);

            File.WriteAllText(Path.Combine(sharedAssetsDir, "logo.png"), "png");
            File.WriteAllText(Path.Combine(sharedIconsDir, "home.svg"), "<svg />");
            File.WriteAllText(Path.Combine(outsideSecretDir, "secret.png"), "secret");

            bool createdSymlink = false;
            try
            {
                Directory.CreateSymbolicLink(linkedSecretDir, outsideSecretDir);
                createdSymlink = true;
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
            {
                createdSymlink = false;
            }

            File.WriteAllText(Path.Combine(webAppDir, "WebApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <RaviaAsset Include="../SharedApp/Assets/**" Link="Assets/%(RecursiveDir)%(Filename)%(Extension)" />
                  </ItemGroup>
                </Project>
                """);

            string appPagePath = Path.Combine(webAppDir, "App.ravia");
            File.WriteAllText(appPagePath, "<Box />\n");

            ProjectDiscovery.Invalidate();
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(appPagePath);

            Assert.Contains("Assets/logo.png", info.LocalAssets.AsImmutableArray());
            Assert.Contains("Assets/icons/home.svg", info.LocalAssets.AsImmutableArray());
            if (createdSymlink)
            {
                Assert.DoesNotContain(info.LocalAssets.AsImmutableArray(), a =>
                    a.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                    a.Contains("LinkedSecret", StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            if (Directory.Exists(linkedSecretDir)) Directory.Delete(linkedSecretDir);
            if (Directory.Exists(baseTemp)) Directory.Delete(baseTemp, recursive: true);
        }
    }

    [Fact]
    public void M46_ExpandAssetInclude_PerDirectoryErrorHandling_PreservesReadableSiblingAssets()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m46-asset-perm-" + Guid.NewGuid().ToString("N"));
        string blockedDir = Path.Combine(tempDir, "Assets", "Blocked");
        try
        {
            string readableBeforeDir = Path.Combine(tempDir, "Assets", "A_Readable");
            string readableAfterDir = Path.Combine(tempDir, "Assets", "Z_Readable");
            Directory.CreateDirectory(readableBeforeDir);
            Directory.CreateDirectory(blockedDir);
            Directory.CreateDirectory(readableAfterDir);

            File.WriteAllText(Path.Combine(readableBeforeDir, "first.png"), "png");
            File.WriteAllText(Path.Combine(blockedDir, "secret.png"), "png");
            File.WriteAllText(Path.Combine(readableAfterDir, "last.png"), "png");

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <RaviaAsset Include="Assets/**" />
                  </ItemGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "App.ravia");
            File.WriteAllText(pagePath, "<Box />\n");

            File.SetUnixFileMode(blockedDir, UnixFileMode.None);

            // Guard against environments running as root where chmod 000 is still readable.
            bool isActuallyUnreadable;
            try
            {
                _ = Directory.GetFiles(blockedDir);
                isActuallyUnreadable = false;
            }
            catch (UnauthorizedAccessException)
            {
                isActuallyUnreadable = true;
            }

            if (!isActuallyUnreadable)
            {
                return;
            }

            ProjectDiscovery.Invalidate();
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(pagePath);

            Assert.Contains("Assets/A_Readable/first.png", info.LocalAssets.AsImmutableArray());
            Assert.Contains("Assets/Z_Readable/last.png", info.LocalAssets.AsImmutableArray());
            Assert.DoesNotContain("Assets/Blocked/secret.png", info.LocalAssets.AsImmutableArray());
        }
        finally
        {
            if (!OperatingSystem.IsWindows() && Directory.Exists(blockedDir))
            {
                File.SetUnixFileMode(blockedDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M48_ProjectDiscoveryAndDocumentStore_CaseDistinctProjects_NeverCollideInEitherOrder()
    {
        string upperRoot = "/virtual/m48-work/App";
        string lowerRoot = "/virtual/m48-work/app";
        string upperHomePath = Path.Combine(upperRoot, "Home.ravia");
        string lowerHomePath = Path.Combine(lowerRoot, "Home.ravia");
        string upperImportsPath = Path.Combine(upperRoot, "_Imports.ravia");
        string lowerImportsPath = Path.Combine(lowerRoot, "_Imports.ravia");
        string upperCssPath = Path.Combine(upperRoot, "Styles", "Default.ravia.css");
        string lowerCssPath = Path.Combine(lowerRoot, "Styles", "Default.ravia.css");

        const string homeMarkup = "<Box />\n";
        const string upperImports = "@using Upper.Controls\n";
        const string lowerImports = "@using Lower.Controls\n";
        const string upperCss = ".upperCard { padding: 8px; }\n";
        const string lowerCss = ".lowerCard { padding: 12px; }\n";

        async Task VerifyOrderAsync(bool upperFirst)
        {
            ProjectDiscovery.Invalidate();

            string firstHome = upperFirst ? upperHomePath : lowerHomePath;
            string secondHome = upperFirst ? lowerHomePath : upperHomePath;

            DiscoveredProjectInfo firstInfo = ProjectDiscovery.DiscoverForFile(firstHome);
            DiscoveredProjectInfo secondInfo = ProjectDiscovery.DiscoverForFile(secondHome);
            Assert.False(string.Equals(firstInfo.ProjectDirectory, secondInfo.ProjectDirectory, StringComparison.Ordinal));

            DiscoveredProjectInfo upperInfo = ProjectDiscovery.DiscoverForFile(upperHomePath);
            DiscoveredProjectInfo lowerInfo = ProjectDiscovery.DiscoverForFile(lowerHomePath);
            Assert.EndsWith("App", upperInfo.ProjectDirectory, StringComparison.Ordinal);
            Assert.EndsWith("app", lowerInfo.ProjectDirectory, StringComparison.Ordinal);

            var store = new DocumentStore();
            if (upperFirst)
            {
                _ = store.Upsert(PositionMapper.FilePathToUri(upperImportsPath), 1, upperImports);
                _ = store.Upsert(PositionMapper.FilePathToUri(lowerImportsPath), 1, lowerImports);
                _ = store.Upsert(PositionMapper.FilePathToUri(upperHomePath), 1, homeMarkup);
                _ = store.Upsert(PositionMapper.FilePathToUri(lowerHomePath), 1, homeMarkup);
            }
            else
            {
                _ = store.Upsert(PositionMapper.FilePathToUri(lowerImportsPath), 1, lowerImports);
                _ = store.Upsert(PositionMapper.FilePathToUri(upperImportsPath), 1, upperImports);
                _ = store.Upsert(PositionMapper.FilePathToUri(lowerHomePath), 1, homeMarkup);
                _ = store.Upsert(PositionMapper.FilePathToUri(upperHomePath), 1, homeMarkup);
            }

            Assert.True(store.TryGet(PositionMapper.FilePathToUri(upperHomePath), out OpenDocument upperDoc));
            Assert.True(store.TryGet(PositionMapper.FilePathToUri(lowerHomePath), out OpenDocument lowerDoc));

            Assert.Contains("Upper.Controls", upperDoc.Parsed.Usings.AsImmutableArray());
            Assert.DoesNotContain("Lower.Controls", upperDoc.Parsed.Usings.AsImmutableArray());
            Assert.Contains("Lower.Controls", lowerDoc.Parsed.Usings.AsImmutableArray());
            Assert.DoesNotContain("Upper.Controls", lowerDoc.Parsed.Usings.AsImmutableArray());

            List<OpenDocument> refreshedUpper = store.RefreshMetadata(upperImportsPath);
            Assert.All(refreshedUpper, d => Assert.EndsWith("App", d.ProjectDirectory, StringComparison.Ordinal));
            Assert.DoesNotContain(refreshedUpper, d => string.Equals(d.FilePath, lowerHomePath, StringComparison.Ordinal));

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var openTexts = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [upperCssPath] = upperCss,
                [lowerCssPath] = lowerCss,
            };

            StylesheetIdeContext upperCtx = await workspace.GetStylesheetContextAsync(upperDoc, openTexts, throwOnReadError: false, CancellationToken.None);
            StylesheetIdeContext lowerCtx = await workspace.GetStylesheetContextAsync(lowerDoc, openTexts, throwOnReadError: false, CancellationToken.None);

            Assert.True(upperCtx.PublicCatalog.TryGetClass("upperCard", out PublicClassCatalogEntry upperCardEntry));
            Assert.False(upperCtx.PublicCatalog.TryGetClass("lowerCard", out PublicClassCatalogEntry missingLowerEntry));
            Assert.True(lowerCtx.PublicCatalog.TryGetClass("lowerCard", out PublicClassCatalogEntry lowerCardEntry));
            Assert.False(lowerCtx.PublicCatalog.TryGetClass("upperCard", out PublicClassCatalogEntry missingUpperEntry));
            _ = (upperCardEntry, missingLowerEntry, lowerCardEntry, missingUpperEntry);
        }

        await VerifyOrderAsync(upperFirst: true);
        await VerifyOrderAsync(upperFirst: false);
    }

    [Fact]
    public async Task M49_DirectCompilationWorkspace_DifferentlyCasedOpenPeerAlias_ProjectedExactlyOnce()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m49-peer-alias-" + Guid.NewGuid().ToString("N"));
        try
        {
            string pagesDir = Path.Combine(tempDir, "Pages");
            Directory.CreateDirectory(pagesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M49App</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string activePath = Path.Combine(pagesDir, "Active.ravia");
            string diskPeerPath = Path.Combine(pagesDir, "Home.ravia");
            string openAliasPeerPath = Path.Combine(tempDir, "pages", "Home.ravia");

            const string activeMarkup = "<Box />\n";
            const string diskPeerMarkup = "@page \"/home\"\n<Box />\n@code { public string DiskMarker => \"from-disk\"; }\n";
            const string openAliasPeerMarkup = "@page \"/home\"\n<Box />\n@code { public string OpenMarker => \"from-open-alias\"; }\n";

            File.WriteAllText(activePath, activeMarkup);
            File.WriteAllText(diskPeerPath, diskPeerMarkup);

            ProjectDiscovery.Invalidate();
            bool isCaseInsensitiveFs = File.Exists(openAliasPeerPath);
            if (!isCaseInsensitiveFs)
            {
                return;
            }

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument activeDoc = store.Upsert(PositionMapper.FilePathToUri(activePath), 1, activeMarkup);

            var liveOpenTexts = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [activePath] = activeMarkup,
                [openAliasPeerPath] = openAliasPeerMarkup,
            };

            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(activeDoc, liveOpenTexts, CancellationToken.None);
            Assert.NotNull(snapshot);
            Assert.NotNull(snapshot!.PeerParsedDocuments);

            int homePeerDocCount = snapshot.PeerParsedDocuments!.Count(d =>
                string.Equals(d.ComponentName, "Home", StringComparison.Ordinal));
            Assert.Equal(1, homePeerDocCount);

            int homeProjectedTreeCount = snapshot.SemanticModel.Compilation.SyntaxTrees.Count(t =>
                t.FilePath.EndsWith("Home.ravia.ide.g.cs", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(1, homeProjectedTreeCount);

            SyntaxTree homeTree = Assert.Single(snapshot.SemanticModel.Compilation.SyntaxTrees, t =>
                t.FilePath.EndsWith("Home.ravia.ide.g.cs", StringComparison.OrdinalIgnoreCase));
            string homeProjectedCode = homeTree.ToString();
            Assert.Contains("from-open-alias", homeProjectedCode, StringComparison.Ordinal);
            Assert.DoesNotContain("from-disk", homeProjectedCode, StringComparison.Ordinal);

            // Also verify MsBuildRoslynWorkspace.CollectProjectPeerDocs does not duplicate the aliased open peer.
            DiscoveredProjectInfo info = ProjectDiscovery.DiscoverForFile(activePath);
            List<Ravia.Compiler.Parsing.RazorDocumentModel> msbuildPeers = MsBuildRoslynWorkspace.CollectProjectPeerDocs(
                loaded: null,
                activeDoc,
                activeDoc.Parsed,
                info,
                info.RootNamespace,
                liveOpenTexts);
            Assert.Equal(1, msbuildPeers.Count(d => string.Equals(d.ComponentName, "Home", StringComparison.Ordinal)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
