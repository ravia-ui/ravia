using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

/// <summary>
/// Regression tests for Wave <c>9E</c> Cluster 2 rename fixes (<c>H3</c>, <c>H4</c>, <c>H5</c>,
/// <c>M7</c>, <c>M8</c>, <c>M9</c>).
/// </summary>
public sealed class LaneBM16ReviewCluster2RenameTests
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
    public async Task H3_Rename_IgnoresNestedProjectWithUnsavedBuffer_AndExplicitlyExcludedPage()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-scope-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            string nestedDir = Path.Combine(tempDir, "NestedApp");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(nestedDir);

            File.WriteAllText(Path.Combine(tempDir, "OuterApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>OuterApp</RootNamespace>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Excluded.ravia" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(nestedDir, "NestedApp.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string glassCssPath = Path.Combine(stylesDir, "Glass.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");
            string nestedPagePath = Path.Combine(nestedDir, "NestedPage.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string glassCss = ".surface { padding: 12px; }\n";
            const string homeMarkup = "<Box Class=\"surface\" />\n";
            const string excludedMarkup = "<Box Class=\"surface\" />\n";
            const string nestedDiskMarkup = "<Box Class=\"surface\" />\n";
            const string nestedUnsavedMarkup = "<Box Class=\"surface px-2\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(glassCssPath, glassCss);
            File.WriteAllText(homePath, homeMarkup);
            File.WriteAllText(excludedPath, excludedMarkup);
            File.WriteAllText(nestedPagePath, nestedDiskMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);

            var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
                [nestedPagePath] = nestedUnsavedMarkup,
                [excludedPath] = excludedMarkup,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panelSurface" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(glassCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(nestedPagePath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H3_Rename_RejectsWhenIncludedProjectFileIsUnreadable()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-unreadable-" + Guid.NewGuid().ToString("N"));
        string lockedPath = Path.Combine(tempDir, "Locked.ravia");
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(lockedPath, "<Box Class=\"surface\" />\n");

            File.SetUnixFileMode(lockedPath, UnixFileMode.None);

            // Guard against environments running as root where chmod 000 is still readable.
            bool isActuallyUnreadable;
            try
            {
                _ = File.ReadAllText(lockedPath);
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

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "cardSurface" },
                workspace,
                openDocs,
                CancellationToken.None));
        }
        finally
        {
            if (!OperatingSystem.IsWindows() && File.Exists(lockedPath))
            {
                File.SetUnixFileMode(lockedPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H4_VariantRename_ResolvesPerPageNamespaceAndSkipsNonStyleVariant()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.Controls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        MetadataReference betaRef = CompileToMemoryReference("Beta.Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Beta")]
            [assembly: RaviaStyleManifest("Beta/Meter")]
            namespace Beta.Controls;
            [RaviaStyleTarget("Beta/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        MetadataReference chipRef = CompileToMemoryReference("Chip.Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Chips")]
            [assembly: RaviaStyleManifest("Chips/Chip")]
            namespace Chip.Controls;
            public enum ChipKind { compact, wide }
            [RaviaStyleTarget("Chips/Chip")]
            public sealed class Chip : RaviaComponent
            {
                [Parameter] public ChipKind Variant { get; set; }
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string root = "/virtual/h4-ns-proj";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pageAcmePath = Path.Combine(root, "PageAcme.ravia");
        string pageBetaPath = Path.Combine(root, "PageBeta.ravia");
        string pageAmbigPath = Path.Combine(root, "PageAmbig.ravia");

        const string defaultCss = """
            Acme/Meter.compact { padding: 4px; }
            Beta/Meter.compact { padding: 6px; }
            Chips/Chip.compact { padding: 2px; }
            """;
        const string pageAcme = """
            @using Acme.Controls
            @using Chip.Controls
            <Meter StyleVariant="compact" />
            <Chip Variant="compact" />
            """;
        const string pageBeta = """
            @using Beta.Controls
            <Meter StyleVariant="compact" />
            """;
        const string pageAmbig = """
            @using Acme.Controls
            @using Beta.Controls
            <Meter StyleVariant="compact" />
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, acmeRef, betaRef, chipRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            });

        var store = new DocumentStore();
        OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [defaultCssPath] = defaultCss,
            [pageAcmePath] = pageAcme,
            [pageBetaPath] = pageBeta,
            [pageAmbigPath] = pageAmbig,
        };

        // Rename Acme/Meter.compact -> dense
        int acmeCompactOff = defaultCss.IndexOf("Acme/Meter.compact", StringComparison.Ordinal) + "Acme/Meter.".Length + 2;
        LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
            defaultDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = PosOf(defaultCss, acmeCompactOff), NewName = "dense" },
            workspace,
            openDocs,
            CancellationToken.None);

        string updatedCss = ApplyEdits(defaultCss, edit.Changes[PositionMapper.FilePathToUri(defaultCssPath)]);
        Assert.Contains("Acme/Meter.dense", updatedCss, StringComparison.Ordinal);
        Assert.Contains("Beta/Meter.compact", updatedCss, StringComparison.Ordinal);

        string updatedAcmePage = ApplyEdits(pageAcme, edit.Changes[PositionMapper.FilePathToUri(pageAcmePath)]);
        Assert.Contains("<Meter StyleVariant=\"dense\" />", updatedAcmePage, StringComparison.Ordinal);
        Assert.Contains("<Chip Variant=\"compact\" />", updatedAcmePage, StringComparison.Ordinal);

        Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(pageBetaPath)));
        Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(pageAmbigPath)));

        // Also rename Chips/Chip.compact -> slim: <Chip Variant="compact" /> (non-style parameter!) MUST remain untouched!
        int chipCompactOff = defaultCss.IndexOf("Chips/Chip.compact", StringComparison.Ordinal) + "Chips/Chip.".Length + 2;
        LspWorkspaceEdit chipEdit = await StylesheetRenameHandler.HandleRenameAsync(
            defaultDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = PosOf(defaultCss, chipCompactOff), NewName = "slim" },
            workspace,
            openDocs,
            CancellationToken.None);

        Assert.False(chipEdit.Changes.ContainsKey(PositionMapper.FilePathToUri(pageAcmePath)));
    }

    [Fact]
    public async Task H5_ColorRename_RespectsUtilityPrecedence_AndRejectsSemanticCollisions()
    {
        string root = "/virtual/h5-color-prec";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string homePath = Path.Combine(root, "Home.ravia");

        const string themeCss = """
            @theme {
                --color-brand: #3b82f6;
                --color-inner-brand: #1d4ed8;
                --color-sm: #ef4444;
            }
            """;
        const string defaultCss = """
            .box { @apply shadow-inner-brand text-sm bg-inner-brand hover:text-brand; }
            """;
        const string homeMarkup = """
            <Box Class="shadow-inner-brand text-sm bg-inner-brand text-brand" />
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultCssPath] = defaultCss },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeMarkup);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [themePath] = themeCss,
            [defaultCssPath] = defaultCss,
            [homePath] = homeMarkup,
        };

        // 1. Renaming --color-inner-brand -> --color-outer-brand MUST NOT touch shadow-inner-brand (which binds to shadow-inner- + brand)!
        int innerOff = themeCss.IndexOf("--color-inner-brand", StringComparison.Ordinal) + 10;
        LspWorkspaceEdit innerEdit = await StylesheetRenameHandler.HandleRenameAsync(
            themeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeDoc.Uri }, Position = PosOf(themeCss, innerOff), NewName = "--color-outer-brand" },
            workspace,
            openDocs,
            CancellationToken.None);

        string updatedCss = ApplyEdits(defaultCss, innerEdit.Changes[PositionMapper.FilePathToUri(defaultCssPath)]);
        Assert.Contains("shadow-inner-brand", updatedCss, StringComparison.Ordinal);
        Assert.Contains("bg-outer-brand", updatedCss, StringComparison.Ordinal);

        string updatedMarkup = ApplyEdits(homeMarkup, innerEdit.Changes[PositionMapper.FilePathToUri(homePath)]);
        Assert.Contains("shadow-inner-brand", updatedMarkup, StringComparison.Ordinal);
        Assert.Contains("bg-outer-brand", updatedMarkup, StringComparison.Ordinal);

        // 2. prepareRename on text-sm returns null (built-in font-size utility!), and renaming --color-sm leaves text-sm untouched!
        int textSmOff = homeMarkup.IndexOf("text-sm", StringComparison.Ordinal) + 5;
        PrepareRenameResult? prepTextSm = await StylesheetRenameHandler.HandlePrepareRenameAsync(
            homeDoc,
            PosOf(homeMarkup, textSmOff),
            workspace,
            CancellationToken.None);
        Assert.Null(prepTextSm);

        int smDeclOff = themeCss.IndexOf("--color-sm", StringComparison.Ordinal) + 9;
        LspWorkspaceEdit smEdit = await StylesheetRenameHandler.HandleRenameAsync(
            themeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeDoc.Uri }, Position = PosOf(themeCss, smDeclOff), NewName = "--color-tiny" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.False(smEdit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
        Assert.False(smEdit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));

        // 3. Reject renaming --color-brand -> --color-sm when text-brand is used in markup OR @apply!
        const string themeNoSm = "@theme {\n    --color-brand: #3b82f6;\n}\n";
        using var wsNoSm = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultCssPath] = ".box { @apply hover:text-brand; }\n" },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeNoSm });

        OpenDocument themeNoSmDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 2, themeNoSm);
        int brandDeclOff = themeNoSm.IndexOf("--color-brand", StringComparison.Ordinal) + 9;

        // 3a. Markup usage `text-brand` -> `text-sm` rejected with -32602
        LspRequestException markupEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            themeNoSmDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeNoSmDoc.Uri }, Position = PosOf(themeNoSm, brandDeclOff), NewName = "--color-sm" },
            wsNoSm,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [homePath] = "<Text Class=\"text-brand\" />\n" },
            CancellationToken.None));
        Assert.Equal(-32602, markupEx.ErrorCode);

        // 3b. @apply usage `hover:text-brand` -> `hover:text-sm` rejected with -32602 even with no markup usages
        LspRequestException applyEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            themeNoSmDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeNoSmDoc.Uri }, Position = PosOf(themeNoSm, brandDeclOff), NewName = "--color-sm" },
            wsNoSm,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            CancellationToken.None));
        Assert.Equal(-32602, applyEx.ErrorCode);
    }

    [Fact]
    public async Task M7_SingleQuotedMarkup_AndCSharpStringsWithParensInAtExpr_WorkInPrepareAndRename()
    {
        string root = "/virtual/m7-single-quotes";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pagePath = Path.Combine(root, "Home.ravia");

        const string themeCss = "@theme { --color-brand: #3b82f6; }\n";
        const string defaultCss = """
            .surface { padding: 8px; }
            Button.primary { background: var(--color-brand); }
            @scope editor { Button { padding: 4px; } }
            """;
        const string singleQuotedPage = """
            <StyleScope Name='editor'>
                <Box Class='@(true ? ")" : "(") surface bg-brand'>
                    <Button Variant='primary'>Go</Button>
                </Box>
            </StyleScope>
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultCssPath] = defaultCss },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, singleQuotedPage);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [pagePath] = singleQuotedPage,
            [defaultCssPath] = defaultCss,
            [themePath] = themeCss,
        };

        // 1. Class='@(...) surface bg-brand' -> rename surface
        LspPosition surfacePos = PosOf(singleQuotedPage, singleQuotedPage.IndexOf("surface", StringComparison.Ordinal) + 2);
        PrepareRenameResult? prepSurface = await StylesheetRenameHandler.HandlePrepareRenameAsync(pageDoc, surfacePos, workspace, CancellationToken.None);
        Assert.NotNull(prepSurface);
        Assert.Equal("surface", prepSurface!.Placeholder);

        LspWorkspaceEdit clsEdit = await StylesheetRenameHandler.HandleRenameAsync(
            pageDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = pageDoc.Uri }, Position = surfacePos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None);
        string updatedAfterCls = ApplyEdits(singleQuotedPage, clsEdit.Changes[pageDoc.Uri]);
        Assert.Contains("Class='@(true ? \")\" : \"(\") panel bg-brand'", updatedAfterCls, StringComparison.Ordinal);

        // 2. Variant='primary'
        LspPosition varPos = PosOf(singleQuotedPage, singleQuotedPage.IndexOf("Variant='primary'", StringComparison.Ordinal) + "Variant='".Length + 2);
        PrepareRenameResult? prepVar = await StylesheetRenameHandler.HandlePrepareRenameAsync(pageDoc, varPos, workspace, CancellationToken.None);
        Assert.NotNull(prepVar);
        Assert.Equal("primary", prepVar!.Placeholder);

        LspWorkspaceEdit varEdit = await StylesheetRenameHandler.HandleRenameAsync(
            pageDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = pageDoc.Uri }, Position = varPos, NewName = "cta" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.Contains("Variant='cta'", ApplyEdits(singleQuotedPage, varEdit.Changes[pageDoc.Uri]), StringComparison.Ordinal);

        // 3. <StyleScope Name='editor'>
        LspPosition scopePos = PosOf(singleQuotedPage, singleQuotedPage.IndexOf("Name='editor'", StringComparison.Ordinal) + "Name='".Length + 2);
        PrepareRenameResult? prepScope = await StylesheetRenameHandler.HandlePrepareRenameAsync(pageDoc, scopePos, workspace, CancellationToken.None);
        Assert.NotNull(prepScope);
        Assert.Equal("editor", prepScope!.Placeholder);

        LspWorkspaceEdit scopeEdit = await StylesheetRenameHandler.HandleRenameAsync(
            pageDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = pageDoc.Uri }, Position = scopePos, NewName = "studio" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.Contains("Name='studio'", ApplyEdits(singleQuotedPage, scopeEdit.Changes[pageDoc.Uri]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--spacing-control", "--spacing-9Bad_")]
    [InlineData("--spacing-control", "--spacing-foo_bar")]
    [InlineData("--spacing-control", "--spacing-foo-")]
    [InlineData("--spacing-control", "--spacing-Upper")]
    [InlineData("--color-brand", "--color-white")]
    [InlineData("--color-brand", "--color-black")]
    [InlineData("--color-brand", "--color-transparent")]
    [InlineData("--color-brand", "--color-badge")]
    public async Task M8_ThemeTokenRename_RejectsInvalidStemsAndReservedColors(string oldToken, string invalidNewName)
    {
        string root = "/virtual/m8-invalid-tokens";
        string themePath = Path.Combine(root, "ravia.theme.css");
        const string themeCss = "@theme {\n    --color-brand: #3b82f6;\n    --spacing-control: 8px;\n}\n";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        int off = themeCss.IndexOf(oldToken, StringComparison.Ordinal) + oldToken.Length - 2;

        LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            themeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeDoc.Uri }, Position = PosOf(themeCss, off), NewName = invalidNewName },
            workspace,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            CancellationToken.None));
        Assert.Equal(-32602, ex.ErrorCode);
    }

    [Fact]
    public async Task M9_JsonOwnedColor_RejectedInPrepareAndRename_AndCssCollisionWithJsonRejected()
    {
        string root = "/virtual/m9-json-theme";
        string themeJsonPath = Path.Combine(root, "ravia.theme.json");
        string themeCssPath = Path.Combine(root, "ravia.theme.css");
        string homePath = Path.Combine(root, "Home.ravia");

        const string themeJson = """
            {
              "colors": {
                "json-only": "#ff0000",
                "joint-brand": "#00ff00"
              }
            }
            """;
        const string themeCss = """
            @theme {
                --color-joint-brand: #00ff00;
                --color-css-only: #0000ff;
            }
            """;
        const string homeMarkup = "<Box Class=\"bg-json-only bg-css-only\" />\n";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [themeJsonPath] = themeJson,
                [themeCssPath] = themeCss,
            });

        var store = new DocumentStore();
        OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeMarkup);
        OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(themeCssPath), 1, themeCss);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [homePath] = homeMarkup,
            [themeCssPath] = themeCss,
        };

        // 1. JSON-only color rejected in prepareRename and rename
        LspPosition jsonColorPos = PosOf(homeMarkup, homeMarkup.IndexOf("bg-json-only", StringComparison.Ordinal) + 5);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(homeDoc, jsonColorPos, workspace, CancellationToken.None));
        LspRequestException exJson = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            homeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = jsonColorPos, NewName = "--color-other" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, exJson.ErrorCode);

        // 2. Jointly owned (JSON + CSS) color rejected in prepareRename and rename
        LspPosition jointPos = PosOf(themeCss, themeCss.IndexOf("--color-joint-brand", StringComparison.Ordinal) + 10);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(cssDoc, jointPos, workspace, CancellationToken.None));
        LspRequestException exJoint = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            cssDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = jointPos, NewName = "--color-other2" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, exJoint.ErrorCode);

        // 3. Renaming CSS-only color to a name already declared in ravia.theme.json rejected with -32602
        LspPosition cssOnlyPos = PosOf(themeCss, themeCss.IndexOf("--color-css-only", StringComparison.Ordinal) + 10);
        Assert.NotNull(await StylesheetRenameHandler.HandlePrepareRenameAsync(cssDoc, cssOnlyPos, workspace, CancellationToken.None));
        LspRequestException exCollision = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            cssDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = cssOnlyPos, NewName = "--color-json-only" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, exCollision.ErrorCode);
    }

    [Fact]
    public async Task H3_Rename_RejectsWhenPeerStylesheetIsUnreadable()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-unreadable-css-" + Guid.NewGuid().ToString("N"));
        string lockedCssPath = Path.Combine(tempDir, "Styles", "Glass.ravia.css");
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(lockedCssPath, ".surface { padding: 12px; }\n");

            File.SetUnixFileMode(lockedCssPath, UnixFileMode.None);

            bool isActuallyUnreadable;
            try
            {
                _ = File.ReadAllText(lockedCssPath);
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

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "cardSurface" },
                workspace,
                openDocs,
                CancellationToken.None));
            Assert.Equal(-32603, ex.ErrorCode);
        }
        finally
        {
            if (!OperatingSystem.IsWindows() && File.Exists(lockedCssPath))
            {
                File.SetUnixFileMode(lockedCssPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H3_Rename_DoesNotExcludePage_ForCompileRemoveOrFalseConditionRemove()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-compile-cond-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <SkipOther>false</SkipOther>
                  </PropertyGroup>
                  <ItemGroup>
                    <Compile Remove="Home.ravia" />
                    <AdditionalFiles Remove="Home.ravia" Condition="false" />
                    <AdditionalFiles Remove="Other.ravia" Condition="'$(SkipOther)' == 'true'" />
                  </ItemGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");
            string otherPath = Path.Combine(tempDir, "Other.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string homeMarkup = "<Box Class=\"surface\" />\n";
            const string otherMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(homePath, homeMarkup);
            File.WriteAllText(otherPath, otherMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panelSurface" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(otherPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class MutatingDuringAwaitWorkspace : IRoslynWorkspace
    {
        private readonly DirectCompilationWorkspace _inner;
        private readonly Action _onBeforeContext;
        private bool _mutated;

        public MutatingDuringAwaitWorkspace(DirectCompilationWorkspace inner, Action onBeforeContext)
        {
            _inner = inner;
            _onBeforeContext = onBeforeContext;
        }

        public Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            int probeRaviaOffset = -1,
            string? probeExpression = null,
            CancellationToken ct = default) =>
            _inner.GetSemanticSnapshotAsync(document, probeRaviaOffset, probeExpression, ct);

        public async Task<SemanticSnapshot?> GetSemanticSnapshotAsync(
            OpenDocument document,
            IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
            CancellationToken ct = default)
        {
            await Task.Yield();
            if (!_mutated)
            {
                _mutated = true;
                _onBeforeContext();
            }

            return await _inner.GetSemanticSnapshotAsync(document, openDocumentTextsOverride, ct).ConfigureAwait(false);
        }

        public Task<StylesheetIdeContext> GetStylesheetContextAsync(OpenDocument document, CancellationToken ct = default) =>
            _inner.GetStylesheetContextAsync(document, ct);

        public async Task<StylesheetIdeContext> GetStylesheetContextAsync(
            OpenDocument document,
            IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
            bool throwOnReadError = false,
            CancellationToken ct = default)
        {
            await Task.Yield();
            if (!_mutated)
            {
                _mutated = true;
                _onBeforeContext();
            }

            return await _inner.GetStylesheetContextAsync(document, openDocumentTextsOverride, throwOnReadError, ct).ConfigureAwait(false);
        }

        public void InvalidateFile(string filePath) => _inner.InvalidateFile(filePath);
        public void AttachOpenDocumentProvider(Func<IReadOnlyDictionary<string, string>> provider) => _inner.AttachOpenDocumentProvider(provider);
        public void Dispose() => _inner.Dispose();
    }

    [Fact]
    public async Task H3_Rename_DoesNotMixRevisions_WhenDidChangeOccursDuringAwait()
    {
        string root = "/virtual/h3-snapshot-isolation";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string glassCssPath = Path.Combine(root, "Styles", "Glass.ravia.css");
        string homePath = Path.Combine(root, "Home.ravia");

        const string defaultCss = ".surface { padding: 8px; }\n";
        const string glassCssV1 = ".surface { padding: 12px; }\n";
        const string glassCssV2 = "\n\n\n/* shifted by didChange */\n.surface { padding: 20px; }\n";
        const string homeV1 = "<Box Class=\"surface\" />\n";

        var store = new DocumentStore();
        OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
        _ = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 1, glassCssV1);
        _ = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeV1);

        var inner = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
                [glassCssPath] = glassCssV1,
            });
        inner.AttachOpenDocumentProvider(() =>
            store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase));

        // Capture V1 snapshot before an intervening didChange mutates Glass.ravia.css to V2 during await!
        var capturedSnapshot = store.AllOpenDocuments.ToDictionary(d => d.FilePath, d => d.Text, StringComparer.OrdinalIgnoreCase);

        using var workspace = new MutatingDuringAwaitWorkspace(inner, () =>
        {
            _ = store.Upsert(PositionMapper.FilePathToUri(glassCssPath), 2, glassCssV2);
        });

        LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
        LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
            defaultDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panel" },
            workspace,
            capturedSnapshot,
            CancellationToken.None);

        // Glass.ravia.css edit MUST target line 0 (V1), NOT line 4 (V2 from the intervening didChange)!
        List<LspTextEdit> glassEdits = edit.Changes[PositionMapper.FilePathToUri(glassCssPath)];
        LspTextEdit singleGlassEdit = Assert.Single(glassEdits);
        Assert.Equal(0, singleGlassEdit.Range.Start.Line);
        Assert.Equal(".panel { padding: 12px; }\n", ApplyEdits(glassCssV1, glassEdits));
    }

    [Fact]
    public async Task H4_AmbiguousMarkupTag_RejectsPrepareRenameAndRename_WithZeroEdits()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.AmbigControls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.AmbigControls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        MetadataReference betaRef = CompileToMemoryReference("Beta.AmbigControls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Beta")]
            [assembly: RaviaStyleManifest("Beta/Meter")]
            namespace Beta.AmbigControls;
            [RaviaStyleTarget("Beta/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string root = "/virtual/h4-ambig-initiator";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pageAmbigPath = Path.Combine(root, "PageAmbig.ravia");

        const string defaultCss = """
            Acme/Meter.compact { padding: 4px; }
            Beta/Meter.compact { padding: 6px; }
            """;
        const string pageAmbig = """
            @using Acme.AmbigControls
            @using Beta.AmbigControls
            <Meter StyleVariant="compact" />
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, acmeRef, betaRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            });

        var store = new DocumentStore();
        OpenDocument ambigDoc = store.Upsert(PositionMapper.FilePathToUri(pageAmbigPath), 1, pageAmbig);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [defaultCssPath] = defaultCss,
            [pageAmbigPath] = pageAmbig,
        };

        LspPosition compactPos = PosOf(pageAmbig, pageAmbig.IndexOf("compact", StringComparison.Ordinal) + 2);

        PrepareRenameResult? prep = await StylesheetRenameHandler.HandlePrepareRenameAsync(
            ambigDoc,
            compactPos,
            workspace,
            CancellationToken.None);
        Assert.Null(prep);

        LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            ambigDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = ambigDoc.Uri }, Position = compactPos, NewName = "dense" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, ex.ErrorCode);
    }

    [Fact]
    public async Task H5_ColorRename_RejectsWhenExistingValidClassBecomesTailwindUtility()
    {
        string root = "/virtual/h5-class-becomes-utility";
        string themePath = Path.Combine(root, "ravia.theme.css");
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");

        const string themeCss = "@theme {\n    --color-brand: #3b82f6;\n}\n";
        const string defaultCss = """
            .bg-ruby { padding: 8px; }
            Button { background: var(--color-brand); }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultCssPath] = defaultCss },
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [themePath] = themeCss,
            [defaultCssPath] = defaultCss,
        };

        int brandOff = themeCss.IndexOf("--color-brand", StringComparison.Ordinal) + 9;
        LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            themeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeDoc.Uri }, Position = PosOf(themeCss, brandOff), NewName = "--color-ruby" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, ex.ErrorCode);
    }

    [Fact]
    public async Task H8_Rename_SkipsExternalDirectorySymlink_AndSurvivesAncestorSymlinkCycle()
    {
        string baseTemp = Path.Combine(Path.GetTempPath(), "ravia-h8-symlink-" + Guid.NewGuid().ToString("N"));
        string projDir = Path.Combine(baseTemp, "App");
        string externalDir = Path.Combine(baseTemp, "ExternalSibling");
        try
        {
            string stylesDir = Path.Combine(projDir, "Styles");
            string subDir = Path.Combine(projDir, "Pages");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(subDir);
            Directory.CreateDirectory(externalDir);

            File.WriteAllText(Path.Combine(projDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string homePath = Path.Combine(subDir, "Home.ravia");
            string externalPagePath = Path.Combine(externalDir, "External.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(homePath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(externalPagePath, "<Box Class=\"surface\" />\n");

            string externalLinkPath = Path.Combine(projDir, "LinkedExternal");
            string loopLinkPath = Path.Combine(subDir, "LoopBack");
            try
            {
                Directory.CreateSymbolicLink(externalLinkPath, externalDir);
                Directory.CreateSymbolicLink(loopLinkPath, projDir);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panel" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.DoesNotContain(edit.Changes.Keys, uri => uri.Contains("External.ravia", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(edit.Changes.Keys, uri => uri.Contains("LinkedExternal", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(edit.Changes.Keys, uri => uri.Contains("LoopBack", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            string loopLink = Path.Combine(projDir, "Pages", "LoopBack");
            string extLink = Path.Combine(projDir, "LinkedExternal");
            if (Directory.Exists(loopLink)) Directory.Delete(loopLink);
            if (Directory.Exists(extLink)) Directory.Delete(extLink);
            if (Directory.Exists(baseTemp)) Directory.Delete(baseTemp, recursive: true);
        }
    }

    [Fact]
    public async Task M7_ExpressionLiteralInClassAttr_RejectsPrepareAndRename_WhileTrailingLiteralStillRenames()
    {
        string root = "/virtual/m7-expr-literal";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string exprPagePath = Path.Combine(root, "ExprPage.ravia");
        string trailingPagePath = Path.Combine(root, "TrailingPage.ravia");

        const string defaultCss = ".surface { padding: 8px; }\n";
        const string exprPage = "<Box Class='@(flag ? \"surface\" : \"other\")' />\n";
        const string trailingPage = "<Box Class='@(flag ? \"a\" : \"b\") surface' />\n";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [defaultCssPath] = defaultCss });

        var store = new DocumentStore();
        OpenDocument exprDoc = store.Upsert(PositionMapper.FilePathToUri(exprPagePath), 1, exprPage);
        OpenDocument trailingDoc = store.Upsert(PositionMapper.FilePathToUri(trailingPagePath), 1, trailingPage);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [defaultCssPath] = defaultCss,
            [exprPagePath] = exprPage,
            [trailingPagePath] = trailingPage,
        };

        // 1. Caret inside `"surface"` inside `@(...)` -> prepareRename returns null and rename throws -32602!
        LspPosition exprSurfacePos = PosOf(exprPage, exprPage.IndexOf("surface", StringComparison.Ordinal) + 2);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(exprDoc, exprSurfacePos, workspace, CancellationToken.None));
        LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            exprDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = exprDoc.Uri }, Position = exprSurfacePos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, ex.ErrorCode);

        // 2. Literal `surface` token AFTER `@(...)` still prepares & renames cleanly!
        LspPosition trailingSurfacePos = PosOf(trailingPage, trailingPage.IndexOf("surface", StringComparison.Ordinal) + 2);
        PrepareRenameResult? prep = await StylesheetRenameHandler.HandlePrepareRenameAsync(trailingDoc, trailingSurfacePos, workspace, CancellationToken.None);
        Assert.NotNull(prep);
        Assert.Equal("surface", prep!.Placeholder);

        LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
            trailingDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = trailingDoc.Uri }, Position = trailingSurfacePos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None);

        Assert.Contains("Class='@(flag ? \"a\" : \"b\") panel'", ApplyEdits(trailingPage, edit.Changes[trailingDoc.Uri]), StringComparison.Ordinal);
        Assert.False(edit.Changes.ContainsKey(exprDoc.Uri));
    }

    [Fact]
    public async Task M26_ColorRename_RejectsGeneratedSlotMemberCollision()
    {
        string root = "/virtual/m26-slot-collision";
        string themePath = Path.Combine(root, "ravia.theme.css");
        const string themeCss = """
            @theme {
                --color-brand: #3b82f6;
                --color-secondary: #10b981;
            }
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss });

        var store = new DocumentStore();
        OpenDocument themeDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 1, themeCss);
        var openDocs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = themeCss };

        // Renaming --color-secondary -> --color-brand-slot collides with RaviaThemeTokens.BrandSlot (from --color-brand)!
        int secOff = themeCss.IndexOf("--color-secondary", StringComparison.Ordinal) + 10;
        LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            themeDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = themeDoc.Uri }, Position = PosOf(themeCss, secOff), NewName = "--color-brand-slot" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, ex.ErrorCode);

        // Reverse direction: with --color-brand-slot and --color-secondary, renaming secondary -> brand collides on BrandSlot!
        const string reverseThemeCss = """
            @theme {
                --color-brand-slot: #3b82f6;
                --color-secondary: #10b981;
            }
            """;
        using var reverseWs = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryThemeFiles: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = reverseThemeCss });
        OpenDocument reverseDoc = store.Upsert(PositionMapper.FilePathToUri(themePath), 2, reverseThemeCss);
        int revSecOff = reverseThemeCss.IndexOf("--color-secondary", StringComparison.Ordinal) + 10;
        LspRequestException revEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            reverseDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = reverseDoc.Uri }, Position = PosOf(reverseThemeCss, revSecOff), NewName = "--color-brand" },
            reverseWs,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [themePath] = reverseThemeCss },
            CancellationToken.None));
        Assert.Equal(-32602, revEx.ErrorCode);
    }

    [Fact]
    public async Task H3_EnableDefaultItemsFalse_StillRenamesExplicitStylesheetAndDefaultMarkup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-default-items-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            // Ravia.Compiler.props adds **\*.ravia and Styles\*.ravia.css explicitly regardless of
            // SDK EnableDefaultItems=false or EnableDefaultAdditionalFiles=false.
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultItems>false</EnableDefaultItems>
                    <EnableDefaultAdditionalFiles>false</EnableDefaultAdditionalFiles>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles/Default.ravia.css" />
                  </ItemGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string skippedCssPath = Path.Combine(stylesDir, "Skipped.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string skippedCss = ".surface { padding: 4px; }\n";
            const string homeMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(skippedCssPath, skippedCss);
            File.WriteAllText(homePath, homeMarkup);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panelSurface" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(skippedCssPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H3_TwoPassMsBuildEvaluation_ItemGroupConditionSeesLaterPropertyGroup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h3-twopass-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            // <ItemGroup> appears BEFORE <PropertyGroup> declaring <SkipExcluded>true</SkipExcluded>.
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <AdditionalFiles Remove="Excluded.ravia" Condition="'$(SkipExcluded)' == 'true'" />
                  </ItemGroup>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <SkipExcluded>true</SkipExcluded>
                  </PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string homePath = Path.Combine(tempDir, "Home.ravia");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(homePath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(excludedPath, "<Box Class=\"surface\" />\n");

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument defaultDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                defaultDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = defaultDoc.Uri }, Position = pos, NewName = "panelSurface" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(homePath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H4_FallbackGlobalOrRaviaType_DoesNotBypassUsingAmbiguityCheck_InEitherUsingOrder()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.H4FallbackControls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.Controls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        MetadataReference betaRef = CompileToMemoryReference("Beta.H4FallbackControls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Beta")]
            [assembly: RaviaStyleManifest("Beta/Meter")]
            namespace Beta.Controls;
            [RaviaStyleTarget("Beta/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        // Declare BOTH a global::Meter AND a Ravia.Meter fallback component.
        MetadataReference fallbackRef = CompileToMemoryReference("Fallback.H4Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Fallback")]
            [assembly: RaviaStyleManifest("Fallback/GlobalMeter")]
            [assembly: RaviaStyleManifest("Fallback/RaviaMeter")]
            [RaviaStyleTarget("Fallback/GlobalMeter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            namespace Ravia
            {
                [RaviaStyleTarget("Fallback/RaviaMeter")]
                public sealed class Meter : RaviaComponent
                {
                    [Parameter] public StyleVariantId StyleVariant { get; set; }
                    public override void Render(scoped ref FrameBuilder b) { }
                }
            }
            """);

        string root = "/virtual/h4-fallback-ambiguity";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pageAcmeFirstPath = Path.Combine(root, "PageAcmeFirst.ravia");
        string pageBetaFirstPath = Path.Combine(root, "PageBetaFirst.ravia");

        const string defaultCss = """
            Acme/Meter.compact { padding: 4px; }
            Beta/Meter.compact { padding: 6px; }
            """;
        const string pageAcmeFirst = """
            @namespace MyApp.Pages
            @using Acme.Controls
            @using Beta.Controls
            <Meter StyleVariant="compact" />
            """;
        const string pageBetaFirst = """
            @namespace MyApp.Pages
            @using Beta.Controls
            @using Acme.Controls
            <Meter StyleVariant="compact" />
            """;

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef, acmeRef, betaRef, fallbackRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [defaultCssPath] = defaultCss,
            });

        var store = new DocumentStore();
        OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
        OpenDocument acmeFirstDoc = store.Upsert(PositionMapper.FilePathToUri(pageAcmeFirstPath), 1, pageAcmeFirst);
        OpenDocument betaFirstDoc = store.Upsert(PositionMapper.FilePathToUri(pageBetaFirstPath), 1, pageBetaFirst);
        var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [defaultCssPath] = defaultCss,
            [pageAcmeFirstPath] = pageAcmeFirst,
            [pageBetaFirstPath] = pageBetaFirst,
        };

        // 1. CSS-initiated rename of Acme/Meter.compact -> dense skips BOTH ambiguous pages!
        int acmeOff = defaultCss.IndexOf("Acme/Meter.compact", StringComparison.Ordinal) + "Acme/Meter.".Length + 2;
        LspWorkspaceEdit cssEdit = await StylesheetRenameHandler.HandleRenameAsync(
            cssDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = PosOf(defaultCss, acmeOff), NewName = "dense" },
            workspace,
            openDocs,
            CancellationToken.None);
        Assert.False(cssEdit.Changes.ContainsKey(acmeFirstDoc.Uri));
        Assert.False(cssEdit.Changes.ContainsKey(betaFirstDoc.Uri));

        // 2. Markup-initiated prepareRename & rename on BOTH @using orders are rejected cleanly!
        LspPosition posA = PosOf(pageAcmeFirst, pageAcmeFirst.IndexOf("compact", StringComparison.Ordinal) + 2);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(acmeFirstDoc, posA, workspace, CancellationToken.None));
        LspRequestException exA = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            acmeFirstDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = acmeFirstDoc.Uri }, Position = posA, NewName = "dense" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, exA.ErrorCode);

        LspPosition posB = PosOf(pageBetaFirst, pageBetaFirst.IndexOf("compact", StringComparison.Ordinal) + 2);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(betaFirstDoc, posB, workspace, CancellationToken.None));
        LspRequestException exB = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            betaFirstDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = betaFirstDoc.Uri }, Position = posB, NewName = "dense" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, exB.ErrorCode);
    }

    [Fact]
    public async Task H9_CaseDistinctPages_ReceiveSeparateAccurateEdits_ViaLspServerAndBuffers()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h9-case-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            string pagesDir = Path.Combine(tempDir, "Pages");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(pagesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string upperPagePath = Path.Combine(pagesDir, "Home.ravia");
            string lowerPagePath = Path.Combine(pagesDir, "home.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string upperMarkup = "\n\n\n<Box Class=\"surface\" />\n";
            const string lowerMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);

            string cssUri = PositionMapper.FilePathToUri(defaultCssPath);
            string upperUri = PositionMapper.FilePathToUri(upperPagePath);
            string lowerUri = PositionMapper.FilePathToUri(lowerPagePath);

            // 1. End-to-end RaviaLspServer test with BOTH case-distinct unsaved open buffers
            //    (neither on disk yet, so they are genuinely distinct even on case-insensitive volumes).
            using (var clientToServer = new AnonymousPipeServerStream(PipeDirection.Out))
            using (var serverIn = new AnonymousPipeClientStream(PipeDirection.In, clientToServer.ClientSafePipeHandle))
            using (var serverOut = new AnonymousPipeServerStream(PipeDirection.Out))
            using (var clientFromServer = new AnonymousPipeClientStream(PipeDirection.In, serverOut.ClientSafePipeHandle))
            using (var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]))
            {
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
                    @params = new { textDocument = new { uri = cssUri, languageId = "ravia-css", version = 1, text = defaultCss } },
                });
                WriteLspMessage(clientToServer, new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didOpen",
                    @params = new { textDocument = new { uri = upperUri, languageId = "ravia", version = 1, text = upperMarkup } },
                });
                WriteLspMessage(clientToServer, new
                {
                    jsonrpc = "2.0",
                    method = "textDocument/didOpen",
                    @params = new { textDocument = new { uri = lowerUri, languageId = "ravia", version = 1, text = lowerMarkup } },
                });

                LspPosition renamePos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
                WriteLspMessage(clientToServer, new
                {
                    jsonrpc = "2.0",
                    id = 2,
                    method = "textDocument/rename",
                    @params = new
                    {
                        textDocument = new { uri = cssUri },
                        position = new { line = renamePos.Line, character = renamePos.Character },
                        newName = "panelSurface",
                    },
                });

                LspWorkspaceEdit? renameEdit = null;
                while (renameEdit is null)
                {
                    JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                    Assert.NotNull(msg);
                    if (msg!.Id.HasValue && msg.Id.Value.ValueKind == JsonValueKind.Number && msg.Id.Value.GetInt32() == 2)
                    {
                        Assert.Null(msg.Error);
                        renameEdit = ((JsonElement)msg.Result!).Deserialize<LspWorkspaceEdit>(LspJson.Options);
                    }
                }

                WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 3, method = "shutdown" });
                WriteLspMessage(clientToServer, new { jsonrpc = "2.0", method = "exit" });
                await serverTask;

                Assert.NotNull(renameEdit);
                Assert.True(renameEdit!.Changes.ContainsKey(upperUri));
                Assert.True(renameEdit.Changes.ContainsKey(lowerUri));

                LspTextEdit upperEdit = Assert.Single(renameEdit.Changes[upperUri]);
                LspTextEdit lowerEdit = Assert.Single(renameEdit.Changes[lowerUri]);
                Assert.Equal(3, upperEdit.Range.Start.Line);
                Assert.Equal(0, lowerEdit.Range.Start.Line);
                Assert.Equal("\n\n\n<Box Class=\"panelSurface\" />\n", ApplyEdits(upperMarkup, renameEdit.Changes[upperUri]));
                Assert.Equal("<Box Class=\"panelSurface\" />\n", ApplyEdits(lowerMarkup, renameEdit.Changes[lowerUri]));
            }

            // 2. Closed disk buffer check on case-sensitive filesystems (both Pages/Home.ravia and Pages/home.ravia on disk).
            File.WriteAllText(upperPagePath, upperMarkup);
            File.WriteAllText(lowerPagePath, lowerMarkup);
            if (Directory.GetFiles(pagesDir).Length == 2)
            {
                using var diskWorkspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
                var store = new DocumentStore();
                OpenDocument cssDoc = store.Upsert(cssUri, 1, defaultCss);
                LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
                LspWorkspaceEdit diskEdit = await StylesheetRenameHandler.HandleRenameAsync(
                    cssDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = pos, NewName = "panelSurface" },
                    diskWorkspace,
                    new Dictionary<string, string>(StringComparer.Ordinal) { [defaultCssPath] = defaultCss },
                    CancellationToken.None);

                Assert.Equal(3, Assert.Single(diskEdit.Changes[upperUri]).Range.Start.Line);
                Assert.Equal(0, Assert.Single(diskEdit.Changes[lowerUri]).Range.Start.Line);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H10_ExcludedImportsRavia_DoesNotPolluteVariantRename()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.H10Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.Controls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        MetadataReference betaRef = CompileToMemoryReference("Beta.H10Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Beta")]
            [assembly: RaviaStyleManifest("Beta/Meter")]
            namespace Beta.Controls;
            [RaviaStyleTarget("Beta/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h10-imports-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            string subDir = Path.Combine(tempDir, "Sub");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(subDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>H10App</RootNamespace>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Sub/_Imports.ravia" />
                  </ItemGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string excludedImportsPath = Path.Combine(subDir, "_Imports.ravia");
            string pagePath = Path.Combine(subDir, "Page.ravia");

            const string defaultCss = """
                Acme/Meter.compact { padding: 4px; }
                Beta/Meter.compact { padding: 6px; }
                """;
            const string excludedImports = "@using Beta.Controls\n";
            const string pageMarkup = """
                @using Acme.Controls
                <Meter StyleVariant="compact" />
                """;

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(excludedImportsPath, excludedImports);
            File.WriteAllText(pagePath, pageMarkup);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, acmeRef, betaRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageMarkup);
            var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [defaultCssPath] = defaultCss,
                [pagePath] = pageMarkup,
            };

            // 1. CSS-initiated rename of Acme/Meter.compact -> dense STILL renames Sub/Page.ravia cleanly!
            int acmeOff = defaultCss.IndexOf("Acme/Meter.compact", StringComparison.Ordinal) + "Acme/Meter.".Length + 2;
            LspWorkspaceEdit cssEdit = await StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = PosOf(defaultCss, acmeOff), NewName = "dense" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(cssEdit.Changes.ContainsKey(pageDoc.Uri));
            Assert.Contains("<Meter StyleVariant=\"dense\" />", ApplyEdits(pageMarkup, cssEdit.Changes[pageDoc.Uri]), StringComparison.Ordinal);

            // 2. Markup-initiated prepareRename & rename from Sub/Page.ravia ALSO ignore excluded Sub/_Imports.ravia!
            LspPosition pageCompactPos = PosOf(pageMarkup, pageMarkup.IndexOf("compact", StringComparison.Ordinal) + 2);
            PrepareRenameResult? prep = await StylesheetRenameHandler.HandlePrepareRenameAsync(pageDoc, pageCompactPos, workspace, CancellationToken.None);
            Assert.NotNull(prep);
            Assert.Equal("compact", prep!.Placeholder);

            // 3. M44: Normal workspace parsing & Variant/StyleVariant completion ALSO ignore excluded Sub/_Imports.ravia!
            LspPosition variantValueStartPos = PosOf(pageMarkup, pageMarkup.IndexOf("StyleVariant=\"", StringComparison.Ordinal) + "StyleVariant=\"".Length);
            LspCompletionList completion = await CompletionHandler.HandleAsync(pageDoc, variantValueStartPos, workspace, CancellationToken.None);
            Assert.Contains(completion.Items, i => string.Equals(i.Label, "compact", StringComparison.Ordinal));

            LspWorkspaceEdit pageEdit = await StylesheetRenameHandler.HandleRenameAsync(
                pageDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = pageDoc.Uri }, Position = pageCompactPos, NewName = "dense" },
                workspace,
                openDocs,
                CancellationToken.None);
            Assert.True(pageEdit.Changes.ContainsKey(cssDoc.Uri));
            Assert.True(pageEdit.Changes.ContainsKey(pageDoc.Uri));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M7_NestedInterpolatedStringWithParen_ProtectsInnerCSharpTextAndRenamesTrailingLiteral()
    {
        string root = "/virtual/m7-nested-interp";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pagePath = Path.Combine(root, "Home.ravia");

        const string defaultCss = ".surface { padding: 8px; }\n";
        const string pageMarkup = "<Box Class='@($\"{F(\") surface \")}\") surface' />\n";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StringComparer.Ordinal) { [defaultCssPath] = defaultCss });

        var store = new DocumentStore();
        OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
        OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageMarkup);
        var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [defaultCssPath] = defaultCss,
            [pagePath] = pageMarkup,
        };

        // 1. Caret on inner `surface` inside C# interpolated string -> prepareRename returns null and rename throws -32602!
        int innerOff = pageMarkup.IndexOf("surface", StringComparison.Ordinal) + 2;
        LspPosition innerPos = PosOf(pageMarkup, innerOff);
        Assert.Null(await StylesheetRenameHandler.HandlePrepareRenameAsync(pageDoc, innerPos, workspace, CancellationToken.None));
        LspRequestException innerEx = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
            pageDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = pageDoc.Uri }, Position = innerPos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None));
        Assert.Equal(-32602, innerEx.ErrorCode);

        // 2. CSS-initiated rename of `.surface` -> leaves inner `") surface "` untouched while renaming trailing literal `surface`!
        LspPosition cssPos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
        LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
            cssDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = cssPos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None);

        string updatedPage = ApplyEdits(pageMarkup, edit.Changes[pageDoc.Uri]);
        Assert.Equal("<Box Class='@($\"{F(\") surface \")}\") panel' />\n", updatedPage);
    }

    [Fact]
    public async Task M31_MalformedCsprojXml_RejectsRenameWithInternalErrorAndZeroEdits()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m31-badxml-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            // Truncated/malformed .csproj that was excluding Excluded.ravia.
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <AdditionalFiles Remove="Excluded.ravia" />
                  </ItemGroup>
                <!-- unclosed Project element
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");
            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(excludedPath, "<Box Class=\"surface\" />\n");

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            var openDocs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [defaultCssPath] = defaultCss,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = pos, NewName = "panel" },
                workspace,
                openDocs,
                CancellationToken.None));
            Assert.Equal(-32603, ex.ErrorCode);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H9_SingleDiskFileAndUnsavedCaseDistinctBuffer_NeverMixOffsets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h9-unsaved-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            string pagesDir = Path.Combine(tempDir, "Pages");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(pagesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string upperDiskPath = Path.Combine(pagesDir, "Home.ravia");
            string lowerUnsavedPath = Path.Combine(pagesDir, "home.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string upperMarkup = "\n\n\n<Box Class=\"surface\" />\n";
            const string lowerMarkup = "<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(upperDiskPath, upperMarkup);

            // Virtual / non-existent case-distinct paths must NEVER alias on any OS.
            string virtualUpper = "/virtual/h9-check/Pages/Home.ravia";
            string virtualLower = "/virtual/h9-check/Pages/home.ravia";
            Assert.False(StylesheetPathComparer.AreSameFilePath(virtualUpper, virtualLower));
            var virtualMap = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [virtualLower] = lowerMarkup,
            };
            Assert.False(StylesheetPathComparer.TryGetValue(virtualMap, virtualUpper, out string? missingVirtual));
            Assert.Null(missingVirtual);

            string cssUri = PositionMapper.FilePathToUri(defaultCssPath);
            string upperUri = PositionMapper.FilePathToUri(upperDiskPath);
            string lowerUri = PositionMapper.FilePathToUri(lowerUnsavedPath);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(cssUri, 1, defaultCss);

            // Only lowerUnsavedPath is open; upperDiskPath is closed on disk.
            var openDocs = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [defaultCssPath] = defaultCss,
                [lowerUnsavedPath] = lowerMarkup,
            };

            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = pos, NewName = "panel" },
                workspace,
                openDocs,
                CancellationToken.None);

            bool isCaseSensitiveFs = !File.Exists(lowerUnsavedPath);
            if (isCaseSensitiveFs)
            {
                // Case-sensitive FS: Home.ravia (closed on disk, line 3) and home.ravia (unsaved open, line 0) are distinct!
                Assert.False(StylesheetPathComparer.AreSameFilePath(upperDiskPath, lowerUnsavedPath));
                Assert.True(edit.Changes.ContainsKey(upperUri));
                Assert.True(edit.Changes.ContainsKey(lowerUri));
                Assert.Equal(3, Assert.Single(edit.Changes[upperUri]).Range.Start.Line);
                Assert.Equal(0, Assert.Single(edit.Changes[lowerUri]).Range.Start.Line);
                Assert.Equal("\n\n\n<Box Class=\"panel\" />\n", ApplyEdits(upperMarkup, edit.Changes[upperUri]));
                Assert.Equal("<Box Class=\"panel\" />\n", ApplyEdits(lowerMarkup, edit.Changes[lowerUri]));
            }
            else
            {
                // Case-insensitive FS: home.ravia is the same physical file as Home.ravia; open buffer edits apply cleanly at line 0 without mixing.
                Assert.True(StylesheetPathComparer.AreSameFilePath(upperDiskPath, lowerUnsavedPath));
                Assert.True(edit.Changes.ContainsKey(lowerUri));
                Assert.False(edit.Changes.ContainsKey(upperUri));
                Assert.Equal(0, Assert.Single(edit.Changes[lowerUri]).Range.Start.Line);
                Assert.Equal("<Box Class=\"panel\" />\n", ApplyEdits(lowerMarkup, edit.Changes[lowerUri]));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H13_BareAndNegatedBooleanPropertyConditions_EvaluateAccuratelyInRename()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h13-boolcond-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <SkipPage>true</SkipPage>
                    <KeepIt>false</KeepIt>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Excluded.ravia" Condition="$(SkipPage)" />
                    <AdditionalFiles Remove="ExcludedAnd.ravia" Condition="$(SkipPage) and !$(KeepIt)" />
                    <AdditionalFiles Remove="Kept.ravia" Condition="!$(SkipPage)" />
                  </ItemGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");
            string excludedAndPath = Path.Combine(tempDir, "ExcludedAnd.ravia");
            string keptPath = Path.Combine(tempDir, "Kept.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(excludedPath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(excludedAndPath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(keptPath, "<Box Class=\"surface\" />\n");

            var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SkipPage"] = "true",
                ["KeepIt"] = "false",
            };
            Assert.Equal(MsBuildConditionResult.True, StylesheetProjectItemFilter.EvaluateCondition("$(SkipPage)", props, tempDir));
            Assert.Equal(MsBuildConditionResult.False, StylesheetProjectItemFilter.EvaluateCondition("!$(SkipPage)", props, tempDir));
            Assert.Equal(MsBuildConditionResult.True, StylesheetProjectItemFilter.EvaluateCondition("$(SkipPage) and !$(KeepIt)", props, tempDir));
            Assert.Equal(MsBuildConditionResult.Unknown, StylesheetProjectItemFilter.EvaluateCondition("$(UnknownFlag)", props, tempDir));

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);

            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = pos, NewName = "panel" },
                workspace,
                new Dictionary<string, string>(StylesheetPathComparer.ExactComparer) { [defaultCssPath] = defaultCss },
                CancellationToken.None);

            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedAndPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(keptPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M15Lsp_ChooseBranchLockedInPass1_NotReEvaluatedAfterPropertyMutation()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m15-choose-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>first</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'first'">
                      <PropertyGroup>
                        <Mode>second</Mode>
                      </PropertyGroup>
                      <ItemGroup>
                        <AdditionalFiles Remove="Excluded.ravia" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <ItemGroup>
                        <AdditionalFiles Remove="Kept.ravia" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");
            string keptPath = Path.Combine(tempDir, "Kept.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(excludedPath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(keptPath, "<Box Class=\"surface\" />\n");

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            LspPosition pos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);

            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = pos, NewName = "panel" },
                workspace,
                new Dictionary<string, string>(StylesheetPathComparer.ExactComparer) { [defaultCssPath] = defaultCss },
                CancellationToken.None);

            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(keptPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M38_PrepareRename_UsesOpenImportsSnapshot_MatchingRename()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.M38Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.Controls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m38-prepare-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M38App</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string importsPath = Path.Combine(tempDir, "_Imports.ravia");
            string pagePath = Path.Combine(tempDir, "Home.ravia");

            const string defaultCss = "Acme/Meter.compact { padding: 4px; }\n";
            const string pageMarkup = "<Meter StyleVariant=\"compact\" />\n";

            // On disk, _Imports.ravia is empty/stale (missing @using Acme.Controls).
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(importsPath, string.Empty);
            File.WriteAllText(pagePath, pageMarkup);

            ProjectDiscovery.Invalidate();

            string cssUri = PositionMapper.FilePathToUri(defaultCssPath);
            string importsUri = PositionMapper.FilePathToUri(importsPath);
            string pageUri = PositionMapper.FilePathToUri(pagePath);
            LspPosition compactPos = PosOf(pageMarkup, pageMarkup.IndexOf("compact", StringComparison.Ordinal) + 2);

            using var clientToServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, clientToServer.ClientSafePipeHandle);
            using var serverOut = new AnonymousPipeServerStream(PipeDirection.Out);
            using var clientFromServer = new AnonymousPipeClientStream(PipeDirection.In, serverOut.ClientSafePipeHandle);
            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, acmeRef]);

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
                @params = new { textDocument = new { uri = cssUri, languageId = "ravia-css", version = 1, text = defaultCss } },
            });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = importsUri, languageId = "ravia", version = 1, text = "@using Acme.Controls\n" } },
            });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = pageUri, languageId = "ravia", version = 1, text = pageMarkup } },
            });

            // 1. With @using Acme.Controls ONLY in the unsaved open _Imports.ravia buffer, prepareRename MUST succeed!
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "textDocument/prepareRename",
                @params = new
                {
                    textDocument = new { uri = pageUri },
                    position = new { line = compactPos.Line, character = compactPos.Character },
                },
            });

            PrepareRenameResult? prepAdded = null;
            while (true)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (msg!.Id.HasValue && msg.Id.Value.ValueKind == JsonValueKind.Number && msg.Id.Value.GetInt32() == 2)
                {
                    Assert.Null(msg.Error);
                    prepAdded = msg.Result is JsonElement el && el.ValueKind != JsonValueKind.Null
                        ? el.Deserialize<PrepareRenameResult>(LspJson.Options)
                        : null;
                    break;
                }
            }

            Assert.NotNull(prepAdded);
            Assert.Equal("compact", prepAdded!.Placeholder);

            // 2. Write @using Acme.Controls to disk, then REMOVE it in the open _Imports.ravia buffer -> prepareRename MUST return null!
            File.WriteAllText(importsPath, "@using Acme.Controls\n");
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didChange",
                @params = new
                {
                    textDocument = new { uri = importsUri, version = 2 },
                    contentChanges = new[] { new { text = string.Empty } },
                },
            });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/prepareRename",
                @params = new
                {
                    textDocument = new { uri = pageUri },
                    position = new { line = compactPos.Line, character = compactPos.Character },
                },
            });

            PrepareRenameResult? prepRemoved = null;
            while (true)
            {
                JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                Assert.NotNull(msg);
                if (msg!.Id.HasValue && msg.Id.Value.ValueKind == JsonValueKind.Number && msg.Id.Value.GetInt32() == 3)
                {
                    Assert.Null(msg.Error);
                    prepRemoved = msg.Result is JsonElement el && el.ValueKind != JsonValueKind.Null
                        ? el.Deserialize<PrepareRenameResult>(LspJson.Options)
                        : null;
                    break;
                }
            }

            Assert.Null(prepRemoved);

            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 4, method = "shutdown" });
            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", method = "exit" });
            await serverTask;
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M39_SkipBalancedCSharpParenthesized_BoundedLinearAllocation_AndAccurateNestedStringProtection()
    {
        var sb = new StringBuilder(48_000);
        for (int i = 0; i < 400; i++)
        {
            sb.Append("<Box Class=\"@(x) p-2 m-1 flex-row items-center justify-between gap-2 rounded-md border\" />\n");
        }

        sb.Append("<Box Class='@($\"{F(\") surface \")}\") surface' />\n");
        string largePage = sb.ToString();
        Assert.True(largePage.Length >= 36_000);

        // Warm up Roslyn lexer static state once before measuring allocation budget.
        int warmupParen = largePage.IndexOf("@(", StringComparison.Ordinal) + 1;
        _ = IncompleteCursorScanner.SkipBalancedCSharpParenthesized(largePage, warmupParen, largePage.Length, out bool warmClosed);
        Assert.True(warmClosed);

        // Scan all 400+ `@(...)` expressions with endLimit = largePage.Length and assert O(N) bounded allocation
        // (quadratic Substring copying alone would allocate > 15 MB of char buffers).
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int scanIdx = 0;
        int exprCount = 0;
        while ((scanIdx = largePage.IndexOf("@(", scanIdx, StringComparison.Ordinal)) >= 0)
        {
            int nextIdx = IncompleteCursorScanner.SkipBalancedCSharpParenthesized(largePage, scanIdx + 1, largePage.Length, out bool closed);
            Assert.True(closed);
            Assert.True(nextIdx > scanIdx + 1);
            scanIdx = nextIdx;
            exprCount++;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(401, exprCount);
        Assert.True(allocated < 8 * 1024 * 1024, $"Expected bounded O(N) allocations (< 8 MB), got {allocated:N0} bytes.");

        // Verify rename still protects the inner interpolated string `") surface "` and renames only trailing `surface`.
        string root = "/virtual/m39-perf-page";
        string defaultCssPath = Path.Combine(root, "Styles", "Default.ravia.css");
        string pagePath = Path.Combine(root, "Large.ravia");
        const string defaultCss = ".surface { padding: 8px; }\n";

        using var workspace = new DirectCompilationWorkspace(
            extraReferences: [RaviaCoreRef],
            inMemoryStylesheetFiles: new Dictionary<string, string>(StylesheetPathComparer.ExactComparer) { [defaultCssPath] = defaultCss });

        var store = new DocumentStore();
        OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
        OpenDocument pageDoc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, largePage);
        var openDocs = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
        {
            [defaultCssPath] = defaultCss,
            [pagePath] = largePage,
        };

        LspPosition cssPos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);
        LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
            cssDoc,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = cssPos, NewName = "panel" },
            workspace,
            openDocs,
            CancellationToken.None);

        string updatedPage = ApplyEdits(largePage, edit.Changes[pageDoc.Uri]);
        Assert.EndsWith("<Box Class='@($\"{F(\") surface \")}\") panel' />\n", updatedPage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task H17_StylesheetAndThemeRename_EmitsEditsUnderMatchedLiveOpenUriWithShiftedLines()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h17-open-uri-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            string diskDefaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string openLowerCssPath = Path.Combine(stylesDir, "default.ravia.css");
            string diskThemeCssPath = Path.Combine(tempDir, "ravia.theme.css");
            string openUpperThemeCssPath = Path.Combine(tempDir, "RAVIA.THEME.CSS");
            string homePath = Path.Combine(tempDir, "Home.ravia");

            const string diskDefaultCss = ".surface { padding: 8px; }\nButton { color: var(--color-brand); }\n";
            const string openLowerCss = "\n\n\n.surface { padding: 8px; }\nButton { color: var(--color-brand); }\n";
            const string diskThemeCss = "@theme {\n    --color-brand: #3b82f6;\n}\n";
            const string openUpperThemeCss = "\n\n@theme {\n    --color-brand: #3b82f6;\n}\n";
            const string homeMarkup = "<Box Class=\"surface bg-brand\" />\n";

            File.WriteAllText(diskDefaultCssPath, diskDefaultCss);
            File.WriteAllText(diskThemeCssPath, diskThemeCss);
            File.WriteAllText(homePath, homeMarkup);

            ProjectDiscovery.Invalidate();
            bool isCaseInsensitiveFs = File.Exists(openLowerCssPath) && File.Exists(openUpperThemeCssPath);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument homeDoc = store.Upsert(PositionMapper.FilePathToUri(homePath), 1, homeMarkup);

            string targetCssPath = isCaseInsensitiveFs ? openLowerCssPath : diskDefaultCssPath;
            string targetThemePath = isCaseInsensitiveFs ? openUpperThemeCssPath : diskThemeCssPath;

            var openDocs = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [homePath] = homeMarkup,
                [targetCssPath] = openLowerCss,
                [targetThemePath] = openUpperThemeCss,
            };

            string targetCssUri = PositionMapper.FilePathToUri(targetCssPath);
            string targetThemeUri = PositionMapper.FilePathToUri(targetThemePath);
            string diskCssUri = PositionMapper.FilePathToUri(diskDefaultCssPath);
            string diskThemeUri = PositionMapper.FilePathToUri(diskThemeCssPath);

            // Verify system identity preserves disk casing while FilePath uses the matched live open path.
            StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(homeDoc, openDocs, throwOnReadError: true, CancellationToken.None);
            var singleStyle = Assert.Single(ctx.SourceFiles);
            Assert.Equal(targetCssPath, singleStyle.Path);
            Assert.Equal("Default", singleStyle.SystemName);

            // 1. Class rename emits edits under the live open stylesheet URI with shifted line 3.
            LspPosition surfacePos = PosOf(homeMarkup, homeMarkup.IndexOf("surface", StringComparison.Ordinal) + 2);
            LspWorkspaceEdit clsEdit = await StylesheetRenameHandler.HandleRenameAsync(
                homeDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = surfacePos, NewName = "panel" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(clsEdit.Changes.ContainsKey(targetCssUri));
            if (isCaseInsensitiveFs)
            {
                Assert.False(clsEdit.Changes.ContainsKey(diskCssUri));
            }

            LspTextEdit cssLineEdit = Assert.Single(clsEdit.Changes[targetCssUri]);
            Assert.Equal(3, cssLineEdit.Range.Start.Line);
            Assert.Equal("\n\n\n.panel { padding: 8px; }\nButton { color: var(--color-brand); }\n", ApplyEdits(openLowerCss, clsEdit.Changes[targetCssUri]));

            // 2. Theme token rename emits edits under BOTH the live open theme URI (line 3) AND live open stylesheet URI (line 4).
            LspPosition brandPos = PosOf(homeMarkup, homeMarkup.IndexOf("bg-brand", StringComparison.Ordinal) + 5);
            LspWorkspaceEdit themeEdit = await StylesheetRenameHandler.HandleRenameAsync(
                homeDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = homeDoc.Uri }, Position = brandPos, NewName = "--color-accent-brand" },
                workspace,
                openDocs,
                CancellationToken.None);

            Assert.True(themeEdit.Changes.ContainsKey(targetThemeUri));
            Assert.True(themeEdit.Changes.ContainsKey(targetCssUri));
            if (isCaseInsensitiveFs)
            {
                Assert.False(themeEdit.Changes.ContainsKey(diskThemeUri));
                Assert.False(themeEdit.Changes.ContainsKey(diskCssUri));
            }

            LspTextEdit themeLineEdit = Assert.Single(themeEdit.Changes[targetThemeUri]);
            Assert.Equal(3, themeLineEdit.Range.Start.Line);
            Assert.Equal("\n\n@theme {\n    --color-accent-brand: #3b82f6;\n}\n", ApplyEdits(openUpperThemeCss, themeEdit.Changes[targetThemeUri]));

            LspTextEdit styleVarEdit = Assert.Single(themeEdit.Changes[targetCssUri]);
            Assert.Equal(4, styleVarEdit.Range.Start.Line);
            Assert.Contains("var(--color-accent-brand)", ApplyEdits(openLowerCss, themeEdit.Changes[targetCssUri]), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task H18_AliasingLiteralInclude_DeduplicatesEdits_AndConflictingDualOpenAliasesReject()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-h18-alias-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            string pagesDir = Path.Combine(tempDir, "Pages");
            Directory.CreateDirectory(stylesDir);
            Directory.CreateDirectory(pagesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Pages/*.ravia" />
                    <AdditionalFiles Include="Pages/home.ravia" />
                  </ItemGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string upperHomePath = Path.Combine(pagesDir, "Home.ravia");
            string lowerHomePath = Path.Combine(pagesDir, "home.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            const string diskHomeMarkup = "<Box Class=\"surface\" />\n";
            const string openLowerHomeMarkup = "\n\n<Box Class=\"surface\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(upperHomePath, diskHomeMarkup);

            ProjectDiscovery.Invalidate();
            bool isCaseInsensitiveFs = File.Exists(lowerHomePath);

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            LspPosition surfacePos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);

            if (isCaseInsensitiveFs)
            {
                string upperHomeUri = PositionMapper.FilePathToUri(upperHomePath);
                string lowerHomeUri = PositionMapper.FilePathToUri(lowerHomePath);

                // (a) Literal include `Pages/home.ravia` + disk walk `Pages/Home.ravia` must emit ONE edit entry under `home.ravia`.
                var singleOpen = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
                {
                    [defaultCssPath] = defaultCss,
                    [lowerHomePath] = openLowerHomeMarkup,
                };

                LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                    cssDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = surfacePos, NewName = "panel" },
                    workspace,
                    singleOpen,
                    CancellationToken.None);

                Assert.Equal(2, edit.Changes.Count);
                Assert.True(edit.Changes.ContainsKey(lowerHomeUri));
                Assert.False(edit.Changes.ContainsKey(upperHomeUri));
                LspTextEdit pageEdit = Assert.Single(edit.Changes[lowerHomeUri]);
                Assert.Equal(2, pageEdit.Range.Start.Line);
                Assert.Equal("\n\n<Box Class=\"panel\" />\n", ApplyEdits(openLowerHomeMarkup, edit.Changes[lowerHomeUri]));

                // (b) Two simultaneously open buffers aliasing one physical file with conflicting text -> rejected with -32602.
                var conflictingDualOpen = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
                {
                    [defaultCssPath] = defaultCss,
                    [upperHomePath] = diskHomeMarkup,
                    [lowerHomePath] = openLowerHomeMarkup,
                };

                LspRequestException ex = await Assert.ThrowsAsync<LspRequestException>(() => StylesheetRenameHandler.HandleRenameAsync(
                    cssDoc,
                    new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = surfacePos, NewName = "panel" },
                    workspace,
                    conflictingDualOpen,
                    CancellationToken.None));
                Assert.Equal(-32602, ex.ErrorCode);
            }

            // (c) Distinct virtual case siblings remain separate and are NOT rejected.
            string vRoot = "/virtual/h18-distinct-siblings";
            string vCssPath = Path.Combine(vRoot, "Styles", "Default.ravia.css");
            string vUpper = Path.Combine(vRoot, "Home.ravia");
            string vLower = Path.Combine(vRoot, "home.ravia");
            using var vWorkspace = new DirectCompilationWorkspace(
                extraReferences: [RaviaCoreRef],
                inMemoryStylesheetFiles: new Dictionary<string, string>(StylesheetPathComparer.ExactComparer) { [vCssPath] = defaultCss });
            OpenDocument vCssDoc = store.Upsert(PositionMapper.FilePathToUri(vCssPath), 1, defaultCss);
            var vOpenDocs = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer)
            {
                [vCssPath] = defaultCss,
                [vUpper] = diskHomeMarkup,
                [vLower] = openLowerHomeMarkup,
            };

            LspWorkspaceEdit vEdit = await StylesheetRenameHandler.HandleRenameAsync(
                vCssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = vCssDoc.Uri }, Position = surfacePos, NewName = "panel" },
                vWorkspace,
                vOpenDocs,
                CancellationToken.None);

            Assert.True(vEdit.Changes.ContainsKey(PositionMapper.FilePathToUri(vUpper)));
            Assert.True(vEdit.Changes.ContainsKey(PositionMapper.FilePathToUri(vLower)));
            Assert.Equal(0, Assert.Single(vEdit.Changes[PositionMapper.FilePathToUri(vUpper)]).Range.Start.Line);
            Assert.Equal(2, Assert.Single(vEdit.Changes[PositionMapper.FilePathToUri(vLower)]).Range.Start.Line);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M51_DidOpenAndDidCloseImports_RefreshesDependentCompletionAndPrepareRename()
    {
        MetadataReference acmeRef = CompileToMemoryReference("Acme.M51Controls", """
            using Ravia;
            [assembly: RaviaStyleLibraryAlias("Acme")]
            [assembly: RaviaStyleManifest("Acme/Meter")]
            namespace Acme.Controls;
            [RaviaStyleTarget("Acme/Meter")]
            public sealed class Meter : RaviaComponent
            {
                [Parameter] public StyleVariantId StyleVariant { get; set; }
                public override void Render(scoped ref FrameBuilder b) { }
            }
            """);

        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m51-imports-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M51App</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string importsPath = Path.Combine(tempDir, "_Imports.ravia");
            string pagePath = Path.Combine(tempDir, "Page.ravia");

            const string defaultCss = "Acme/Meter.compact { padding: 4px; }\n";
            const string pageMarkup = "<Meter StyleVariant=\"compact\" />\n";

            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(importsPath, string.Empty);
            File.WriteAllText(pagePath, pageMarkup);

            ProjectDiscovery.Invalidate();

            string cssUri = PositionMapper.FilePathToUri(defaultCssPath);
            string importsUri = PositionMapper.FilePathToUri(importsPath);
            string pageUri = PositionMapper.FilePathToUri(pagePath);
            LspPosition variantPos = PosOf(pageMarkup, pageMarkup.IndexOf("compact", StringComparison.Ordinal) + 2);

            using var clientToServer = new AnonymousPipeServerStream(PipeDirection.Out);
            using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, clientToServer.ClientSafePipeHandle);
            using var serverOut = new AnonymousPipeServerStream(PipeDirection.Out);
            using var clientFromServer = new AnonymousPipeClientStream(PipeDirection.In, serverOut.ClientSafePipeHandle);
            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef, acmeRef]);

            var serverTransport = new LspTransport(serverIn, serverOut);
            var clientTransport = new LspTransport(clientFromServer, clientToServer);
            using var server = new RaviaLspServer(serverTransport, workspace);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Task<int> serverTask = Task.Run(() => server.RunAsync(cts.Token));

            async Task<JsonRpcMessage> ReadResponseByIdAsync(int expectedId)
            {
                while (true)
                {
                    JsonRpcMessage? msg = await clientTransport.ReadMessageAsync(cts.Token);
                    Assert.NotNull(msg);
                    if (msg!.Id.HasValue && msg.Id.Value.ValueKind == JsonValueKind.Number && msg.Id.Value.GetInt32() == expectedId)
                    {
                        return msg;
                    }
                }
            }

            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
            _ = await ReadResponseByIdAsync(1);

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = cssUri, languageId = "ravia-css", version = 1, text = defaultCss } },
            });
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = pageUri, languageId = "ravia", version = 1, text = pageMarkup } },
            });

            // 1. Open dirty _Imports.ravia adding @using Acme.Controls AFTER Page.ravia is already open.
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didOpen",
                @params = new { textDocument = new { uri = importsUri, languageId = "ravia", version = 1, text = "@using Acme.Controls\n" } },
            });

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 2,
                method = "textDocument/completion",
                @params = new { textDocument = new { uri = pageUri }, position = new { line = variantPos.Line, character = variantPos.Character } },
            });
            JsonRpcMessage compOpenMsg = await ReadResponseByIdAsync(2);
            Assert.Null(compOpenMsg.Error);
            LspCompletionList? compOpen = compOpenMsg.Result is JsonElement compOpenEl
                ? compOpenEl.Deserialize<LspCompletionList>(LspJson.Options)
                : null;
            Assert.NotNull(compOpen);
            Assert.Contains(compOpen!.Items, item => item.Label == "compact");

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "textDocument/prepareRename",
                @params = new { textDocument = new { uri = pageUri }, position = new { line = variantPos.Line, character = variantPos.Character } },
            });
            JsonRpcMessage prepOpenMsg = await ReadResponseByIdAsync(3);
            Assert.Null(prepOpenMsg.Error);
            PrepareRenameResult? prepOpen = prepOpenMsg.Result is JsonElement prepOpenEl && prepOpenEl.ValueKind != JsonValueKind.Null
                ? prepOpenEl.Deserialize<PrepareRenameResult>(LspJson.Options)
                : null;
            Assert.NotNull(prepOpen);
            Assert.Equal("compact", prepOpen!.Placeholder);

            // 2. Close _Imports.ravia without saving -> BOTH completion and prepareRename revert cleanly.
            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                method = "textDocument/didClose",
                @params = new { textDocument = new { uri = importsUri } },
            });

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 4,
                method = "textDocument/completion",
                @params = new { textDocument = new { uri = pageUri }, position = new { line = variantPos.Line, character = variantPos.Character } },
            });
            JsonRpcMessage compClosedMsg = await ReadResponseByIdAsync(4);
            Assert.Null(compClosedMsg.Error);
            LspCompletionList? compClosed = compClosedMsg.Result is JsonElement compClosedEl
                ? compClosedEl.Deserialize<LspCompletionList>(LspJson.Options)
                : null;
            Assert.NotNull(compClosed);
            Assert.DoesNotContain(compClosed!.Items, item => item.Label == "compact");

            WriteLspMessage(clientToServer, new
            {
                jsonrpc = "2.0",
                id = 5,
                method = "textDocument/prepareRename",
                @params = new { textDocument = new { uri = pageUri }, position = new { line = variantPos.Line, character = variantPos.Character } },
            });
            JsonRpcMessage prepClosedMsg = await ReadResponseByIdAsync(5);
            Assert.Null(prepClosedMsg.Error);
            PrepareRenameResult? prepClosed = prepClosedMsg.Result is JsonElement prepClosedEl && prepClosedEl.ValueKind != JsonValueKind.Null
                ? prepClosedEl.Deserialize<PrepareRenameResult>(LspJson.Options)
                : null;
            Assert.Null(prepClosed);

            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", id = 6, method = "shutdown" });
            WriteLspMessage(clientToServer, new { jsonrpc = "2.0", method = "exit" });
            await serverTask;
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task M52_EvaluatorSeedsWellKnownMsBuildProjectProperties_ExcludesMatchingItemsInRename()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-m52-msbuild-props-" + Guid.NewGuid().ToString("N"));
        try
        {
            string stylesDir = Path.Combine(tempDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(tempDir, "App.csproj");
            File.WriteAllText(csprojPath, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
                  <Choose>
                    <When Condition="'$(MSBuildProjectName)' == 'App'">
                      <ItemGroup>
                        <AdditionalFiles Remove="Excluded.ravia" Condition="Exists('$(MSBuildProjectName).csproj')" />
                        <AdditionalFiles Remove="ExcludedByMeta.ravia" Condition="'$(MSBuildProjectFile)' == 'App.csproj' and '$(MSBuildProjectExtension)' == '.csproj' and Exists('$(MSBuildProjectFullPath)') and Exists('$(MSBuildThisFileDirectory)Kept.ravia') and Exists('$(ProjectDir)Kept.ravia')" />
                      </ItemGroup>
                    </When>
                  </Choose>
                </Project>
                """);

            string defaultCssPath = Path.Combine(stylesDir, "Default.ravia.css");
            string excludedPath = Path.Combine(tempDir, "Excluded.ravia");
            string excludedByMetaPath = Path.Combine(tempDir, "ExcludedByMeta.ravia");
            string keptPath = Path.Combine(tempDir, "Kept.ravia");

            const string defaultCss = ".surface { padding: 8px; }\n";
            File.WriteAllText(defaultCssPath, defaultCss);
            File.WriteAllText(excludedPath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(excludedByMetaPath, "<Box Class=\"surface\" />\n");
            File.WriteAllText(keptPath, "<Box Class=\"surface\" />\n");

            ProjectDiscovery.Invalidate();

            using var workspace = new DirectCompilationWorkspace(extraReferences: [RaviaCoreRef]);
            var store = new DocumentStore();
            OpenDocument cssDoc = store.Upsert(PositionMapper.FilePathToUri(defaultCssPath), 1, defaultCss);
            LspPosition surfacePos = PosOf(defaultCss, defaultCss.IndexOf("surface", StringComparison.Ordinal) + 2);

            LspWorkspaceEdit edit = await StylesheetRenameHandler.HandleRenameAsync(
                cssDoc,
                new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = cssDoc.Uri }, Position = surfacePos, NewName = "panel" },
                workspace,
                new Dictionary<string, string>(StylesheetPathComparer.ExactComparer) { [defaultCssPath] = defaultCss },
                CancellationToken.None);

            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(defaultCssPath)));
            Assert.True(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(keptPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedPath)));
            Assert.False(edit.Changes.ContainsKey(PositionMapper.FilePathToUri(excludedByMetaPath)));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void WriteLspMessage(Stream output, object payload)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, LspJson.Options);
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {json.Length}\r\n\r\n");
        output.Write(header, 0, header.Length);
        output.Write(json, 0, json.Length);
        output.Flush();
    }
}
