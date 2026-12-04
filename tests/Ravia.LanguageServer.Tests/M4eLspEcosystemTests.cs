using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M4eLspEcosystemTests
{
    [Fact]
    public async Task ExternalAssemblyXmlDocs_RenderInHoverAndCompletions_AndProjectAssetsJsonResolvesThem()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m4e_lsp_xmldoc_" + Guid.NewGuid().ToString("N"));
        try
        {
            string pkgFolder = Path.Combine(tempDir, "packages");
            string libDir = Path.Combine(pkgFolder, "acme.widgets", "1.0.0", "lib", "net11.0");
            string appDir = Path.Combine(tempDir, "app");
            string objDir = Path.Combine(appDir, "obj");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(objDir);

            // Compile an external component library DLL + sibling .xml documentation file.
            const string libSource = """
                using Ravia;

                namespace Acme.Widgets;

                /// <summary>Renders a fancy <c>AcmeBadge</c> banner with <see cref="T:Ravia.ColorToken"/>.</summary>
                /// <remarks>Zero-GC portable component shipped in a NuGet package.</remarks>
                public sealed class AcmeBadge : RaviaComponent
                {
                    /// <summary>Primary badge label shown to users.</summary>
                    [Parameter]
                    public string BadgeTitle { get; set; } = string.Empty;

                    /// <summary>Computes a display code for <paramref name="seed"/>.</summary>
                    /// <param name="seed">Numeric seed value.</param>
                    /// <returns>Formatted badge identifier.</returns>
                    public static string FormatBadgeCode(int seed) => seed.ToString();

                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
                """;

            string dllPath = Path.Combine(libDir, "Acme.Widgets.dll");
            string xmlPath = Path.Combine(libDir, "Acme.Widgets.xml");

            CSharpCompilation libComp = CSharpCompilation.Create(
                "Acme.Widgets",
                [CSharpSyntaxTree.ParseText(libSource, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
                [
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                    MetadataReference.CreateFromFile(typeof(RaviaComponent).Assembly.Location),
                ],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using (FileStream dllStream = File.Create(dllPath))
            using (FileStream xmlStream = File.Create(xmlPath))
            {
                var emitResult = libComp.Emit(dllStream, xmlDocumentationStream: xmlStream);
                Assert.True(emitResult.Success);
            }

            // Write obj/project.assets.json pointing at the local NuGet package folder.
            string escapedPkgFolder = pkgFolder.Replace("\\", "\\\\");
            File.WriteAllText(Path.Combine(objDir, "project.assets.json"), $$"""
                {
                  "version": 3,
                  "targets": {
                    "net11.0": {
                      "Acme.Widgets/1.0.0": {
                        "type": "package",
                        "compile": {
                          "lib/net11.0/Acme.Widgets.dll": {}
                        }
                      }
                    }
                  },
                  "libraries": {
                    "Acme.Widgets/1.0.0": {
                      "type": "package",
                      "path": "acme.widgets/1.0.0"
                    }
                  },
                  "packageFolders": {
                    "{{escapedPkgFolder}}": {}
                  }
                }
                """);

            File.WriteAllText(Path.Combine(appDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>DemoApp</RootNamespace>
                    <PackageId>DemoApp</PackageId>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaUsing Include="Acme.Widgets" />
                    <RaviaAsset Include="assets/icons/star.svg" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(appDir, "_Imports.ravia"), "@inject ILocalization L\n");
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.json"), """
                { "colors": { "brand-teal": { "light": "#0D9488", "dark": "#2DD4BF" } } }
                """);

            string pagePath = Path.Combine(appDir, "Home.ravia");
            const string pageText = """
                <Col Class="p-4 bg-brand-teal/50">
                    <Icon Src="asset://DemoApp/assets/icons/star.svg" Class="w-5 h-5" />
                    <AcmeBadge BadgeTitle="@AcmeBadge.FormatBadgeCode(7)" />
                    <Text>@L["hello"]</Text>
                </Col>
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            // 1. Zero false-positive RAV021 / RAV010 diagnostics (local <RaviaAsset>, custom @theme, _Imports, <RaviaUsing>).
            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, d => d.Code is "RAV021" or "RAV010");

            // 2. Hover on external NuGet type `AcmeBadge` returns formatted XML <summary> + <remarks>.
            int badgeOffset = pageText.IndexOf("AcmeBadge", StringComparison.Ordinal) + 2;
            LspHover? typeHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc,
                doc.Positions.GetPosition(badgeOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(typeHover);
            Assert.Contains("AcmeBadge", typeHover!.Contents.Value, StringComparison.Ordinal);
            Assert.Contains("Zero-GC portable component", typeHover.Contents.Value, StringComparison.Ordinal);

            // 3. Hover on custom @theme token `bg-brand-teal/50` describes custom slot.
            int themeTokOffset = pageText.IndexOf("bg-brand-teal/50", StringComparison.Ordinal) + 4;
            LspHover? themeHover = await NavigationAndHoverHandler.HandleHoverAsync(
                doc,
                doc.Positions.GetPosition(themeTokOffset),
                workspace,
                CancellationToken.None);
            Assert.NotNull(themeHover);
            Assert.Contains("brand-teal", themeHover!.Contents.Value, StringComparison.Ordinal);

            // 4. Attribute completion on `<AcmeBadge ` includes `BadgeTitle` with XML doc summary.
            string attrProbe = "<AcmeBadge Bad";
            OpenDocument attrDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(appDir, "AttrProbe.ravia")), 1, attrProbe);
            LspCompletionList attrList = await CompletionHandler.HandleAsync(
                attrDoc,
                new LspPosition(0, attrProbe.Length),
                workspace,
                CancellationToken.None);
            LspCompletionItem? titleItem = attrList.Items?.FirstOrDefault(i => i.Label == "BadgeTitle");
            Assert.NotNull(titleItem);
            Assert.Contains("Primary badge label", titleItem!.Documentation?.Value ?? string.Empty, StringComparison.Ordinal);

            // 5. Tailwind completion includes custom @theme token `bg-brand-teal`, and `@in` suggests `inject`.
            string twProbe = "<Box Class=\"bg-brand\" />";
            OpenDocument twDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(appDir, "TwProbe.ravia")), 1, twProbe);
            LspCompletionList twList = await CompletionHandler.HandleAsync(
                twDoc,
                new LspPosition(0, twProbe.IndexOf("bg-brand", StringComparison.Ordinal) + "bg-brand".Length),
                workspace,
                CancellationToken.None);
            Assert.Contains(twList.Items!, i => i.Label == "bg-brand-teal");

            OpenDocument dirDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(appDir, "DirProbe.ravia")), 1, "@inj");
            LspCompletionList dirList = await CompletionHandler.HandleAsync(
                dirDoc,
                new LspPosition(0, 4),
                workspace,
                CancellationToken.None);
            Assert.Contains(dirList.Items!, i => i.Label == "inject");

            // 6. Exercise XmlDocFormatter tags (<code>, <para>, <see langword/href>, <typeparamref>, malformed fallback) & EnsureProjectReferencesHaveXmlDocs.
            string? rich = XmlDocFormatter.FormatXml(
                "<member><summary>Uses <see langword=\"true\"/> and <typeparamref name=\"T\"/>.<para>Second paragraph with <see href=\"https://ravia-ui.dev\"/>.</para><code>var x = 1;</code></summary><param name=\"p\">Param <c>p</c>.</param><returns>Done.</returns><remarks>Note.</remarks></member>");
            Assert.NotNull(rich);
            Assert.Contains("`true`", rich!, StringComparison.Ordinal);
            Assert.Contains("`T`", rich!, StringComparison.Ordinal);
            Assert.Contains("```csharp", rich!, StringComparison.Ordinal);
            Assert.Contains("**Parameters**", rich!, StringComparison.Ordinal);
            Assert.Contains("**Returns:**", rich!, StringComparison.Ordinal);
            Assert.Null(XmlDocFormatter.FormatXml("   "));
            Assert.NotNull(XmlDocFormatter.FormatXml("<summary>Fragment</summary>"));
            XmlDocumentationResolver.InvalidateCache();
            XmlDocumentationProvider? initialXml = XmlDocumentationResolver.TryGetXmlProviderForAssembly(dllPath);
            Assert.NotNull(initialXml);
            Assert.Null(XmlDocumentationResolver.TryGetXmlProviderForAssembly(null));

            // Modifying sibling .xml updates its mtime and refreshes the cached XmlDocumentationProvider without manual invalidation.
            string siblingXmlPath = Path.ChangeExtension(dllPath, ".xml");
            File.SetLastWriteTimeUtc(siblingXmlPath, File.GetLastWriteTimeUtc(siblingXmlPath).AddSeconds(5));
            XmlDocumentationProvider? reloadedXml = XmlDocumentationResolver.TryGetXmlProviderForAssembly(dllPath);
            Assert.NotNull(reloadedXml);
            Assert.NotSame(initialXml, reloadedXml);

            // Tag completion for NuGet component <AcmeBadge surfaces its XML <summary> documentation.
            string tagCompProbe = "<AcmeB";
            OpenDocument tagCompDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(appDir, "TagComp.ravia")), 1, tagCompProbe);
            LspCompletionList tagCompList = await CompletionHandler.HandleAsync(
                tagCompDoc,
                new LspPosition(0, tagCompProbe.Length),
                workspace,
                CancellationToken.None);
            LspCompletionItem? widgetTagItem = tagCompList.Items?.FirstOrDefault(i => i.Label == "AcmeBadge");
            Assert.NotNull(widgetTagItem);
            Assert.NotNull(widgetTagItem!.Documentation);
            Assert.Contains("Acme", widgetTagItem.Documentation!.Value, StringComparison.Ordinal);

            // 7. EnsureProjectReferencesHaveXmlDocs upgrades a bare PortableExecutableReference with sibling .xml.
            using var adhoc = new AdhocWorkspace();
            Project proj = adhoc.AddProject("XmlDocUpgradeTest", LanguageNames.CSharp)
                .AddMetadataReference(MetadataReference.CreateFromFile(dllPath));
            Project upgraded = XmlDocumentationResolver.EnsureProjectReferencesHaveXmlDocs(proj);
            Assert.NotSame(proj, upgraded);
            Assert.NotEmpty(upgraded.MetadataReferences);

            // 8. ProjectDiscovery wildcard <RaviaAsset Include="assets/**" />, LogicalName/Link precedence, ravia.theme.css, and live _Imports refresh.
            Directory.CreateDirectory(Path.Combine(appDir, "assets", "icons"));
            Directory.CreateDirectory(Path.Combine(appDir, "shared", "sub"));
            File.WriteAllText(Path.Combine(appDir, "assets", "icons", "star.svg"), "<svg viewBox=\"0 0 24 24\"><path d=\"M0 0L10 10\"/></svg>");
            File.WriteAllText(Path.Combine(appDir, "shared", "sub", "badge.png"), "png");
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), "@theme { --color-accent-extra: #FF5500; }\n");
            File.WriteAllText(Path.Combine(appDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>DemoApp</RootNamespace>
                    <AssemblyName>DemoApp</AssemblyName>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaUsing Include="Acme.Widgets" />
                    <RaviaAsset Include="assets/**" />
                    <RaviaAsset Include="raw/icon.svg" LogicalName="\assets\icons\custom-logical.svg" Link="assets/icons/ignored-link.svg" />
                    <RaviaAsset Include="raw/logo.png">
                      <Link>assets/linked-logo.png</Link>
                    </RaviaAsset>
                    <RaviaAsset Include="shared/**" Link="assets/shared/%(RecursiveDir)%(Filename)%(Extension)" />
                  </ItemGroup>
                </Project>
                """);
            ProjectDiscovery.Invalidate(Path.Combine(appDir, "App.csproj"));
            DiscoveredProjectInfo refreshed = ProjectDiscovery.DiscoverForFile(pagePath);
            string[] discoveredAssets = [.. Enumerable.Range(0, refreshed.LocalAssets.Length).Select(i => refreshed.LocalAssets[i])];
            Assert.Contains("assets/icons/star.svg", discoveredAssets);
            Assert.Contains("assets/icons/custom-logical.svg", discoveredAssets);
            Assert.Contains("assets/linked-logo.png", discoveredAssets);
            Assert.Contains("assets/shared/sub/badge.png", discoveredAssets);
            Assert.DoesNotContain("raw/icon.svg", discoveredAssets);
            Assert.DoesNotContain("assets/icons/ignored-link.svg", discoveredAssets);
            Assert.DoesNotContain("raw/logo.png", discoveredAssets);

            string customAssetProbePath = Path.Combine(appDir, "CustomAssetProbe.ravia");
            string customAssetProbeText = """
                <Row>
                    <Icon Src="asset://DemoApp/assets/icons/custom-logical.svg" />
                    <Image Src="asset://DemoApp/assets/linked-logo.png" />
                    <Image Src="asset://DemoApp/assets/shared/sub/badge.png" />
                </Row>
                """;
            File.WriteAllText(customAssetProbePath, customAssetProbeText);
            OpenDocument customAssetDoc = store.Upsert(PositionMapper.FilePathToUri(customAssetProbePath), 1, customAssetProbeText);
            List<LspDiagnostic> customAssetDiags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(
                customAssetDoc,
                workspace,
                CancellationToken.None);
            Assert.DoesNotContain(customAssetDiags, d => d.Code == "RAV021");

            Assert.True(refreshed.CustomTheme.TryGetCustomColor("accent-extra", out _));
            Assert.True(ProjectDiscovery.IsImportsOrThemeFile(Path.Combine(appDir, "_Imports.ravia")));
            Assert.True(ProjectDiscovery.IsImportsOrThemeFile(Path.Combine(appDir, "ravia.theme.css")));
            List<OpenDocument> refreshedDocs = store.RefreshMetadata(Path.Combine(appDir, "_Imports.ravia"));
            Assert.NotEmpty(refreshedDocs);

            // 9. XmlDocumentationResolver edge cases: runtime-only package, _._ placeholder, project library skipped, malformed assets json.
            File.WriteAllText(Path.Combine(objDir, "project.assets.json"), $$"""
                {
                  "version": 3,
                  "targets": {
                    "net11.0/osx-arm64": {
                      "Acme.Widgets/1.0.0": {
                        "type": "package",
                        "runtime": {
                          "lib/net11.0/_._": {},
                          "lib/net11.0/Acme.Widgets.dll": {}
                        }
                      },
                      "LocalProj/1.0.0": {
                        "type": "project"
                      }
                    }
                  },
                  "libraries": {
                    "Acme.Widgets/1.0.0": { "type": "package", "path": "acme.widgets/1.0.0" },
                    "LocalProj/1.0.0": { "type": "project", "path": "../LocalProj/LocalProj.csproj" }
                  },
                  "packageFolders": { "{{escapedPkgFolder}}": {} }
                }
                """);
            List<string> runtimeDlls = XmlDocumentationResolver.DiscoverNuGetCompileAssemblies(appDir, preferredTfm: null);
            Assert.Contains(runtimeDlls, p => p.EndsWith("Acme.Widgets.dll", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(XmlDocumentationResolver.DiscoverNuGetCompileAssemblies(string.Empty, null));
            File.WriteAllText(Path.Combine(objDir, "project.assets.json"), "{ invalid json");
            Assert.Empty(XmlDocumentationResolver.DiscoverNuGetCompileAssemblies(appDir, "net11.0"));
        }
        finally
        {
            ProjectDiscovery.Invalidate();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
