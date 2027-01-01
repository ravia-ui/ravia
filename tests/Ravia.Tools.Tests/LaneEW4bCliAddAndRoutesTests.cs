using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed class LaneEW4bCliAddAndRoutesTests
{
    private const string SampleSha256Lower = "aa:bb:cc:dd:ee:ff:00:11:22:33:44:55:66:77:88:99:aa:bb:cc:dd:ee:ff:00:11:22:33:44:55:66:77:88:99";
    private const string SampleSha256Upper = "AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99:AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99";

    // MF-1: ravia add camera wires multi-TFM .Apple/.Android, paired RaviaRepoRoot ProjectReferences,
    // <RaviaPermission>, real platform-conditional App.cs wiring, and is 100% idempotent.
    [Fact]
    public async Task Mf1_AddCamera_MultiTfmWithRepoRoot_WiresHardwareAndIsIdempotent()
    {
        using var temp = new TempDir();
        string csprojPath = Path.Combine(temp.Path, "MyApp.csproj");
        string appCsPath = Path.Combine(temp.Path, "App.cs");

        File.WriteAllText(csprojPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <ApplicationTitle>MyApp</ApplicationTitle>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>

              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(appCsPath, """
            using Ravia;

            namespace MyApp;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder
                        .UseWindowTitle("MyApp");
                }
            }
            """);

        // First run: installs core + platform refs + local repo ProjectReferences + permission + App.cs wiring.
        using var out1 = new StringWriter();
        using var err1 = new StringWriter();
        int exit1 = await RaviaCliApp.RunAsync(
            ["add", "camera", "--project", csprojPath, "--json"],
            out1,
            err1);

        Assert.Equal(0, exit1);
        Assert.Equal(string.Empty, err1.ToString());

        using (JsonDocument doc = JsonDocument.Parse(out1.ToString()))
        {
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());
            Assert.Equal("camera", doc.RootElement.GetProperty("feature").GetString());
            Assert.Equal("Ravia.Camera", doc.RootElement.GetProperty("corePackage").GetString());
            Assert.Equal("Ravia.Camera.Apple", doc.RootElement.GetProperty("applePackage").GetString());
            Assert.Equal("Ravia.Camera.Android", doc.RootElement.GetProperty("androidPackage").GetString());
        }

        string csprojAfter1 = File.ReadAllText(csprojPath);
        Assert.Contains("Include=\"Ravia.Camera\"", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Camera.Apple\"", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Camera.Android\"", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("GetTargetPlatformIdentifier($(TargetFramework)))' == 'ios' or '$([MSBuild]::GetTargetPlatformIdentifier($(TargetFramework)))' == ''", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("GetTargetPlatformIdentifier($(TargetFramework)))' == 'android'", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera/Ravia.Camera.csproj", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Apple/Ravia.Camera.Apple.csproj", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Android/Ravia.Camera.Android.csproj", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Apple/buildTransitive/Ravia.Camera.Apple.targets", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Camera.Android/buildTransitive/Ravia.Camera.Android.targets", csprojAfter1, StringComparison.Ordinal);
        Assert.Contains("<RaviaPermission Include=\"Camera\" UsageDescription=\"MyApp uses the camera to capture photos and scan codes.\" />", csprojAfter1, StringComparison.Ordinal);

        string appAfter1 = File.ReadAllText(appCsPath);
        Assert.Contains("using Ravia.Camera;", appAfter1, StringComparison.Ordinal);
        Assert.Contains("using Ravia.Camera.Android;", appAfter1, StringComparison.Ordinal);
        Assert.Contains("using Ravia.Camera.Apple;", appAfter1, StringComparison.Ordinal);
        Assert.Contains("#if ANDROID", appAfter1, StringComparison.Ordinal);
        Assert.Contains("builder.UseAndroidCamera();", appAfter1, StringComparison.Ordinal);
        Assert.Contains("#elif IOS", appAfter1, StringComparison.Ordinal);
        Assert.Contains("builder.UseAppleCamera();", appAfter1, StringComparison.Ordinal);
        Assert.Contains("OperatingSystem.IsMacOS()", appAfter1, StringComparison.Ordinal);
        Assert.Contains("builder.UseCamera();", appAfter1, StringComparison.Ordinal);

        // Second run: 100% idempotent (zero edits, identical file contents).
        using var out2 = new StringWriter();
        using var err2 = new StringWriter();
        int exit2 = await RaviaCliApp.RunAsync(
            ["add", "camera", "--project", csprojPath, "--json"],
            out2,
            err2);

        Assert.Equal(0, exit2);
        using (JsonDocument doc2 = JsonDocument.Parse(out2.ToString()))
        {
            Assert.False(doc2.RootElement.GetProperty("modified").GetBoolean());
            Assert.Equal(0, doc2.RootElement.GetProperty("edits").GetArrayLength());
        }

        Assert.Equal(csprojAfter1, File.ReadAllText(csprojPath));
        Assert.Equal(appAfter1, File.ReadAllText(appCsPath));

        // Regression #1: Sequential second feature (`ravia add audio`) must NOT nest usings inside camera's #else block!
        using var out3 = new StringWriter();
        using var err3 = new StringWriter();
        int exit3 = await RaviaCliApp.RunAsync(["add", "audio", "--project", csprojPath], out3, err3);
        Assert.Equal(0, exit3);
        string appAfter2 = File.ReadAllText(appCsPath);
        int firstEndif = appAfter2.IndexOf("#endif", StringComparison.Ordinal);
        int audioUsing = appAfter2.IndexOf("using Ravia.Audio;", StringComparison.Ordinal);
        Assert.True(firstEndif > 0 && audioUsing > firstEndif, $"Expected 'using Ravia.Audio;' after first #endif:\n{appAfter2}");

        // Regression #2: `ravia add rust` sets <EnableRaviaRust>true</EnableRaviaRust> and imports Ravia.Rust.targets.
        using var out4 = new StringWriter();
        using var err4 = new StringWriter();
        int exit4 = await RaviaCliApp.RunAsync(["add", "rust", "--project", csprojPath], out4, err4);
        Assert.Equal(0, exit4);
        string csprojAfterRust = File.ReadAllText(csprojPath);
        Assert.Contains("<EnableRaviaRust>true</EnableRaviaRust>", csprojAfterRust, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Rust/buildTransitive/Ravia.Rust.targets", csprojAfterRust, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mf1_AddCamera_SplitWorkspace_PlacesPermissionsOnHeadsAndCoreInShared()
    {
        using var temp = new TempDir();
        string sharedDir = Path.Combine(temp.Path, "Demo.Shared");
        string iosDir = Path.Combine(temp.Path, "Demo.iOS");
        string androidDir = Path.Combine(temp.Path, "Demo.Android");
        string desktopDir = Path.Combine(temp.Path, "Demo.Desktop");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(iosDir);
        Directory.CreateDirectory(androidDir);
        Directory.CreateDirectory(desktopDir);

        string sharedProj = Path.Combine(sharedDir, "Demo.Shared.csproj");
        string sharedAppCs = Path.Combine(sharedDir, "App.cs");
        string iosProj = Path.Combine(iosDir, "Demo.iOS.csproj");
        string androidProj = Path.Combine(androidDir, "Demo.Android.csproj");
        string desktopProj = Path.Combine(desktopDir, "Demo.Desktop.csproj");

        File.WriteAllText(sharedAppCs, """
            using Ravia;
            namespace Demo.Shared;
            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseWindowTitle("Demo");
                }
            }
            """);

        File.WriteAllText(sharedProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(iosProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0-ios</TargetFramework>
                <ApplicationTitle>Demo</ApplicationTitle>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Demo.Shared/Demo.Shared.csproj" />
              </ItemGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(androidProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0-android</TargetFramework>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Demo.Shared/Demo.Shared.csproj" />
              </ItemGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(desktopProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Demo.Shared/Demo.Shared.csproj" />
              </ItemGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = await RaviaCliApp.RunAsync(["add", "camera", "--project", iosProj], stdout, stderr);

        Assert.Equal(0, exit);
        string sharedXml = File.ReadAllText(sharedProj);
        string iosXml = File.ReadAllText(iosProj);
        string androidXml = File.ReadAllText(androidProj);
        string desktopXml = File.ReadAllText(desktopProj);

        Assert.Contains("Include=\"Ravia.Camera\"", sharedXml, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaPermission", sharedXml, StringComparison.Ordinal);
        Assert.DoesNotContain("Ravia.Camera.Apple", sharedXml, StringComparison.Ordinal);

        // Regression #2: Shared App.cs must NOT receive platform .Apple/.Android usings in --split workspaces.
        string sharedAppAfter = File.ReadAllText(sharedAppCs);
        Assert.DoesNotContain("Ravia.Camera.Apple", sharedAppAfter, StringComparison.Ordinal);
        Assert.DoesNotContain("UseAppleCamera", sharedAppAfter, StringComparison.Ordinal);

        Assert.Contains("Include=\"Ravia.Camera.Apple\"", iosXml, StringComparison.Ordinal);
        Assert.Contains("<RaviaPermission Include=\"Camera\"", iosXml, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Camera.Apple\"", desktopXml, StringComparison.Ordinal);
        Assert.Contains("<RaviaPermission Include=\"Camera\"", desktopXml, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Camera.Android\"", androidXml, StringComparison.Ordinal);
        Assert.Contains("<RaviaPermission Include=\"Camera\"", androidXml, StringComparison.Ordinal);

        // Regression #2b: `ravia add three` in --split mode wires Ravia.Three + <RaviaNativeFlavor>three</RaviaNativeFlavor> onto head .csproj files.
        using var threeOut = new StringWriter();
        using var threeErr = new StringWriter();
        int threeExit = await RaviaCliApp.RunAsync(["add", "three", "--project", iosProj], threeOut, threeErr);
        Assert.Equal(0, threeExit);
        Assert.Contains("<RaviaNativeFlavor>three</RaviaNativeFlavor>", File.ReadAllText(iosProj), StringComparison.Ordinal);
        Assert.Contains("<RaviaNativeFlavor>three</RaviaNativeFlavor>", File.ReadAllText(androidProj), StringComparison.Ordinal);
        Assert.Contains("<RaviaNativeFlavor>three</RaviaNativeFlavor>", File.ReadAllText(desktopProj), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mf1_AddFeatureGuards_RejectUnpackagedLottieAndWeb_ThreeFlavorAndTestOnlyGuard()
    {
        using var temp = new TempDir();
        string csprojPath = Path.Combine(temp.Path, "App.csproj");
        File.WriteAllText(csprojPath, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);

        // Unpackaged / unknown features must exit 2.
        foreach (string forbidden in new[] { "lottie", "unknown-pkg" })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", forbidden, "--project", csprojPath], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("Unknown or unpackaged feature", stderr.ToString(), StringComparison.Ordinal);
        }

        // Test-only feature rejected on non-test app unless --force.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "testing", "--project", csprojPath], stdout, stderr);
            Assert.Equal(2, exit);
            Assert.Contains("--force", stderr.ToString(), StringComparison.Ordinal);
        }

        // three adds Ravia.Three + <RaviaNativeFlavor>three</RaviaNativeFlavor> without App.cs wiring.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "three", "--project", csprojPath], stdout, stderr);
            Assert.Equal(0, exit);
            string xml = File.ReadAllText(csprojPath);
            Assert.Contains("Include=\"Ravia.Three\"", xml, StringComparison.Ordinal);
            Assert.Contains("<RaviaNativeFlavor>three</RaviaNativeFlavor>", xml, StringComparison.Ordinal);
        }

        // --list --json exposes exactly the 17 curated packaged features (including M12 web/webgpu & M13 fx).
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["add", "--list", "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement features = doc.RootElement.GetProperty("features");
            Assert.Equal(17, features.GetArrayLength());
            string[] keys = features.EnumerateArray().Select(static e => e.GetProperty("key").GetString()!).ToArray();
            Assert.DoesNotContain("lottie", keys);
            Assert.Contains("web", keys);
            Assert.Contains("webgpu", keys);
            Assert.Contains("three", keys);
            Assert.Contains("fx", keys);
            Assert.Contains("sqlite", keys);
        }
    }

    [Fact]
    public async Task Mf1_AddSqlite_RepoGatedAndPureNuGet_WiresPackageAnalyzerTargetsAndIsIdempotent()
    {
        using var temp = new TempDir();

        // 1. Repo-gated multi-TFM project: wires PackageReference, local ProjectReference,
        //    Ravia.Sqlite.Generators analyzer ProjectReference, and buildTransitive targets Import.
        string repoCsproj = Path.Combine(temp.Path, "RepoApp.csproj");
        string repoAppCs = Path.Combine(temp.Path, "App.cs");
        File.WriteAllText(repoCsproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <OutputType>Exe</OutputType>
                <RaviaVersion>0.1.0-alpha.4</RaviaVersion>
                <RaviaRepoRoot Condition="'$(RaviaRepoRoot)' == ''">/repo/ravia</RaviaRepoRoot>
              </PropertyGroup>
              <ItemGroup Condition="'$(RaviaRepoRoot)' == ''">
                <PackageReference Include="Ravia.App" Version="$(RaviaVersion)" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(repoAppCs, """
            using Ravia;
            namespace RepoApp;
            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseWindowTitle("RepoApp");
                }
            }
            """);
        string appCsBefore = File.ReadAllText(repoAppCs);

        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int exit = await RaviaCliApp.RunAsync(["add", "sqlite", "--project", repoCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.True(doc.RootElement.GetProperty("modified").GetBoolean());
            Assert.Equal("sqlite", doc.RootElement.GetProperty("feature").GetString());
            Assert.Equal("Ravia.Sqlite", doc.RootElement.GetProperty("corePackage").GetString());
            Assert.False(doc.RootElement.TryGetProperty("applePackage", out _));
            Assert.False(doc.RootElement.TryGetProperty("androidPackage", out _));
        }

        string repoXmlAfter = File.ReadAllText(repoCsproj);
        Assert.Contains("Include=\"Ravia.Sqlite\"", repoXmlAfter, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Sqlite/Ravia.Sqlite.csproj", repoXmlAfter, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Sqlite.Generators/Ravia.Sqlite.Generators.csproj", repoXmlAfter, StringComparison.Ordinal);
        Assert.Contains("OutputItemType=\"Analyzer\"", repoXmlAfter, StringComparison.Ordinal);
        Assert.Contains("$(RaviaRepoRoot)/src/Ravia.Sqlite/buildTransitive/Ravia.Sqlite.targets", repoXmlAfter, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaPermission", repoXmlAfter, StringComparison.Ordinal);
        Assert.Equal(appCsBefore, File.ReadAllText(repoAppCs));

        // Re-running via alias 'db' is 100% idempotent.
        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int exit = await RaviaCliApp.RunAsync(["add", "db", "--project", repoCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.False(doc.RootElement.GetProperty("modified").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("edits").GetArrayLength());
        }

        Assert.Equal(repoXmlAfter, File.ReadAllText(repoCsproj));

        // 2. Pure NuGet project with no <RaviaVersion> uses DefaultFallbackVersion (0.1.0-alpha.6).
        string nugetDir = Path.Combine(temp.Path, "NuGetApp");
        Directory.CreateDirectory(nugetDir);
        string nugetCsproj = Path.Combine(nugetDir, "NuGetApp.csproj");
        File.WriteAllText(nugetCsproj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        using (var stdout = new StringWriter())
        using (var stderr = new StringWriter())
        {
            int exit = await RaviaCliApp.RunAsync(["add", "sqlite", "--project", nugetCsproj], stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());
        }

        string nugetXml = File.ReadAllText(nugetCsproj);
        Assert.Contains("<PackageReference Include=\"Ravia.Sqlite\" Version=\"0.1.0-alpha.6\" />", nugetXml, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaRepoRoot", nugetXml, StringComparison.Ordinal);
    }

    // MF-3: ravia routes --well-known scans <ProjectReference> @page directives, preserves raw Apple ApplicationId,
    // normalizes hyphenated Android package name, scopes AASA by --host, and extracts keystore SHA-256 zero-argv.
    [Fact]
    public async Task Mf3_RoutesWellKnown_SplitProjectAndAndroidNormalizationAndZeroArgvKeytool()
    {
        using var temp = new TempDir();
        string sharedDir = Path.Combine(temp.Path, "Notes.Shared");
        string androidDir = Path.Combine(temp.Path, "Notes.Android");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(androidDir);

        string sharedProj = Path.Combine(sharedDir, "Notes.Shared.csproj");
        string androidProj = Path.Combine(androidDir, "Notes.Android.csproj");

        File.WriteAllText(sharedProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RootNamespace>Notes.Shared</RootNamespace>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(sharedDir, "NoteDetailPage.ravia"), """
            @page "/notes/{Id:int}"
            <Box><Text>Note</Text></Box>
            """);

        File.WriteAllText(Path.Combine(sharedDir, "SettingsPage.ravia"), """
            @page "/settings"
            <Box><Text>Settings</Text></Box>
            """);

        File.WriteAllText(androidProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0-android</TargetFramework>
                <ApplicationId>com.acme.my-app</ApplicationId>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Notes.Shared/Notes.Shared.csproj" />
                <RaviaDeepLink Include="https" Host="app.example.com" PathPrefix="/notes" AutoVerify="true" />
                <RaviaDeepLink Include="https" Host="admin.example.com" PathPrefix="/settings" />
              </ItemGroup>
            </Project>
            """);

        string outDir = Path.Combine(temp.Path, "dist", ".well-known");

        // 1. Multiple hosts without --host or --all-hosts must exit 2.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["routes", "--project", androidProj, "--well-known", "--team-id", "ABCDE12345", "--sha256", SampleSha256Lower, "--output", outDir],
                stdout,
                stderr);
            Assert.Equal(2, exit);
            Assert.Contains("--host", stderr.ToString(), StringComparison.Ordinal);
        }

        // 2. Scoped --host emits AASA with raw hyphenated Apple ID + /notes/* and assetlinks with normalized Android package.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                [
                    "routes", "--project", androidProj, "--well-known",
                    "--host", "app.example.com",
                    "--team-id", "abcde12345",
                    "--sha256", SampleSha256Lower,
                    "--output", outDir,
                    "--json",
                ],
                stdout,
                stderr);

            Assert.Equal(0, exit);
            Assert.Equal(string.Empty, stderr.ToString());

            string aasaPath = Path.Combine(outDir, "apple-app-site-association");
            string assetLinksPath = Path.Combine(outDir, "assetlinks.json");
            Assert.True(File.Exists(aasaPath));
            Assert.True(File.Exists(assetLinksPath));

            using JsonDocument aasa = JsonDocument.Parse(File.ReadAllText(aasaPath));
            JsonElement detail = aasa.RootElement.GetProperty("applinks").GetProperty("details")[0];
            Assert.Equal("ABCDE12345.com.acme.my-app", detail.GetProperty("appIDs")[0].GetString());
            string[] components = detail.GetProperty("components").EnumerateArray()
                .Select(static c => c.GetProperty("/").GetString()!)
                .ToArray();
            Assert.Contains("/notes/*", components);
            Assert.DoesNotContain("/settings", components);

            using JsonDocument links = JsonDocument.Parse(File.ReadAllText(assetLinksPath));
            JsonElement target = links.RootElement[0].GetProperty("target");
            Assert.Equal("com.acme.my_app", target.GetProperty("package_name").GetString());
            Assert.Equal(SampleSha256Upper, target.GetProperty("sha256_cert_fingerprints")[0].GetString());
        }

        // 3. Zero-argv keytool extraction via -storepass:env (never raw -storepass <secret>).
        {
            string fakeKeystore = Path.Combine(temp.Path, "upload.keystore");
            File.WriteAllText(fakeKeystore, "stub");
            var runner = new RecordingCommandRunner((file, args) =>
            {
                Assert.Equal("keytool", file);
                Assert.Contains("-storepass:env", args);
                Assert.DoesNotContain("-storepass", args);
                Assert.DoesNotContain("super-secret-pass", args);
                return new ProcessCommandResult(0, $"Certificate fingerprints:\n\t SHA256: {SampleSha256Lower}\n", string.Empty);
            });
            var env = new FakeDoctorEnv(new Dictionary<string, string> { ["MY_KS_PASS"] = "super-secret-pass" });
            string ksOutDir = Path.Combine(temp.Path, "dist-ks");

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                [
                    "routes", "--project", androidProj, "--well-known",
                    "--host", "app.example.com",
                    "--keystore", fakeKeystore,
                    "--key-alias", "upload",
                    "--keystore-pass-env", "MY_KS_PASS",
                    "--output", ksOutDir,
                ],
                stdout,
                stderr,
                mcpInput: null,
                mcpOutput: null,
                runner: runner,
                doctorEnvironment: env,
                rasterizerFactory: null);

            Assert.Equal(0, exit);
            string linksText = File.ReadAllText(Path.Combine(ksOutDir, "assetlinks.json"));
            Assert.Contains(SampleSha256Upper, linksText, StringComparison.Ordinal);
        }

        // 4. Raw --keystore-pass (space & '=' forms), invalid --team-id, and invalid --sha256 must exit 2 without echoing secrets.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int rawPassExit = await RaviaCliApp.RunAsync(
                ["routes", "--project", androidProj, "--well-known", "--keystore-pass", "leaked"],
                stdout,
                stderr);
            Assert.Equal(2, rawPassExit);

            using var inlineErr = new StringWriter();
            int inlinePassExit = await RaviaCliApp.RunAsync(
                ["routes", "--project", androidProj, "--well-known", "--keystore-pass=SuperSecretInline"],
                stdout,
                inlineErr);
            Assert.Equal(2, inlinePassExit);
            Assert.DoesNotContain("SuperSecretInline", inlineErr.ToString(), StringComparison.Ordinal);

            int badTeamExit = await RaviaCliApp.RunAsync(
                ["routes", "--project", androidProj, "--well-known", "--host", "app.example.com", "--team-id", "BAD"],
                stdout,
                stderr);
            Assert.Equal(2, badTeamExit);

            int badShaExit = await RaviaCliApp.RunAsync(
                ["routes", "--project", androidProj, "--well-known", "--host", "app.example.com", "--sha256", "NOT_HEX"],
                stdout,
                stderr);
            Assert.Equal(2, badShaExit);
        }
    }

    [Fact]
    public async Task AddAndRoutes_HelpListDryRunAndMultiHostValidation_BehaveCleanly()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "--help"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "--list"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "--list", "--json"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["add"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["add", "--unknown-flag"], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["routes", "--help"], stdout, stderr));
        Assert.Equal(2, await RaviaCliApp.RunAsync(["routes", "--unknown-flag"], stdout, stderr));

        using var temp = new TempDir();
        string appProj = Path.Combine(temp.Path, "MultiHostApp.csproj");
        File.WriteAllText(appProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <ApplicationId>com.acme.multi</ApplicationId>
                <RaviaVersion>0.1.0-alpha.3</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <RaviaDeepLink Include="https" Scheme="https" Host="a.example.com" PathPrefix="/a" AutoVerify="true" />
                <RaviaDeepLink Include="https" Scheme="https" Host="b.example.com" PathPrefix="/b" AutoVerify="true" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(temp.Path, "Pages.ravia"), "@page \"/a/{Id:int}\"\n@page \"/b/home\"\n<Col />");

        // Dry-run ravia add leaves .csproj unchanged
        string beforeXml = File.ReadAllText(appProj);
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", appProj, "--dry-run", "--no-wire", "--json"], stdout, stderr));
        Assert.Equal(beforeXml, File.ReadAllText(appProj));

        // Plain `ravia routes` listing (human + JSON)
        Assert.Equal(0, await RaviaCliApp.RunAsync(["routes", "--project", appProj], stdout, stderr));
        Assert.Equal(0, await RaviaCliApp.RunAsync(["routes", "--project", appProj, "--json"], stdout, stderr));

        // Multi-host without --host/--all-hosts fails with exit 2; --all-hosts succeeds emitting per-host dirs
        string wkOut = Path.Combine(temp.Path, "wk-all");
        Assert.Equal(2, await RaviaCliApp.RunAsync(["routes", "--project", appProj, "--well-known", "--team-id", "ABCDE12345", "--output", wkOut], stdout, stderr));
        int allHostsExit = await RaviaCliApp.RunAsync(
            ["routes", "--project", appProj, "--well-known", "--all-hosts", "--team-id", "ABCDE12345", "--sha256", "AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99:AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99", "--output", wkOut, "--json"],
            stdout,
            stderr);
        Assert.Equal(0, allHostsExit);
        Assert.True(File.Exists(Path.Combine(wkOut, "a.example.com", "apple-app-site-association")));
        Assert.True(File.Exists(Path.Combine(wkOut, "b.example.com", "apple-app-site-association")));
    }

    [Fact]
    public async Task AddCommand_Video_InstallsAndWiresAppleAdapter()
    {
        using var temp = new TempDir();
        string appProj = Path.Combine(temp.Path, "VideoApp.csproj");
        string appCs = Path.Combine(temp.Path, "App.cs");
        File.WriteAllText(appProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
                <RaviaVersion>0.1.0-alpha.6</RaviaVersion>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(appCs, """
            using Ravia;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                }
            }
            """);

        using var dryOut = new StringWriter();
        using var dryErr = new StringWriter();
        int dryExit = await RaviaCliApp.RunAsync(["add", "video", "--project", appProj, "--dry-run", "--json"], dryOut, dryErr);
        Assert.Equal(0, dryExit);
        Assert.Contains("\"applePackage\": \"Ravia.Video.Apple\"", dryOut.ToString(), StringComparison.Ordinal);

        using var applyOut = new StringWriter();
        using var applyErr = new StringWriter();
        int applyExit = await RaviaCliApp.RunAsync(["add", "video", "--project", appProj, "--json"], applyOut, applyErr);
        Assert.Equal(0, applyExit);

        string csprojText = File.ReadAllText(appProj);
        Assert.Contains("Include=\"Ravia.Video\"", csprojText, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Video.Apple\"", csprojText, StringComparison.Ordinal);

        string appCsText = File.ReadAllText(appCs);
        Assert.Contains("using Ravia.Video;", appCsText, StringComparison.Ordinal);
        Assert.Contains("using Ravia.Video.Apple;", appCsText, StringComparison.Ordinal);
        Assert.Contains("builder.UseAppleVideo();", appCsText, StringComparison.Ordinal);
        Assert.Contains("builder.UseVideo();", appCsText, StringComparison.Ordinal);

        // Repeat run is strictly idempotent.
        using var repeatOut = new StringWriter();
        using var repeatErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", appProj, "--json"], repeatOut, repeatErr));
        Assert.Equal(appCsText, File.ReadAllText(appCs));

        // Legacy upgrade: existing plain `builder.UseVideo();` upgrades cleanly to Apple hardware registration.
        using var legacyTemp = new TempDir();
        string legacyProj = Path.Combine(legacyTemp.Path, "LegacyVideoApp.csproj");
        string legacyAppCs = Path.Combine(legacyTemp.Path, "App.cs");
        File.WriteAllText(legacyProj, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFrameworks>net11.0;net11.0-ios</TargetFrameworks>
                <RaviaVersion>0.1.0-alpha.6</RaviaVersion>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ravia.Video" Version="0.1.0-alpha.6" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(legacyAppCs, """
            using Ravia;
            using Ravia.Video;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseVideo();
                }
            }
            """);

        using var upgOut = new StringWriter();
        using var upgErr = new StringWriter();
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", legacyProj, "--json"], upgOut, upgErr));
        string upgradedAppCs = File.ReadAllText(legacyAppCs);
        Assert.Contains("using Ravia.Video.Apple;", upgradedAppCs, StringComparison.Ordinal);
        Assert.Contains("builder.UseAppleVideo();", upgradedAppCs, StringComparison.Ordinal);
        Assert.Contains("Include=\"Ravia.Video.Apple\"", File.ReadAllText(legacyProj), StringComparison.Ordinal);

        // Repeat run after upgrade is idempotent.
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", legacyProj, "--json"], upgOut, upgErr));
        Assert.Equal(upgradedAppCs, File.ReadAllText(legacyAppCs));

        // Explicit synthetic-only opt-in (`UseVideo(syntheticOnly: true)`) is preserved untouched.
        using var synTemp = new TempDir();
        string synProj = Path.Combine(synTemp.Path, "SynVideoApp.csproj");
        string synAppCs = Path.Combine(synTemp.Path, "App.cs");
        File.WriteAllText(synProj, File.ReadAllText(legacyProj));
        string originalSynAppCs = """
            using Ravia;
            using Ravia.Video;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    builder.UseVideo(syntheticOnly: true);
                }
            }
            """;
        File.WriteAllText(synAppCs, originalSynAppCs);
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", synProj, "--json"], upgOut, upgErr));
        Assert.Equal(originalSynAppCs, File.ReadAllText(synAppCs));

        // Round 3 P2 #2: Multiple methods + commented registrations must NOT rewrite unrelated ConfigureOther.
        using var multiMethodTemp = new TempDir();
        string mmProj = Path.Combine(multiMethodTemp.Path, "MultiMethodApp.csproj");
        string mmAppCs = Path.Combine(multiMethodTemp.Path, "App.cs");
        File.WriteAllText(mmProj, File.ReadAllText(legacyProj));
        string originalMmAppCs = """
            using Ravia;
            using Ravia.Video;

            public static class App
            {
                public static void Configure(RaviaAppBuilder builder)
                {
                    // builder.UseVideo();
                    builder.UseVideo(syntheticOnly: true);
                }

                private static void ConfigureOther(RaviaAppBuilder builder)
                {
                    builder.UseVideo();
                }
            }
            """;
        File.WriteAllText(mmAppCs, originalMmAppCs);
        Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", mmProj, "--json"], upgOut, upgErr));
        Assert.Equal(originalMmAppCs, File.ReadAllText(mmAppCs));

        // Round 4 P1 #1, P1 #2, P2 #3: Single-line Configure, multiline comment before call, inline arg comment,
        // and expression-bodied Configure followed by unrelated method — all syntax-validated with Roslyn.
        static void AssertValidCSharpSyntaxAllTargets(string code)
        {
            string[][] symbolSets = [[], ["ANDROID"], ["IOS"], ["RAVIA_BROWSER"]];
            foreach (string[] symbols in symbolSets)
            {
                var parseOpts = Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
                Microsoft.CodeAnalysis.SyntaxTree tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(code, parseOpts);
                Microsoft.CodeAnalysis.Diagnostic[] errors = tree.GetDiagnostics()
                    .Where(static d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                    .ToArray();
                Assert.True(
                    errors.Length == 0,
                    $"Roslyn syntax errors ({string.Join(",", symbols)}): {string.Join("; ", errors.Select(static e => e.ToString()))}\n{code}");
            }
        }

        // (a) Single-line Configure method `{ builder.UseVideo(); }` must start #if on a new line (no CS1040).
        using (var singleLineTemp = new TempDir())
        {
            string slProj = Path.Combine(singleLineTemp.Path, "SingleLineApp.csproj");
            string slAppCs = Path.Combine(singleLineTemp.Path, "App.cs");
            File.WriteAllText(slProj, File.ReadAllText(legacyProj));
            File.WriteAllText(slAppCs, """
                using Ravia;
                using Ravia.Video;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder) { builder.UseVideo(); }
                }
                """);
            Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", slProj, "--json"], upgOut, upgErr));
            string migrated = File.ReadAllText(slAppCs);
            Assert.Contains("builder.UseAppleVideo();", migrated, StringComparison.Ordinal);
            AssertValidCSharpSyntaxAllTargets(migrated);
        }

        // (b) Multiline comment ending right before standalone invocation + trailing inline comment: migrated cleanly, comments preserved.
        using (var commentTemp = new TempDir())
        {
            string cmProj = Path.Combine(commentTemp.Path, "CommentApp.csproj");
            string cmAppCs = Path.Combine(commentTemp.Path, "App.cs");
            File.WriteAllText(cmProj, File.ReadAllText(legacyProj));
            File.WriteAllText(cmAppCs, """
                using Ravia;
                using Ravia.Video;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        /* Hardware video registration
                         */ builder.UseVideo(); // keep valid
                    }
                }
                """);
            Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", cmProj, "--json"], upgOut, upgErr));
            string migrated = File.ReadAllText(cmAppCs);
            Assert.Contains("/* Hardware video registration", migrated, StringComparison.Ordinal);
            Assert.Contains("*/", migrated, StringComparison.Ordinal);
            Assert.Contains("// keep valid", migrated, StringComparison.Ordinal);
            Assert.Contains("builder.UseAppleVideo();", migrated, StringComparison.Ordinal);
            AssertValidCSharpSyntaxAllTargets(migrated);
        }

        // (b2) Round 5 P3: Comment inside the invocation itself is preserved untouched with a manual-wiring note.
        using (var innerCommentTemp = new TempDir())
        {
            string icProj = Path.Combine(innerCommentTemp.Path, "InnerCommentApp.csproj");
            string icAppCs = Path.Combine(innerCommentTemp.Path, "App.cs");
            File.WriteAllText(icProj, File.ReadAllText(legacyProj));
            string originalInner = """
                using Ravia;
                using Ravia.Video;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseVideo(/* retain default playback configuration */);
                    }
                }
                """;
            File.WriteAllText(icAppCs, originalInner);
            using var icOut = new StringWriter();
            using var icErr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", icProj, "--json"], icOut, icErr));
            string afterInner = File.ReadAllText(icAppCs);
            Assert.Equal(originalInner, afterInner);
            Assert.Contains("/* retain default playback configuration */", afterInner, StringComparison.Ordinal);
            Assert.Contains("UseAppleVideo()", icOut.ToString(), StringComparison.Ordinal);
            AssertValidCSharpSyntaxAllTargets(afterInner);
        }

        // (d) Round 5 P1: Non-standalone expression contexts (assignment, discard, lambda) must NOT be rewritten into invalid C#.
        string[] expressionBodies =
        [
            "var configured = builder.UseVideo();",
            "_ = builder.UseVideo();",
            "Action enable = () => builder.UseVideo();",
        ];
        foreach (string exprStmt in expressionBodies)
        {
            using var exprStmtTemp = new TempDir();
            string esProj = Path.Combine(exprStmtTemp.Path, "ExprStmtApp.csproj");
            string esAppCs = Path.Combine(exprStmtTemp.Path, "App.cs");
            File.WriteAllText(esProj, File.ReadAllText(legacyProj));
            string originalEs = $$"""
                using System;
                using Ravia;
                using Ravia.Video;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        {{exprStmt}}
                    }
                }
                """;
            File.WriteAllText(esAppCs, originalEs);
            using var esOut = new StringWriter();
            using var esErr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", esProj, "--json"], esOut, esErr));
            string afterEs = File.ReadAllText(esAppCs);
            Assert.Equal(originalEs, afterEs);
            Assert.Contains("UseAppleVideo()", esOut.ToString(), StringComparison.Ordinal);
            AssertValidCSharpSyntaxAllTargets(afterEs);
        }

        // (c) Expression-bodied Configure followed by unrelated block-bodied ConfigureOther must NOT touch ConfigureOther.
        using (var exprTemp = new TempDir())
        {
            string exProj = Path.Combine(exprTemp.Path, "ExprApp.csproj");
            string exAppCs = Path.Combine(exprTemp.Path, "App.cs");
            File.WriteAllText(exProj, File.ReadAllText(legacyProj));
            string originalExprAppCs = """
                using Ravia;
                using Ravia.Video;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                        => builder.UseVideo(syntheticOnly: true);

                    private static void ConfigureOther(RaviaAppBuilder builder)
                    {
                        builder.UseVideo();
                    }
                }
                """;
            File.WriteAllText(exAppCs, originalExprAppCs);
            using var exOut = new StringWriter();
            using var exErr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["add", "video", "--project", exProj, "--json"], exOut, exErr));
            Assert.Equal(originalExprAppCs, File.ReadAllText(exAppCs));
            Assert.Contains("not block-bodied", exOut.ToString(), StringComparison.OrdinalIgnoreCase);
            AssertValidCSharpSyntaxAllTargets(File.ReadAllText(exAppCs));
        }
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"ravia-e4b-add-routes-{Guid.NewGuid():N}");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed class RecordingCommandRunner(Func<string, IReadOnlyList<string>, ProcessCommandResult> handler) : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default) =>
            Task.FromResult(handler(fileName, arguments));
    }

    private sealed class FakeDoctorEnv(IReadOnlyDictionary<string, string> envVars) : IDoctorEnvironment
    {
        public bool IsMacOS => true;
        public bool IsLinux => false;
        public bool IsWindows => false;
        public string OsDisplayName => "macOS";
        public System.Runtime.InteropServices.Architecture ProcessArchitecture => System.Runtime.InteropServices.Architecture.Arm64;
        public string HomeDirectory => System.IO.Path.GetTempPath();
        public string? GetEnvironmentVariable(string name) => envVars.TryGetValue(name, out string? v) ? v : null;
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public IReadOnlyList<string> EnumerateDirectories(string path) => Directory.Exists(path) ? Directory.GetDirectories(path) : Array.Empty<string>();
        public string? TryReadAllText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
        public string? FindExecutableOnPath(string toolName) => null;
    }
}
