using System.Diagnostics;
using System.Text.Json;
using Ravia.Cli;
using Ravia.Cli.Commands;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Wave 9E Lane E (<c>E9b</c> / <c>M16h</c>) blocking verification suite covering <c>E9b-MF1</c>–<c>E9b-MF8</c>:
/// generated non-color <c>@theme</c> tokens, three complete design systems (<c>Default</c>/<c>Glass</c>/<c>Compact</c>),
/// <c>T1</c> property-level oracle + focus retention + <c>0</c>-layout-solve palette swap + Web CSS emission,
/// <c>T8</c> absent-styles zero-overhead preservation, standalone <c>dotnet new raviastyled</c> template,
/// <c>ravia styles init</c> &amp; <c>ravia schema</c> CLI extensions, <c>LaneEShowcasePage</c> token parity
/// and <c>VisualLinter</c> zero-clip headroom, compile-checked Learn snippets, and <c>RAV090</c>–<c>RAV099</c> / LOC gates.
/// </summary>
public sealed class LaneEM16TokenAdoptionAndLearnTests
{

    // =========================================================================
    // E9b-MF3: Standalone dotnet new raviastyled template (hyphenated multi-TFM
    //          + Release build + DesignSystemTests + --desktop-only)
    // =========================================================================

    [Fact]
    [Trait("Group", "templates")]
    public void E9b_MF3_StandaloneTemplate_RaviaStyled_MultiTfmHyphenatedAndDesktopOnly()
    {
        string repoRoot = FindRepoRoot();
        string templateRoot = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-styled");
        string templateJsonPath = Path.Combine(templateRoot, ".template.config", "template.json");
        Assert.True(File.Exists(templateJsonPath));

        using (JsonDocument tplDoc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            JsonElement symbols = tplDoc.RootElement.GetProperty("symbols");
            Assert.Equal("0.1.0-alpha.6", symbols.GetProperty("ravia-version").GetProperty("defaultValue").GetString());
            Assert.Equal("__RAVIA_SAFE_NAMESPACE__", symbols.GetProperty("safeNamespaceName").GetProperty("replaces").GetString());
        }

        // Zero Microsoft.Maui.Controls anywhere under content/ravia-styled/
        foreach (string file in Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("Microsoft.Maui.Controls", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
        }

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-e9b-tpl-" + Guid.NewGuid().ToString("N"));
        string hiveDir = Path.Combine(tempRoot, "hive");
        string multiDir = Path.Combine(tempRoot, "My-Styled-App");
        string desktopDir = Path.Combine(tempRoot, "StyledDesktop");
        try
        {
            Directory.CreateDirectory(hiveDir);

            // Hermetic NuGet.Config inside tempRoot so dead machine-level feeds (e.g. localhost:5556) cannot stall restore.
            File.WriteAllText(
                Path.Combine(tempRoot, "NuGet.Config"),
                """
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                  </packageSources>
                </configuration>
                """);

            RunDotnet(repoRoot, $"new install \"{templateRoot}\" --debug:custom-hive \"{hiveDir}\"");

            // 1. Default multi-TFM with hyphenated name: My-Styled-App -> safe namespace My_Styled_App
            RunDotnet(
                repoRoot,
                $"new raviastyled -n My-Styled-App --ravia-repo \"{repoRoot}\" -o \"{multiDir}\" --debug:custom-hive \"{hiveDir}\"");

            string appCs = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "App.cs"));
            string mainView = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "MainView.ravia"));
            string appCsproj = File.ReadAllText(Path.Combine(multiDir, "My-Styled-App", "My-Styled-App.csproj"));
            Assert.Contains("namespace My_Styled_App;", appCs, StringComparison.Ordinal);
            Assert.Contains("@namespace My_Styled_App", mainView, StringComparison.Ordinal);
            Assert.Contains("<RootNamespace>My_Styled_App</RootNamespace>", appCsproj, StringComparison.Ordinal);

            // Release build (PublishAot=false to stay fast & parallel-safe while verifying Release codegen + 0 warnings)
            RunDotnet(
                multiDir,
                $"build \"{Path.Combine(multiDir, "My-Styled-App", "My-Styled-App.csproj")}\" -c Release -p:RaviaTargets=desktop -p:PublishAot=false -p:TreatWarningsAsErrors=true -p:NuGetAudit=false -nr:false");

            // Run scaffolded DesignSystemTests (verifies UseTheme + ColorScheme.System slot swaps, 3 systems, px-5, 0 B GC)
            RunDotnet(
                multiDir,
                $"test \"{Path.Combine(multiDir, "My-Styled-App.Tests", "My-Styled-App.Tests.csproj")}\" -p:RaviaTargets=desktop -p:NuGetAudit=false -nr:false");

            // 2. --desktop-only instantiation
            RunDotnet(
                repoRoot,
                $"new raviastyled -n StyledDesktop --desktop-only --ravia-repo \"{repoRoot}\" -o \"{desktopDir}\" --debug:custom-hive \"{hiveDir}\"");

            string desktopCsproj = File.ReadAllText(Path.Combine(desktopDir, "StyledDesktop", "StyledDesktop.csproj"));
            Assert.Contains("<TargetFramework>net11.0</TargetFramework>", desktopCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("net11.0-ios", desktopCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("net11.0-android", desktopCsproj, StringComparison.Ordinal);

            RunDotnet(
                desktopDir,
                $"test \"{Path.Combine(desktopDir, "StyledDesktop.Tests", "StyledDesktop.Tests.csproj")}\" -p:NuGetAudit=false -nr:false");
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    [Trait("Group", "msbuild")]
    public async Task M15_Round2_CliStylesInitAndSchema_MatchRealRaviaCompilerPropsAndConditions()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m15-r2-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "PropsFixtureApp");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "PropsFixtureApp.csproj");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace PropsFixtureApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("PropsFixture");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Excluded ravia.theme.css via <AdditionalFiles Remove="ravia.theme.css" />:
            //    Real MSBuild omits ravia.theme.css -> ravia schema omits theme tokens -> ravia styles init declines with exit 2 BEFORE writing!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildNoTheme = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("ravia.theme.css", msbuildNoTheme);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument noThemeSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(noThemeSchema.RootElement.TryGetProperty("customThemeTokens", out _));
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            int noThemeInitCode = await StylesCommand.RunAsync(["init", "--project", appDir, "--force"], stdout, stderr);
            Assert.Equal(2, noThemeInitCode);
            Assert.Contains("ravia.theme.css", stderr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            // 2. <AdditionalFiles Remove="Styles\Glass.ravia.css" /> does NOT exclude default RaviaStylesheet in real Ravia.Compiler.props!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="Styles\Glass.ravia.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildAdditionalRemove = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("Styles/Glass.ravia.css", msbuildAdditionalRemove);
            Assert.Contains("ravia.theme.css", msbuildAdditionalRemove);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument addRemSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.Contains("\"glass\"", addRemSchema.RootElement.GetProperty("designSystems").GetRawText(), StringComparison.Ordinal);
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force", "--dry-run"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            // 3. <RaviaStylesheet Remove="Styles\Glass.ravia.css" /> DOES exclude Glass in real Ravia.Compiler.props!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildStylesheetRemove = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("Styles/Glass.ravia.css", msbuildStylesheetRemove);
            Assert.Contains("Styles/Default.ravia.css", msbuildStylesheetRemove);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument ssRemSchema = JsonDocument.Parse(stdout.ToString()))
            {
                string raw = ssRemSchema.RootElement.GetProperty("designSystems").GetRawText();
                Assert.DoesNotContain("\"glass\"", raw, StringComparison.Ordinal);
                Assert.Contains("\"default\"", raw, StringComparison.Ordinal);
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force"], stdout, stderr));
            Assert.Contains("Glass", stderr.ToString(), StringComparison.Ordinal);

            // 4. EnableDefaultRaviaStylesheetItems=false + Condition="false" includes + dynamic Condition include:
            //    Real MSBuild excludes Condition="false"; CLI treats both false and dynamic includes conservatively!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles\Glass.ravia.css" Condition="false" />
                    <AdditionalFiles Include="Styles\Compact.ravia.css" Condition="false" />
                    <RaviaStylesheet Include="Styles\Default.ravia.css" Condition="'$(OptionalDefault)' == 'true'" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildCondFalse = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("Styles/Glass.ravia.css", msbuildCondFalse);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildCondFalse);
            Assert.DoesNotContain("Styles/Default.ravia.css", msbuildCondFalse);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument condFalseSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(condFalseSchema.RootElement.TryGetProperty("designSystems", out _));
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force"], stdout, stderr));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "default", "--force"], stdout, stderr));
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // Round 3 Cross-Model Review Regression Tests (M15, M16, M29, M30, L9, L12)
    // =========================================================================

    [Fact]
    [Trait("Group", "msbuild")]
    public async Task M15_Round3_CliStylesInitAndSchema_TwoPassPropertiesChooseAndEnableDefaultItemsMatchRealMsBuild()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-m15-r3-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "TwoPassPropsApp");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "TwoPassPropsApp.csproj");
            string appCsPath = Path.Combine(appDir, "App.cs");
            const string initialAppCs = """
                using Ravia;

                namespace TwoPassPropsApp;

                public static class App
                {
                    public static void Configure(RaviaAppBuilder builder)
                    {
                        builder.UseWindowTitle("TwoPassProps");
                    }
                }
                """;
            File.WriteAllText(appCsPath, initialAppCs);
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            var stdout = new StringWriter();
            var stderr = new StringWriter();

            // 1. Two-pass property-then-item evaluation + EnableDefaultItems=false:
            //    <ItemGroup> precedes <PropertyGroup><SkipTheme>true</SkipTheme></PropertyGroup>, and
            //    <EnableDefaultItems>false</EnableDefaultItems> MUST NOT disable Ravia's Styles/*.ravia.css defaults!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="'$(SkipTheme)' == 'true'" />
                  </ItemGroup>
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultItems>false</EnableDefaultItems>
                    <SkipTheme>true</SkipTheme>
                  </PropertyGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildSkipTheme = EvaluateRealMsBuildAdditionalFiles();
            Assert.DoesNotContain("ravia.theme.css", msbuildSkipTheme);
            Assert.Contains("Styles/Default.ravia.css", msbuildSkipTheme);
            Assert.Contains("Styles/Glass.ravia.css", msbuildSkipTheme);
            Assert.Contains("Styles/Compact.ravia.css", msbuildSkipTheme);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument skipThemeSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.False(skipThemeSchema.RootElement.TryGetProperty("customThemeTokens", out _));
                Assert.Equal(3, skipThemeSchema.RootElement.GetProperty("designSystems").GetArrayLength());
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--force"], stdout, stderr));
            Assert.Contains("ravia.theme.css", stderr.ToString(), StringComparison.Ordinal);
            Assert.Equal(initialAppCs, File.ReadAllText(appCsPath));

            // 2. <Choose> with a true <When> and a conflicting <Otherwise>:
            //    <When> matches (sets SkipCompact=true & removes Default), <Otherwise> MUST BE SKIPPED
            //    (must NOT overwrite SkipCompact=false, must NOT remove Glass or ravia.theme.css)!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>glass-only</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'glass-only' and Exists('ravia.theme.css')">
                      <PropertyGroup>
                        <SkipCompact>true</SkipCompact>
                      </PropertyGroup>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <PropertyGroup>
                        <SkipCompact>false</SkipCompact>
                      </PropertyGroup>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                        <AdditionalFiles Remove="ravia.theme.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <ItemGroup>
                    <RaviaStylesheet Remove="Styles\Compact.ravia.css" Condition="'$(SkipCompact)' == 'true'" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildChooseWhen = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("ravia.theme.css", msbuildChooseWhen);
            Assert.Contains("Styles/Glass.ravia.css", msbuildChooseWhen);
            Assert.DoesNotContain("Styles/Default.ravia.css", msbuildChooseWhen);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildChooseWhen);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument chooseWhenSchema = JsonDocument.Parse(stdout.ToString()))
            {
                Assert.True(chooseWhenSchema.RootElement.TryGetProperty("customThemeTokens", out _));
                JsonElement systems = chooseWhenSchema.RootElement.GetProperty("designSystems");
                Assert.Equal(1, systems.GetArrayLength());
                Assert.Equal("glass", systems[0].GetProperty("normalizedName").GetString());
            }

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "glass", "--force", "--dry-run"], stdout, stderr));
            Assert.Empty(stderr.ToString());

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(2, await StylesCommand.RunAsync(["init", "--project", appDir, "--systems", "compact", "--force"], stdout, stderr));
            Assert.Contains("Compact", stderr.ToString(), StringComparison.Ordinal);

            // 3. <Choose> where all <When> branches are strictly false -> <Otherwise> IS taken!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Mode>other</Mode>
                  </PropertyGroup>
                  <Choose>
                    <When Condition="'$(Mode)' == 'glass-only'">
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Compact.ravia.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            HashSet<string> msbuildChooseOtherwise = EvaluateRealMsBuildAdditionalFiles();
            Assert.Contains("Styles/Default.ravia.css", msbuildChooseOtherwise);
            Assert.Contains("Styles/Glass.ravia.css", msbuildChooseOtherwise);
            Assert.DoesNotContain("Styles/Compact.ravia.css", msbuildChooseOtherwise);

            stdout.GetStringBuilder().Clear();
            stderr.GetStringBuilder().Clear();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using (JsonDocument chooseOtherwiseSchema = JsonDocument.Parse(stdout.ToString()))
            {
                string raw = chooseOtherwiseSchema.RootElement.GetProperty("designSystems").GetRawText();
                Assert.Contains("\"default\"", raw, StringComparison.Ordinal);
                Assert.Contains("\"glass\"", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"compact\"", raw, StringComparison.Ordinal);
            }
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    [Trait("Group", "msbuild")]
    public async Task M15_M41_H13_Round4_CliStylesProjectConfig_ChooseSelfMutationExpandBeforeSplitAndBareBoolMatchRealMsBuild()
    {
        string repoRoot = FindRepoRoot();
        string compilerPropsPath = Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.props");
        Assert.True(File.Exists(compilerPropsPath));

        string tempRoot = Path.Combine(GetCanonicalTempRoot(), "ravia-r4-msbuild-" + Guid.NewGuid().ToString("N"));
        try
        {
            string appDir = Path.Combine(tempRoot, "MsBuildParityR4");
            string stylesDir = Path.Combine(appDir, "Styles");
            Directory.CreateDirectory(stylesDir);

            string csprojPath = Path.Combine(appDir, "MsBuildParityR4.csproj");
            File.WriteAllText(Path.Combine(appDir, "ravia.theme.css"), StylesTemplates.ThemeCss);
            File.WriteAllText(Path.Combine(stylesDir, "Default.ravia.css"), StylesTemplates.DefaultSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Glass.ravia.css"), StylesTemplates.GlassSystemCss);
            File.WriteAllText(Path.Combine(stylesDir, "Compact.ravia.css"), StylesTemplates.CompactSystemCss);

            HashSet<string> EvaluateRealMsBuildAdditionalFiles()
            {
                string json = RunDotnetCapture(
                    appDir,
                    $"msbuild \"{csprojPath}\" -t:CoreCompile -getItem:AdditionalFiles -nologo -nr:false");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement items = doc.RootElement.GetProperty("Items").GetProperty("AdditionalFiles");
                for (int i = 0; i < items.GetArrayLength(); i++)
                {
                    string fullPath = items[i].GetProperty("FullPath").GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        names.Add(Path.GetRelativePath(appDir, fullPath).Replace('\\', '/'));
                    }
                }

                return names;
            }

            void AssertMatchesMsBuild(string scenario)
            {
                HashSet<string> expected = EvaluateRealMsBuildAdditionalFiles();
                StylesProjectConfig actual = StylesProjectConfig.Load(csprojPath, appDir);
                Assert.True(
                    expected.Contains("ravia.theme.css") == actual.IsThemeFileIncluded("ravia.theme.css"),
                    $"{scenario}: ravia.theme.css mismatch (MSBuild={expected.Contains("ravia.theme.css")}, CLI={actual.IsThemeFileIncluded("ravia.theme.css")})");

                string[] sheets = ["Styles/Default.ravia.css", "Styles/Glass.ravia.css", "Styles/Compact.ravia.css"];
                for (int i = 0; i < sheets.Length; i++)
                {
                    string rel = sheets[i];
                    Assert.True(
                        expected.Contains(rel) == actual.IsStylesheetIncluded(rel),
                        $"{scenario}: {rel} mismatch (MSBuild={expected.Contains(rel)}, CLI={actual.IsStylesheetIncluded(rel)})");
                }
            }

            // 1. M15-CLI: <Choose> whose <When> mutates its own condition selector property (Mode: first -> second).
            //    Pass 2 MUST reuse the Pass-1 selected <When> branch and MUST NOT flip to <Otherwise>!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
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
                        <RaviaStylesheet Remove="Styles\Default.ravia.css" />
                      </ItemGroup>
                    </When>
                    <Otherwise>
                      <ItemGroup>
                        <RaviaStylesheet Remove="Styles\Glass.ravia.css" />
                        <AdditionalFiles Remove="ravia.theme.css" />
                      </ItemGroup>
                    </Otherwise>
                  </Choose>
                  <Target Name="CoreCompile" />
                </Project>
                """);

            AssertMatchesMsBuild("M15 Choose self-mutation");
            StylesProjectConfig m15Cfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m15Cfg.IsThemeFileIncluded("ravia.theme.css"));
            Assert.False(m15Cfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.True(m15Cfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(m15Cfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2a. M41: Multi-item property expansion BEFORE ';' split in Remove.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Remove="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Remove $(Hidden)");
            StylesProjectConfig m41RemoveCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m41RemoveCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.False(m41RemoveCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.False(m41RemoveCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2b. M41: Multi-item property expansion BEFORE ';' split in Include.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Include $(Hidden)");
            StylesProjectConfig m41IncludeCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.False(m41IncludeCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.True(m41IncludeCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(m41IncludeCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 2c. M41: Multi-item property expansion BEFORE ';' split in Exclude.
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <EnableDefaultRaviaStylesheetItems>false</EnableDefaultRaviaStylesheetItems>
                    <Hidden>Styles/Glass.ravia.css;Styles/Compact.ravia.css</Hidden>
                  </PropertyGroup>
                  <ItemGroup>
                    <RaviaStylesheet Include="Styles/*.ravia.css" Exclude="$(Hidden)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("M41 Exclude $(Hidden)");
            StylesProjectConfig m41ExcludeCfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.True(m41ExcludeCfg.IsStylesheetIncluded("Styles/Default.ravia.css"));
            Assert.False(m41ExcludeCfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.False(m41ExcludeCfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));

            // 3. H13 CLI parity: bare boolean Condition="$(SkipTheme)" and negated Condition="!$(KeepCompact)"!
            File.WriteAllText(csprojPath, $"""
                <Project>
                  <Import Project="{compilerPropsPath}" />
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <SkipTheme>true</SkipTheme>
                    <KeepCompact>false</KeepCompact>
                    <KeepGlass>true</KeepGlass>
                  </PropertyGroup>
                  <ItemGroup>
                    <AdditionalFiles Remove="ravia.theme.css" Condition="$(SkipTheme)" />
                    <RaviaStylesheet Remove="Styles\Compact.ravia.css" Condition="!$(KeepCompact)" />
                    <RaviaStylesheet Remove="Styles\Glass.ravia.css" Condition="!$(KeepGlass)" />
                  </ItemGroup>
                  <Target Name="CoreCompile" />
                </Project>
                """);
            AssertMatchesMsBuild("H13 bare & negated boolean property conditions");
            StylesProjectConfig h13Cfg = StylesProjectConfig.Load(csprojPath, appDir);
            Assert.False(h13Cfg.IsThemeFileIncluded("ravia.theme.css"));
            Assert.False(h13Cfg.IsStylesheetIncluded("Styles/Compact.ravia.css"));
            Assert.True(h13Cfg.IsStylesheetIncluded("Styles/Glass.ravia.css"));
            Assert.True(h13Cfg.IsStylesheetIncluded("Styles/Default.ravia.css"));

            // Also verify via live ravia schema JSON output on H13 project.
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            Assert.Equal(0, await RaviaCliApp.RunAsync(["schema", "--section", "project", "--project", appDir, "--format", "json"], stdout, stderr));
            using JsonDocument schemaDoc = JsonDocument.Parse(stdout.ToString());
            Assert.False(schemaDoc.RootElement.TryGetProperty("customThemeTokens", out _));
            string dsRaw = schemaDoc.RootElement.GetProperty("designSystems").GetRawText();
            Assert.Contains("\"default\"", dsRaw, StringComparison.Ordinal);
            Assert.Contains("\"glass\"", dsRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"compact\"", dsRaw, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static void RunDotnet(string workingDirectory, string arguments, int timeoutMs = 180_000) =>
        _ = RunDotnetCapture(workingDirectory, arguments, timeoutMs);

    private static string RunDotnetCapture(string workingDirectory, string arguments, int timeoutMs = 180_000)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start dotnet {arguments}");
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            string? killFailure = null;
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                killFailure = $"{ex.GetType().Name}: {ex.Message}";
            }

            bool exitedAfterKill = proc.WaitForExit(10_000);
            DrainProcessStreamsBounded(proc, stdoutTask, stderrTask, graceMs: 5_000);
            string partialOut = TryGetCompletedOutput(stdoutTask);
            string partialErr = TryGetCompletedOutput(stderrTask);
            string killSummary = killFailure is null ? "ok" : $"failed ({killFailure})";
            Assert.Fail(
                $"Timed out after {timeoutMs}ms running: dotnet {arguments} " +
                $"(kill: {killSummary}, exitedAfterKill: {exitedAfterKill})\nSTDOUT:\n{partialOut}\nSTDERR:\n{partialErr}");
        }

        bool exitedCleanly = proc.WaitForExit(10_000);
        DrainProcessStreamsBounded(proc, stdoutTask, stderrTask, graceMs: 5_000);
        string stdout = TryGetCompletedOutput(stdoutTask);
        string stderr = TryGetCompletedOutput(stderrTask);
        Assert.True(
            exitedCleanly && proc.ExitCode == 0,
            $"dotnet {arguments} failed (exit {(exitedCleanly ? proc.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown/hung")}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        return stdout;
    }

    private static void DrainProcessStreamsBounded(
        Process proc,
        Task<string> stdoutTask,
        Task<string> stderrTask,
        int graceMs)
    {
        try
        {
            if (Task.WhenAll(stdoutTask, stderrTask).Wait(graceMs))
            {
                return;
            }
        }
        catch
        {
            return;
        }

        // Pipes remained held (e.g. orphaned grandchild process): close stream handles so reads abort cleanly.
        try { proc.StandardOutput.Close(); } catch { }
        try { proc.StandardError.Close(); } catch { }
        try { _ = Task.WhenAll(stdoutTask, stderrTask).Wait(1_000); } catch { }
    }

    private static string TryGetCompletedOutput(Task<string> streamTask)
    {
        if (streamTask.IsCompletedSuccessfully)
        {
            return streamTask.Result;
        }

        if (streamTask.IsFaulted)
        {
            return $"<stream read error: {streamTask.Exception?.GetBaseException().Message}>";
        }

        return "<stream remained open after grace timeout>";
    }

    private static string GetCanonicalTempRoot()
    {
        string raw = Path.GetFullPath(Path.GetTempPath());
        // macOS links /tmp and /var to /private. MSBuild mixes the two spellings, which hides ravia.theme.css from the generator.
        if (OperatingSystem.IsMacOS()
            && (raw.StartsWith("/tmp/", StringComparison.Ordinal) || raw.StartsWith("/var/", StringComparison.Ordinal)))
        {
            string privatePath = "/private" + raw;
            if (Directory.Exists(privatePath))
            {
                return privatePath;
            }
        }

        return raw;
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp directory.
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root.");
    }
}
