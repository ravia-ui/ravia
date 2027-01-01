using System.Xml.Linq;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Contract tests for M12e.2 (<c>E5b</c>): Playwright Chromium E2E gate (<c>make verify-web</c>),
/// 37-package Web NuGet manifest parity, <c>Ravia.Web.DevHost</c> packaging guard, template/CLI
/// readiness stamps, and production Web Learn guides.
/// </summary>
public sealed class LaneEW5bWebE2eAndPackagingTests
{
    [Fact]
    public void WebNuGetProjects_IncludeBuildAndBuildTransitiveMirrors_AndDevHostGuard()
    {
        string repoRoot = LocateRepoRoot();

        XDocument webCsproj = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.Web", "Ravia.Web.csproj"));
        string[] webPaths = webCsproj
            .Descendants("None")
            .Select(static e => e.Attribute("PackagePath")?.Value ?? string.Empty)
            .ToArray();
        Assert.Contains("buildTransitive/Ravia.Web.props", webPaths);
        Assert.Contains("buildTransitive/Ravia.Web.targets", webPaths);
        Assert.Contains("build/Ravia.Web.props", webPaths);
        Assert.Contains("build/Ravia.Web.targets", webPaths);
        Assert.Contains("tools/devhost/Ravia.Web.DevHost.dll", webPaths);

        XElement? guardTarget = webCsproj
            .Descendants("Target")
            .SingleOrDefault(static t => t.Attribute("Name")?.Value == "_VerifyRaviaWebDevHostArtifacts");
        Assert.NotNull(guardTarget);
        Assert.Equal("GenerateNuspec", guardTarget!.Attribute("BeforeTargets")?.Value);
        Assert.Contains("RaviaPackNuGet", guardTarget.Attribute("Condition")?.Value ?? string.Empty, StringComparison.Ordinal);

        XDocument webGpuCsproj = XDocument.Load(Path.Combine(repoRoot, "src", "Ravia.WebGpu", "Ravia.WebGpu.csproj"));
        string[] webGpuPaths = webGpuCsproj
            .Descendants("None")
            .Select(static e => e.Attribute("PackagePath")?.Value ?? string.Empty)
            .ToArray();
        Assert.Contains("buildTransitive/Ravia.WebGpu.targets", webGpuPaths);
        Assert.Contains("build/Ravia.WebGpu.targets", webGpuPaths);

        string webProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Web", "buildTransitive", "Ravia.Web.props"));
        Assert.Contains("%(_RaviaAssetResolved._RaviaLogicalName)", webProps, StringComparison.Ordinal);
        Assert.Contains("%(_RaviaFontResolved._RaviaLogicalName)", webProps, StringComparison.Ordinal);
        Assert.Contains("ContentRoot=\"%(_RaviaWebStaticCandidate.AssetContentRoot)\"", webProps, StringComparison.Ordinal);
    }

    [Fact]
    public void PackAndVerifyNuGetScripts_CoverAllSixWebPackages_AndOptInAdapters()
    {
        string repoRoot = LocateRepoRoot();
        string packScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "pack-nuget.sh"));
        string verifyFeed = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh"));
        string publishWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));

        string[] webPackages =
        [
            "Ravia.Web",
            "Ravia.WebGpu",
            "Ravia.Video.Web",
            "Ravia.MapLibre.Web",
            "Ravia.Audio.Web",
            "Ravia.Camera.Web",
        ];

        foreach (string pkg in webPackages)
        {
            Assert.Contains($"\"{pkg}\"", packScript, StringComparison.Ordinal);
            Assert.Contains(pkg, publishWorkflow, StringComparison.Ordinal);
            Assert.Contains(pkg, verifyFeed, StringComparison.Ordinal);
        }

        Assert.Contains("tools/devhost/Ravia.Web.DevHost.dll", packScript, StringComparison.Ordinal);
        Assert.Contains("Ravia.Web.DevHost\" not in deps", packScript, StringComparison.Ordinal);
        Assert.Contains("--skip-web", verifyFeed, StringComparison.Ordinal);
        Assert.Contains("ComputeRunArguments", verifyFeed, StringComparison.Ordinal);
        Assert.Contains("_content/WebSplitApp.Shared/Assets/app-icon.svg", verifyFeed, StringComparison.Ordinal);
        Assert.Contains("dotnet workload install maui-mobile wasm-tools", publishWorkflow, StringComparison.Ordinal);
    }

    [Fact]
    public void VerifyWebHarness_MakefileAndScripts_FollowLockedW6AContract()
    {
        string repoRoot = LocateRepoRoot();

        string makefile = File.ReadAllText(Path.Combine(repoRoot, "Makefile"));
        Assert.Contains("verify-web:", makefile, StringComparison.Ordinal);
        Assert.Contains("tools/verify-web.sh", makefile, StringComparison.Ordinal);

        string verifyWebSh = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-web.sh"));
        Assert.Contains("MSBUILDDISABLENODEREUSE=1", verifyWebSh, StringComparison.Ordinal);
        Assert.Contains("tools/web-e2e/run-web-e2e.mjs", verifyWebSh, StringComparison.Ordinal);

        string runWebE2e = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "run-web-e2e.mjs"));
        Assert.Contains("VERIFY_WEB_PASS", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("--ravia-repo", runWebE2e, StringComparison.Ordinal);
        Assert.DoesNotContain("--repo-root", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"note-row-1\"", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"new-note-btn\"", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("/notes/1", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("assertZeroSteadyStateGc", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("assertZeroIdleRafWindow", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("crossOriginIsolated", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("navigator.serviceWorker.ready", runWebE2e, StringComparison.Ordinal);
        Assert.Contains("beforeunload", runWebE2e, StringComparison.Ordinal);

        string staticServer = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "lib", "static-dist-server.mjs"));
        Assert.Contains("parseHeadersFile", staticServer, StringComparison.Ordinal);
        Assert.Contains("resolveHeadersForPath", staticServer, StringComparison.Ordinal);
        Assert.Contains("Content-Encoding", staticServer, StringComparison.Ordinal);
        Assert.Contains("/_framework/", staticServer, StringComparison.Ordinal);

        string launcher = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "lib", "browser-launcher.mjs"));
        Assert.Contains("RAVIA_WEB_E2E_HEADED", launcher, StringComparison.Ordinal);
        Assert.Contains("createE2ePage", launcher, StringComparison.Ordinal);
        Assert.Contains("export default null;", launcher, StringComparison.Ordinal);

        string assertions = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "lib", "parity-assertions.mjs"));
        Assert.Contains("export async function assertZeroIdleRafWindow", assertions, StringComparison.Ordinal);
    }

    [Fact]
    public void WebTemplateAndCliMainJs_StampDeterministicRendererReadinessAttributes()
    {
        string repoRoot = LocateRepoRoot();
        string templateMainJs = File.ReadAllText(Path.Combine(
            repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", "Web", "RaviaStarterApp.Web", "wwwroot", "main.js"));
        string cliAddWeb = File.ReadAllText(Path.Combine(
            repoRoot, "src", "Ravia.Cli", "Commands", "AddCommand.Web.cs"));

        foreach (string content in new[] { templateMainJs, cliAddWeb })
        {
            Assert.Contains("GetActiveRenderer", content, StringComparison.Ordinal);
            Assert.Contains("document.documentElement.dataset.raviaRenderer", content, StringComparison.Ordinal);
            Assert.Contains("document.documentElement.dataset.raviaWebgpuReady", content, StringComparison.Ordinal);
        }

        string starterDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-app", "RaviaStarterApp");
        foreach (string file in new[] { "AppShell.ravia", "NotesPage.ravia", "NoteInspectorPage.ravia", "NewNoteSheet.ravia" })
        {
            string markup = File.ReadAllText(Path.Combine(starterDir, file));
            Assert.Contains("@namespace RaviaStarterApp", markup, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LearnProductionWebGuides_AndSnippets_AreWiredAndFreeOfStalePrototypeApi()
    {
        string repoRoot = LocateRepoRoot();

        string webGuide = File.ReadAllText(Path.Combine(
            repoRoot, "learn", "src", "content", "docs", "guides", "web-and-webgpu.mdx"));
        Assert.DoesNotContain("RaviaWebMediaAdapters.Register", webGuide, StringComparison.Ordinal);
        Assert.Contains("UseWebVideo()", webGuide, StringComparison.Ordinal);
        Assert.Contains("UseWebMapLibre()", webGuide, StringComparison.Ordinal);
        Assert.Contains("LaneEW5bSnippets.cs", webGuide, StringComparison.Ordinal);
        Assert.Contains("/guides/deploying-web/", webGuide, StringComparison.Ordinal);

        string deployGuide = File.ReadAllText(Path.Combine(
            repoRoot, "learn", "src", "content", "docs", "guides", "deploying-web.md"));
        Assert.Contains("dotnet new ravia", deployGuide, StringComparison.Ordinal);
        Assert.Contains("ravia package web", deployGuide, StringComparison.Ordinal);
        Assert.Contains("--coop-coep", deployGuide, StringComparison.Ordinal);
        Assert.Contains("make verify-web", deployGuide, StringComparison.Ordinal);
        Assert.Contains("dataset.raviaRenderer", deployGuide, StringComparison.Ordinal);
        Assert.DoesNotContain("analyze-size --web --project", deployGuide, StringComparison.Ordinal);
        Assert.Contains("ravia analyze-size --web MyApp.Web/MyApp.Web.csproj", deployGuide, StringComparison.Ordinal);

        string astroConfig = File.ReadAllText(Path.Combine(repoRoot, "learn", "astro.config.mjs"));
        Assert.Contains("guides/deploying-web", astroConfig, StringComparison.Ordinal);

        string snippet = File.ReadAllText(Path.Combine(
            repoRoot, "learn", "snippets", "Ravia.Learn.Snippets", "LaneEW5bSnippets.cs"));
        Assert.Contains("using Ravia.Web.Bridges;", snippet, StringComparison.Ordinal);
        Assert.Contains("namespace Ravia.Learn.Snippets;", snippet, StringComparison.Ordinal);
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx from test output directory.");
    }
}
