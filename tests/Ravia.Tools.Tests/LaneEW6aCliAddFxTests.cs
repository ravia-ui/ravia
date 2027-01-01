using System.Text.Json;
using Ravia.Cli;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Contract and regression tests for <c>M13e</c> (<c>E6a</c>): <c>ravia add fx</c> (and <c>effects</c> alias)
/// across single-project, <c>--split</c>, single-project <c>--web</c> sync, <c>--split --web</c> transitive
/// <c>.Shared</c>-only wiring, repo-gated vs pure NuGet mode, <c>--dry-run</c>, <c>--json</c>, and idempotency.
/// </summary>
public sealed class LaneEW6aCliAddFxTests
{
    [Fact]
    public async Task AddFx_CatalogList_ExposesFxWithEffectsAliasAndPureCSharpMetadata()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exit = await RaviaCliApp.RunAsync(["add", "--list", "--json"], stdout, stderr);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, stderr.ToString());

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement features = doc.RootElement.GetProperty("features");
        Assert.Equal(17, features.GetArrayLength());

        JsonElement fx = features.EnumerateArray().Single(static e => e.GetProperty("key").GetString() == "fx");
        Assert.Equal("Ravia.Fx", fx.GetProperty("corePackage").GetString());
        Assert.False(fx.TryGetProperty("applePackage", out JsonElement ap) && ap.ValueKind == JsonValueKind.String);
        Assert.False(fx.TryGetProperty("androidPackage", out JsonElement an) && an.ValueKind == JsonValueKind.String);
        Assert.False(fx.GetProperty("isTestOnly").GetBoolean());

        string[] aliases = fx.GetProperty("aliases").EnumerateArray().Select(static a => a.GetString()!).ToArray();
        Assert.Contains("effects", aliases);
    }

    [Fact]
    public async Task AddFx_SingleProjectAndWebCompanion_WiresRaviaFxAndIsIdempotent()
    {
        using var temp = new TempDir();

        string appDir = Path.Combine(temp.Path, "GlassApp");
        string webDir = Path.Combine(temp.Path, "GlassApp.Web");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(webDir);

        string csprojPath = Path.Combine(appDir, "GlassApp.csproj");
        string webCsprojPath = Path.Combine(webDir, "GlassApp.Web.csproj");
        string appCsPath = Path.Combine(appDir, "App.cs");

        File.WriteAllText(csprojPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(webCsprojPath, """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.Web" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        string originalAppCs = """
            using Ravia;

            namespace GlassApp;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseTitle("GlassApp");
                }
            }
            """;
        File.WriteAllText(appCsPath, originalAppCs);

        // 1. Dry-run via 'effects' alias reports planned edits without mutating disk.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "effects", "--project", csprojPath, "--dry-run", "--json"], stdout, stderr);

            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("fx", doc.RootElement.GetProperty("feature").GetString());
            Assert.Equal("Ravia.Fx", doc.RootElement.GetProperty("corePackage").GetString());
            Assert.True(doc.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());
            Assert.DoesNotContain("Ravia.Fx", File.ReadAllText(csprojPath), StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.Fx", File.ReadAllText(webCsprojPath), StringComparison.Ordinal);
        }

        // 2. Real run via 'fx' wires core project + companion single-project .Web project (no App.cs Use*() mutation).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "fx", "--project", csprojPath, "--json"], stdout, stderr);

            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal("fx", doc.RootElement.GetProperty("feature").GetString());
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());

            string coreXml = File.ReadAllText(csprojPath);
            string webXml = File.ReadAllText(webCsprojPath);
            Assert.Contains("Include=\"Ravia.Fx\"", coreXml, StringComparison.Ordinal);
            Assert.Contains("Version=\"$(RaviaVersion)\"", coreXml, StringComparison.Ordinal);
            Assert.Contains("Include=\"Ravia.Fx\"", webXml, StringComparison.Ordinal);
            Assert.Equal(originalAppCs, File.ReadAllText(appCsPath));
        }

        // 3. Re-running via 'effects' alias is 100% idempotent.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "effects", "--project", csprojPath, "--json"], stdout, stderr);

            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.False(doc.RootElement.GetProperty("modified").GetBoolean());
        }
    }

    [Fact]
    public async Task AddFx_SplitWithWebAndRepoGated_WiresSharedOnlyWithoutWebDuplication()
    {
        using var temp = new TempDir();

        string sharedDir = Path.Combine(temp.Path, "Aurora.Shared");
        string desktopDir = Path.Combine(temp.Path, "Aurora.Desktop");
        string webDir = Path.Combine(temp.Path, "Aurora.Web");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(desktopDir);
        Directory.CreateDirectory(webDir);

        string sharedCsproj = Path.Combine(sharedDir, "Aurora.Shared.csproj");
        string desktopCsproj = Path.Combine(desktopDir, "Aurora.Desktop.csproj");
        string webCsproj = Path.Combine(webDir, "Aurora.Web.csproj");

        File.WriteAllText(sharedCsproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(desktopCsproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Aurora.Shared/Aurora.Shared.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(webCsproj, """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Aurora.Shared/Aurora.Shared.csproj" />
                <PackageReference Include="Ravia.Web" Version="$(RaviaVersion)" Condition="'$(RaviaRepoRoot)' == ''" />
              </ItemGroup>
            </Project>
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exit = await RaviaCliApp.RunAsync(["add", "fx", "--project", desktopCsproj, "--json"], stdout, stderr);

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());

        string sharedXml = File.ReadAllText(sharedCsproj);
        string desktopXml = File.ReadAllText(desktopCsproj);
        string webXml = File.ReadAllText(webCsproj);

        // Shared gets both PackageReference (NuGet mode) and ProjectReference (RaviaRepoRoot mode).
        Assert.Contains("Include=\"Ravia.Fx\"", sharedXml, StringComparison.Ordinal);
        Assert.Contains("src/Ravia.Fx/Ravia.Fx.csproj", sharedXml, StringComparison.Ordinal);

        // Desktop and Web inherit Ravia.Fx transitively from Aurora.Shared without duplication.
        Assert.DoesNotContain("Ravia.Fx", desktopXml, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Fx", webXml, StringComparison.Ordinal);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ravia-e6a-cli-" + Guid.NewGuid().ToString("N"));

        public TempDir()
        {
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }
}
