using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ravia.Cli.Cng;

namespace Ravia.Cli.Commands;

/// <summary>Single file edit summary emitted by <c>ravia add --json</c>.</summary>
internal sealed record AddFileEditEntry(
    string Path,
    string Kind,
    IReadOnlyList<string> Actions);

/// <summary>Machine-readable output emitted by <c>ravia add &lt;feature&gt; --json</c>.</summary>
internal sealed record AddCommandReport(
    string SchemaVersion,
    string Feature,
    string CorePackage,
    string? ApplePackage,
    string? AndroidPackage,
    bool DryRun,
    bool Modified,
    IReadOnlyList<AddFileEditEntry> Edits,
    IReadOnlyList<string> Notes,
    string? WebPackage = null);

/// <summary>Catalog entry emitted by <c>ravia add --list --json</c>.</summary>
internal sealed record AddCatalogEntryDto(
    string Key,
    IReadOnlyList<string> Aliases,
    string Description,
    string CorePackage,
    string? ApplePackage,
    string? AndroidPackage,
    bool IsTestOnly,
    string? WebPackage = null);

/// <summary>Catalog list report emitted by <c>ravia add --list --json</c>.</summary>
internal sealed record AddCatalogReport(
    string SchemaVersion,
    IReadOnlyList<AddCatalogEntryDto> Features);

/// <summary>
/// Implements <c>ravia add &lt;feature&gt;</c> for single-project multi-TFM and <c>--split</c> Ravia workspaces:
/// injects core and TFM-conditioned <c>.Apple</c>/<c>.Android</c> packages (plus paired <c>RaviaRepoRoot</c>
/// <c>ProjectReference</c>s when dogfooding), adds <c>&lt;RaviaPermission&gt;</c> items on head projects,
/// and wires real platform-conditional <c>UseApple*()</c>/<c>UseAndroid*()</c> extensions in <c>App.cs</c>.
/// </summary>
internal static partial class AddCommand
{
    private const string AppleTfmCondition =
        "'$([MSBuild]::GetTargetPlatformIdentifier($(TargetFramework)))' == 'ios' or '$([MSBuild]::GetTargetPlatformIdentifier($(TargetFramework)))' == ''";

    private const string AndroidTfmCondition =
        "'$([MSBuild]::GetTargetPlatformIdentifier($(TargetFramework)))' == 'android'";

    private const string RepoNuGetCondition = "'$(RaviaRepoRoot)' == ''";
    private const string RepoLocalCondition = "'$(RaviaRepoRoot)' != ''";
    internal const string DefaultFallbackVersion = "0.1.0-alpha.6";

    [GeneratedRegex(@"public\s+static\s+void\s+Configure\s*\(\s*(?:global::)?(?:Ravia\.)?RaviaAppBuilder\s+(?<param>[A-Za-z_][A-Za-z0-9_]*)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigureMethodRegex();

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        (bool handledByPlugins, int pluginExitCode) = await TryRunPluginModeAsync(
            args,
            stdout,
            stderr,
            workingDirectory,
            ct).ConfigureAwait(false);
        if (handledByPlugins)
        {
            return pluginExitCode;
        }

        if (!TryParseArgs(
            args,
            out string? featureName,
            out string? projectArg,
            out string? usageDescriptionOverride,
            out string? webRendererOverride,
            out bool dryRun,
            out bool noWire,
            out bool force,
            out bool asJson,
            out bool listOnly,
            out bool showHelp,
            out string? parseError))
        {
            await stderr.WriteLineAsync(parseError).ConfigureAwait(false);
            return 2;
        }

        if (showHelp)
        {
            WriteHelp(stdout);
            return 0;
        }

        if (listOnly)
        {
            return await WriteCatalogListAsync(asJson, stdout).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(featureName))
        {
            await stderr.WriteLineAsync($"Specify a feature to add (supported: {AddFeatureCatalog.FormatSupportedKeys()}). Run 'ravia add --help' for usage.").ConfigureAwait(false);
            return 2;
        }

        if (!AddFeatureCatalog.TryGet(featureName, out AddFeatureSpec? feature))
        {
            await stderr.WriteLineAsync($"Unknown or unpackaged feature '{featureName}'. Supported features: {AddFeatureCatalog.FormatSupportedKeys()}.").ConfigureAwait(false);
            return 2;
        }

        if (!feature.IsWebHeadFeature && !string.IsNullOrWhiteSpace(webRendererOverride))
        {
            await stderr.WriteLineAsync($"Option '--renderer' is only supported with 'ravia add web' or 'ravia add webgpu'.").ConfigureAwait(false);
            return 2;
        }

        string effectiveWebRenderer = "html";
        if (feature.IsWebHeadFeature &&
            !TryNormalizeWebRendererOption(webRendererOverride, feature.Key, out effectiveWebRenderer, out string? rendererError))
        {
            await stderr.WriteLineAsync(rendererError).ConfigureAwait(false);
            return 2;
        }

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        if (!TryResolveWorkspace(projectArg, baseDir, out AddWorkspace? workspace, out string? resolveError))
        {
            await stderr.WriteLineAsync(resolveError).ConfigureAwait(false);
            return 2;
        }

        AddWorkspace ws = workspace!;
        if (feature.IsTestOnly && !ws.IsTestProject && !force)
        {
            await stderr.WriteLineAsync(
                $"Feature '{feature.Key}' ({feature.CorePackageId}) is intended for test projects (<IsTestProject>true</IsTestProject>). Target '{Path.GetFileName(ws.CoreProjectPath)}' is not a test project; pass --force to add it anyway.")
                .ConfigureAwait(false);
            return 2;
        }

        var edits = new List<AddFileEditEntry>();
        var notes = new List<string>();
        bool anyModified = false;

        // 1. Companion Web head features (`web` / `webgpu`) or standard csproj edits.
        if (feature.IsWebHeadFeature)
        {
            ApplyWebHeadFeature(ws, feature, effectiveWebRenderer, dryRun, edits, notes, ref anyModified);
        }
        else if (ws.IsSplit)
        {
            bool wireCoreOnHeads = !string.IsNullOrEmpty(feature.RepoNativeFlavor);

            ApplyCsprojEdit(
                ws.CoreProjectPath,
                feature,
                addCore: true,
                addApple: false,
                addAndroid: false,
                addPermissions: false,
                ws.ApplicationTitle,
                usageDescriptionOverride,
                dryRun,
                edits,
                ref anyModified);

            if (ws.IosProjectPath is not null)
            {
                ApplyCsprojEdit(
                    ws.IosProjectPath,
                    feature,
                    addCore: wireCoreOnHeads,
                    addApple: feature.ApplePackageId is not null,
                    addAndroid: false,
                    addPermissions: feature.Permissions.Count > 0,
                    ws.ApplicationTitle,
                    usageDescriptionOverride,
                    dryRun,
                    edits,
                    ref anyModified,
                    useExplicitPlatformTfmCondition: false);
            }

            if (ws.DesktopProjectPath is not null)
            {
                bool desktopSupportsApple = !IsNonAppleDesktopHead(ws.DesktopProjectPath);
                ApplyCsprojEdit(
                    ws.DesktopProjectPath,
                    feature,
                    addCore: wireCoreOnHeads,
                    addApple: feature.ApplePackageId is not null && desktopSupportsApple,
                    addAndroid: false,
                    addPermissions: feature.Permissions.Count > 0,
                    ws.ApplicationTitle,
                    usageDescriptionOverride,
                    dryRun,
                    edits,
                    ref anyModified,
                    useExplicitPlatformTfmCondition: false);
            }

            if (ws.AndroidProjectPath is not null)
            {
                ApplyCsprojEdit(
                    ws.AndroidProjectPath,
                    feature,
                    addCore: wireCoreOnHeads,
                    addApple: false,
                    addAndroid: feature.AndroidPackageId is not null,
                    addPermissions: feature.Permissions.Count > 0,
                    ws.ApplicationTitle,
                    usageDescriptionOverride,
                    dryRun,
                    edits,
                    ref anyModified,
                    useExplicitPlatformTfmCondition: false);
            }

            ApplyWebFeatureSyncIfPresent(ws, feature, dryRun, edits, notes, ref anyModified);
        }
        else
        {
            ApplyCsprojEdit(
                ws.CoreProjectPath,
                feature,
                addCore: true,
                addApple: feature.ApplePackageId is not null,
                addAndroid: feature.AndroidPackageId is not null,
                addPermissions: feature.Permissions.Count > 0,
                ws.ApplicationTitle,
                usageDescriptionOverride,
                dryRun,
                edits,
                ref anyModified,
                useExplicitPlatformTfmCondition: true);

            ApplyWebFeatureSyncIfPresent(ws, feature, dryRun, edits, notes, ref anyModified);
        }

        // 2. Wire App.cs when applicable.
        if (!noWire && !feature.IsWebHeadFeature && feature.HasAppBuilderWiring)
        {
            if (ws.IsSplit && feature.IsFederatedHardware)
            {
                string appleMethod = feature.AppleUseMethod ?? feature.UseMethod ?? string.Empty;
                string androidMethod = feature.AndroidUseMethod ?? feature.UseMethod ?? string.Empty;
                notes.Add(
                    $"Split workspace detected: wire {appleMethod}() / {androidMethod}() in your .iOS, .Android, and .Desktop head entrypoints (skipped platform adapter wiring in {Path.GetFileName(ws.CoreProjectPath)}'s Shared App.cs).");
            }
            else
            {
                string? appCsPath = ws.AppCsPath;
                if (appCsPath is not null && File.Exists(appCsPath))
                {
                    ApplyAppCsEdit(appCsPath, feature, dryRun, edits, notes, ref anyModified);
                }
                else
                {
                    notes.Add($"App.cs was not found alongside '{Path.GetFileName(ws.CoreProjectPath)}'; skipped builder wiring.");
                }
            }
        }

        var report = new AddCommandReport(
            SchemaVersion: "1.0",
            Feature: feature.Key,
            CorePackage: feature.CorePackageId,
            ApplePackage: feature.ApplePackageId,
            AndroidPackage: feature.AndroidPackageId,
            DryRun: dryRun,
            Modified: anyModified,
            Edits: edits,
            Notes: notes,
            WebPackage: feature.WebPackageId);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.AddCommandReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await WriteHumanOutputAsync(report, stdout).ConfigureAwait(false);
        }

        return 0;
    }

    private static void ApplyCsprojEdit(
        string csprojPath,
        AddFeatureSpec feature,
        bool addCore,
        bool addApple,
        bool addAndroid,
        bool addPermissions,
        string appTitle,
        string? usageDescriptionOverride,
        bool dryRun,
        List<AddFileEditEntry> edits,
        ref bool anyModified,
        bool useExplicitPlatformTfmCondition = true)
    {
        if (!addCore && !addApple && !addAndroid && !addPermissions)
        {
            return;
        }

        XDocument doc = LoadXmlPreservingWhitespace(csprojPath);
        XElement root = doc.Root ?? throw new InvalidOperationException($"Project file '{csprojPath}' has no root element.");
        XNamespace ns = root.Name.Namespace;

        bool repoGated = UsesRaviaRepoRootGate(root);
        string versionExpr = ResolveVersionExpression(root, csprojPath);
        var actions = new List<string>();

        if (addCore)
        {
            AddPackageAndOptionalRepoRef(
                root,
                ns,
                feature.CorePackageId,
                versionExpr,
                repoGated,
                tfmCondition: null,
                actions);

            if (repoGated && !string.IsNullOrEmpty(feature.RepoAnalyzerProjectId))
            {
                AddRepoAnalyzerProjectReference(root, ns, feature.RepoAnalyzerProjectId, actions);
            }

            if (repoGated && !string.IsNullOrEmpty(feature.RepoNativeFlavor))
            {
                EnsureProperty(root, ns, "RaviaNativeFlavor", feature.RepoNativeFlavor, actions);
            }

            if (string.Equals(feature.Key, "rust", StringComparison.OrdinalIgnoreCase))
            {
                EnsureProperty(root, ns, "EnableRaviaRust", "true", actions);
            }
        }

        if (addApple && feature.ApplePackageId is not null)
        {
            AddPackageAndOptionalRepoRef(
                root,
                ns,
                feature.ApplePackageId,
                versionExpr,
                repoGated,
                tfmCondition: useExplicitPlatformTfmCondition ? AppleTfmCondition : null,
                actions);
        }

        if (addAndroid && feature.AndroidPackageId is not null)
        {
            AddPackageAndOptionalRepoRef(
                root,
                ns,
                feature.AndroidPackageId,
                versionExpr,
                repoGated,
                tfmCondition: useExplicitPlatformTfmCondition ? AndroidTfmCondition : null,
                actions);
        }

        if (addPermissions)
        {
            for (int i = 0; i < feature.Permissions.Count; i++)
            {
                AddFeaturePermission perm = feature.Permissions[i];
                if (HasItem(root, "RaviaPermission", perm.Name))
                {
                    continue;
                }

                bool requiresUsage = RaviaPermissionCatalog.TryGetStandard(perm.Name, out RaviaPermissionDefinition? def)
                    && def.RequiresAppleUsageDescription;

                var elem = new XElement(ns + "RaviaPermission", new XAttribute("Include", perm.Name));
                if (requiresUsage)
                {
                    string usage = !string.IsNullOrWhiteSpace(usageDescriptionOverride)
                        ? usageDescriptionOverride.Trim()
                        : (perm.DefaultUsageDescriptionTemplate ?? "{AppTitle} requires this permission.")
                            .Replace("{AppTitle}", appTitle, StringComparison.Ordinal);
                    elem.Add(new XAttribute("UsageDescription", usage));
                }

                XElement targetGroup = FindOrCreateItemGroup(root, ns, condition: null, preferExistingChild: "RaviaPermission");
                AppendElementIndented(targetGroup, elem);
                actions.Add($"Added <RaviaPermission Include=\"{perm.Name}\" />");
            }
        }

        if (actions.Count > 0)
        {
            anyModified = true;
            if (!dryRun)
            {
                SaveXmlPreservingFormatting(doc, csprojPath);
            }

            edits.Add(new AddFileEditEntry(csprojPath, "csproj", actions));
        }
    }

    private static void AddPackageAndOptionalRepoRef(
        XElement root,
        XNamespace ns,
        string packageId,
        string versionExpr,
        bool repoGated,
        string? tfmCondition,
        List<string> actions)
    {
        if (!HasItem(root, "PackageReference", packageId))
        {
            string? pkgGroupCond = CombineConditions(repoGated ? RepoNuGetCondition : null, tfmCondition);
            XElement pkgGroup = FindOrCreateItemGroup(root, ns, pkgGroupCond, preferExistingChild: "PackageReference");
            var pkgEl = new XElement(
                ns + "PackageReference",
                new XAttribute("Include", packageId),
                new XAttribute("Version", versionExpr));
            AppendElementIndented(pkgGroup, pkgEl);
            actions.Add(tfmCondition is null
                ? $"Added PackageReference {packageId} ({versionExpr})"
                : $"Added conditional PackageReference {packageId} ({versionExpr})");
        }

        if (repoGated)
        {
            string projInclude = $"$(RaviaRepoRoot)/src/{packageId}/{packageId}.csproj";
            string? projGroupCond = CombineConditions(RepoLocalCondition, tfmCondition);
            if (!HasProjectReference(root, packageId))
            {
                XElement projGroup = FindOrCreateItemGroup(root, ns, projGroupCond, preferExistingChild: "ProjectReference");
                var projEl = new XElement(ns + "ProjectReference", new XAttribute("Include", projInclude));
                AppendElementIndented(projGroup, projEl);
                actions.Add($"Added local ProjectReference {projInclude}");
            }

            if (PackageHasBuildTransitiveTargets(packageId))
            {
                string targetsPath = $"$(RaviaRepoRoot)/src/{packageId}/buildTransitive/{packageId}.targets";
                if (!HasImport(root, targetsPath))
                {
                    string importCond = $"{projGroupCond} and Exists('{targetsPath}')";
                    var importEl = new XElement(
                        ns + "Import",
                        new XAttribute("Project", targetsPath),
                        new XAttribute("Condition", importCond));
                    root.Add(new XText("\n  "), importEl, new XText("\n"));
                    actions.Add($"Added local targets Import {targetsPath}");
                }
            }
        }
    }

    private static void AddRepoAnalyzerProjectReference(
        XElement root,
        XNamespace ns,
        string analyzerProjectId,
        List<string> actions)
    {
        if (HasProjectReference(root, analyzerProjectId))
        {
            return;
        }

        string projInclude = $"$(RaviaRepoRoot)/src/{analyzerProjectId}/{analyzerProjectId}.csproj";
        XElement projGroup = FindOrCreateItemGroup(root, ns, RepoLocalCondition, preferExistingChild: "ProjectReference");
        var projEl = new XElement(
            ns + "ProjectReference",
            new XAttribute("Include", projInclude),
            new XAttribute("Condition", "'$(RaviaSkipAnalyzers)' != 'true'"),
            new XAttribute("OutputItemType", "Analyzer"),
            new XAttribute("ReferenceOutputAssembly", "false"),
            new XAttribute("SetTargetFramework", "TargetFramework=netstandard2.0"),
            new XAttribute("GlobalPropertiesToRemove", "TargetFramework;PublishAot;RuntimeIdentifier;SelfContained"));
        AppendElementIndented(projGroup, projEl);
        actions.Add($"Added local analyzer ProjectReference {projInclude}");
    }

    private static void EnsureProperty(
        XElement root,
        XNamespace ns,
        string propertyName,
        string value,
        List<string> actions)
    {
        XElement? existing = root.Elements()
            .Where(static e => e.Name.LocalName == "PropertyGroup")
            .SelectMany(static pg => pg.Elements())
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, propertyName, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            if (string.Equals(existing.Value.Trim(), value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            existing.Value = value;
            actions.Add($"Updated <{propertyName}>{value}</{propertyName}>");
            return;
        }

        XElement? pg = root.Elements().FirstOrDefault(static e => e.Name.LocalName == "PropertyGroup" && e.Attribute("Condition") is null);
        if (pg is null)
        {
            pg = new XElement(ns + "PropertyGroup");
            root.AddFirst(new XText("\n  "), pg, new XText("\n"));
        }

        AppendElementIndented(pg, new XElement(ns + propertyName, value));
        actions.Add($"Added <{propertyName}>{value}</{propertyName}>");
    }

    private static void ApplyAppCsEdit(
        string appCsPath,
        AddFeatureSpec feature,
        bool dryRun,
        List<AddFileEditEntry> edits,
        List<string> notes,
        ref bool anyModified)
    {
        string original = File.ReadAllText(appCsPath);
        string newline = original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        string maskedOriginal = MaskCSharpCommentsAndStrings(original);
        Match match = ConfigureMethodRegex().Match(maskedOriginal);
        if (!match.Success)
        {
            notes.Add($"Could not locate 'public static void Configure(RaviaAppBuilder ...)' in '{appCsPath}'; skipped builder wiring.");
            return;
        }

        string paramName = match.Groups["param"].Value;
        int firstBodyTokenIdx = match.Index + match.Length;
        while (firstBodyTokenIdx < maskedOriginal.Length && char.IsWhiteSpace(maskedOriginal[firstBodyTokenIdx]))
        {
            firstBodyTokenIdx++;
        }

        if (firstBodyTokenIdx >= maskedOriginal.Length || maskedOriginal[firstBodyTokenIdx] != '{')
        {
            notes.Add($"Skipped automatic wiring in '{Path.GetFileName(appCsPath)}': 'Configure(...)' is not block-bodied (e.g. expression-bodied); wire {feature.AppleUseMethod ?? feature.UseMethod}() manually.");
            return;
        }

        int braceIdx = firstBodyTokenIdx;
        int closeBraceIdx = FindMatchingClosingBrace(maskedOriginal, braceIdx);
        if (closeBraceIdx < 0)
        {
            notes.Add($"Could not locate closing brace of Configure(...) in '{appCsPath}'; skipped builder wiring.");
            return;
        }

        string maskedBody = maskedOriginal[(braceIdx + 1)..closeBraceIdx];

        // Idempotency check scoped strictly to Configure(...) body (ignoring comments, strings, and other methods).
        bool hasAppleCall = feature.AppleUseMethod is not null && ContainsMethodInvocation(maskedBody, feature.AppleUseMethod);
        bool hasAndroidCall = feature.AndroidUseMethod is not null && ContainsMethodInvocation(maskedBody, feature.AndroidUseMethod);
        bool hasWebCall = feature.WebUseMethod is not null && ContainsMethodInvocation(maskedBody, feature.WebUseMethod);
        bool hasCoreCall = feature.UseMethod is not null && ContainsMethodInvocation(maskedBody, feature.UseMethod);

        if (hasAppleCall || hasAndroidCall || hasWebCall || (hasCoreCall && !feature.IsFederatedHardware))
        {
            return;
        }

        string wiringBlock = BuildAppCsWiringBlock(feature, paramName, newline);
        string updated;
        bool upgradedLegacyCoreCall = false;

        if (hasCoreCall && feature.IsFederatedHardware && feature.UseMethod is not null)
        {
            if (!TryUpgradeLegacyCoreCall(original, maskedBody, braceIdx + 1, paramName, feature.UseMethod, wiringBlock, newline, out updated))
            {
                notes.Add($"Preserved existing '{paramName}.{feature.UseMethod}(...)' call in '{Path.GetFileName(appCsPath)}'; wire {feature.AppleUseMethod ?? feature.UseMethod}() manually if Apple hardware playback is desired.");
                return;
            }

            upgradedLegacyCoreCall = true;
        }
        else
        {
            updated = original.Insert(braceIdx + 1, newline + wiringBlock);
        }

        // Insert missing using directives at the top of App.cs.
        string usingsBlock = BuildMissingUsingsBlock(updated, feature, newline);
        if (usingsBlock.Length > 0)
        {
            int insertPos = FindUsingInsertOffset(updated);
            updated = updated.Insert(insertPos, usingsBlock);
        }

        if (!string.Equals(updated, original, StringComparison.Ordinal))
        {
            anyModified = true;
            if (!dryRun)
            {
                File.WriteAllText(appCsPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            string androidLabel = feature.AndroidUseMethod ?? feature.UseMethod ?? string.Empty;
            string appleLabel = feature.AppleUseMethod ?? feature.UseMethod ?? string.Empty;
            string actionLabel = upgradedLegacyCoreCall
                ? $"Upgraded {feature.UseMethod}() to platform-conditional {androidLabel}() / {appleLabel}() / {feature.UseMethod}() in App.cs"
                : feature.IsFederatedHardware
                    ? $"Wired platform-conditional {androidLabel}() / {appleLabel}() / {feature.UseMethod}() in App.cs"
                    : $"Wired {feature.UseMethod}() in App.cs";
            edits.Add(new AddFileEditEntry(appCsPath, "app.cs", [actionLabel]));
        }
    }

    private static string BuildAppCsWiringBlock(AddFeatureSpec feature, string paramName, string nl)
    {
        if (feature.IsFederatedHardware)
        {
            string androidCall = feature.AndroidUseMethod ?? feature.UseMethod!;
            string appleCall = feature.AppleUseMethod ?? feature.UseMethod!;
            string webCall = feature.WebUseMethod ?? feature.UseMethod ?? appleCall;
            string fallbackCall = feature.UseMethod ?? appleCall;

            var sb = new StringBuilder();
            sb.Append("#if ANDROID").Append(nl);
            sb.Append("        ").Append(paramName).Append('.').Append(androidCall).Append("();").Append(nl);
            sb.Append("#elif IOS").Append(nl);
            sb.Append("        ").Append(paramName).Append('.').Append(appleCall).Append("();").Append(nl);
            sb.Append("#elif RAVIA_BROWSER").Append(nl);
            sb.Append("        ").Append(paramName).Append('.').Append(webCall).Append("();").Append(nl);
            sb.Append("#else").Append(nl);
            sb.Append("        if (OperatingSystem.IsMacOS())").Append(nl);
            sb.Append("        {").Append(nl);
            sb.Append("            ").Append(paramName).Append('.').Append(appleCall).Append("();").Append(nl);
            sb.Append("        }").Append(nl);
            sb.Append("        else").Append(nl);
            sb.Append("        {").Append(nl);
            sb.Append("            ").Append(paramName).Append('.').Append(fallbackCall).Append("();").Append(nl);
            sb.Append("        }").Append(nl);
            sb.Append("#endif").Append(nl);
            return sb.ToString();
        }

        return $"        {paramName}.{feature.UseMethod}();{nl}";
    }

    private static string BuildMissingUsingsBlock(string source, AddFeatureSpec feature, string nl)
    {
        var sb = new StringBuilder();
        if (feature.CoreNamespace is not null && !ContainsUsing(source, feature.CoreNamespace))
        {
            sb.Append("using ").Append(feature.CoreNamespace).Append(';').Append(nl);
        }

        if (feature.IsFederatedHardware)
        {
            bool needAndroid = feature.AndroidNamespace is not null && !ContainsUsing(source, feature.AndroidNamespace);
            bool needApple = feature.AppleNamespace is not null && !ContainsUsing(source, feature.AppleNamespace);
            bool needWeb = feature.WebNamespace is not null && !ContainsUsing(source, feature.WebNamespace);
            if (needAndroid || needApple || needWeb)
            {
                sb.Append("#if ANDROID").Append(nl);
                if (feature.AndroidNamespace is not null)
                {
                    sb.Append("using ").Append(feature.AndroidNamespace).Append(';').Append(nl);
                }

                sb.Append("#elif IOS").Append(nl);
                if (feature.AppleNamespace is not null)
                {
                    sb.Append("using ").Append(feature.AppleNamespace).Append(';').Append(nl);
                }

                sb.Append("#elif RAVIA_BROWSER").Append(nl);
                if (feature.WebNamespace is not null)
                {
                    sb.Append("using ").Append(feature.WebNamespace).Append(';').Append(nl);
                }

                sb.Append("#else").Append(nl);
                if (feature.AppleNamespace is not null)
                {
                    sb.Append("using ").Append(feature.AppleNamespace).Append(';').Append(nl);
                }

                sb.Append("#endif").Append(nl);
            }
        }

        return sb.ToString();
    }

    private static int FindUsingInsertOffset(string source)
    {
        int offset = 0;
        int lastUsingEnd = -1;
        int preprocessorDepth = 0;
        bool blockHadUsing = false;

        while (offset < source.Length)
        {
            int lineEnd = source.IndexOf('\n', offset);
            int end = lineEnd >= 0 ? lineEnd + 1 : source.Length;
            string line = source[offset..end].Trim();

            if (line.StartsWith("#if", StringComparison.Ordinal))
            {
                if (preprocessorDepth == 0)
                {
                    blockHadUsing = false;
                }

                preprocessorDepth++;
            }
            else if (line.StartsWith("#endif", StringComparison.Ordinal))
            {
                if (preprocessorDepth > 0)
                {
                    preprocessorDepth--;
                    if (preprocessorDepth == 0 && blockHadUsing)
                    {
                        lastUsingEnd = end;
                        blockHadUsing = false;
                    }
                }
            }
            else if (line.StartsWith("using ", StringComparison.Ordinal) && line.EndsWith(';'))
            {
                if (preprocessorDepth == 0)
                {
                    lastUsingEnd = end;
                }
                else
                {
                    blockHadUsing = true;
                }
            }
            else if (preprocessorDepth == 0 &&
                     (line.StartsWith("namespace ", StringComparison.Ordinal) ||
                      line.StartsWith("public ", StringComparison.Ordinal) ||
                      line.StartsWith("internal ", StringComparison.Ordinal)))
            {
                break;
            }

            offset = end;
        }

        return lastUsingEnd >= 0 ? lastUsingEnd : 0;
    }

    private static bool ContainsUsing(string source, string ns) =>
        source.Contains($"using {ns};", StringComparison.Ordinal);

    private static bool ContainsMethodInvocation(string source, string methodName) =>
        source.Contains($".{methodName}(", StringComparison.Ordinal);

    private static async Task<int> WriteCatalogListAsync(bool asJson, TextWriter stdout)
    {
        if (asJson)
        {
            var entries = AddFeatureCatalog.All
                .Select(static f => new AddCatalogEntryDto(
                    f.Key,
                    f.Aliases,
                    f.Description,
                    f.CorePackageId,
                    f.ApplePackageId,
                    f.AndroidPackageId,
                    f.IsTestOnly,
                    f.WebPackageId))
                .ToArray();
            var report = new AddCatalogReport("1.0", entries);
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.AddCatalogReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return 0;
        }

        await stdout.WriteLineAsync("Available Ravia UI features (ravia add <feature>):").ConfigureAwait(false);
        for (int i = 0; i < AddFeatureCatalog.All.Count; i++)
        {
            AddFeatureSpec f = AddFeatureCatalog.All[i];
            string suffix = f.IsTestOnly ? " [test-only]" : string.Empty;
            await stdout.WriteLineAsync($"  {f.Key,-12} {f.CorePackageId,-26} {f.Description}{suffix}").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task WriteHumanOutputAsync(AddCommandReport report, TextWriter stdout)
    {
        string prefix = report.DryRun ? "[dry-run] " : string.Empty;
        if (!report.Modified)
        {
            await stdout.WriteLineAsync($"{prefix}Feature '{report.Feature}' ({report.CorePackage}) is already installed and wired (no changes made).").ConfigureAwait(false);
        }
        else
        {
            for (int i = 0; i < report.Edits.Count; i++)
            {
                AddFileEditEntry edit = report.Edits[i];
                for (int a = 0; a < edit.Actions.Count; a++)
                {
                    await stdout.WriteLineAsync($"{prefix}{edit.Actions[a]} ({Path.GetFileName(edit.Path)})").ConfigureAwait(false);
                }
            }
        }

        for (int i = 0; i < report.Notes.Count; i++)
        {
            await stdout.WriteLineAsync($"Note: {report.Notes[i]}").ConfigureAwait(false);
        }
    }

    private static bool TryParseArgs(
        IReadOnlyList<string> args,
        out string? featureName,
        out string? projectArg,
        out string? usageDescription,
        out string? webRenderer,
        out bool dryRun,
        out bool noWire,
        out bool force,
        out bool asJson,
        out bool listOnly,
        out bool showHelp,
        out string? error)
    {
        featureName = null;
        projectArg = null;
        usageDescription = null;
        webRenderer = null;
        dryRun = false;
        noWire = false;
        force = false;
        asJson = false;
        listOnly = false;
        showHelp = false;
        error = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    return true;
                case "--list":
                    listOnly = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--no-wire":
                    noWire = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (i + 1 >= args.Count)
                    {
                        error = $"Missing value for '{arg}'.";
                        return false;
                    }

                    projectArg = args[++i];
                    break;
                case "--usage-description":
                    if (i + 1 >= args.Count)
                    {
                        error = $"Missing value for '{arg}'.";
                        return false;
                    }

                    usageDescription = args[++i];
                    break;
                case "--renderer":
                case "--web-renderer":
                    if (i + 1 >= args.Count)
                    {
                        error = $"Missing value for '{arg}'.";
                        return false;
                    }

                    webRenderer = args[++i];
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{arg}'. Run 'ravia add --help' for usage.";
                        return false;
                    }

                    if (featureName is not null)
                    {
                        error = $"Unexpected extra argument '{arg}'. Specify a single feature name.";
                        return false;
                    }

                    featureName = arg;
                    break;
            }
        }

        return true;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia add <feature> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Add an optional Ravia UI capability package, platform adapters, <RaviaPermission> items, and App.cs wiring.");
        stdout.WriteLine();
        stdout.WriteLine($"Features: {AddFeatureCatalog.FormatSupportedKeys()}");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>             Target .csproj, .slnx, or directory (default: current directory)");
        stdout.WriteLine("  --renderer <html|webgpu|both>    Web renderer for 'ravia add web|webgpu'");
        stdout.WriteLine("  --usage-description <text>       Custom Apple TCC UsageDescription for injected <RaviaPermission>");
        stdout.WriteLine("  --no-wire                        Skip wiring builder.Use*() in App.cs");
        stdout.WriteLine("  --dry-run                        Preview edits without modifying files");
        stdout.WriteLine("  --force                          Allow adding test-only features to non-test projects");
        stdout.WriteLine("  --list                           List all supported features");
        stdout.WriteLine("  --json                           Emit camelCase JSON output");
        stdout.WriteLine("  -h, --help                       Show this help message");
    }
}
