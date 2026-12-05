using Ravia.LanguageServer.Handlers;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class M5a1LanguageServerTests
{
    [Fact]
    public async Task M5a1Primitives_ZeroCs0246Diagnostics_AndRaviaFontCompletionsAndHoverWork()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m5a1_lsp_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RootNamespace>M5a1LspDemo</RootNamespace>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaFont Include="assets/fonts/RaviaDisplay.ttf" Family="Ravia Display" />
                    <RaviaFont Include="assets/fonts/JetBrainsMono.ttf" />
                  </ItemGroup>
                </Project>
                """);

            string pagePath = Path.Combine(tempDir, "TypographyPage.ravia");
            const string pageText = """
                <SelectionArea Class="flex-col gap-2 font-[Ravia_Display]">
                    <RichText Class="text-sm">
                        <Span>Published by </Span>
                        <Span Class="font-bold underline" OnClick="@(() => Pick("ada"))">Ada</Span>
                    </RichText>
                    <SelectionOptOut Class="p-2">
                        <Text Selectable="false">Metadata</Text>
                    </SelectionOptOut>
                </SelectionArea>

                @code {
                    private string _picked = string.Empty;
                    private void Pick(string name) => _picked = name;
                }
                """;
            File.WriteAllText(pagePath, pageText);

            ProjectDiscovery.Invalidate();
            DiscoveredProjectInfo discovered = ProjectDiscovery.DiscoverForFile(pagePath);
            var fontList = new List<string>(discovered.LocalFonts.Length);
            for (int i = 0; i < discovered.LocalFonts.Length; i++)
            {
                fontList.Add(discovered.LocalFonts[i]);
            }

            Assert.Contains("Ravia Display", fontList);
            Assert.Contains("JetBrainsMono", fontList);

            using var workspace = new DirectCompilationWorkspace();
            var store = new DocumentStore();
            OpenDocument doc = store.Upsert(PositionMapper.FilePathToUri(pagePath), 1, pageText);

            // 1. Diagnostics: zero CS0246 / error diagnostics on SelectionArea, RichText, Span, SelectionOptOut!
            List<LspDiagnostic> diags = await DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
            Assert.DoesNotContain(diags, static d => d.Severity == 1);

            // 2. Tailwind completion inside Class="font-[" surfaces <RaviaFont> families.
            int fontTokenIdx = pageText.IndexOf("font-[Ravia_Display]", StringComparison.Ordinal);
            Assert.True(fontTokenIdx > 0);
            LspPosition fontPos = doc.Positions.GetPosition(fontTokenIdx + "font-[".Length);
            LspCompletionList fontCompletions = await CompletionHandler.HandleAsync(doc, fontPos, workspace, CancellationToken.None);
            Assert.Contains(fontCompletions.Items!, static i => i.Label == "font-[Ravia_Display]");
            Assert.Contains(fontCompletions.Items!, static i => i.Label == "font-[JetBrainsMono]");

            // 3. Hover over font-[Ravia_Display] describes the custom registered font family.
            LspHover? fontHover = await NavigationAndHoverHandler.HandleHoverAsync(doc, fontPos, workspace, CancellationToken.None);
            Assert.NotNull(fontHover);
            Assert.Contains("Ravia Display", fontHover!.Contents.Value, StringComparison.Ordinal);

            // 4. Tag completion for "<Rich" and "<Selection" surfaces new M5a.1 primitives.
            OpenDocument tagDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "TagProbe.ravia")), 1, "<Rich");
            LspCompletionList richTagCompletions = await CompletionHandler.HandleAsync(tagDoc, new LspPosition(0, 5), workspace, CancellationToken.None);
            Assert.Contains(richTagCompletions.Items!, static i => i.Label == "RichText");

            OpenDocument selDoc = store.Upsert(PositionMapper.FilePathToUri(Path.Combine(tempDir, "SelProbe.ravia")), 1, "<Selection");
            LspCompletionList selTagCompletions = await CompletionHandler.HandleAsync(selDoc, new LspPosition(0, 10), workspace, CancellationToken.None);
            Assert.Contains(selTagCompletions.Items!, static i => i.Label == "SelectionArea");
            Assert.Contains(selTagCompletions.Items!, static i => i.Label == "SelectionOptOut");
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
