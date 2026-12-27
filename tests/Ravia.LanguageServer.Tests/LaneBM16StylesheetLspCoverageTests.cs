using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

/// <summary>
/// Targeted behavioral tests exercising Wave <c>9E</c> (<c>B9e</c>) LSP stylesheet/theme completions,
/// hover documentation, and markup-initiated cross-file rename across <c>.ravia.css</c>,
/// <c>ravia.theme.css</c>, and <c>.ravia</c>.
/// </summary>
public sealed class LaneBM16StylesheetLspCoverageTests
{
    private static readonly MetadataReference RaviaCoreRef =
        MetadataReference.CreateFromFile(typeof(Ravia.RaviaComponent).Assembly.Location);

    private static readonly MetadataReference AcmeBinaryRef = BuildAcmeReference();

    private const string ThemeCss = """
        @theme {
            --color-brand: #2563EB;
            --color-content: #18181B;
            --spacing-control: 8px;
            --spacing-toolbar: var(--spacing-control);
            --radius-control: 8px;
            --font-size-body: 14px;
        }
        @theme dark {
            --color-brand: #60A5FA;
            --color-content: #F4F4F5;
        }
        """;

    private const string DefaultCss = """
        .surface { border-width: 1px; border-radius: var(--radius-control); }
        Button { padding: 8px 16px; text-color: var(--color-content); }
        Button.primary { background: var(--color-brand); }
        Acme/Meter { width: 120px; @part fill { background: var(--color-brand); } }
        @scope editor { Button { padding: 6px 12px; } }
        """;

    private const string GlassCss = """
        @theme {
            --spacing-control: 10px;
            --radius-control: 12px;
        }
        .glass { @apply backdrop-glass-md shadow-inner; border-width: 1px; }
        .surface { @apply glass; border-radius: var(--radius-control); }
        Button {
            @apply glass px-4 py-2;
            flex-direction: row;
            align-items: center;
            justify-content: space-between;
            font-weight: bold;
            gap: var(--spacing-control);
            text-color: var(--color-content);
        }
        Button.primary { background: var(--color-brand); }
        Acme/Meter { width: 120px; @part fill { background: var(--color-brand); } }
        @scope editor { Button { padding: 4px 8px; } }
        """;

    private const string HomeRavia = """
        @using Acme.BinaryControls
        <StyleScope Name="editor">
            <Box Class="surface rounded-xl bg-brand/50">
                <Button Variant="primary" Class="px-5">Save</Button>
                <AcmeButton StyleVariant="compact" />
            </Box>
        </StyleScope>
        """;

    private static LspPosition PosOf(string text, int offset) => new PositionMapper(text).GetPosition(offset);

    [Fact]
    public async Task StylesheetAndTheme_TopLevelSelectorsAliasVariantsPropertyValuesAndThemeCompletions()
    {
        string root = "/virtual/b9e-cov-comp";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");

        string probeTopLevel = "Bu";
        string probeAlias = "Acme/";
        string probeVariant = "Button.";
        string probeCss = """
            .localHelper { padding: 4px; }
            Button {
                flex-direction: ;
                align-items: ;
                justify-content: ;
                font-weight: ;
                width: ;
                background: ;
                gap: var(--);
                border-radius: var(--);
                font-size: var(--);
            }
            @theme {
                --;
                --spacing-alias: var(--);
            }
            """;

        string probeTheme = """
            @theme {
                --color-brand: #2563EB;
                --spacing-control: 8px;
                --;
                --spacing-alias: var(--);
            }
            @theme dark {
                --;
            }
            """;

        var store = new DocumentStore();
        var workspace = new DirectCompilationWorkspace(
            extraReferences: [AcmeBinaryRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultPath] = DefaultCss,
                [glassPath] = probeCss,
            },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [themePath] = probeTheme,
            });

        OpenDocument topLevelDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(root, "Styles", "TopLevel.ravia.css")), 1, probeTopLevel);
        OpenDocument aliasDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(root, "Styles", "Alias.ravia.css")), 1, probeAlias);
        OpenDocument variantDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(root, "Styles", "Variant.ravia.css")), 1, probeVariant);
        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassPath), 1, probeCss);
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, probeTheme);

        // Top-level selector ("Bu" -> Button)
        IReadOnlyList<LspCompletionItem> topLevel = (await CompletionHandler.HandleAsync(
            topLevelDoc, PosOf(probeTopLevel, probeTopLevel.Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(topLevel, c => c.Label == "Button");

        // Alias member ("Acme/" -> Acme/Meter, Acme/Button)
        IReadOnlyList<LspCompletionItem> aliasMembers = (await CompletionHandler.HandleAsync(
            aliasDoc, PosOf(probeAlias, probeAlias.Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(aliasMembers, c => c.Label.Contains("Meter", StringComparison.Ordinal));

        // Target variant ("Button." -> primary from Default.ravia.css)
        IReadOnlyList<LspCompletionItem> variants = (await CompletionHandler.HandleAsync(
            variantDoc, PosOf(probeVariant, probeVariant.Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(variants, c => c.Label == "primary");

        // Property values across enums, dimensions, and paint
        IReadOnlyList<LspCompletionItem> flexDir = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("flex-direction: ", StringComparison.Ordinal) + "flex-direction: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(flexDir, c => c.Label == "row");
        Assert.Contains(flexDir, c => c.Label == "column");

        IReadOnlyList<LspCompletionItem> alignItems = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("align-items: ", StringComparison.Ordinal) + "align-items: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(alignItems, c => c.Label == "center");

        IReadOnlyList<LspCompletionItem> justify = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("justify-content: ", StringComparison.Ordinal) + "justify-content: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(justify, c => c.Label == "space-between");

        IReadOnlyList<LspCompletionItem> fontWeight = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("font-weight: ", StringComparison.Ordinal) + "font-weight: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(fontWeight, c => c.Label == "bold" || c.Label == "700");

        IReadOnlyList<LspCompletionItem> widthVals = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("width: ", StringComparison.Ordinal) + "width: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(widthVals, c => c.Label == "auto");

        IReadOnlyList<LspCompletionItem> bgVals = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("background: ", StringComparison.Ordinal) + "background: ".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(bgVals, c => c.Label.Contains("var(--color-brand)", StringComparison.Ordinal));

        // var(--) token completions for spacing / radius / font-size
        IReadOnlyList<LspCompletionItem> gapVars = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, probeCss.IndexOf("gap: var(--", StringComparison.Ordinal) + "gap: var(--".Length), workspace, CancellationToken.None)).Items;
        Assert.Contains(gapVars, c => c.Label == "--spacing-control");

        // @theme block property & value completions inside .ravia.css and ravia.theme.css
        int cssThemePropIdx = probeCss.IndexOf("@theme {\n    --", StringComparison.Ordinal) + "@theme {\n    --".Length;
        IReadOnlyList<LspCompletionItem> cssThemeProps = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, cssThemePropIdx), workspace, CancellationToken.None)).Items;
        Assert.NotEmpty(cssThemeProps);

        int cssThemeValIdx = probeCss.IndexOf("--spacing-alias: var(--", StringComparison.Ordinal) + "--spacing-alias: var(--".Length;
        IReadOnlyList<LspCompletionItem> cssThemeVals = (await CompletionHandler.HandleAsync(
            glassDoc, PosOf(probeCss, cssThemeValIdx), workspace, CancellationToken.None)).Items;
        Assert.Contains(cssThemeVals, c => c.Label == "--spacing-control");

        int rootThemePropIdx = probeTheme.IndexOf("--spacing-control: 8px;\n    --", StringComparison.Ordinal) + "--spacing-control: 8px;\n    --".Length;
        IReadOnlyList<LspCompletionItem> rootThemeProps = (await CompletionHandler.HandleAsync(
            themeDoc, PosOf(probeTheme, rootThemePropIdx), workspace, CancellationToken.None)).Items;
        Assert.NotEmpty(rootThemeProps);

        int darkThemePropIdx = probeTheme.IndexOf("@theme dark {\n    --", StringComparison.Ordinal) + "@theme dark {\n    --".Length;
        IReadOnlyList<LspCompletionItem> darkThemeProps = (await CompletionHandler.HandleAsync(
            themeDoc, PosOf(probeTheme, darkThemePropIdx), workspace, CancellationToken.None)).Items;
        Assert.DoesNotContain(darkThemeProps, c => c.Label.StartsWith("--spacing-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StylesheetThemeAndMarkup_HoverCoversPropertiesTokensApplySelectorsAndAttributes()
    {
        string root = "/virtual/b9e-cov-hover";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        string homePath = Path.Combine(root, "Home.ravia");

        var store = new DocumentStore();
        var workspace = new DirectCompilationWorkspace(
            extraReferences: [AcmeBinaryRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultPath] = DefaultCss,
                [glassPath] = GlassCss,
            },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [themePath] = ThemeCss,
            });

        OpenDocument glassDoc = store.Upsert(PositionMapper.FilePathToUri(glassPath), 1, GlassCss);
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, ThemeCss);
        OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, HomeRavia);

        LspHover? propHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("flex-direction", StringComparison.Ordinal) + 3), workspace, CancellationToken.None);
        Assert.NotNull(propHover);
        Assert.Contains("flex-direction", propHover!.Contents.Value, StringComparison.Ordinal);

        LspHover? spacingVarHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("--spacing-control)", StringComparison.Ordinal) + 4), workspace, CancellationToken.None);
        Assert.NotNull(spacingVarHover);
        Assert.Contains("10px", spacingVarHover!.Contents.Value, StringComparison.Ordinal);

        LspHover? colorVarHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("--color-brand)", StringComparison.Ordinal) + 4), workspace, CancellationToken.None);
        Assert.NotNull(colorVarHover);
        Assert.Contains("--color-brand", colorVarHover!.Contents.Value, StringComparison.Ordinal);

        LspHover? applyUtilHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("px-4", StringComparison.Ordinal) + 1), workspace, CancellationToken.None);
        Assert.NotNull(applyUtilHover);

        LspHover? applyHelperHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("@apply glass", StringComparison.Ordinal) + 9), workspace, CancellationToken.None);
        Assert.NotNull(applyHelperHover);

        LspHover? variantHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("Button.primary", StringComparison.Ordinal) + 10), workspace, CancellationToken.None);
        Assert.NotNull(variantHover);

        LspHover? partHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("@part fill", StringComparison.Ordinal) + 7), workspace, CancellationToken.None);
        Assert.NotNull(partHover);

        LspHover? scopeHover = await NavigationAndHoverHandler.HandleHoverAsync(
            glassDoc, PosOf(GlassCss, GlassCss.IndexOf("@scope editor", StringComparison.Ordinal) + 9), workspace, CancellationToken.None);
        Assert.NotNull(scopeHover);

        // ravia.theme.css hovers: color and non-color tokens
        LspHover? themeColorHover = await NavigationAndHoverHandler.HandleHoverAsync(
            themeDoc, PosOf(ThemeCss, ThemeCss.IndexOf("--color-brand", StringComparison.Ordinal) + 4), workspace, CancellationToken.None);
        Assert.NotNull(themeColorHover);
        Assert.Contains("#2563EB", themeColorHover!.Contents.Value, StringComparison.OrdinalIgnoreCase);

        LspHover? themeSpacingHover = await NavigationAndHoverHandler.HandleHoverAsync(
            themeDoc, PosOf(ThemeCss, ThemeCss.IndexOf("--spacing-control", StringComparison.Ordinal) + 4), workspace, CancellationToken.None);
        Assert.NotNull(themeSpacingHover);
        Assert.Contains("8px", themeSpacingHover!.Contents.Value, StringComparison.Ordinal);

        // .ravia markup M16 hovers: Class="surface", Variant="primary", <StyleScope Name="editor">
        LspHover? markupClassHover = await NavigationAndHoverHandler.HandleHoverAsync(
            homeDoc, PosOf(HomeRavia, HomeRavia.IndexOf("surface", StringComparison.Ordinal) + 2), workspace, CancellationToken.None);
        Assert.NotNull(markupClassHover);
        Assert.Contains(".surface", markupClassHover!.Contents.Value, StringComparison.Ordinal);

        LspHover? markupVariantHover = await NavigationAndHoverHandler.HandleHoverAsync(
            homeDoc, PosOf(HomeRavia, HomeRavia.IndexOf("Variant=\"primary\"", StringComparison.Ordinal) + 11), workspace, CancellationToken.None);
        Assert.NotNull(markupVariantHover);

        LspHover? markupScopeHover = await NavigationAndHoverHandler.HandleHoverAsync(
            homeDoc, PosOf(HomeRavia, HomeRavia.IndexOf("Name=\"editor\"", StringComparison.Ordinal) + 8), workspace, CancellationToken.None);
        Assert.NotNull(markupScopeHover);
    }

    [Fact]
    public async Task MarkupInitiated_PrepareRenameAndRename_AcrossClassVariantScopeAndColorToken()
    {
        string root = "/virtual/b9e-cov-rename";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string glassPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        string homePath = Path.Combine(root, "Home.ravia");

        var store = new DocumentStore();
        var workspace = new DirectCompilationWorkspace(
            extraReferences: [AcmeBinaryRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultPath] = DefaultCss,
                [glassPath] = GlassCss,
            },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [themePath] = ThemeCss,
            });

        OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, HomeRavia);
        _ = store.Upsert(PositionMapper.FilePathToUri(defaultPath), 1, DefaultCss);
        _ = store.Upsert(PositionMapper.FilePathToUri(glassPath), 1, GlassCss);
        _ = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, ThemeCss);

        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [homePath] = HomeRavia,
            [defaultPath] = DefaultCss,
            [glassPath] = GlassCss,
            [themePath] = ThemeCss,
        };

        // 1. Rename public class from Home.ravia Class="surface ..."
        LspPosition surfacePos = PosOf(HomeRavia, HomeRavia.IndexOf("surface", StringComparison.Ordinal) + 2);
        PrepareRenameResult? prepSurface = await StylesheetRenameHandler.HandlePrepareRenameAsync(homeDoc, surfacePos, workspace, CancellationToken.None);
        Assert.NotNull(prepSurface);
        Assert.Equal("surface", prepSurface!.Placeholder);

        LspWorkspaceEdit editSurface = await StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = surfacePos, NewName = "panelSurface" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.NotNull(editSurface.Changes);
        Assert.True(editSurface.Changes!.Count >= 3);

        // 2. Rename Variant="primary" from Home.ravia
        LspPosition variantPos = PosOf(HomeRavia, HomeRavia.IndexOf("Variant=\"primary\"", StringComparison.Ordinal) + 11);
        PrepareRenameResult? prepVariant = await StylesheetRenameHandler.HandlePrepareRenameAsync(homeDoc, variantPos, workspace, CancellationToken.None);
        Assert.NotNull(prepVariant);
        Assert.Equal("primary", prepVariant!.Placeholder);

        LspWorkspaceEdit editVariant = await StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = variantPos, NewName = "cta" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.NotNull(editVariant.Changes);
        Assert.True(editVariant.Changes!.Count >= 3);

        // 3. Rename <StyleScope Name="editor"> from Home.ravia
        LspPosition scopePos = PosOf(HomeRavia, HomeRavia.IndexOf("Name=\"editor\"", StringComparison.Ordinal) + 8);
        PrepareRenameResult? prepScope = await StylesheetRenameHandler.HandlePrepareRenameAsync(homeDoc, scopePos, workspace, CancellationToken.None);
        Assert.NotNull(prepScope);
        Assert.Equal("editor", prepScope!.Placeholder);

        LspWorkspaceEdit editScope = await StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = scopePos, NewName = "studio" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.NotNull(editScope.Changes);
        Assert.True(editScope.Changes!.Count >= 3);

        // 4. Rename custom theme color from Home.ravia bg-brand/50 (reject built-in collision, accept custom name)
        LspPosition colorPos = PosOf(HomeRavia, HomeRavia.IndexOf("bg-brand/50", StringComparison.Ordinal) + 4);
        PrepareRenameResult? prepColor = await StylesheetRenameHandler.HandlePrepareRenameAsync(homeDoc, colorPos, workspace, CancellationToken.None);
        Assert.NotNull(prepColor);

        await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = colorPos, NewName = "--color-accent" },
            workspace,
            openDocs,
            CancellationToken.None));

        LspWorkspaceEdit editColor = await StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = colorPos, NewName = "--color-brand-primary" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.NotNull(editColor.Changes);
        Assert.True(editColor.Changes!.Count >= 4);
    }

    private static MetadataReference BuildAcmeReference()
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

        var compilation = CSharpCompilation.Create(
            "Ravia.M16.FixtureLib",
            [CSharpSyntaxTree.ParseText(acmeSrc, new CSharpParseOptions(LanguageVersion.Preview))],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var result = compilation.Emit(ms);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        ms.Position = 0;
        return MetadataReference.CreateFromStream(ms);
    }
}
