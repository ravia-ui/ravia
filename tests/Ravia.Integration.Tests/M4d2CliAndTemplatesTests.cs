using System.Text.Json;
using Microsoft.CodeAnalysis;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
[Trait("Group", "templates")]
public sealed class M4d2CliAndTemplatesTests
{

    [Fact]
    public async Task RaviaTemplates_AndAppTargets_ConformToZeroMauiControlsAndZeroGcStarterInvariants()
    {
        string repoRoot = LocateRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app");
        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        Assert.True(File.Exists(templateJsonPath), $"Missing {templateJsonPath}");

        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            Assert.Equal("ravia", doc.RootElement.GetProperty("shortName").GetString());
            JsonElement symbols = doc.RootElement.GetProperty("symbols");
            Assert.True(symbols.TryGetProperty("split", out _));
            Assert.True(symbols.TryGetProperty("desktop-only", out _));
            Assert.True(symbols.TryGetProperty("ravia-repo", out _));
            Assert.True(symbols.TryGetProperty("app-id", out _));

            // Verify the --split source mapping into RaviaStarterApp.Shared excludes RaviaStarterApp.csproj while keeping shared App.cs (M12 --split --web CNG).
            JsonElement splitSharedSource = doc.RootElement.GetProperty("sources")
                .EnumerateArray()
                .Single(static s =>
                    s.TryGetProperty("condition", out JsonElement cond) &&
                    cond.GetString() == "(split)" &&
                    s.TryGetProperty("target", out JsonElement target) &&
                    target.GetString() == "./RaviaStarterApp.Shared");
            string[] splitExcludes = splitSharedSource.GetProperty("exclude")
                .EnumerateArray()
                .Select(static e => e.GetString() ?? string.Empty)
                .ToArray();
            Assert.Contains("RaviaStarterApp.csproj", splitExcludes);
            Assert.DoesNotContain("App.cs", splitExcludes);
        }

        Assert.False(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Shared", "App.cs")));

        // Verify zero Microsoft.Maui.Controls references across src/Ravia.App and templates/Ravia.Templates.
        string[] checkDirs = [Path.Combine(repoRoot, "src", "Ravia.App"), Path.Combine(repoRoot, "templates", "Ravia.Templates")];
        foreach (string dir in checkDirs)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                string ext = Path.GetExtension(file);
                if (ext is ".cs" or ".ravia" or ".csproj" or ".props" or ".targets" or ".xml" or ".plist")
                {
                    string text = File.ReadAllText(file);
                    Assert.DoesNotContain("Include=\"Microsoft.Maui.Controls", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("using Microsoft.Maui.Controls", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("<UseMaui>", text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Verify starter template uses zero-GC List<NoteItem> and cached RowTestId (no per-frame interpolated TestId).
        string notesPage = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "NotesPage.ravia"));
        Assert.Contains("TestId=\"@item.RowTestId\"", notesPage, StringComparison.Ordinal);
        Assert.DoesNotContain("TestId=\"@($\"", notesPage, StringComparison.Ordinal);
        string notesStore = File.ReadAllText(Path.Combine(templateRoot, "RaviaStarterApp", "Models", "NotesStore.cs"));
        Assert.Contains("public List<NoteItem> Items => _items;", notesStore, StringComparison.Ordinal);

        // Verify default single-project zero-Platforms layout (App.cs), Split layout, and Ravia.App props/targets/CNG exist.
        Assert.False(Directory.Exists(Path.Combine(templateRoot, "RaviaStarterApp", "Platforms")));
        string appCsPath = Path.Combine(templateRoot, "RaviaStarterApp", "App.cs");
        Assert.True(File.Exists(appCsPath));
        string appCsText = File.ReadAllText(appCsPath);
        Assert.Contains("public static void Configure(RaviaAppBuilder builder)", appCsText, StringComparison.Ordinal);
        Assert.DoesNotContain("using Ravia.Host;", appCsText, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Split.slnx")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop", "Program.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Desktop", "AppIcon.icns")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "AppDelegate.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.iOS", "Info.plist")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android", "MainActivity.cs")));
        Assert.True(File.Exists(Path.Combine(templateRoot, "Split", "RaviaStarterApp.Android", "AndroidManifest.xml")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.Cng.targets")));

        // Materialize --split template in an isolated custom hive and verify App.cs is absent from SplitApp.Shared.
        string splitTemp = Path.Combine(Path.GetTempPath(), "ravia_m4d2_split_" + Guid.NewGuid().ToString("N"));
        try
        {
            string hiveDir = Path.Combine(splitTemp, "hive");
            string splitOut = Path.Combine(splitTemp, "SplitApp");
            ProcessCommandResult installRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["new", "install", templateRoot, "--debug:custom-hive", hiveDir]);
            Assert.True(installRes.ExitCode == 0, installRes.StandardOutput + "\n" + installRes.StandardError);

            ProcessCommandResult createRes = await MobileDiagnosticsHelper.DefaultRunner.RunAsync(
                "dotnet",
                ["new", "ravia", "-n", "SplitApp", "--split", "-o", splitOut, "--debug:custom-hive", hiveDir]);
            Assert.True(createRes.ExitCode == 0, createRes.StandardOutput + "\n" + createRes.StandardError);

            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "SplitApp.Shared.csproj")));
            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "AppShell.ravia")));
            Assert.True(File.Exists(Path.Combine(splitOut, "SplitApp.Shared", "App.cs")));
        }
        finally
        {
            if (Directory.Exists(splitTemp))
            {
                Directory.Delete(splitTemp, recursive: true);
            }
        }
    }

    private static string LocateRepoRoot()
    {
        string? cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(Path.Combine(cur, "RaviaUi.slnx")))
            {
                return cur;
            }

            cur = Path.GetDirectoryName(cur);
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test base directory.");
    }
}
