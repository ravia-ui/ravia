using System.Text;
using System.Xml.Linq;

namespace Ravia.Cli.Commands;

internal static partial class AddCommand
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static bool TryNormalizeWebRendererOption(string? raw, string featureKey, out string renderer, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            renderer = string.Equals(featureKey, "webgpu", StringComparison.OrdinalIgnoreCase) ? "webgpu" : "html";
            return true;
        }

        string trimmed = raw.Trim().ToLowerInvariant();
        if (trimmed is "html" or "webgpu" or "both")
        {
            renderer = trimmed;
            return true;
        }

        renderer = "html";
        error = $"Unsupported --renderer value '{raw}'. Expected html, webgpu, or both.";
        return false;
    }

    private static void ApplyWebHeadFeature(
        AddWorkspace ws,
        AddFeatureSpec feature,
        string renderer,
        bool dryRun,
        List<AddFileEditEntry> edits,
        List<string> notes,
        ref bool anyModified)
    {
        XDocument coreDoc = LoadXmlPreservingWhitespace(ws.CoreProjectPath);
        XElement coreRoot = coreDoc.Root ?? throw new InvalidOperationException($"Project file '{ws.CoreProjectPath}' has no root element.");
        bool repoGated = UsesRaviaRepoRootGate(coreRoot);
        string versionExpr = ResolveVersionExpression(coreRoot, ws.CoreProjectPath);
        string? repoRootValue = ReadProperty(coreDoc, "RaviaRepoRoot");

        string coreFileStem = Path.GetFileNameWithoutExtension(ws.CoreProjectPath);
        string appStem = ws.IsSplit && coreFileStem.EndsWith(".Shared", StringComparison.OrdinalIgnoreCase)
            ? coreFileStem[..^".Shared".Length]
            : coreFileStem;

        string rootNamespace = ReadProperty(coreDoc, "RootNamespace") ?? SanitizeCSharpNamespace(appStem);
        string webProjectName = appStem + ".Web";
        string coreDir = Path.GetDirectoryName(ws.CoreProjectPath) ?? Environment.CurrentDirectory;
        string workspaceRoot = Directory.GetParent(coreDir)?.FullName ?? coreDir;

        string webCsprojPath;
        if (!string.IsNullOrWhiteSpace(ws.WebProjectPath))
        {
            webCsprojPath = ws.WebProjectPath;
        }
        else
        {
            string webDir = Path.Combine(workspaceRoot, webProjectName);
            webCsprojPath = Path.Combine(webDir, webProjectName + ".csproj");
        }

        if (!MacOsBundleBuilder.IsPathWithinBoundary(webCsprojPath, workspaceRoot))
        {
            throw new InvalidOperationException($"Resolved Web project path '{webCsprojPath}' escapes workspace root '{workspaceRoot}'.");
        }

        string webDirFull = Path.GetDirectoryName(webCsprojPath)!;
        bool useWebGpu = renderer is "webgpu" or "both";

        // 1. For --split workspaces: ensure <App>.Shared references Ravia.Web and has App.cs.
        if (ws.IsSplit)
        {
            ApplySplitSharedWebSupport(ws.CoreProjectPath, versionExpr, repoGated, dryRun, edits, ref anyModified);
            EnsureSplitSharedAppCs(ws.CoreProjectPath, rootNamespace, ws.ApplicationTitle, dryRun, edits, notes, ref anyModified);
        }

        // 2. Scaffold new or upgrade existing <App>.Web.csproj (including syncing already-installed brownfield features).
        if (!File.Exists(webCsprojPath))
        {
            string csprojContent = BuildCompanionWebCsproj(
                webProjectName: webProjectName,
                appStem: appStem,
                rootNamespace: rootNamespace,
                appTitle: ws.ApplicationTitle,
                renderer: renderer,
                isSplit: ws.IsSplit,
                repoGated: repoGated,
                versionExpr: versionExpr,
                repoRootValue: repoRootValue,
                coreDoc: coreDoc);

            XDocument webDoc = XDocument.Parse(csprojContent, LoadOptions.PreserveWhitespace);
            XElement webRoot = webDoc.Root!;
            var actions = new List<string> { $"Created companion WebAssembly project ({renderer})" };
            SyncInstalledCoreFeaturesToWebDocument(
                coreRoot: coreRoot,
                webRoot: webRoot,
                webCsprojPath: webCsprojPath,
                isSplit: ws.IsSplit,
                repoGated: repoGated,
                versionExpr: versionExpr,
                repoRootValue: repoRootValue,
                actions: actions,
                notes: notes);

            if (!dryRun)
            {
                string? dir = Path.GetDirectoryName(webCsprojPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                SaveXmlPreservingFormatting(webDoc, webCsprojPath);
            }

            anyModified = true;
            edits.Add(new AddFileEditEntry(webCsprojPath, "csproj", actions));
        }
        else
        {
            UpgradeExistingWebCsproj(
                webCsprojPath: webCsprojPath,
                coreRoot: coreRoot,
                isSplit: ws.IsSplit,
                renderer: renderer,
                useWebGpu: useWebGpu,
                versionExpr: versionExpr,
                repoGated: repoGated,
                repoRootValue: repoRootValue,
                dryRun: dryRun,
                edits: edits,
                notes: notes,
                ref anyModified);
        }

        // 3. Ensure Properties/launchSettings.json & wwwroot/{index.html,main.js,favicon.svg}.
        string launchSettingsPath = Path.Combine(webDirFull, "Properties", "launchSettings.json");
        if (!File.Exists(launchSettingsPath))
        {
            WriteNewFileIfNotDryRun(launchSettingsPath, BuildWebLaunchSettingsJson(webProjectName), dryRun);
            anyModified = true;
            edits.Add(new AddFileEditEntry(launchSettingsPath, "config", ["Created pure-.NET WasmAppHost launchSettings.json"]));
        }

        string indexHtmlPath = Path.Combine(webDirFull, "wwwroot", "index.html");
        if (!File.Exists(indexHtmlPath))
        {
            WriteNewFileIfNotDryRun(indexHtmlPath, BuildWebIndexHtml(ws.ApplicationTitle, renderer), dryRun);
            anyModified = true;
            edits.Add(new AddFileEditEntry(indexHtmlPath, "wwwroot", [$"Created wwwroot/index.html ({renderer})"]));
        }
        else if (useWebGpu)
        {
            string existingHtml = File.ReadAllText(indexHtmlPath);
            if (!existingHtml.Contains("id=\"ravia-webgpu-canvas\"", StringComparison.Ordinal) &&
                !existingHtml.Contains("id='ravia-webgpu-canvas'", StringComparison.Ordinal))
            {
                string updatedHtml = InjectWebGpuCanvasIntoIndexHtml(existingHtml);
                if (!string.Equals(updatedHtml, existingHtml, StringComparison.Ordinal))
                {
                    if (!dryRun)
                    {
                        File.WriteAllText(indexHtmlPath, updatedHtml, s_utf8NoBom);
                    }

                    anyModified = true;
                    edits.Add(new AddFileEditEntry(indexHtmlPath, "wwwroot", ["Added <canvas id=\"ravia-webgpu-canvas\"> to wwwroot/index.html"]));
                }
            }
        }

        string mainJsPath = Path.Combine(webDirFull, "wwwroot", "main.js");
        if (!File.Exists(mainJsPath))
        {
            WriteNewFileIfNotDryRun(mainJsPath, BuildWebMainJs(), dryRun);
            anyModified = true;
            edits.Add(new AddFileEditEntry(mainJsPath, "wwwroot", ["Created wwwroot/main.js (fixed RaviaWebExports + diagnostics hash scrub)"]));
        }

        string faviconPath = Path.Combine(webDirFull, "wwwroot", "favicon.svg");
        if (!File.Exists(faviconPath))
        {
            WriteNewFileIfNotDryRun(faviconPath, BuildWebFaviconSvg(), dryRun);
            anyModified = true;
            edits.Add(new AddFileEditEntry(faviconPath, "wwwroot", ["Created wwwroot/favicon.svg"]));
        }

        // 4. Register <App>.Web/<App>.Web.csproj in parent <App>.slnx if present.
        if (!string.IsNullOrWhiteSpace(ws.SolutionPath) && File.Exists(ws.SolutionPath))
        {
            RegisterProjectInSlnx(ws.SolutionPath, webCsprojPath, dryRun, edits, ref anyModified);
        }

        if (feature.Key == "webgpu")
        {
            notes.Add($"Run 'ravia run -t web --watch --web-renderer {renderer}' to launch the browser WebGPU dev loop (zero Node.js).");
        }
        else
        {
            notes.Add("Run 'ravia run -t web --watch' to launch the pure-.NET browser dev loop (requires .NET 'wasm-tools' workload).");
        }
    }

    private static void ApplyWebFeatureSyncIfPresent(
        AddWorkspace ws,
        AddFeatureSpec feature,
        bool dryRun,
        List<AddFileEditEntry> edits,
        List<string> notes,
        ref bool anyModified)
    {
        if (string.IsNullOrWhiteSpace(ws.WebProjectPath) || !File.Exists(ws.WebProjectPath))
        {
            return;
        }

        bool syncCore = !ws.IsSplit && feature.SupportsWeb;
        bool syncWebAdapter = !string.IsNullOrWhiteSpace(feature.WebPackageId);
        if (!syncCore && !syncWebAdapter)
        {
            return;
        }

        XDocument webDoc = LoadXmlPreservingWhitespace(ws.WebProjectPath);
        XElement webRoot = webDoc.Root ?? throw new InvalidOperationException($"Project file '{ws.WebProjectPath}' has no root element.");
        bool repoGated = UsesRaviaRepoRootGate(webRoot);
        string versionExpr = ResolveVersionExpression(webRoot, ws.WebProjectPath);
        string? repoRootValue = ReadProperty(webDoc, "RaviaRepoRoot") ?? Environment.GetEnvironmentVariable("RAVIA_REPO_ROOT");
        var actions = new List<string>();

        SyncSingleFeatureToWebDocument(
            webRoot: webRoot,
            webCsprojPath: ws.WebProjectPath,
            isSplit: ws.IsSplit,
            repoGated: repoGated,
            versionExpr: versionExpr,
            repoRootValue: repoRootValue,
            feature: feature,
            actions: actions,
            notes: notes);

        if (actions.Count > 0)
        {
            anyModified = true;
            if (!dryRun)
            {
                SaveXmlPreservingFormatting(webDoc, ws.WebProjectPath);
            }

            edits.Add(new AddFileEditEntry(ws.WebProjectPath, "csproj", actions));
        }
    }

    private static void SyncInstalledCoreFeaturesToWebDocument(
        XElement coreRoot,
        XElement webRoot,
        string webCsprojPath,
        bool isSplit,
        bool repoGated,
        string versionExpr,
        string? repoRootValue,
        List<string> actions,
        List<string> notes)
    {
        for (int i = 0; i < AddFeatureCatalog.All.Count; i++)
        {
            AddFeatureSpec candidate = AddFeatureCatalog.All[i];
            if (candidate.IsWebHeadFeature)
            {
                continue;
            }

            bool installedInCore = HasItem(coreRoot, "PackageReference", candidate.CorePackageId) ||
                HasProjectReference(coreRoot, candidate.CorePackageId);
            if (!installedInCore)
            {
                continue;
            }

            SyncSingleFeatureToWebDocument(
                webRoot: webRoot,
                webCsprojPath: webCsprojPath,
                isSplit: isSplit,
                repoGated: repoGated,
                versionExpr: versionExpr,
                repoRootValue: repoRootValue,
                feature: candidate,
                actions: actions,
                notes: notes);
        }
    }

    private static void SyncSingleFeatureToWebDocument(
        XElement webRoot,
        string webCsprojPath,
        bool isSplit,
        bool repoGated,
        string versionExpr,
        string? repoRootValue,
        AddFeatureSpec feature,
        List<string> actions,
        List<string> notes)
    {
        bool syncCore = !isSplit && feature.SupportsWeb;
        bool syncWebAdapter = !string.IsNullOrWhiteSpace(feature.WebPackageId);
        if (!syncCore && !syncWebAdapter)
        {
            return;
        }

        XNamespace ns = webRoot.Name.Namespace;
        if (syncCore)
        {
            AddPackageAndOptionalRepoRef(
                webRoot,
                ns,
                feature.CorePackageId,
                versionExpr,
                repoGated,
                tfmCondition: null,
                actions);
            if (repoGated && !string.IsNullOrEmpty(feature.RepoAnalyzerProjectId))
            {
                AddRepoAnalyzerProjectReference(webRoot, ns, feature.RepoAnalyzerProjectId, actions);
            }
        }

        if (syncWebAdapter && feature.WebPackageId is not null)
        {
            if (!HasItem(webRoot, "PackageReference", feature.WebPackageId))
            {
                string? pkgCond = repoGated ? RepoNuGetCondition : null;
                XElement pkgGroup = FindOrCreateItemGroup(webRoot, ns, pkgCond, preferExistingChild: "PackageReference");
                var pkgEl = new XElement(
                    ns + "PackageReference",
                    new XAttribute("Include", feature.WebPackageId),
                    new XAttribute("Version", versionExpr));
                AppendElementIndented(pkgGroup, pkgEl);
                actions.Add($"Added PackageReference {feature.WebPackageId} ({versionExpr})");
            }

            if (repoGated)
            {
                bool localExists = !string.IsNullOrWhiteSpace(repoRootValue) &&
                    File.Exists(Path.Combine(repoRootValue, "src", feature.WebPackageId, feature.WebPackageId + ".csproj"));
                if (localExists)
                {
                    string projInclude = $"$(RaviaRepoRoot)/src/{feature.WebPackageId}/{feature.WebPackageId}.csproj";
                    if (!HasProjectReference(webRoot, feature.WebPackageId))
                    {
                        XElement projGroup = FindOrCreateItemGroup(webRoot, ns, RepoLocalCondition, preferExistingChild: "ProjectReference");
                        AppendElementIndented(projGroup, new XElement(ns + "ProjectReference", new XAttribute("Include", projInclude)));
                        actions.Add($"Added local ProjectReference {projInclude}");
                    }

                    string targetsPath = $"$(RaviaRepoRoot)/src/{feature.WebPackageId}/buildTransitive/{feature.WebPackageId}.targets";
                    if (!HasImport(webRoot, targetsPath))
                    {
                        var importEl = new XElement(
                            ns + "Import",
                            new XAttribute("Project", targetsPath),
                            new XAttribute("Condition", $"{RepoLocalCondition} and Exists('{targetsPath}')"));
                        webRoot.Add(new XText("\n  "), importEl, new XText("\n"));
                        actions.Add($"Added local targets Import {targetsPath}");
                    }
                }
                else
                {
                    notes.Add($"Companion Web project '{Path.GetFileName(webCsprojPath)}' added NuGet reference '{feature.WebPackageId}'; local repo ProjectReference was skipped because 'src/{feature.WebPackageId}/{feature.WebPackageId}.csproj' was not found under RaviaRepoRoot.");
                }
            }
        }
    }

    private static void ApplySplitSharedWebSupport(
        string sharedCsprojPath,
        string versionExpr,
        bool repoGated,
        bool dryRun,
        List<AddFileEditEntry> edits,
        ref bool anyModified)
    {
        XDocument doc = LoadXmlPreservingWhitespace(sharedCsprojPath);
        XElement root = doc.Root ?? throw new InvalidOperationException($"Project file '{sharedCsprojPath}' has no root element.");
        XNamespace ns = root.Name.Namespace;
        var actions = new List<string>();

        if (!HasItem(root, "PackageReference", "Ravia.Web"))
        {
            string? pkgCond = repoGated ? RepoNuGetCondition : null;
            XElement pkgGroup = FindOrCreateItemGroup(root, ns, pkgCond, preferExistingChild: "PackageReference");
            AppendElementIndented(
                pkgGroup,
                new XElement(ns + "PackageReference", new XAttribute("Include", "Ravia.Web"), new XAttribute("Version", versionExpr)));
            actions.Add($"Added PackageReference Ravia.Web ({versionExpr})");
        }

        if (repoGated)
        {
            EnsureProperty(root, ns, "RaviaEnableWebLibrary", "true", actions);
            if (!HasProjectReference(root, "Ravia.Web"))
            {
                XElement projGroup = FindOrCreateItemGroup(root, ns, RepoLocalCondition, preferExistingChild: "ProjectReference");
                AppendElementIndented(projGroup, new XElement(ns + "ProjectReference", new XAttribute("Include", "$(RaviaRepoRoot)/src/Ravia.Web/Ravia.Web.csproj")));
                actions.Add("Added local ProjectReference $(RaviaRepoRoot)/src/Ravia.Web/Ravia.Web.csproj");
            }
        }

        if (actions.Count > 0)
        {
            anyModified = true;
            if (!dryRun)
            {
                SaveXmlPreservingFormatting(doc, sharedCsprojPath);
            }

            edits.Add(new AddFileEditEntry(sharedCsprojPath, "csproj", actions));
        }
    }

    private static void EnsureSplitSharedAppCs(
        string sharedCsprojPath,
        string rootNamespace,
        string appTitle,
        bool dryRun,
        List<AddFileEditEntry> edits,
        List<string> notes,
        ref bool anyModified)
    {
        string sharedDir = Path.GetDirectoryName(sharedCsprojPath) ?? Environment.CurrentDirectory;
        string appCsPath = Path.Combine(sharedDir, "App.cs");
        if (File.Exists(appCsPath))
        {
            return;
        }

        bool hasAppBootstrap = Directory.Exists(sharedDir) &&
            Directory.EnumerateFiles(sharedDir, "*.cs", SearchOption.AllDirectories)
                .Where(p => !RunProjectResolver.IsIgnoredBuildPath(p, sharedDir))
                .Any(static f =>
                {
                    try
                    {
                        return File.ReadAllText(f).Contains("AppBootstrap.CreateShell", StringComparison.Ordinal) ||
                               File.ReadAllText(f).Contains("class AppBootstrap", StringComparison.Ordinal);
                    }
                    catch
                    {
                        return false;
                    }
                });

        string escapedTitle = appTitle.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        string content = hasAppBootstrap
            ? $$"""
              using Ravia;

              namespace {{rootNamespace}};

              /// <summary>Cross-platform application bootstrapper consumed by Ravia CNG Web entrypoints.</summary>
              public static class App
              {
                  /// <summary>Configures shared window options, plugins, services, and the root component.</summary>
                  public static void Configure(RaviaAppBuilder builder)
                  {
                      builder
                          .UseWindowTitle("{{escapedTitle}}")
                          .UseInitialSize(1024f, 680f)
                          .UseFocusRingMode(FocusRingMode.ExplicitOnly)
                          .UseRoot<AppShell>(_ =>
                          {
                              var (root, _, _) = AppBootstrap.CreateShell();
                              root.OwnsControllers = true;
                              return root;
                          });
                  }
              }
              """
            : $$"""
              using Ravia;

              namespace {{rootNamespace}};

              /// <summary>Cross-platform application bootstrapper consumed by Ravia CNG entrypoints.</summary>
              public static class App
              {
                  /// <summary>Configures shared window options, plugins, services, and the root component.</summary>
                  public static void Configure(RaviaAppBuilder builder)
                  {
                      builder
                          .UseWindowTitle("{{escapedTitle}}")
                          .UseInitialSize(1024f, 680f);
                      // TODO: Register your root component via builder.UseRoot<YourRootComponent>();
                  }
              }
              """;

        WriteNewFileIfNotDryRun(appCsPath, content + "\n", dryRun);
        anyModified = true;
        edits.Add(new AddFileEditEntry(appCsPath, "app.cs", ["Auto-scaffolded starter App.cs in .Shared for CNG Web entrypoint"]));
        if (!hasAppBootstrap)
        {
            notes.Add($"Scaffolded '{Path.GetFileName(appCsPath)}' in '{Path.GetFileName(sharedDir)}'; register your root component via builder.UseRoot<T>().");
        }
    }

    private static void UpgradeExistingWebCsproj(
        string webCsprojPath,
        XElement coreRoot,
        bool isSplit,
        string renderer,
        bool useWebGpu,
        string versionExpr,
        bool repoGated,
        string? repoRootValue,
        bool dryRun,
        List<AddFileEditEntry> edits,
        List<string> notes,
        ref bool anyModified)
    {
        XDocument doc = LoadXmlPreservingWhitespace(webCsprojPath);
        XElement root = doc.Root ?? throw new InvalidOperationException($"Project file '{webCsprojPath}' has no root element.");
        XNamespace ns = root.Name.Namespace;
        bool usesRaviaApp = HasItem(root, "PackageReference", "Ravia.App") ||
            root.Elements().Any(static e => e.Name.LocalName == "Import" && ((string?)e.Attribute("Project") ?? string.Empty).Contains("Ravia.App.targets", StringComparison.OrdinalIgnoreCase));
        var actions = new List<string>();

        EnsureProperty(root, ns, "RaviaWebRenderer", renderer, actions);

        if (!HasItem(root, "PackageReference", "Ravia.Web"))
        {
            string? pkgCond = repoGated ? RepoNuGetCondition : null;
            XElement pkgGroup = FindOrCreateItemGroup(root, ns, pkgCond, preferExistingChild: "PackageReference");
            AppendElementIndented(pkgGroup, new XElement(ns + "PackageReference", new XAttribute("Include", "Ravia.Web"), new XAttribute("Version", versionExpr)));
            actions.Add($"Added PackageReference Ravia.Web ({versionExpr})");
        }

        if (useWebGpu && !HasItem(root, "PackageReference", "Ravia.WebGpu"))
        {
            string? pkgCond = repoGated ? RepoNuGetCondition : null;
            XElement pkgGroup = FindOrCreateItemGroup(root, ns, pkgCond, preferExistingChild: "PackageReference");
            AppendElementIndented(pkgGroup, new XElement(ns + "PackageReference", new XAttribute("Include", "Ravia.WebGpu"), new XAttribute("Version", versionExpr)));
            actions.Add($"Added PackageReference Ravia.WebGpu ({versionExpr})");
        }

        // Only add direct repo ProjectReference/Import when NOT using centralized Ravia.App.targets (prevents MSB4011).
        if (repoGated && !usesRaviaApp)
        {
            AddPackageAndOptionalRepoRef(root, ns, "Ravia.Web", versionExpr, repoGated: true, tfmCondition: null, actions);
            if (useWebGpu)
            {
                AddPackageAndOptionalRepoRef(root, ns, "Ravia.WebGpu", versionExpr, repoGated: true, tfmCondition: null, actions);
            }
        }

        SyncInstalledCoreFeaturesToWebDocument(
            coreRoot: coreRoot,
            webRoot: root,
            webCsprojPath: webCsprojPath,
            isSplit: isSplit,
            repoGated: repoGated,
            versionExpr: versionExpr,
            repoRootValue: repoRootValue,
            actions: actions,
            notes: notes);

        if (actions.Count > 0)
        {
            anyModified = true;
            if (!dryRun)
            {
                SaveXmlPreservingFormatting(doc, webCsprojPath);
            }

            edits.Add(new AddFileEditEntry(webCsprojPath, "csproj", actions));
        }
    }

    private static string BuildCompanionWebCsproj(
        string webProjectName,
        string appStem,
        string rootNamespace,
        string appTitle,
        string renderer,
        bool isSplit,
        bool repoGated,
        string versionExpr,
        string? repoRootValue,
        XDocument coreDoc)
    {
        bool useWebGpu = renderer is "webgpu" or "both";
        var sb = new StringBuilder(2048);
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk.WebAssembly\">");
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine("    <TargetFramework>net11.0</TargetFramework>");
        sb.AppendLine("    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>");
        sb.AppendLine("    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>");
        sb.Append("    <AssemblyName>").Append(EscapeXml(webProjectName)).AppendLine("</AssemblyName>");
        sb.Append("    <RootNamespace>").Append(EscapeXml(rootNamespace)).AppendLine(".Web</RootNamespace>");
        sb.Append("    <ApplicationTitle>").Append(EscapeXml(appTitle)).AppendLine("</ApplicationTitle>");
        sb.AppendLine("    <WasmMainJSPath>wwwroot/main.js</WasmMainJSPath>");
        sb.AppendLine("    <RaviaAppRole>App</RaviaAppRole>");
        sb.AppendLine("    <RaviaSingleProject>false</RaviaSingleProject>");
        sb.AppendLine("    <RaviaGenerateEntrypoints>true</RaviaGenerateEntrypoints>");
        sb.Append("    <RaviaAppEntryType>").Append(EscapeXml(rootNamespace)).AppendLine(".App</RaviaAppEntryType>");
        sb.Append("    <RaviaWebRenderer>").Append(renderer).AppendLine("</RaviaWebRenderer>");
        sb.AppendLine("    <RaviaWebRootElementId>app</RaviaWebRootElementId>");
        sb.AppendLine("    <RaviaWebCanvasElementId>ravia-webgpu-canvas</RaviaWebCanvasElementId>");
        string resolvedVersionLiteral = ReadProperty(coreDoc, "RaviaVersion") ?? DefaultFallbackVersion;
        sb.Append("    <RaviaVersion>").Append(EscapeXml(resolvedVersionLiteral)).AppendLine("</RaviaVersion>");
        if (repoGated)
        {
            sb.Append("    <RaviaRepoRoot Condition=\"'$(RaviaRepoRoot)' == ''\">").Append(EscapeXml(repoRootValue ?? string.Empty)).AppendLine("</RaviaRepoRoot>");
        }

        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();
        if (repoGated)
        {
            sb.AppendLine("  <Import Project=\"$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.props\" Condition=\"'$(RaviaRepoRoot)' != ''\" />");
            sb.AppendLine();
        }

        if (isSplit)
        {
            sb.AppendLine("  <ItemGroup>");
            sb.Append("    <ProjectReference Include=\"../").Append(EscapeXml(appStem)).Append(".Shared/").Append(EscapeXml(appStem)).AppendLine(".Shared.csproj\" />");
            sb.AppendLine("  </ItemGroup>");
        }
        else
        {
            sb.AppendLine("  <ItemGroup>");
            sb.Append("    <Compile Include=\"../").Append(EscapeXml(appStem)).AppendLine("/**/*.cs\"");
            sb.Append("             Exclude=\"../").Append(EscapeXml(appStem)).Append("/bin/**;../").Append(EscapeXml(appStem)).Append("/obj/**;../").Append(EscapeXml(appStem)).Append("/Platforms/**;../").Append(EscapeXml(appStem)).AppendLine("/Program.cs\"");
            sb.AppendLine("             Link=\"Shared/%(RecursiveDir)%(Filename)%(Extension)\" />");
            sb.Append("    <AdditionalFiles Include=\"../").Append(EscapeXml(appStem)).AppendLine("/**/*.ravia\"");
            sb.Append("                     Exclude=\"../").Append(EscapeXml(appStem)).Append("/bin/**;../").Append(EscapeXml(appStem)).Append("/obj/**;../").Append(EscapeXml(appStem)).AppendLine("/Platforms/**\"");
            sb.AppendLine("                     Link=\"Shared/%(RecursiveDir)%(Filename)%(Extension)\" />");
            sb.Append("    <AdditionalFiles Include=\"../").Append(EscapeXml(appStem)).Append("/ravia.theme.json\" Condition=\"Exists('../").Append(EscapeXml(appStem)).AppendLine("/ravia.theme.json')\" Link=\"ravia.theme.json\" />");
            sb.Append("    <AdditionalFiles Include=\"../").Append(EscapeXml(appStem)).Append("/ravia.theme.css\" Condition=\"Exists('../").Append(EscapeXml(appStem)).AppendLine("/ravia.theme.css')\" Link=\"ravia.theme.css\" />");
            sb.Append("    <RaviaLocalization Include=\"../").Append(EscapeXml(appStem)).Append("/**/*.arb;../").Append(EscapeXml(appStem)).AppendLine("/**/*.ravia.l10n.json\"");
            sb.Append("                       Exclude=\"../").Append(EscapeXml(appStem)).Append("/bin/**;../").Append(EscapeXml(appStem)).AppendLine("/obj/**\"");
            sb.AppendLine("                       Link=\"Shared/%(RecursiveDir)%(Filename)%(Extension)\" />");

            AppendForwardedAssetsAndFonts(sb, appStem, coreDoc);
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine();
        sb.AppendLine(repoGated ? "  <ItemGroup Condition=\"'$(RaviaRepoRoot)' == ''\">" : "  <ItemGroup>");
        sb.Append("    <PackageReference Include=\"Ravia.App\" Version=\"").Append(EscapeXml(versionExpr)).AppendLine("\" />");
        sb.Append("    <PackageReference Include=\"Ravia.Web\" Version=\"").Append(EscapeXml(versionExpr)).AppendLine("\" />");
        if (useWebGpu)
        {
            sb.Append("    <PackageReference Include=\"Ravia.WebGpu\" Version=\"").Append(EscapeXml(versionExpr)).AppendLine("\" />");
        }

        sb.AppendLine("  </ItemGroup>");
        if (repoGated)
        {
            sb.AppendLine();
            sb.AppendLine("  <Import Project=\"$(RaviaRepoRoot)/src/Ravia.App/buildTransitive/Ravia.App.targets\" Condition=\"'$(RaviaRepoRoot)' != ''\" />");
        }

        sb.AppendLine("</Project>");
        return sb.ToString();
    }

    private static void AppendForwardedAssetsAndFonts(StringBuilder sb, string appStem, XDocument coreDoc)
    {
        bool wroteAnyAsset = false;
        foreach (XElement asset in coreDoc.Descendants().Where(static e => e.Name.LocalName == "RaviaAsset"))
        {
            string? inc = ((string?)asset.Attribute("Include"))?.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(inc) || inc.StartsWith("..", StringComparison.Ordinal))
            {
                continue;
            }

            string link = BuildForwardedLink(inc);
            sb.Append("    <RaviaAsset Include=\"../").Append(EscapeXml(appStem)).Append('/').Append(EscapeXml(inc))
                .Append("\" Link=\"").Append(EscapeXml(link)).Append('"');
            AppendOptionalAttribute(sb, asset, "LogicalName");
            sb.AppendLine(" />");
            wroteAnyAsset = true;
        }

        if (!wroteAnyAsset)
        {
            sb.Append("    <RaviaAsset Include=\"../").Append(EscapeXml(appStem)).Append("/Assets/**\" Condition=\"Exists('../").Append(EscapeXml(appStem)).AppendLine("/Assets')\" Link=\"Assets/%(RecursiveDir)%(Filename)%(Extension)\" />");
        }

        foreach (XElement font in coreDoc.Descendants().Where(static e => e.Name.LocalName == "RaviaFont"))
        {
            string? inc = ((string?)font.Attribute("Include"))?.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(inc) || inc.StartsWith("..", StringComparison.Ordinal))
            {
                continue;
            }

            string link = BuildForwardedLink(inc);
            sb.Append("    <RaviaFont Include=\"../").Append(EscapeXml(appStem)).Append('/').Append(EscapeXml(inc))
                .Append("\" Link=\"").Append(EscapeXml(link)).Append('"');
            AppendOptionalAttribute(sb, font, "Family");
            AppendOptionalAttribute(sb, font, "Weight");
            AppendOptionalAttribute(sb, font, "Style");
            AppendOptionalAttribute(sb, font, "LogicalName");
            sb.AppendLine(" />");
        }
    }

    private static string BuildForwardedLink(string normalizedInclude)
    {
        int wildIdx = normalizedInclude.IndexOfAny(['*', '?']);
        if (wildIdx < 0)
        {
            return normalizedInclude;
        }

        string beforeWild = normalizedInclude[..wildIdx];
        int lastSlash = beforeWild.LastIndexOf('/');
        string dirPrefix = lastSlash >= 0 ? beforeWild[..(lastSlash + 1)] : string.Empty;
        return dirPrefix + "%(RecursiveDir)%(Filename)%(Extension)";
    }

    private static void AppendOptionalAttribute(StringBuilder sb, XElement source, string attributeName)
    {
        string? value = (string?)source.Attribute(attributeName);
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.Append(' ').Append(attributeName).Append("=\"").Append(EscapeXml(value)).Append('"');
        }
    }

    private static void RegisterProjectInSlnx(
        string slnxPath,
        string webCsprojPath,
        bool dryRun,
        List<AddFileEditEntry> edits,
        ref bool anyModified)
    {
        string slnDir = Path.GetDirectoryName(slnxPath) ?? Environment.CurrentDirectory;
        string relPath = Path.GetRelativePath(slnDir, webCsprojPath).Replace('\\', '/');
        XDocument doc = LoadXmlPreservingWhitespace(slnxPath);
        XElement? root = doc.Root;
        if (root is null)
        {
            return;
        }

        bool alreadyRegistered = root.Descendants()
            .Where(static e => e.Name.LocalName == "Project")
            .Any(e => string.Equals(((string?)e.Attribute("Path"))?.Replace('\\', '/'), relPath, StringComparison.OrdinalIgnoreCase));
        if (alreadyRegistered)
        {
            return;
        }

        XElement projEl = new(root.Name.Namespace + "Project", new XAttribute("Path", relPath));
        if (root.LastNode is XText trailing && trailing.Value.Contains('\n', StringComparison.Ordinal))
        {
            trailing.AddBeforeSelf(new XText("\n  "), projEl);
        }
        else
        {
            root.Add(new XText("\n  "), projEl, new XText("\n"));
        }

        anyModified = true;
        if (!dryRun)
        {
            SaveXmlPreservingFormatting(doc, slnxPath);
        }

        edits.Add(new AddFileEditEntry(slnxPath, "slnx", [$"Registered {relPath} in {Path.GetFileName(slnxPath)}"]));
    }

    private static string InjectWebGpuCanvasIntoIndexHtml(string html)
    {
        int bodyEnd = html.IndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (bodyEnd < 0)
        {
            return html;
        }

        return html.Insert(bodyEnd, "    <canvas id=\"ravia-webgpu-canvas\"></canvas>\n");
    }

    private static string BuildWebLaunchSettingsJson(string webProjectName) =>
        $$"""
        {
          "$schema": "https://json.schemastore.org/launchsettings.json",
          "profiles": {
            "{{webProjectName}}": {
              "commandName": "Project",
              "launchBrowser": true,
              "inspectUri": "{wsProtocol}://{url.hostname}:{url.port}/_framework/debug/ws-proxy?browser={browserInspectUri}",
              "applicationUrl": "http://127.0.0.1:5177",
              "environmentVariables": {
                "ASPNETCORE_ENVIRONMENT": "Development"
              }
            }
          }
        }
        """;

    private static string BuildWebIndexHtml(string appTitle, string renderer)
    {
        string body = renderer switch
        {
            "both" =>
                "    <main id=\"ravia-web-shell\" class=\"ravia-dual-grid\">\n        <div id=\"app\"></div>\n        <canvas id=\"ravia-webgpu-canvas\"></canvas>\n    </main>",
            "webgpu" =>
                "    <main id=\"ravia-web-shell\">\n        <canvas id=\"ravia-webgpu-canvas\"></canvas>\n        <div id=\"app\" hidden></div>\n    </main>",
            _ =>
                "    <main id=\"ravia-web-shell\">\n        <div id=\"app\"></div>\n    </main>",
        };

        return $$"""
        <!DOCTYPE html>
        <html lang="en" data-ravia-theme="dark">
        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1" />
            <base href="/" />
            <title>{{EscapeXml(appTitle)}}</title>
            <link rel="icon" type="image/svg+xml" href="./favicon.svg" />
            <link rel="stylesheet" href="./_content/Ravia.Web/ravia-web.css" />
            <style>
                html, body { margin: 0; padding: 0; width: 100%; min-height: 100vh; background: var(--ravia-app-background, #0a0d12); color: var(--ravia-text-primary, #f8fafc); font-family: system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; }
                #ravia-web-shell { width: 100%; min-height: 100vh; display: flex; flex-direction: column; }
                #app { width: 100%; flex: 1; min-width: 0; }
                #ravia-webgpu-canvas { width: 100%; min-height: 100vh; flex: 1; display: block; }
                .ravia-dual-grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 12px; padding: 12px; min-height: 100vh; box-sizing: border-box; }
                @media (max-width: 960px) { .ravia-dual-grid { grid-template-columns: minmax(0, 1fr); } }
            </style>
        </head>
        <body>
        {{body}}
            <script type="module" src="./main.js"></script>
        </body>
        </html>
        """;
    }

    private static string BuildWebMainJs() =>
        """
        import { dotnet } from './_framework/dotnet.js';

        function consumeDiagnosticsPortFromHash() {
            const hash = window.location.hash;
            if (!hash || hash.length <= 1) {
                return 0;
            }

            const params = new URLSearchParams(hash.substring(1));
            const portText = params.get('ravia-diag-port');
            if (!portText) {
                return 0;
            }

            params.delete('ravia-diag-port');
            const remaining = params.toString();
            const cleanUrl = `${window.location.pathname}${window.location.search}${remaining ? `#${remaining}` : ''}`;
            try {
                window.history.replaceState(window.history.state, '', cleanUrl);
            } catch {
                // Ignore history restriction on opaque origins.
            }

            const parsed = Number.parseInt(portText, 10);
            return Number.isInteger(parsed) && parsed >= 1 && parsed <= 65535 ? parsed : 0;
        }

        const diagPort = consumeDiagnosticsPortFromHash();

        try {
            const { getAssemblyExports, getConfig, runMain } = await dotnet
                .withDiagnosticTracing(false)
                .create();

            const config = getConfig();
            const exports = await getAssemblyExports(config.mainAssemblyName);
            const entry = exports?.Ravia?.Web?.Generated?.RaviaWebExports ?? null;

            await runMain();

            const activeRenderer = entry && typeof entry.GetActiveRenderer === 'function'
                ? entry.GetActiveRenderer()
                : 'ready';
            const webGpuReady = Boolean(entry && typeof entry.IsWebGpuReady === 'function' && entry.IsWebGpuReady());

            const canvasEl = document.getElementById('ravia-webgpu-canvas');
            const htmlRootEl = document.getElementById('app');
            if (canvasEl && entry && typeof entry.IsWebGpuReady === 'function' && !webGpuReady) {
                canvasEl.style.display = 'none';
                if (htmlRootEl) {
                    htmlRootEl.hidden = false;
                }
            }

            document.documentElement.dataset.raviaRenderer = activeRenderer;
            document.documentElement.dataset.raviaWebgpuReady = webGpuReady ? '1' : '0';

            if (diagPort > 0 && entry && typeof entry.ConnectDiagnostics === 'function') {
                entry.ConnectDiagnostics(diagPort);
            }
        } catch (err) {
            console.error('[Ravia WASM boot failed]', err);
        }
        """;

    private static string BuildWebFaviconSvg() =>
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256" fill="none" role="img" aria-label="Ravia UI">
          <circle cx="128" cy="128" r="108" fill="#0A0D12" />
          <circle cx="104" cy="154" r="44" fill="#34D399" />
          <path d="M 76 56 L 154 56 A 48 48 0 0 1 196 124" stroke="#F8FAFC" stroke-width="24" stroke-linecap="round" />
        </svg>
        """;

    private static void WriteNewFileIfNotDryRun(string path, string content, bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, content, s_utf8NoBom);
    }

    internal static string SanitizeCSharpNamespace(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "RaviaApp";
        }

        string[] segments = raw.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        var validSegments = new List<string>(segments.Length);
        var segSb = new StringBuilder();
        for (int i = 0; i < segments.Length; i++)
        {
            segSb.Clear();
            string seg = segments[i].Trim();
            for (int j = 0; j < seg.Length; j++)
            {
                char c = seg[j];
                bool isAsciiId = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                segSb.Append(isAsciiId ? c : '_');
            }

            if (segSb.Length == 0)
            {
                continue;
            }

            if (segSb[0] >= '0' && segSb[0] <= '9')
            {
                segSb.Insert(0, '_');
            }

            validSegments.Add(segSb.ToString());
        }

        return validSegments.Count == 0 ? "RaviaApp" : string.Join('.', validSegments);
    }

    private static string EscapeXml(string value) =>
        value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
}
