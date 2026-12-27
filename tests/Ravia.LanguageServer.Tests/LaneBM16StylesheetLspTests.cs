using System.IO.Pipes;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

/// <summary>
/// Wave <c>9E</c> Slice <c>B9e</c> (<c>M16g.2</c> — Styling Tooling, LSP &amp; Cross-File Rename)
/// blocking Must-Fail verification (<c>B9e-MF1</c>–<c>B9e-MF4</c>).
/// </summary>
public sealed class LaneBM16StylesheetLspTests
{
    private static readonly MetadataReference RaviaCoreRef =
        MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location);

    private static readonly MetadataReference RaviaControlsRef = BuildPrecompiledControlsStubReference();

    private static MetadataReference BuildPrecompiledControlsStubReference()
    {
        const string controlsSrc = """
            using Ravia;

            [assembly: RaviaStyleLibraryAlias("Ravia.Controls")]
            [assembly: RaviaStyleManifest("Ravia.Controls/Chip")]

            namespace Ravia.Controls;

            public enum ChipVariant { Filled, Outlined, Soft }

            [RaviaStyleTarget("Ravia.Controls/Chip")]
            public sealed class Chip : RaviaComponent
            {
                [Parameter] public ChipVariant Variant { get; set; }
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                [Parameter] public bool Unstyled { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        return CompileToMemoryReference("Ravia.Controls", controlsSrc);
    }

    private static MetadataReference BuildPrecompiledAcmeBinaryReference()
    {
        const string acmeSrc = """
            using Ravia;

            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Button")]
            [assembly: RaviaStyleManifest("Acme/Meter", parts: "fill")]

            namespace Acme.BinaryControls;

            [RaviaStyleTarget("Acme/Button")]
            public sealed class AcmeButton : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                [Parameter] public bool Unstyled { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }

            [RaviaStyleTarget("Acme/Meter")]
            [RaviaStylePart("fill")]
            public sealed class AcmeMeter : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        return CompileToMemoryReference("Ravia.M16.FixtureLib", acmeSrc);
    }

    private static MetadataReference CompileToMemoryReference(string assemblyName, string source)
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

        CSharpCompilation comp = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = comp.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(ms.ToArray());
    }

    [Fact]
    public async Task B9e_MF1_Completions_StylesheetThemeAndMarkup()
    {
        MetadataReference acmeRef = BuildPrecompiledAcmeBinaryReference();
        const string projDir = "/tmp/b9e-mf1-proj";
        string themePath = Path.Combine(projDir, "ravia.theme.css");
        string defaultCssPath = Path.Combine(projDir, "Styles", "Default.ravia.css");
        string glassCssPath = Path.Combine(projDir, "Styles", "Glass.ravia.css");
        string pagePath = Path.Combine(projDir, "Home.ravia");
        string customCsPath = Path.Combine(projDir, "MyPanel.cs");

        const string themeCss = """
            @theme {
                --color-brand: #3b82f6;
                --color-live-unsaved: #ec4899;
                --spacing-control: 10px;
                --radius-control: 8px;
                --font-size-body: 14px;
            }
            @theme dark {
                --color-brand: #60a5fa;
            }
            """;

        const string defaultCss = """
            .surface { padding: 8px; }
            Button { padding: 6px 12px; }
            Button.primary { background: var(--color-brand); }
            Acme/Button.compact { padding: 4px; }
            @scope editor { Button { padding: 4px 8px; } }
            """;

        const string glassCss = """
            @theme { --spacing-control: 12px; }
            .glass { @apply backdrop-glass-md shadow-inner; border-width: 1px; }
            .surface { @apply glass; }
            Button {
                
            }
            Button.primary { background: var(--color-brand); }
            Acme/Button { @apply ; }
            Acme/Button.compact { padding: 4px; }
            Acme/Meter {
                @part 
            }
            @scope editor { Button { padding: 4px 8px; } }
            """;

        const string customPanelCs = """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("App")]
            namespace DemoApp;
            [RaviaStyleTarget("App/MyPanel")]
            public sealed class MyPanel : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;

        var stylesheets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [defaultCssPath] = defaultCss,
            [glassCssPath] = glassCss,
        };
        var themes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [themePath] = themeCss,
        };
        var csFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [customCsPath] = customPanelCs,
        };

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, RaviaControlsRef, acmeRef],
            inMemoryCsFiles: csFiles,
            inMemoryStylesheetFiles: stylesheets,
            inMemoryThemeFiles: themes);

        var store = new DocumentStore();
        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 1, glassCss);

        // 1. Every direct property + alias from StylePropertySchema.Entries is offered inside Button { ... }
        int insideButtonOff = glassCss.IndexOf("Button {\n", StringComparison.Ordinal) + "Button {\n    ".Length;
        LspCompletionList propList = await CompletionHandler.HandleAsync(glassDoc, glassDoc.Positions.GetPosition(insideButtonOff), workspace, CancellationToken.None);
        HashSet<string> propLabels = propList.Items.Select(i => i.Label).ToHashSet(StringComparer.Ordinal);
        foreach (StylePropertySchemaEntry entry in StylePropertySchema.Entries)
        {
            if (entry.CanonicalName.StartsWith("@apply:", StringComparison.Ordinal)) continue;
            Assert.Contains(entry.CanonicalName, propLabels);
            if (entry.Alias is not null)
            {
                Assert.Contains(entry.Alias, propLabels);
            }
        }

        // 2. Kind-filtered var(--...) completions (spacing vs radius vs font-size vs color)
        string varProbeCss = """
            Button {
                padding: var(--);
                border-radius: var(--);
                font-size: var(--);
                background: var(--);
            }
            """;
        OpenDocument varDoc = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 2, varProbeCss);

        async Task<HashSet<string>> GetVarLabelsAfter(string snippet)
        {
            int idx = varProbeCss.IndexOf(snippet, StringComparison.Ordinal) + snippet.Length - 1;
            LspCompletionList list = await CompletionHandler.HandleAsync(varDoc, varDoc.Positions.GetPosition(idx), workspace, CancellationToken.None);
            return list.Items.Select(i => i.Label).ToHashSet(StringComparer.Ordinal);
        }

        HashSet<string> padVars = await GetVarLabelsAfter("padding: var(--)");
        Assert.Contains("--spacing-control", padVars);
        Assert.DoesNotContain("--color-brand", padVars);
        Assert.DoesNotContain("--radius-control", padVars);
        Assert.DoesNotContain("--font-size-body", padVars);

        HashSet<string> radVars = await GetVarLabelsAfter("border-radius: var(--)");
        Assert.Contains("--radius-control", radVars);
        Assert.DoesNotContain("--spacing-control", radVars);

        HashSet<string> fsVars = await GetVarLabelsAfter("font-size: var(--)");
        Assert.Contains("--font-size-body", fsVars);
        Assert.DoesNotContain("--spacing-control", fsVars);

        HashSet<string> bgVars = await GetVarLabelsAfter("background: var(--)");
        Assert.Contains("--color-brand", bgVars);
        Assert.Contains("--color-live-unsaved", bgVars);
        Assert.DoesNotContain("--spacing-control", bgVars);

        // 3. @part completions on Acme/Meter offer ONLY published 'fill'
        OpenDocument glassDocRestored = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 3, glassCss);
        int partOff = glassCss.IndexOf("@part ", StringComparison.Ordinal) + "@part ".Length;
        LspCompletionList partList = await CompletionHandler.HandleAsync(glassDocRestored, glassDocRestored.Positions.GetPosition(partOff), workspace, CancellationToken.None);
        Assert.Equal(["fill"], partList.Items.Select(i => i.Label).ToArray());

        // 4. @apply: disabled: allowed on Acme/Button, FORBIDDEN on built-in Button; local .glass offered in .surface but NOT inside .glass
        int acmeApplyOff = glassCss.IndexOf("Acme/Button { @apply ", StringComparison.Ordinal) + "Acme/Button { @apply ".Length;
        LspCompletionList acmeApplyList = await CompletionHandler.HandleAsync(glassDocRestored, glassDocRestored.Positions.GetPosition(acmeApplyOff), workspace, CancellationToken.None);
        Assert.Contains(acmeApplyList.Items, i => i.Label == "disabled:");
        Assert.Contains(acmeApplyList.Items, i => i.Label == "glass");

        string primApplyCss = ".glass { @apply  ; }\n.surface { @apply  ; }\nButton { @apply  ; }\n";
        OpenDocument primApplyDoc = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 4, primApplyCss);
        int btnApplyOff = primApplyCss.IndexOf("Button { @apply ", StringComparison.Ordinal) + "Button { @apply ".Length;
        LspCompletionList btnApplyList = await CompletionHandler.HandleAsync(primApplyDoc, primApplyDoc.Positions.GetPosition(btnApplyOff), workspace, CancellationToken.None);
        Assert.DoesNotContain(btnApplyList.Items, i => i.Label == "disabled:");
        Assert.Contains(btnApplyList.Items, i => i.Label == "glass");

        int selfGlassApplyOff = primApplyCss.IndexOf(".glass { @apply ", StringComparison.Ordinal) + ".glass { @apply ".Length;
        LspCompletionList selfGlassList = await CompletionHandler.HandleAsync(primApplyDoc, primApplyDoc.Positions.GetPosition(selfGlassApplyOff), workspace, CancellationToken.None);
        Assert.DoesNotContain(selfGlassList.Items, i => i.Label == "glass");
        Assert.Contains(selfGlassList.Items, i => i.Label == "surface");

        // 5. ravia.theme.css completions (@theme dark offers ONLY --color-*)
        string themeCursorCss = "@theme dark {\n    --\n}\n";
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCursorCss);
        int darkOff = themeCursorCss.IndexOf("--", StringComparison.Ordinal) + 2;
        LspCompletionList darkList = await CompletionHandler.HandleAsync(themeDoc, themeDoc.Positions.GetPosition(darkOff), workspace, CancellationToken.None);
        Assert.Contains(darkList.Items, i => i.Label.StartsWith("--color-", StringComparison.Ordinal));
        Assert.DoesNotContain(darkList.Items, i => i.Label.StartsWith("--spacing-", StringComparison.Ordinal));
        Assert.DoesNotContain(darkList.Items, i => i.Label.StartsWith("--radius-", StringComparison.Ordinal));
        Assert.DoesNotContain(darkList.Items, i => i.Label.StartsWith("--font-size-", StringComparison.Ordinal));

        // 6. .ravia completions: public .surface, live unsaved --color-live-unsaved, Variant/StyleVariant, <StyleScope Name>, custom StyleVariant/Unstyled
        store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 5, glassCss);
        store.Upsert(PositionMapper.FilePathToUri(themePath), 2, themeCss);
        string markup = """
            @using DemoApp
            @using Ravia.Controls
            @using Acme.BinaryControls
            <StyleScope Name="">
                <Box Class="sur ">
                    <Button Variant="" />
                    <AcmeButton StyleVariant="" />
                    <Chip Variant="ChipVariant." />
                    <Chip Variant="Chi" />
                    <MyPanel  />
                </Box>
            </StyleScope>
            """;
        OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, markup);

        // <Chip Variant="ChipVariant." /> offers C# enum members Outlined/Filled/Soft (not M16 style variants!)
        int chipEnumOff = markup.IndexOf("<Chip Variant=\"ChipVariant.", StringComparison.Ordinal) + "<Chip Variant=\"ChipVariant.".Length;
        LspCompletionList chipEnumList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(chipEnumOff), workspace, CancellationToken.None);
        HashSet<string> chipEnumLabels = chipEnumList.Items.Select(i => i.Label).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Outlined", chipEnumLabels);
        Assert.Contains("Filled", chipEnumLabels);
        Assert.Contains("Soft", chipEnumLabels);

        // <Chip Variant="Chi|" /> offers C# symbol ChipVariant via CompleteCSharpSymbolsAsync (never empty or M16 variants!)
        int chipPrefixOff = markup.IndexOf("<Chip Variant=\"Chi\"", StringComparison.Ordinal) + "<Chip Variant=\"Chi".Length;
        LspCompletionList chipPrefixList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(chipPrefixOff), workspace, CancellationToken.None);
        Assert.Contains(chipPrefixList.Items, i => i.Label == "ChipVariant");

        // Public class & live unsaved theme color inside Class="..."
        int classOff = markup.IndexOf("Class=\"sur", StringComparison.Ordinal) + "Class=\"sur".Length;
        LspCompletionList clsList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(classOff), workspace, CancellationToken.None);
        Assert.Contains(clsList.Items, i => i.Label == "surface");

        int classSpaceOff = markup.IndexOf("Class=\"sur ", StringComparison.Ordinal) + "Class=\"sur ".Length;
        LspCompletionList themeColorList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(classSpaceOff), workspace, CancellationToken.None);
        Assert.Contains(themeColorList.Items, i => i.Label == "bg-live-unsaved");

        // Variant="" on <Button> -> primary (NOT compact!)
        int btnVarOff = markup.IndexOf("<Button Variant=\"", StringComparison.Ordinal) + "<Button Variant=\"".Length;
        LspCompletionList btnVarList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(btnVarOff), workspace, CancellationToken.None);
        Assert.Contains(btnVarList.Items, i => i.Label == "primary");
        Assert.DoesNotContain(btnVarList.Items, i => i.Label == "compact");

        // StyleVariant="" on <AcmeButton> -> compact (NOT primary!)
        int acmeVarOff = markup.IndexOf("<AcmeButton StyleVariant=\"", StringComparison.Ordinal) + "<AcmeButton StyleVariant=\"".Length;
        LspCompletionList acmeVarList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(acmeVarOff), workspace, CancellationToken.None);
        Assert.Contains(acmeVarList.Items, i => i.Label == "compact");
        Assert.DoesNotContain(acmeVarList.Items, i => i.Label == "primary");

        // <StyleScope Name=""> -> editor
        int scopeOff = markup.IndexOf("<StyleScope Name=\"", StringComparison.Ordinal) + "<StyleScope Name=\"".Length;
        LspCompletionList scopeList = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(scopeOff), workspace, CancellationToken.None);
        Assert.Contains(scopeList.Items, i => i.Label == "editor");

        // <MyPanel  /> offers StyleVariant and Unstyled
        int panelAttrOff = markup.IndexOf("<MyPanel ", StringComparison.Ordinal) + "<MyPanel ".Length;
        LspCompletionList panelAttrs = await CompletionHandler.HandleAsync(pageDoc, pageDoc.Positions.GetPosition(panelAttrOff), workspace, CancellationToken.None);
        Assert.Contains(panelAttrs.Items, i => i.Label == "StyleVariant");
        Assert.Contains(panelAttrs.Items, i => i.Label == "Unstyled");
    }

    [Fact]
    public async Task B9e_MF2_DiagnosticsQuickFixesOpenCssGuardsAndPeerRefresh()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-b9e-mf2-" + Guid.NewGuid().ToString("N"));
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
            string defaultPath = Path.Combine(stylesDir, "Default.ravia.css");
            string glassPath = Path.Combine(stylesDir, "Glass.ravia.css");
            string panelCsPath = Path.Combine(tempDir, "MyPanel.cs");
            string pagePath = Path.Combine(tempDir, "Home.ravia");

            File.WriteAllText(themePath, "@theme { --color-brand: #3b82f6; --spacing-control: 8px; }\n");
            File.WriteAllText(defaultPath, """
                .surface { padding: 8px; }
                Button.primary { background: var(--color-brand); }
                Ravia.Controls/Chip.compact { padding: 4px; }
                @scope editor { Button { padding: 4px; } }
                """);
            File.WriteAllText(glassPath, """
                .surface { padding: 10px; }
                Button.primary { background: var(--color-brand); }
                Ravia.Controls/Chip.compact { padding: 2px; }
                @scope editor { Button { padding: 2px; } }
                """);
            File.WriteAllText(panelCsPath, """
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("DemoApp")]
                namespace DemoApp;
                [RaviaStyleTarget("DemoApp/MyPanel")]
                public sealed class MyPanel : RaviaComponent
                {
                    [Parameter] public bool Unstyled { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                public sealed class StyleVariantOnlyPanel : RaviaComponent
                {
                    [Parameter] public StyleVariantId StyleVariant { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }

                public sealed class VariantAsStylePanel : RaviaComponent
                {
                    [Parameter] public StyleVariantId Variant { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
                """);
            const string cleanPage = """
                @using Ravia.Controls
                <StyleScope Name="editor">
                    <Box Class="surface rounded-xl bg-brand">
                        <Button Variant="primary">Save</Button>
                        <Chip Variant="ChipVariant.Outlined" StyleVariant="compact" />
                        <MyPanel Unstyled="true" />
                        <StyleVariantOnlyPanel Variant="compact" />
                        <VariantAsStylePanel StyleVariant="compact" />
                    </Box>
                </StyleScope>
                """;
            File.WriteAllText(pagePath, cleanPage);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, RaviaControlsRef]);
            var store = new DocumentStore();
            string pageUri = PositionMapper.FilePathToUri(pagePath);
            string glassUri = PositionMapper.FilePathToUri(glassPath);
            string themeUri = PositionMapper.FilePathToUri(themePath);

            // 1. Clean .ravia markup has ZERO false RAV010, CS0029, or CS0117 errors.
            OpenDocument pageDoc = store.Upsert(pageUri, 1, cleanPage);
            List<LspDiagnostic> cleanDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(pageDoc, workspace, CancellationToken.None);
            Assert.DoesNotContain(cleanDiags, d => d.Code is "RAV010" or "CS0029" or "CS0117" or "RAV096" or "RAV098");

            // 2. Open CSS/theme tabs survive RefreshMetadata and SemanticTokensHandler cleanly.
            OpenDocument glassDoc = store.Upsert(glassUri, 1, File.ReadAllText(glassPath));
            OpenDocument themeDoc = store.Upsert(themeUri, 1, File.ReadAllText(themePath));
            List<OpenDocument> refreshed = store.RefreshMetadata(glassPath);
            Assert.NotEmpty(refreshed);
            SemanticTokensResult cssTokens = await SemanticTokensHandler.HandleAsync(glassDoc, workspace, CancellationToken.None);
            SemanticTokensResult themeTokens = await SemanticTokensHandler.HandleAsync(themeDoc, workspace, CancellationToken.None);
            Assert.Empty(cssTokens.Data);
            Assert.Empty(themeTokens.Data);

            // 3. Stylesheet diagnostics (RAV090/RAV091/RAV092/RAV097) & Theme CSS diagnostics (RAV034/RAV092)
            OpenDocument badGlass = store.Upsert(glassUri, 2, ".a { @apply b; }\n.b { @apply a; }\nButton { bogus-prop: 10px; padding: var(--spacing-missing); broken-syntax }\n");
            List<LspDiagnostic> badCssDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badGlass, workspace, CancellationToken.None);
            Assert.Contains(badCssDiags, d => d.Code == "RAV090");
            Assert.Contains(badCssDiags, d => d.Code == "RAV091");
            Assert.Contains(badCssDiags, d => d.Code == "RAV092");
            Assert.Contains(badCssDiags, d => d.Code == "RAV097");

            OpenDocument badTheme = store.Upsert(themeUri, 2, "@theme { --spacing-a: var(--spacing-b); --spacing-b: var(--spacing-a); }\n");
            List<LspDiagnostic> badThemeDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badTheme, workspace, CancellationToken.None);
            Assert.Contains(badThemeDiags, d => d.Code is "RAV034" or "RAV092");

            // Unsaved empty ravia.theme.css buffer MUST NOT fall back to stale on-disk CustomTheme!
            workspace.AttachOpenDocumentProvider(() => store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase));
            store.Upsert(themeUri, 3, string.Empty);
            store.Upsert(glassUri, 3, File.ReadAllText(glassPath));
            List<LspDiagnostic> emptyThemePageDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(pageDoc, workspace, CancellationToken.None);
            Assert.Contains(emptyThemePageDiags, d => d.Code == "RAV010" && d.Message.Contains("bg-brand", StringComparison.Ordinal));

            // Restore clean theme/glass and verify RAV096 + RAV098 + quote-preserving quick fixes!
            store.Upsert(themeUri, 4, File.ReadAllText(themePath));
            store.Upsert(glassUri, 4, File.ReadAllText(glassPath));
            const string typoPage = """
                <StyleScope Name="editr">
                    <Button Variant="primry" />
                    <Button Variant="primary" Unstyled="true" />
                </StyleScope>
                """;
            OpenDocument typoDoc = store.Upsert(pageUri, 2, typoPage);
            List<LspDiagnostic> typoDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(typoDoc, workspace, CancellationToken.None);
            LspDiagnostic varTypo = Assert.Single(typoDiags, d => d.Code == "RAV096" && d.Message.Contains("primary", StringComparison.Ordinal));
            LspDiagnostic scopeTypo = Assert.Single(typoDiags, d => d.Code == "RAV096" && d.Message.Contains("editor", StringComparison.Ordinal));
            Assert.Contains(typoDiags, d => d.Code == "RAV098");

            // Quote-preserving quick fixes on RAV096 (and synthetic RAV095/RAV091/RAV094).
            List<LspCodeAction> varFixes = CodeActionHandler.Handle(typoDoc, new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = pageUri },
                Range = varTypo.Range,
                Context = new CodeActionContext { Diagnostics = [varTypo, scopeTypo] },
            });
            Assert.Equal(2, varFixes.Count);
            string appliedText = typoPage;
            foreach (LspCodeAction act in varFixes)
            {
                LspTextEdit edit = Assert.Single(act.Edit!.Changes[pageUri]);
                int s = typoDoc.Positions.GetOffset(edit.Range.Start);
                int e = typoDoc.Positions.GetOffset(edit.Range.End);
                string snippet = typoPage.Substring(s, e - s);
                if (snippet.Contains("primry", StringComparison.Ordinal))
                {
                    Assert.Contains("primary", edit.NewText, StringComparison.Ordinal);
                    Assert.Equal(snippet.Replace("primry", "primary", StringComparison.Ordinal), edit.NewText);
                }
                else
                {
                    Assert.Equal(snippet.Replace("editr", "editor", StringComparison.Ordinal), edit.NewText);
                }
            }

            _ = appliedText;
            Assert.Equal("Variant=\"primary\"", CodeActionHandler.FormatStyleQuickFixReplacement("Variant=\"primry\"", "primary"));
            Assert.Equal("\"primary\"", CodeActionHandler.FormatStyleQuickFixReplacement("\"primry\"", "primary"));
            Assert.Equal("@part fill", CodeActionHandler.FormatStyleQuickFixReplacement("@part fil", "fill"));
            Assert.Equal("var(--spacing-control)", CodeActionHandler.FormatStyleQuickFixReplacement("var(--spacing-cntrol)", "--spacing-control"));

            // 4. Full JSON-RPC RaviaLspServer peer diagnostic refresh on didChange of Styles/Glass.ravia.css
            using var c2sServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var c2sClient = new AnonymousPipeClientStream(PipeDirection.In, c2sServer.ClientSafePipeHandle);
            using var s2cServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var s2cClient = new AnonymousPipeClientStream(PipeDirection.In, s2cServer.ClientSafePipeHandle);

            using var serverWs = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, RaviaControlsRef]);
            using var clientTransport = new LspTransport(s2cClient, c2sServer);
            Task<int> serverTask = Task.Run(() => Ravia.LanguageServer.Program.RunAsync(c2sClient, s2cServer, workspace: serverWs, enableMsBuild: false));

            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = pageUri, languageId = "ravia", version = 1, text = cleanPage } },
            });
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = glassUri, languageId = "css", version = 1, text = File.ReadAllText(glassPath) } },
            });
            // Remove .surface from Glass.ravia.css via didChange -> Home.ravia must immediately get RAV096!
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didChange",
                @params = new
                {
                    textDocument = new { uri = glassUri, version = 2 },
                    contentChanges = new[] { new { text = "Button.primary { background: var(--color-brand); }\n@scope editor { Button { padding: 2px; } }\n" } },
                },
            });
            // Wait briefly for peer diagnostic publish, then close Glass -> Home.ravia reverts to disk (0 RAV096).
            bool sawPeerRav096 = false;
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!sawPeerRav096 && !cts.IsCancellationRequested)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                if (msg is null) break;
                if (msg.Method == "textDocument/publishDiagnostics" && msg.Params.HasValue)
                {
                    PublishDiagnosticsParams? pub = JsonSerializer.Deserialize<PublishDiagnosticsParams>(msg.Params.Value.GetRawText(), LspJson.Options);
                    if (pub is not null && string.Equals(pub.Uri, pageUri, StringComparison.Ordinal) &&
                        pub.Diagnostics.Any(d => d.Code == "RAV096" && d.Message.Contains("surface", StringComparison.Ordinal)))
                    {
                        sawPeerRav096 = true;
                    }
                }
            }

            Assert.True(sawPeerRav096, "Expected peer .ravia diagnostics to refresh with RAV096 when Styles/Glass.ravia.css dropped .surface via didChange.");

            // Close Glass.ravia.css -> Home.ravia reverts to disk state (0 RAV096 for .surface)!
            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", method = "textDocument/didClose", @params = new { textDocument = new { uri = glassUri } } });
            bool sawRevertedAfterClose = false;
            while (!sawRevertedAfterClose && !cts.IsCancellationRequested)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                if (msg is null) break;
                if (msg.Method == "textDocument/publishDiagnostics" && msg.Params.HasValue)
                {
                    PublishDiagnosticsParams? pub = JsonSerializer.Deserialize<PublishDiagnosticsParams>(msg.Params.Value.GetRawText(), LspJson.Options);
                    if (pub is not null && string.Equals(pub.Uri, pageUri, StringComparison.Ordinal) &&
                        !pub.Diagnostics.Any(d => d.Code == "RAV096" && d.Message.Contains("surface", StringComparison.Ordinal)))
                    {
                        sawRevertedAfterClose = true;
                    }
                }
            }

            Assert.True(sawRevertedAfterClose, "Expected Home.ravia diagnostics to revert cleanly after didClose on Styles/Glass.ravia.css.");

            // Delete .surface on disk and send workspace/didChangeWatchedFiles -> peer Home.ravia picks up RAV096!
            File.WriteAllText(glassPath, "Button.primary { background: var(--color-brand); }\n@scope editor { Button { padding: 2px; } }\n");
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                method = "workspace/didChangeWatchedFiles",
                @params = new { changes = new[] { new { uri = glassUri, type = 2 } } },
            });
            bool sawWatchedRav096 = false;
            while (!sawWatchedRav096 && !cts.IsCancellationRequested)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                if (msg is null) break;
                if (msg.Method == "textDocument/publishDiagnostics" && msg.Params.HasValue)
                {
                    PublishDiagnosticsParams? pub = JsonSerializer.Deserialize<PublishDiagnosticsParams>(msg.Params.Value.GetRawText(), LspJson.Options);
                    if (pub is not null && string.Equals(pub.Uri, pageUri, StringComparison.Ordinal) &&
                        pub.Diagnostics.Any(d => d.Code == "RAV096" && d.Message.Contains("surface", StringComparison.Ordinal)))
                    {
                        sawWatchedRav096 = true;
                    }
                }
            }

            Assert.True(sawWatchedRav096, "Expected peer .ravia diagnostics to refresh on workspace/didChangeWatchedFiles for Styles/Glass.ravia.css.");

            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", id = 2, method = "shutdown" });
            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", method = "exit" });
            Assert.Equal(0, await serverTask);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task B9e_MF3_HoverAndMultiLocationDefinition_SourceAndBinaryFixture()
    {
        MetadataReference binaryAcmeRef = BuildPrecompiledAcmeBinaryReference();
        const string projDir = "/tmp/B9eMf3Proj";
        string themePath = Path.Combine(projDir, "ravia.theme.css");
        string defaultCssPath = Path.Combine(projDir, "Styles", "Default.ravia.css");
        string glassCssPath = Path.Combine(projDir, "Styles", "Glass.ravia.css");
        string sourceMeterPath = Path.Combine(projDir, "SourceMeter.cs");
        string pagePath = Path.Combine(projDir, "Home.ravia");

        const string themeCss = "@theme {\n    --spacing-control: 10px;\n    --color-brand: #3b82f6;\n}\n";
        const string defaultCss = """
            .surface { padding: 8px; }
            Button.primary { background: var(--color-brand); }
            @scope editor { Button { padding: 4px; } }
            """;
        const string glassCss = """
            @theme { --spacing-control: 12px; }
            .glass { border-width: 1px; }
            .surface { @apply glass; gap: var(--spacing-control); }
            Button.primary { background: var(--color-brand); }
            LocalLib/SourceMeter { @part fill { background: var(--color-brand); } }
            Acme/Meter { @part fill { background: var(--color-brand); } }
            @scope editor { Button { padding: 6px; } }
            """;
        const string sourceMeterCs = """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("LocalLib")]
            namespace DemoApp;
            [RaviaStyleTarget("LocalLib/SourceMeter")]
            [RaviaStylePart("fill")]
            public sealed class SourceMeter : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """;
        const string pageRavia = """
            <StyleScope Name="editor">
                <Box Class="surface bg-brand/50">
                    <Button Variant="primary">Go</Button>
                </Box>
            </StyleScope>
            @code {
                private DesignSystemId _sys = DesignSystems.Glass;
                private StyleClassId _cls = RaviaStyleClasses.Surface;
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, binaryAcmeRef],
            inMemoryCsFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [sourceMeterPath] = sourceMeterCs },
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
                [glassCssPath] = glassCss,
            },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 1, glassCss);
        OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageRavia);

        // 1. var(--spacing-control) -> both ravia.theme.css & Glass.ravia.css @theme declarations
        int varOff = glassCss.IndexOf("var(--spacing-control)", StringComparison.Ordinal) + 6;
        List<LspLocation> varDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, glassDoc.Positions.GetPosition(varOff), workspace, CancellationToken.None);
        Assert.Contains(varDefs, l => l.Uri.EndsWith("ravia.theme.css", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(varDefs, l => l.Uri.EndsWith("Glass.ravia.css", StringComparison.OrdinalIgnoreCase));

        // 2. @apply glass -> .glass block
        int applyOff = glassCss.IndexOf("@apply glass", StringComparison.Ordinal) + "@apply ".Length + 2;
        List<LspLocation> helperDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, glassDoc.Positions.GetPosition(applyOff), workspace, CancellationToken.None);
        Assert.Single(helperDefs);
        Assert.Equal(glassDoc.Uri, helperDefs[0].Uri);

        // 3. Source-available LocalLib/SourceMeter & @part fill -> SourceMeter.cs!
        int srcTargetOff = glassCss.IndexOf("LocalLib/SourceMeter", StringComparison.Ordinal) + 10;
        List<LspLocation> srcTargetDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, glassDoc.Positions.GetPosition(srcTargetOff), workspace, CancellationToken.None);
        Assert.Contains(srcTargetDefs, l => l.Uri.EndsWith("SourceMeter.cs", StringComparison.OrdinalIgnoreCase));

        int srcPartOff = glassCss.IndexOf("LocalLib/SourceMeter { @part fill", StringComparison.Ordinal) + "LocalLib/SourceMeter { @part ".Length + 1;
        List<LspLocation> srcPartDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, glassDoc.Positions.GetPosition(srcPartOff), workspace, CancellationToken.None);
        Assert.Contains(srcPartDefs, l => l.Uri.EndsWith("SourceMeter.cs", StringComparison.OrdinalIgnoreCase));

        // 4. Binary-only precompiled Ravia.M16.FixtureLib.dll (Acme/Meter @part fill):
        //    rich Hover metadata, RAV095 on unknown part, and clean empty [] on definition (zero crash!)
        int binTargetOff = glassCss.IndexOf("Acme/Meter", StringComparison.Ordinal) + 5;
        LspHover? binHover = await NavigationAndHoverHandler.HandleHoverAsync(glassDoc, glassDoc.Positions.GetPosition(binTargetOff), workspace, CancellationToken.None);
        Assert.NotNull(binHover);
        Assert.Contains("Ravia.M16.FixtureLib", binHover!.Contents.Value, StringComparison.Ordinal);
        Assert.Contains("fill", binHover.Contents.Value, StringComparison.Ordinal);

        List<LspLocation> binTargetDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(glassDoc, glassDoc.Positions.GetPosition(binTargetOff), workspace, CancellationToken.None);
        Assert.Empty(binTargetDefs);

        OpenDocument badBinPartDoc = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 2, "Acme/Meter { @part track { padding: 2px; } }\n");
        List<LspDiagnostic> binPartDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(badBinPartDoc, workspace, CancellationToken.None);
        Assert.Contains(binPartDiags, d => d.Code == "RAV095");
        store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 3, glassCss);

        // 5. Multi-location .ravia Class="surface", hover on bg-brand/50 preserving /opacity, Variant="primary", <StyleScope Name="editor"> -> BOTH Default.ravia.css & Glass.ravia.css
        int clsOff = pageRavia.IndexOf("Class=\"surface", StringComparison.Ordinal) + "Class=\"".Length + 2;
        List<LspLocation> clsDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, pageDoc.Positions.GetPosition(clsOff), workspace, CancellationToken.None);
        Assert.Equal(2, clsDefs.Count);

        int opacityHoverOff = pageRavia.IndexOf("bg-brand/50", StringComparison.Ordinal) + 3;
        LspHover? opacityHover = await NavigationAndHoverHandler.HandleHoverAsync(pageDoc, pageDoc.Positions.GetPosition(opacityHoverOff), workspace, CancellationToken.None);
        Assert.NotNull(opacityHover);
        Assert.Contains("bg-brand/50", opacityHover!.Contents.Value, StringComparison.Ordinal);

        int variantOff = pageRavia.IndexOf("Variant=\"primary\"", StringComparison.Ordinal) + "Variant=\"".Length + 2;
        List<LspLocation> varMarkupDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, pageDoc.Positions.GetPosition(variantOff), workspace, CancellationToken.None);
        Assert.Equal(2, varMarkupDefs.Count);

        int scopeOff = pageRavia.IndexOf("Name=\"editor\"", StringComparison.Ordinal) + "Name=\"".Length + 2;
        List<LspLocation> scopeDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, pageDoc.Positions.GetPosition(scopeOff), workspace, CancellationToken.None);
        Assert.Equal(2, scopeDefs.Count);

        // 6. Generated C# symbols (DesignSystems.Glass & RaviaStyleClasses.Surface) -> .ravia.css!
        int dsOff = pageRavia.IndexOf("DesignSystems.Glass", StringComparison.Ordinal) + "DesignSystems.".Length + 1;
        List<LspLocation> dsDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, pageDoc.Positions.GetPosition(dsOff), workspace, CancellationToken.None);
        Assert.Contains(dsDefs, l => l.Uri.EndsWith("Glass.ravia.css", StringComparison.OrdinalIgnoreCase));

        int scOff = pageRavia.IndexOf("RaviaStyleClasses.Surface", StringComparison.Ordinal) + "RaviaStyleClasses.".Length + 1;
        List<LspLocation> scDefs = await NavigationAndHoverHandler.HandleDefinitionsAsync(pageDoc, pageDoc.Positions.GetPosition(scOff), workspace, CancellationToken.None);
        Assert.Equal(2, scDefs.Count);
    }

    [Fact]
    public async Task B9e_MF4_PrepareRenameAndCrossFileRename_JsonRpcAndGuards()
    {
        MetadataReference binaryAcmeRef = BuildPrecompiledAcmeBinaryReference();
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-b9e-mf4-" + Guid.NewGuid().ToString("N"));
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
            string defaultPath = Path.Combine(stylesDir, "Default.ravia.css");
            string glassPath = Path.Combine(stylesDir, "Glass.ravia.css");
            string pagePath = Path.Combine(tempDir, "Home.ravia");

            const string themeCss = """
                @theme {
                    --color-brand: #3b82f6;
                    --spacing-control: 10px;
                }
                @theme dark {
                    --color-brand: #60a5fa;
                }
                """;
            const string defaultCss = """
                .surface { padding: 8px; }
                Button.primary { background: var(--color-brand); padding: var(--spacing-control); }
                Box.primary { padding: 4px; }
                @scope editor { Button { padding: 4px; } }
                """;
            const string glassCss = """
                @theme { --spacing-control: 12px; }
                .glassOnly { border-width: 1px; }
                .glassCard { padding: 6px; }
                .surface { @apply glassOnly bg-brand md:hover:text-brand/80; }
                Button.primary { background: var(--color-brand); gap: var(--spacing-control); }
                Acme/Meter { @part fill { background: var(--color-brand); } }
                @scope editor { Button { padding: 6px; } }
                """;
            const string pageRavia = """
                @using Ravia.Controls
                <StyleScope Name="editor">
                    <Box Class="surface glassCard bg-brand text-brand border-brand ring-brand shadow-brand from-brand via-brand to-brand shadow-inner-brand ring-glow-brand shimmer-brand md:hover:bg-brand/80 @(true ? "bg-brand" : "")">
                        <Button Variant="primary">Go</Button>
                        <Box Variant="primary" />
                        <Chip Variant="ChipVariant.Outlined" />
                    </Box>
                </StyleScope>
                """;

            File.WriteAllText(themePath, themeCss);
            File.WriteAllText(defaultPath, defaultCss);
            File.WriteAllText(glassPath, glassCss);
            File.WriteAllText(pagePath, pageRavia);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, RaviaControlsRef, binaryAcmeRef]);
            var store = new DocumentStore();
            string themeUri = PositionMapper.FilePathToUri(themePath);
            string defaultUri = PositionMapper.FilePathToUri(defaultPath);
            string glassUri = PositionMapper.FilePathToUri(glassPath);
            string pageUri = PositionMapper.FilePathToUri(pagePath);

            OpenDocument themeDoc = store.Upsert(themeUri, 1, themeCss);
            OpenDocument defaultDoc = store.Upsert(defaultUri, 1, defaultCss);
            OpenDocument glassDoc = store.Upsert(glassUri, 1, glassCss);
            OpenDocument pageDoc = store.Upsert(pageUri, 1, pageRavia);
            Dictionary<string, string> openMap = new(StringComparer.OrdinalIgnoreCase)
            {
                [themePath] = themeCss,
                [defaultPath] = defaultCss,
                [glassPath] = glassCss,
                [pagePath] = pageRavia,
            };

            // 1. Private single-file .glassOnly renames ONLY in Glass.ravia.css
            int privOff = glassCss.IndexOf(".glassOnly", StringComparison.Ordinal) + 2;
            PrepareRenameResult? privPrep = await StylesheetRenameHandler.HandlePrepareRenameAsync(glassDoc, glassDoc.Positions.GetPosition(privOff), workspace, CancellationToken.None);
            Assert.NotNull(privPrep);
            Assert.Equal("glassOnly", privPrep!.Placeholder);

            LspWorkspaceEdit privEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(privOff), NewName = "frostedHelper" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Single(privEdit.Changes);
            Assert.True(privEdit.Changes.ContainsKey(glassUri));
            Assert.Equal(2, privEdit.Changes[glassUri].Count); // selector + @apply

            // 2. Cross-file public .surface renames across Default.ravia.css, Glass.ravia.css, AND Home.ravia
            int pubOff = glassCss.IndexOf(".surface", StringComparison.Ordinal) + 2;
            LspWorkspaceEdit pubEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(pubOff), NewName = "cardSurface" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(3, pubEdit.Changes.Count);
            Assert.True(pubEdit.Changes.ContainsKey(defaultUri));
            Assert.True(pubEdit.Changes.ContainsKey(glassUri));
            Assert.True(pubEdit.Changes.ContainsKey(pageUri));

            // 3. --color-brand renames across theme + stylesheets + ALL 11 Tailwind color prefixes (preserving md:hover: & /80, skipping @(...))
            int brandOff = themeCss.IndexOf("--color-brand", StringComparison.Ordinal) + 3;
            LspWorkspaceEdit colorEdit = await StylesheetRenameHandler.HandleRenameAsync(
                themeDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeUri }, Position = themeDoc.Positions.GetPosition(brandOff), NewName = "--color-cobalt" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(4, colorEdit.Changes.Count);
            Assert.Equal(2, colorEdit.Changes[themeUri].Count); // @theme + @theme dark
            List<string> markupNewTexts = colorEdit.Changes[pageUri].Select(e => e.NewText).ToList();
            string[] expectedEleven =
            [
                "bg-cobalt", "text-cobalt", "border-cobalt", "ring-cobalt", "shadow-cobalt",
                "from-cobalt", "via-cobalt", "to-cobalt", "shadow-inner-cobalt", "ring-glow-cobalt", "shimmer-cobalt",
                "md:hover:bg-cobalt/80",
            ];
            foreach (string exp in expectedEleven)
            {
                Assert.Contains(exp, markupNewTexts);
            }

            Assert.Equal(12, markupNewTexts.Count); // 11 prefixes + stacked md:hover:/80; @(true ? "bg-brand" : "") untouched!

            // 3b. Non-color @theme token (--spacing-control) renames across theme + stylesheets ONLY (0 .ravia edits).
            int spacingOff = themeCss.IndexOf("--spacing-control", StringComparison.Ordinal) + 3;
            LspWorkspaceEdit spacingEdit = await StylesheetRenameHandler.HandleRenameAsync(
                themeDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeUri }, Position = themeDoc.Positions.GetPosition(spacingOff), NewName = "--spacing-ctrl" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(3, spacingEdit.Changes.Count);
            Assert.True(spacingEdit.Changes.ContainsKey(themeUri));
            Assert.True(spacingEdit.Changes.ContainsKey(defaultUri));
            Assert.True(spacingEdit.Changes.ContainsKey(glassUri));
            Assert.False(spacingEdit.Changes.ContainsKey(pageUri));

            // 3c. Incomplete `.glassCard` (declared only in Glass.ravia.css but referenced in Home.ravia) renames across both!
            int incompleteClsOff = glassCss.IndexOf(".glassCard", StringComparison.Ordinal) + 2;
            LspWorkspaceEdit incompleteClsEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(incompleteClsOff), NewName = "frostedCard" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(2, incompleteClsEdit.Changes.Count);
            Assert.True(incompleteClsEdit.Changes.ContainsKey(glassUri));
            Assert.True(incompleteClsEdit.Changes.ContainsKey(pageUri));

            // 4. Target-scoped Button.primary renames Button.primary + <Button Variant="primary"> ONLY (never Box.primary or Chip!)
            int btnVarOff = defaultCss.IndexOf("Button.primary", StringComparison.Ordinal) + "Button.".Length + 2;
            LspWorkspaceEdit varEdit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultUri }, Position = defaultDoc.Positions.GetPosition(btnVarOff), NewName = "cta" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Single(varEdit.Changes[defaultUri]); // Button.primary only, NOT Box.primary!
            Assert.Single(varEdit.Changes[glassUri]);
            Assert.Single(varEdit.Changes[pageUri]); // <Button Variant="primary"> only, NOT <Box Variant="primary"> or <Chip>!

            // 5. @scope editor renames across Default.ravia.css, Glass.ravia.css, AND <StyleScope Name="editor">
            int scopeOff = glassCss.IndexOf("@scope editor", StringComparison.Ordinal) + "@scope ".Length + 1;
            LspWorkspaceEdit scopeEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(scopeOff), NewName = "workspace" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(3, scopeEdit.Changes.Count);
            Assert.True(scopeEdit.Changes.ContainsKey(defaultUri));
            Assert.True(scopeEdit.Changes.ContainsKey(glassUri));
            Assert.True(scopeEdit.Changes.ContainsKey(pageUri));

            // 6. Rebuild-only (@part fill, Acme/Meter) -> prepareRename = null, rename throws -32602; colliding/invalid name -> -32602!
            int partOff = glassCss.IndexOf("@part fill", StringComparison.Ordinal) + "@part ".Length + 1;
            Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(glassDoc, glassDoc.Positions.GetPosition(partOff), workspace, CancellationToken.None));
            LspRequestException partEx = await Assert.ThrowsAsync<LspRequestException>(() =>
                StylesheetRenameHandler.HandleRenameAsync(
                    glassDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(partOff), NewName = "bar" },
                    workspace,
                    openMap,
                    CancellationToken.None));
            Assert.Equal(-32602, partEx.ErrorCode);

            // Colliding class name (.surface already exists) -> -32602
            LspRequestException colEx = await Assert.ThrowsAsync<LspRequestException>(() =>
                StylesheetRenameHandler.HandleRenameAsync(
                    glassDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUri }, Position = glassDoc.Positions.GetPosition(privOff), NewName = "surface" },
                    workspace,
                    openMap,
                    CancellationToken.None));
            Assert.Equal(-32602, colEx.ErrorCode);

            // Prefix-mismatched token rename (--color-brand -> --spacing-brand) -> -32602
            LspRequestException prefixEx = await Assert.ThrowsAsync<LspRequestException>(() =>
                StylesheetRenameHandler.HandleRenameAsync(
                    themeDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeUri }, Position = themeDoc.Positions.GetPosition(brandOff), NewName = "--spacing-brand" },
                    workspace,
                    openMap,
                    CancellationToken.None));
            Assert.Equal(-32602, prefixEx.ErrorCode);

            // 7. Full JSON-RPC RaviaLspServer returns exact -32602 error on rebuild-only rename!
            using var c2sServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var c2sClient = new AnonymousPipeClientStream(PipeDirection.In, c2sServer.ClientSafePipeHandle);
            using var s2cServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var s2cClient = new AnonymousPipeClientStream(PipeDirection.In, s2cServer.ClientSafePipeHandle);

            using var srvWs = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, RaviaControlsRef, binaryAcmeRef]);
            using var clientTransport = new LspTransport(s2cClient, c2sServer);
            Task<int> srvTask = Task.Run(() => Ravia.LanguageServer.Program.RunAsync(c2sClient, s2cServer, workspace: srvWs, enableMsBuild: false));

            LspPosition partPos = glassDoc.Positions.GetPosition(partOff);
            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = glassUri, languageId = "css", version = 1, text = glassCss } },
            });
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                id = 10,
                method = "textDocument/prepareRename",
                @params = new { textDocument = new { uri = glassUri }, position = new { line = partPos.Line, character = partPos.Character } },
            });
            await SendJsonAsync(c2sServer, new
            {
                jsonrpc = "2.0",
                id = 11,
                method = "textDocument/rename",
                @params = new { textDocument = new { uri = glassUri }, position = new { line = partPos.Line, character = partPos.Character }, newName = "bar" },
            });

            bool sawRenameCap = false;
            bool sawNullPrepare = false;
            bool gotPrepareResponse = false;
            int? renameErrCode = null;
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!cts.IsCancellationRequested && (!sawRenameCap || !gotPrepareResponse || !renameErrCode.HasValue))
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                if (msg is null) break;
                if (msg.Id is { ValueKind: JsonValueKind.Number } idEl)
                {
                    int idVal = idEl.GetInt32();
                    if (idVal == 1 && msg.Result is JsonElement initRes)
                    {
                        sawRenameCap = initRes.GetRawText().Contains("prepareProvider", StringComparison.Ordinal);
                    }
                    else if (idVal == 10)
                    {
                        gotPrepareResponse = true;
                        sawNullPrepare = msg.Error is null && (msg.Result is null || (msg.Result is JsonElement je && je.ValueKind == JsonValueKind.Null));
                    }
                    else if (idVal == 11)
                    {
                        renameErrCode = msg.Error?.Code;
                    }
                }
            }

            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", id = 12, method = "shutdown" });
            await SendJsonAsync(c2sServer, new { jsonrpc = "2.0", method = "exit" });

            Assert.True(sawRenameCap, "Expected initialize capabilities to advertise renameProvider.prepareProvider=true.");
            Assert.True(sawNullPrepare, "Expected prepareRename on rebuild-only @part to return null.");
            Assert.Equal(-32602, renameErrCode);
            Assert.Equal(0, await srvTask);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task B9e_Round1_RenameSafety_CssTriggeredComponentMetadata_Comments_AndProjectIsolation()
    {
        MetadataReference binaryAcmeRef = BuildPrecompiledAcmeBinaryReference();
        string tempDirA = Path.Combine(Path.GetTempPath(), "ravia-b9e-r1a-" + Guid.NewGuid().ToString("N"));
        string tempDirB = Path.Combine(Path.GetTempPath(), "ravia-b9e-r1b-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDirA = Path.Combine(tempDirA, "Styles");
            Directory.CreateDirectory(stylesDirA);
            Directory.CreateDirectory(tempDirB);
            File.WriteAllText(Path.Combine(tempDirA, "ProjA.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><RootNamespace>ProjA</RootNamespace></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(tempDirB, "ProjB.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><RootNamespace>ProjB</RootNamespace></PropertyGroup></Project>");

            string glassPathA = Path.Combine(stylesDirA, "Glass.ravia.css");
            string pagePathA = Path.Combine(tempDirA, "Home.ravia");
            string cardsCsPathA = Path.Combine(tempDirA, "Cards.cs");
            string otherPagePathB = Path.Combine(tempDirB, "Other.ravia");

            const string cardsCs = """
                using Ravia;
                [assembly: RaviaStyleLibraryAlias("ProjA")]
                namespace ProjA
                {
                    [RaviaStyleTarget("ProjA/Card")]
                    public sealed class DemoCard : RaviaComponent
                    {
                        public override void Render(scoped ref FrameBuilder b) { }
                    }
                }
                namespace OtherNs
                {
                    public sealed class Card : RaviaComponent
                    {
                        [Parameter] public string? StyleVariant { get; set; }
                        public override void Render(scoped ref FrameBuilder b) { }
                    }
                }
                """;
            const string glassCss = """
                .primary { padding: 8px; }
                .combo { @apply /* keep comment */ primary; }
                /* leading .dot */ Button.primary /* trailing .dot */ { padding: 6px; }
                Acme/Button.compact { padding: 4px; }
                ProjA/Card.compact { padding: 5px; }
                Ravia.Controls/Chip.compact { padding: 3px; }
                """;
            const string pageA = """
                @using Ravia.Controls
                @using Acme.BinaryControls
                @using ProjA
                @* <Button Variant="primary" /> *@
                <!-- <Button Variant="primary" /> -->
                <Box Class="primary">
                    <Text>@codeName</Text>
                    <Button Variant="primary" />
                    <AcmeButton StyleVariant="compact" />
                    <DemoCard StyleVariant="compact" />
                    <OtherNs.Card StyleVariant="compact" />
                    <Chip Variant="compact" StyleVariant="compact" />
                    <Ravia.Controls.Chip Variant="compact" StyleVariant="compact" />
                </Box>
                @code {
                    private string codeName = "ok";
                    private char closeBraceChar = '}';
                    private string verbatimWinPath = @"C:\dir\";
                }
                <Button Variant="primary" />
                """;
            const string pageB = """
                <Box Class="primary">
                    <Button Variant="primary" />
                </Box>
                """;

            File.WriteAllText(cardsCsPathA, cardsCs);
            File.WriteAllText(glassPathA, glassCss);
            File.WriteAllText(pagePathA, pageA);
            File.WriteAllText(otherPagePathB, pageB);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, RaviaControlsRef, binaryAcmeRef]);
            var store = new DocumentStore();
            string glassUriA = PositionMapper.FilePathToUri(glassPathA);
            string pageUriA = PositionMapper.FilePathToUri(pagePathA);
            string pageUriB = PositionMapper.FilePathToUri(otherPagePathB);
            OpenDocument glassDocA = store.Upsert(glassUriA, 1, glassCss);
            store.Upsert(pageUriA, 1, pageA);
            store.Upsert(pageUriB, 1, pageB);

            IReadOnlyDictionary<string, string> openMap = store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase);

            // 1. Renaming `.primary` class must NEVER corrupt `Button.primary`, must skip `@apply /* comment */`, and must NEVER leak into Project B!
            int clsPrimaryOff = glassCss.IndexOf(".primary", StringComparison.Ordinal) + 2;
            LspWorkspaceEdit clsEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDocA,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUriA }, Position = glassDocA.Positions.GetPosition(clsPrimaryOff), NewName = "accentBox" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Equal(2, clsEdit.Changes[glassUriA].Count); // `.primary` + `@apply /* keep comment */ primary` ONLY (NOT Button.primary!)
            Assert.Single(clsEdit.Changes[pageUriA]);
            Assert.False(clsEdit.Changes.ContainsKey(pageUriB), "Cross-file rename leaked edits into unrelated open Project B!");

            // 2. `.ravia.css`-triggered `Ravia.Controls/Chip.compact` rename skips `Chip.Variant` (both simple & qualified) and renames ONLY `StyleVariant`!
            int chipCompactOff = glassCss.IndexOf("Chip.compact", StringComparison.Ordinal) + "Chip.".Length + 2;
            LspWorkspaceEdit chipVarEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDocA,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUriA }, Position = glassDocA.Positions.GetPosition(chipCompactOff), NewName = "dense" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Single(chipVarEdit.Changes[glassUriA]);
            Assert.Equal(2, chipVarEdit.Changes[pageUriA].Count); // ONLY the two StyleVariant="compact" attrs, NEVER Variant="compact"!
            foreach (LspTextEdit e in chipVarEdit.Changes[pageUriA])
            {
                int start = new PositionMapper(pageA).GetOffset(e.Range.Start);
                string before = pageA.Substring(Math.Max(0, start - 15), Math.Min(15, start));
                Assert.Contains("StyleVariant=", before, StringComparison.Ordinal);
            }

            // 3. `.ravia.css`-triggered `Acme/Button.compact` rename matches `<AcmeButton StyleVariant="compact" />` whose C# name differs from manifest target!
            int acmeCompactOff = glassCss.IndexOf("Acme/Button.compact", StringComparison.Ordinal) + "Acme/Button.".Length + 2;
            LspWorkspaceEdit acmeVarEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDocA,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUriA }, Position = glassDocA.Positions.GetPosition(acmeCompactOff), NewName = "mini" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Single(acmeVarEdit.Changes[glassUriA]);
            Assert.Single(acmeVarEdit.Changes[pageUriA]);

            // 3b. Unstyled `<OtherNs.Card StyleVariant="compact" />` MUST remain untouched when renaming `ProjA/Card.compact`!
            int cardCompactOff = glassCss.IndexOf("ProjA/Card.compact", StringComparison.Ordinal) + "ProjA/Card.".Length + 2;
            LspWorkspaceEdit cardVarEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDocA,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUriA }, Position = glassDocA.Positions.GetPosition(cardCompactOff), NewName = "dense" },
                workspace,
                openMap,
                CancellationToken.None);
            Assert.Single(cardVarEdit.Changes[glassUriA]);
            LspTextEdit cardPageEdit = Assert.Single(cardVarEdit.Changes[pageUriA]); // ONLY `<DemoCard StyleVariant="compact" />`, NEVER `<OtherNs.Card>`!
            int cardEditStart = new PositionMapper(pageA).GetOffset(cardPageEdit.Range.Start);
            string beforeCardEdit = pageA.Substring(Math.Max(0, cardEditStart - 30), Math.Min(30, cardEditStart));
            Assert.Contains("<DemoCard", beforeCardEdit, StringComparison.Ordinal);

            // 4. `/* leading .dot */ Button.primary /* trailing .dot */` + `@* *@` / `<!-- -->` comments + `@codeName` + char `'}'` & verbatim `@"C:\dir\"` inside `@code { ... }`!
            int btnPrimOff = glassCss.IndexOf("Button.primary", StringComparison.Ordinal) + "Button.".Length + 2;
            LspWorkspaceEdit btnVarEdit = await StylesheetRenameHandler.HandleRenameAsync(
                glassDocA,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = glassUriA }, Position = glassDocA.Positions.GetPosition(btnPrimOff), NewName = "cta" },
                workspace,
                openMap,
                CancellationToken.None);
            LspTextEdit cssBtnEdit = Assert.Single(btnVarEdit.Changes[glassUriA]);
            int cssStart = glassDocA.Positions.GetOffset(cssBtnEdit.Range.Start);
            int cssEnd = glassDocA.Positions.GetOffset(cssBtnEdit.Range.End);
            Assert.Equal("primary", glassCss.Substring(cssStart, cssEnd - cssStart));
            Assert.Equal(2, btnVarEdit.Changes[pageUriA].Count); // Both live `<Button Variant="primary" />` (before & after @code), skipping @* *@ and <!-- -->!
            Assert.False(btnVarEdit.Changes.ContainsKey(pageUriB));
        }
        finally
        {
            if (Directory.Exists(tempDirA)) Directory.Delete(tempDirA, recursive: true);
            if (Directory.Exists(tempDirB)) Directory.Delete(tempDirB, recursive: true);
        }
    }

    private static async Task SendJsonAsync(Stream stream, object payload)
    {
        byte[] json = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, LspJson.Options));
        byte[] header = System.Text.Encoding.ASCII.GetBytes($"Content-Length: {json.Length}\r\n\r\n");
        await stream.WriteAsync(header).ConfigureAwait(false);
        await stream.WriteAsync(json).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }
}
