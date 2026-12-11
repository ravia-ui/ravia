using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class LaneBW1LocalizationLspTests
{
    [Fact]
    public async Task MustFail7_Lsp_GeneratedCatalog_CompletionHoverViewUnwrappedDefinitionAndWatchedFileRefresh()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_b1_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            string l10nDir = Path.Combine(tempDir, "l10n");
            Directory.CreateDirectory(l10nDir);

            File.WriteAllText(Path.Combine(tempDir, "Demo.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>DemoApp</RootNamespace>
                  </PropertyGroup>
                </Project>
                """);

            string enArbPath = Path.Combine(l10nDir, "app_en.arb");
            const string enArbV1 = """
                {
                  "@@locale": "en",
                  "pageTitle": "Welcome Home",
                  "@pageTitle": {
                    "description": "Primary greeting banner"
                  },
                  "itemsCount": "{count, plural, =0{No items} one{# item} other{# items}}",
                  "@itemsCount": {
                    "description": "Summary of selected items",
                    "placeholders": {
                      "count": { "type": "int" }
                    }
                  }
                }
                """;
            File.WriteAllText(enArbPath, enArbV1);

            string pagePath = Path.Combine(tempDir, "Home.ravia");
            const string pageText = """
                @inject AppStrings L

                <Col Class="p-4">
                    <Text>@L.PageTitle</Text>
                    <Text>@L.ItemsCount(_count)</Text>
                    <Text>@AppStrings.For(Localization).ItemsCount(_count)</Text>
                </Col>

                @code {
                    private int _count = 3;
                }
                """;
            File.WriteAllText(pagePath, pageText);

            var store = new DocumentStore();
            string pageUri = PositionMapper.FilePathToUri(pagePath);
            OpenDocument doc = store.Upsert(pageUri, 1, pageText);

            using var workspace = new DirectCompilationWorkspace();

            // 1. Diagnostics: zero Roslyn errors for @inject AppStrings L, @L.ItemsCount, and AppStrings.For(Localization).ItemsCount.
            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, d => d.Severity == 1);

            // 2. Completion: typing "@L." suggests PageTitle and ItemsCount!
            string completionText = pageText.Replace("@L.PageTitle", "@L.", StringComparison.Ordinal);
            OpenDocument compDoc = store.Upsert(pageUri, 2, completionText);
            int dotPos = completionText.IndexOf("@L.", StringComparison.Ordinal) + 3;
            LspCompletionList compList = await CompletionHandler.HandleAsync(
                compDoc,
                compDoc.Positions.GetPosition(dotPos),
                workspace,
                CancellationToken.None);
            Assert.Contains(compList.Items, i => i.Label == "PageTitle");
            Assert.Contains(compList.Items, i => i.Label == "ItemsCount");

            // Restore valid doc for hover & definition checks.
            doc = store.Upsert(pageUri, 3, pageText);

            // 3. Hover on @L.ItemsCount shows XML doc preview from template ARB!
            int hoverOffset = pageText.IndexOf("ItemsCount(_count)", StringComparison.Ordinal) + 2;
            LspHover? hover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc,
                doc.Positions.GetPosition(hoverOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(hover);
            Assert.Contains("Summary of selected items", hover!.Contents.Value, StringComparison.Ordinal);

            // 4. Go-to-Definition on @L.ItemsCount jumps to exact 0-based UTF-16 line & columns in app_en.arb!
            LspLocation? defDirect = await NavigationAndHoverHandler.HandleDefinitionAsync(
                doc,
                doc.Positions.GetPosition(hoverOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(defDirect);
            Assert.Equal(PositionMapper.FilePathToUri(enArbPath), defDirect!.Value.Uri);
            string[] arbLines = enArbV1.Split('\n');
            int expectedKeyLine = Array.FindIndex(arbLines, l => l.Contains("\"itemsCount\"", StringComparison.Ordinal));
            int expectedStartChar = arbLines[expectedKeyLine].IndexOf("\"itemsCount\"", StringComparison.Ordinal);
            int expectedEndChar = expectedStartChar + "\"itemsCount\"".Length;
            Assert.Equal(expectedKeyLine, defDirect.Value.Range.Start.Line);
            Assert.Equal(expectedStartChar, defDirect.Value.Range.Start.Character);
            Assert.Equal(expectedEndChar, defDirect.Value.Range.End.Character);

            // 5. Go-to-Definition on AppStrings.For(Localization).ItemsCount unwraps nested View struct to exact same .arb location!
            int viewOffset = pageText.IndexOf("For(Localization).ItemsCount", StringComparison.Ordinal) + "For(Localization).".Length + 2;
            LspLocation? defView = await NavigationAndHoverHandler.HandleDefinitionAsync(
                doc,
                doc.Positions.GetPosition(viewOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(defView);
            Assert.Equal(defDirect.Value.Uri, defView!.Value.Uri);
            Assert.Equal(expectedKeyLine, defView.Value.Range.Start.Line);
            Assert.Equal(expectedStartChar, defView.Value.Range.Start.Character);
            Assert.Equal(expectedEndChar, defView.Value.Range.End.Character);

            // 6. Watched .arb file change invalidates ProjectDiscovery & workspace and surfaces new key immediately!
            Assert.True(ProjectDiscovery.IsImportsOrThemeFile(enArbPath));
            const string enArbV2 = """
                {
                  "@@locale": "en",
                  "pageTitle": "Welcome Home",
                  "itemsCount": "{count, plural, one{# item} other{# items}}",
                  "freshKey": "Freshly Added"
                }
                """;
            File.WriteAllText(enArbPath, enArbV2);
            ProjectDiscovery.Invalidate(enArbPath);
            workspace.InvalidateFile(enArbPath);

            string pageWithFreshKey = pageText.Replace("@L.PageTitle", "@L.FreshKey", StringComparison.Ordinal);
            OpenDocument updatedDoc = store.Upsert(pageUri, 4, pageWithFreshKey);
            List<LspDiagnostic> refreshedDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(updatedDoc, workspace, CancellationToken.None);
            Assert.DoesNotContain(refreshedDiags, d => d.Severity == 1);
        }
        finally
        {
            ProjectDiscovery.Invalidate();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    [Fact]
    public async Task Coverage_LocalizationProjectHelper_CustomMetadataGlobsAndDisabledDefaults()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia_lsp_l10n_cov_{Guid.NewGuid():N}");
        string customDir = Path.Combine(tempDir, "custom");
        string nestedDir = Path.Combine(tempDir, "extra", "sub");
        string ignoredDir = Path.Combine(tempDir, "ignored");
        Directory.CreateDirectory(customDir);
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(ignoredDir);

        try
        {
            string csprojPath = Path.Combine(tempDir, "CustomL10nApp.csproj");
            File.WriteAllText(
                csprojPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>CustomL10nApp</RootNamespace>
                    <RaviaLocalizationDefaultLocale>en</RaviaLocalizationDefaultLocale>
                    <RaviaLocalizationClassName>DefaultStrings</RaviaLocalizationClassName>
                    <RaviaLocalizationNamespace>CustomL10nApp.I18n</RaviaLocalizationNamespace>
                    <EnableDefaultRaviaLocalizationItems>false</EnableDefaultRaviaLocalizationItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaLocalization Include="custom/*.arb" ClassName="CheckoutStrings" Namespace="CustomL10nApp.Checkout" IsTemplate="true" />
                    <RaviaLocalization Include="extra/**/*.ravia.l10n.json">
                      <ClassName>ExtraStrings</ClassName>
                      <Namespace>CustomL10nApp.Extra</Namespace>
                      <Locale>en</Locale>
                    </RaviaLocalization>
                    <RaviaLocalization Include="missing_dir/*.arb" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(customDir, "checkout_en.arb"), """{ "@@locale": "en", "payNow": "Pay now" }""");
            File.WriteAllText(Path.Combine(nestedDir, "extra_en.ravia.l10n.json"), """{ "locale": "en", "messages": { "banner": "Promo" } }""");
            File.WriteAllText(Path.Combine(ignoredDir, "ignored_en.arb"), """{ "@@locale": "en", "hidden": "Hidden" }""");

            string pagePath = Path.Combine(tempDir, "Home.ravia");
            const string pageText = """
                @using CustomL10nApp.Checkout
                @using CustomL10nApp.Extra
                @inject CheckoutStrings Checkout
                @inject ExtraStrings Extra

                <Col>
                  <Text>@Checkout.PayNow</Text>
                  <Text>@Extra.Banner</Text>
                </Col>
                """;
            File.WriteAllText(pagePath, pageText);

            var store = new DocumentStore();
            string pageUri = PositionMapper.FilePathToUri(pagePath);
            OpenDocument doc = store.Upsert(pageUri, 1, pageText);
            using var workspace = new DirectCompilationWorkspace();

            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, d => d.Severity == 1);

            int payOffset = pageText.IndexOf("PayNow", StringComparison.Ordinal) + 2;
            LspLocation? defPay = await NavigationAndHoverHandler.HandleDefinitionAsync(
                doc,
                doc.Positions.GetPosition(payOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(defPay);
            Assert.Equal(PositionMapper.FilePathToUri(Path.Combine(customDir, "checkout_en.arb")), defPay!.Value.Uri);
        }
        finally
        {
            ProjectDiscovery.Invalidate();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
