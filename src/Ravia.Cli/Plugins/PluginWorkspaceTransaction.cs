using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

/// <summary>A planned UTF-8 file write inside a transactional workspace commit.</summary>
public sealed record RaviaPluginPlannedFile(
    string Path,
    string Kind,
    string Action,
    string Content);

/// <summary>Outcome returned by <see cref="PluginWorkspaceTransaction.CommitWorkspaceAsync"/>.</summary>
public sealed record RaviaPluginCommitResult(
    bool Succeeded,
    bool Modified,
    IReadOnlyList<RaviaPluginEditEntry> Edits,
    string? Error = null);

/// <summary>
/// Executes atomic, cross-process-locked workspace mutations for plugin manifests, locks, generated MSBuild props,
/// CPM version props, and one-time <c>&lt;Import&gt;</c> anchor patches, with full byte-level rollback on failure.
/// </summary>
public static partial class PluginWorkspaceTransaction
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Builds the ordered change set for <paramref name="workspace"/> and commits it atomically unless
    /// <paramref name="dryRun"/> is true.
    /// </summary>
    public static async Task<RaviaPluginCommitResult> CommitWorkspaceAsync(
        RaviaPluginWorkspace workspace,
        RaviaPluginsAppConfigV1 appConfig,
        RaviaPluginsLockV1 lockFile,
        IReadOnlyDictionary<string, string?>? expectedBaselineHashes,
        bool dryRun,
        Func<string, int, Task>? beforeReplaceHook = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(appConfig);
        ArgumentNullException.ThrowIfNull(lockFile);

        List<RaviaPluginPlannedFile> plan = BuildOrderedPlan(workspace, appConfig, lockFile, out string? validationError);
        if (!string.IsNullOrEmpty(validationError))
        {
            return new RaviaPluginCommitResult(false, false, Array.Empty<RaviaPluginEditEntry>(), validationError);
        }

        return await CommitPlannedFilesAsync(
            workspace.WorkspaceRoot,
            plan,
            expectedBaselineHashes,
            dryRun,
            beforeReplaceHook,
            ct).ConfigureAwait(false);
    }

    /// <summary>Captures BOM/CRLF-normalized baseline hashes for workspace plugin files before mutations begin.</summary>
    public static Dictionary<string, string?> CaptureBaselineHashes(RaviaPluginWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        var hashes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        void Record(string path)
        {
            if (File.Exists(path))
            {
                string raw = File.ReadAllText(path);
                hashes[Path.GetFullPath(path)] = PluginPropsGenerator.ComputeNormalizedContentHash(raw);
            }
            else
            {
                hashes[Path.GetFullPath(path)] = null;
            }
        }

        Record(Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.json"));
        Record(Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.lock.json"));
        Record(Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.generated.props"));
        if (workspace.IsCentralPackageManagement)
        {
            Record(Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.versions.props"));
            IReadOnlyList<string> dirPkgPaths = workspace.EffectiveDirectoryPackagesPropsPaths;
            if (dirPkgPaths.Count > 0)
            {
                for (int i = 0; i < dirPkgPaths.Count; i++)
                {
                    Record(dirPkgPaths[i]);
                }
            }
            else
            {
                Record(Path.Combine(workspace.WorkspaceRoot, "Directory.Packages.props"));
            }
        }

        for (int i = 0; i < workspace.Projects.Count; i++)
        {
            Record(workspace.Projects[i].ProjectPath);
        }

        return hashes;
    }

    internal static List<RaviaPluginPlannedFile> BuildOrderedPlan(
        RaviaPluginWorkspace workspace,
        RaviaPluginsAppConfigV1 appConfig,
        RaviaPluginsLockV1 lockFile,
        out string? error)
    {
        error = null;
        var plan = new List<RaviaPluginPlannedFile>();

        // Canonicalize config keys before serialization for byte-identical determinism.
        var canonicalConfig = new RaviaPluginsAppConfigV1
        {
            Plugins = new Dictionary<string, RaviaPluginSelectionV1>(StringComparer.Ordinal),
        };
        foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in appConfig.Plugins
            .OrderBy(static p => p.Key, StringComparer.Ordinal))
        {
            canonicalConfig.Plugins[kvp.Key] = kvp.Value;
        }

        string configJson = NormalizeLfWithTrailingNewline(
            JsonSerializer.Serialize(canonicalConfig, RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1));
        string lockJson = NormalizeLfWithTrailingNewline(
            JsonSerializer.Serialize(lockFile, RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1));

        // In-memory validation of serialized config & lock before generating props or writing anything.
        RaviaPluginsAppConfigV1? roundTrippedConfig = JsonSerializer.Deserialize(
            configJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsAppConfigV1);
        if (roundTrippedConfig is null || !RaviaPluginManifestValidator.ValidateAppConfig(roundTrippedConfig).IsValid)
        {
            error = "Generated ravia.plugins.json failed in-memory schema validation.";
            return plan;
        }

        RaviaPluginsLockV1? roundTrippedLock = JsonSerializer.Deserialize(
            lockJson,
            RaviaPluginSchemaJsonContext.Default.RaviaPluginsLockV1);
        if (roundTrippedLock is null || !RaviaPluginManifestValidator.ValidateLock(roundTrippedLock, lockFile.InputDigest).IsValid)
        {
            error = "Generated ravia.plugins.lock.json failed in-memory schema validation.";
            return plan;
        }

        string configHash = PluginPropsGenerator.ComputeNormalizedContentHash(configJson);
        string lockHash = PluginPropsGenerator.ComputeNormalizedContentHash(lockJson);

        string? versionsXml = null;
        string? versionsHash = null;
        if (workspace.IsCentralPackageManagement)
        {
            versionsXml = PluginPropsGenerator.GenerateVersionsPropsXml(lockFile);
            if (!TryValidateXml(versionsXml, out string? vXmlErr))
            {
                error = $"Generated ravia.plugins.versions.props is invalid XML: {vXmlErr}";
                return plan;
            }

            versionsHash = PluginPropsGenerator.ComputeNormalizedContentHash(versionsXml);
        }

        string propsXml = PluginPropsGenerator.GeneratePropsXml(
            lockFile,
            workspace,
            configHash,
            lockHash,
            versionsHash);
        if (!TryValidateXml(propsXml, out string? pXmlErr))
        {
            error = $"Generated ravia.plugins.generated.props is invalid XML: {pXmlErr}";
            return plan;
        }

        string configPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.json");
        string lockPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.lock.json");
        string versionsPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.versions.props");
        string propsPath = Path.Combine(workspace.WorkspaceRoot, "ravia.plugins.generated.props");

        plan.Add(new RaviaPluginPlannedFile(
            configPath,
            "manifest",
            File.Exists(configPath) ? "update" : "create",
            configJson));
        plan.Add(new RaviaPluginPlannedFile(
            lockPath,
            "lock",
            File.Exists(lockPath) ? "update" : "create",
            lockJson));

        if (workspace.IsCentralPackageManagement && versionsXml is not null)
        {
            plan.Add(new RaviaPluginPlannedFile(
                versionsPath,
                "cpm-versions",
                File.Exists(versionsPath) ? "update" : "create",
                versionsXml));
        }

        plan.Add(new RaviaPluginPlannedFile(
            propsPath,
            "generated-props",
            File.Exists(propsPath) ? "update" : "create",
            propsXml));

        // Patch or bootstrap every governing Directory.Packages.props once for CPM import (preserving user <PackageVersion> entries).
        if (workspace.IsCentralPackageManagement)
        {
            IReadOnlyList<string> dirPkgPaths = workspace.EffectiveDirectoryPackagesPropsPaths;
            if (dirPkgPaths.Count > 0)
            {
                for (int i = 0; i < dirPkgPaths.Count; i++)
                {
                    string dirPkgPath = dirPkgPaths[i];
                    string dirPkgDir = Path.GetDirectoryName(dirPkgPath) ?? workspace.WorkspaceRoot;
                    string relVersions = Path.GetRelativePath(dirPkgDir, versionsPath).Replace('\\', '/');
                    if (!File.Exists(dirPkgPath))
                    {
                        string bootstrapXml =
                            "<Project>\n" +
                            $"  <Import Project=\"{relVersions}\" Condition=\"Exists('{relVersions}')\" />\n" +
                            "</Project>\n";
                        plan.Add(new RaviaPluginPlannedFile(dirPkgPath, "cpm-import", "create", bootstrapXml));
                        continue;
                    }

                    string existingContent = File.ReadAllText(dirPkgPath);
                    bool hasExactVersionsImport = false;
                    try
                    {
                        XDocument dpDoc = AssetsGenerator.LoadXmlSafe(dirPkgPath);
                        hasExactVersionsImport = RaviaPluginWorkspaceDiscovery.HasExactImportTarget(dpDoc, dirPkgDir, versionsPath);
                    }
                    catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
                    {
                        hasExactVersionsImport = false;
                    }

                    if (!hasExactVersionsImport)
                    {
                        string patched = InsertImportBeforeClosingProject(existingContent, relVersions);
                        if (!TryValidateXml(patched, out string? dpErr))
                        {
                            error = $"Patched '{Path.GetFileName(dirPkgPath)}' failed XML validation: {dpErr}";
                            return plan;
                        }

                        plan.Add(new RaviaPluginPlannedFile(dirPkgPath, "cpm-import", "patch", patched));
                    }
                }
            }
            else
            {
                string newDirPkgPath = Path.Combine(workspace.WorkspaceRoot, "Directory.Packages.props");
                string bootstrapXml =
                    "<Project>\n" +
                    "  <Import Project=\"ravia.plugins.versions.props\" Condition=\"Exists('ravia.plugins.versions.props')\" />\n" +
                    "</Project>\n";
                plan.Add(new RaviaPluginPlannedFile(newDirPkgPath, "cpm-import", "create", bootstrapXml));
            }
        }

        // Patch any workspace .csproj lacking the exact pre-restore ravia.plugins.generated.props <Import>.
        foreach (RaviaPluginWorkspaceProject project in workspace.Projects.OrderBy(static p => p.ProjectPath, StringComparer.Ordinal))
        {
            if (project.ImportsGeneratedProps)
            {
                continue;
            }

            string existingCsproj = File.ReadAllText(project.ProjectPath);
            string patchedCsproj = InsertGeneratedPropsImportAtAnchor(existingCsproj, project.ExpectedGeneratedPropsRelativePath);
            if (!TryValidateXml(patchedCsproj, out string? csErr))
            {
                error = $"Patched '{Path.GetFileName(project.ProjectPath)}' failed XML validation: {csErr}";
                return plan;
            }

            plan.Add(new RaviaPluginPlannedFile(project.ProjectPath, "project-import", "patch", patchedCsproj));
        }

        return plan;
    }

    /// <summary>
    /// Commits <paramref name="plannedFiles"/> atomically under a cross-process workspace lock with full rollback.
    /// </summary>
    public static async Task<RaviaPluginCommitResult> CommitPlannedFilesAsync(
        string workspaceRoot,
        IReadOnlyList<RaviaPluginPlannedFile> plannedFiles,
        IReadOnlyDictionary<string, string?>? expectedBaselineHashes,
        bool dryRun,
        Func<string, int, Task>? beforeReplaceHook = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        ArgumentNullException.ThrowIfNull(plannedFiles);

        if (dryRun)
        {
            List<(RaviaPluginPlannedFile File, byte[] TargetBytes)> dryChanged = await ComputeChangedFilesAsync(plannedFiles, ct).ConfigureAwait(false);
            if (dryChanged.Count == 0)
            {
                return new RaviaPluginCommitResult(true, false, Array.Empty<RaviaPluginEditEntry>());
            }

            List<RaviaPluginEditEntry> dryEdits = dryChanged
                .Select(static c => new RaviaPluginEditEntry(c.File.Path, c.File.Kind, c.File.Action))
                .ToList();
            return new RaviaPluginCommitResult(true, true, dryEdits);
        }

        // Acquire cross-process lock BEFORE baseline check and diffing so concurrent edits are never missed.
        string lockFilePath = GetWorkspaceLockFilePath(workspaceRoot);
        using FileStream? lockHandle = await AcquireWorkspaceLockAsync(lockFilePath, ct).ConfigureAwait(false);
        if (lockHandle is null)
        {
            return new RaviaPluginCommitResult(
                false,
                false,
                Array.Empty<RaviaPluginEditEntry>(),
                $"Could not acquire workspace transaction lock for '{workspaceRoot}'; another Ravia CLI process may be mutating plugins.");
        }

        // Verify no concurrent external edit occurred since baseline capture.
        if (expectedBaselineHashes is not null)
        {
            foreach (KeyValuePair<string, string?> kvp in expectedBaselineHashes)
            {
                string? currentHash = File.Exists(kvp.Key)
                    ? PluginPropsGenerator.ComputeNormalizedContentHash(await File.ReadAllTextAsync(kvp.Key, ct).ConfigureAwait(false))
                    : null;
                if (!string.Equals(currentHash, kvp.Value, StringComparison.Ordinal))
                {
                    return new RaviaPluginCommitResult(
                        false,
                        false,
                        Array.Empty<RaviaPluginEditEntry>(),
                        $"Concurrent modification detected on '{Path.GetFileName(kvp.Key)}' before commit. Re-run the command.");
                }
            }
        }

        List<(RaviaPluginPlannedFile File, byte[] TargetBytes)> changedFiles = await ComputeChangedFilesAsync(plannedFiles, ct).ConfigureAwait(false);
        if (changedFiles.Count == 0)
        {
            return new RaviaPluginCommitResult(true, false, Array.Empty<RaviaPluginEditEntry>());
        }

        List<RaviaPluginEditEntry> edits = changedFiles
            .Select(static c => new RaviaPluginEditEntry(c.File.Path, c.File.Kind, c.File.Action))
            .ToList();

        var backups = new List<(string Path, bool Existed, byte[]? OriginalBytes)>(changedFiles.Count);
        var stagedTemps = new List<string>(changedFiles.Count);

        try
        {
            // Stage all temp files first in their target directories.
            for (int i = 0; i < changedFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                (RaviaPluginPlannedFile pf, byte[] targetBytes) = changedFiles[i];
                string? dir = Path.GetDirectoryName(pf.Path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tmpPath = $"{pf.Path}.ravia-tmp-{Guid.NewGuid():N}";
                // Track temp path BEFORE writing so cancellation or partial write failure always cleans it up.
                stagedTemps.Add(tmpPath);
                await File.WriteAllBytesAsync(tmpPath, targetBytes, ct).ConfigureAwait(false);
            }

            // Replace targets in deterministic order, recording backups immediately before each replace.
            for (int i = 0; i < changedFiles.Count; i++)
            {
                (RaviaPluginPlannedFile pf, _) = changedFiles[i];
                string tmpPath = stagedTemps[i];

                if (beforeReplaceHook is not null)
                {
                    await beforeReplaceHook(pf.Path, i).ConfigureAwait(false);
                }

                bool existed = File.Exists(pf.Path);
                byte[]? original = existed ? await File.ReadAllBytesAsync(pf.Path, ct).ConfigureAwait(false) : null;
                backups.Add((pf.Path, existed, original));

                File.Move(tmpPath, pf.Path, overwrite: true);
            }

            return new RaviaPluginCommitResult(true, true, edits);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            List<string> rollbackErrors = RollbackChanges(backups, stagedTemps);
            string errorMessage = rollbackErrors.Count == 0
                ? $"Transaction failed and was rolled back cleanly: {ex.Message}"
                : $"Transaction failed ({ex.Message}) and rollback/cleanup was incomplete: {string.Join("; ", rollbackErrors)}";
            return new RaviaPluginCommitResult(
                false,
                false,
                Array.Empty<RaviaPluginEditEntry>(),
                errorMessage);
        }
        catch (OperationCanceledException)
        {
            _ = RollbackChanges(backups, stagedTemps);
            throw;
        }
    }

    internal static string InsertGeneratedPropsImportAtAnchor(string csprojText, string relativePropsPath)
    {
        string newline = csprojText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string importLine = $"  <Import Project=\"{relativePropsPath}\" Condition=\"Exists('{relativePropsPath}')\" />";

        // Mask XML <!-- ... --> comment ranges with spaces of identical length so commented tags never skew anchors.
        string scanText = MaskXmlComments(csprojText);

        // Use safe XML structure (with line/column info) to pick ONLY direct children of <Project> as insertion anchors,
        // so we never insert an <Import> inside nested elements like <Choose>/<When>/<Otherwise> or <Target>.
        XDocument? parsedDoc = TryLoadXmlWithLineInfo(csprojText);
        if (parsedDoc?.Root is not null)
        {
            XElement? lastAnchor = null;
            XElement? firstItemGroupOrTargets = null;
            bool seenItemGroup = false;

            foreach (XElement child in parsedDoc.Root.Elements())
            {
                string name = child.Name.LocalName;
                if (string.Equals(name, "Import", StringComparison.OrdinalIgnoreCase))
                {
                    string? proj = child.Attribute("Project")?.Value;
                    if (!string.IsNullOrEmpty(proj) && proj.Contains("Ravia.App.targets", StringComparison.OrdinalIgnoreCase))
                    {
                        firstItemGroupOrTargets ??= child;
                        break;
                    }

                    if (!string.IsNullOrEmpty(proj) && proj.Contains("Ravia.App.props", StringComparison.OrdinalIgnoreCase))
                    {
                        lastAnchor = child;
                    }

                    continue;
                }

                if (string.Equals(name, "ItemGroup", StringComparison.OrdinalIgnoreCase))
                {
                    seenItemGroup = true;
                    firstItemGroupOrTargets ??= child;
                    continue;
                }

                if (string.Equals(name, "PropertyGroup", StringComparison.OrdinalIgnoreCase))
                {
                    if (!seenItemGroup || ElementContainsPluginEvaluatedProperty(child))
                    {
                        lastAnchor = child;
                    }

                    continue;
                }

                if (string.Equals(name, "Choose", StringComparison.OrdinalIgnoreCase) &&
                    ElementContainsPluginEvaluatedProperty(child))
                {
                    lastAnchor = child;
                }
            }

            if (lastAnchor is not null && TryFindTopLevelElementEndOffset(csprojText, scanText, lastAnchor, out int anchorEnd))
            {
                return csprojText[..anchorEnd] + newline + newline + importLine + csprojText[anchorEnd..];
            }

            if (firstItemGroupOrTargets is not null && TryGetElementStartOffset(csprojText, firstItemGroupOrTargets, out int beforeStart))
            {
                int lineStart = csprojText.LastIndexOf('\n', Math.Max(0, beforeStart - 1));
                int anchor = lineStart >= 0 ? lineStart + 1 : beforeStart;
                if (anchor < beforeStart && csprojText[anchor] != scanText[anchor])
                {
                    anchor = beforeStart;
                }

                return csprojText[..anchor] + importLine + newline + newline + csprojText[anchor..];
            }

            return InsertImportBeforeClosingProject(csprojText, relativePropsPath);
        }

        return InsertImportBeforeClosingProject(csprojText, relativePropsPath);
    }

    private static XDocument? TryLoadXmlWithLineInfo(string xml)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var sr = new StringReader(xml);
            using var reader = XmlReader.Create(sr, settings);
            return XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static bool ElementContainsPluginEvaluatedProperty(XElement element)
    {
        foreach (XElement desc in element.Descendants())
        {
            string local = desc.Name.LocalName;
            if (string.Equals(local, "TargetFramework", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "TargetFrameworks", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "OutputType", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "RaviaAppRole", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "RaviaDesktopHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "RuntimeIdentifier", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "RuntimeIdentifiers", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "AndroidApplication", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "UsingMicrosoftNETSdkWebAssembly", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(local, "RaviaPluginTargets", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetElementStartOffset(string text, XElement element, out int startOffset)
    {
        startOffset = -1;
        IXmlLineInfo info = element;
        if (!info.HasLineInfo() || info.LineNumber < 1 || info.LinePosition < 1)
        {
            return false;
        }

        int line = 1;
        int pos = 0;
        while (line < info.LineNumber && pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0)
            {
                return false;
            }

            pos = nl + 1;
            line++;
        }

        // LinePosition points to the element name immediately after '<'.
        int nameIdx = pos + info.LinePosition - 1;
        int openIdx = nameIdx > 0 ? text.LastIndexOf('<', Math.Min(nameIdx, text.Length - 1)) : 0;
        if (openIdx < 0)
        {
            return false;
        }

        startOffset = openIdx;
        return true;
    }

    private static bool TryFindTopLevelElementEndOffset(string originalText, string scanText, XElement element, out int endOffset)
    {
        endOffset = -1;
        if (!TryGetElementStartOffset(originalText, element, out int startIdx))
        {
            return false;
        }

        string tagName = element.Name.LocalName;
        int firstGt = scanText.IndexOf('>', startIdx);
        if (firstGt < 0)
        {
            return false;
        }

        // Self-closing tag: <Import ... /> or <PropertyGroup />
        if (firstGt > startIdx && scanText[firstGt - 1] == '/')
        {
            endOffset = firstGt + 1;
            return true;
        }

        // Track nested same-name tags (e.g. nested <Choose>) so we match the exact closing tag of this top-level element.
        int depth = 1;
        int cursor = firstGt + 1;
        while (cursor < scanText.Length && depth > 0)
        {
            int lt = scanText.IndexOf('<', cursor);
            if (lt < 0)
            {
                return false;
            }

            int gt = scanText.IndexOf('>', lt + 1);
            if (gt < 0)
            {
                return false;
            }

            string inner = scanText[(lt + 1)..gt].Trim();
            if (inner.StartsWith("/", StringComparison.Ordinal))
            {
                string closeName = inner[1..].Trim();
                int colon = closeName.IndexOf(':');
                if (colon >= 0)
                {
                    closeName = closeName[(colon + 1)..];
                }

                if (string.Equals(closeName, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    depth--;
                    if (depth == 0)
                    {
                        endOffset = gt + 1;
                        return true;
                    }
                }
            }
            else if (!inner.EndsWith("/", StringComparison.Ordinal) && !inner.StartsWith("?", StringComparison.Ordinal) && !inner.StartsWith("!", StringComparison.Ordinal))
            {
                int sep = inner.IndexOfAny([' ', '\t', '\r', '\n']);
                string openName = sep >= 0 ? inner[..sep] : inner;
                int colon = openName.IndexOf(':');
                if (colon >= 0)
                {
                    openName = openName[(colon + 1)..];
                }

                if (string.Equals(openName, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
            }

            cursor = gt + 1;
        }

        return false;
    }

    private static string InsertImportBeforeClosingProject(string xmlText, string relativePath)
    {
        string newline = xmlText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string importLine = $"  <Import Project=\"{relativePath}\" Condition=\"Exists('{relativePath}')\" />";
        string scanText = MaskXmlComments(xmlText);
        int closeIdx = scanText.LastIndexOf("</Project>", StringComparison.OrdinalIgnoreCase);
        if (closeIdx < 0)
        {
            return xmlText + newline + importLine + newline;
        }

        string before = xmlText[..closeIdx].TrimEnd();
        return before + newline + newline + importLine + newline + xmlText[closeIdx..];
    }

    internal static bool ContainsImportEndingWith(string xml, string fileName)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, settings);
            XDocument doc = XDocument.Load(xr);
            return doc.Descendants()
                .Where(static e => string.Equals(e.Name.LocalName, "Import", StringComparison.OrdinalIgnoreCase))
                .Any(e =>
                {
                    string? p = e.Attribute("Project")?.Value?.Trim();
                    return !string.IsNullOrEmpty(p) &&
                           p.Replace('\\', '/').EndsWith(fileName, StringComparison.OrdinalIgnoreCase);
                });
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool TryValidateXml(string xml, out string? error)
    {
        error = null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, settings);
            _ = XDocument.Load(xr);
            return true;
        }
        catch (XmlException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string NormalizeLfWithTrailingNewline(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized.EndsWith('\n') ? normalized : normalized + "\n";
    }

    internal static string GetWorkspaceLockFilePath(string workspaceRoot)
    {
        string full = Path.GetFullPath(workspaceRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            full = full.ToLowerInvariant();
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(full));
        string hex16 = Convert.ToHexStringLower(hash)[..16];
        return Path.Combine(Path.GetTempPath(), $"ravia-plugin-ws-{hex16}.lock");
    }

    private static async Task<List<(RaviaPluginPlannedFile File, byte[] TargetBytes)>> ComputeChangedFilesAsync(
        IReadOnlyList<RaviaPluginPlannedFile> plannedFiles,
        CancellationToken ct)
    {
        var changedFiles = new List<(RaviaPluginPlannedFile File, byte[] TargetBytes)>();
        for (int i = 0; i < plannedFiles.Count; i++)
        {
            RaviaPluginPlannedFile pf = plannedFiles[i];
            byte[] targetBytes = Utf8NoBom.GetBytes(pf.Content);
            if (File.Exists(pf.Path))
            {
                byte[] existingBytes = await File.ReadAllBytesAsync(pf.Path, ct).ConfigureAwait(false);
                if (existingBytes.AsSpan().SequenceEqual(targetBytes))
                {
                    continue;
                }
            }

            changedFiles.Add((pf, targetBytes));
        }

        return changedFiles;
    }

    private static string MaskXmlComments(string xml)
    {
        if (!xml.Contains("<!--", StringComparison.Ordinal))
        {
            return xml;
        }

        char[] chars = xml.ToCharArray();
        int idx = 0;
        while (idx < chars.Length)
        {
            int start = xml.IndexOf("<!--", idx, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            int end = xml.IndexOf("-->", start + 4, StringComparison.Ordinal);
            int stop = end >= 0 ? end + 3 : chars.Length;
            for (int i = start; i < stop; i++)
            {
                if (chars[i] != '\n' && chars[i] != '\r')
                {
                    chars[i] = ' ';
                }
            }

            idx = stop;
        }

        return new string(chars);
    }

    private static async Task<FileStream?> AcquireWorkspaceLockAsync(string lockPath, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    return null;
                }

                await Task.Delay(50, ct).ConfigureAwait(false);
            }
        }
    }

    private static List<string> RollbackChanges(
        List<(string Path, bool Existed, byte[]? OriginalBytes)> backups,
        List<string> stagedTemps)
    {
        var errors = new List<string>();
        for (int i = backups.Count - 1; i >= 0; i--)
        {
            (string path, bool existed, byte[]? original) = backups[i];
            try
            {
                if (existed && original is not null)
                {
                    File.WriteAllBytes(path, original);
                }
                else if (!existed && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"failed to restore '{Path.GetFileName(path)}': {ex.Message}");
            }
        }

        for (int i = 0; i < stagedTemps.Count; i++)
        {
            try
            {
                if (File.Exists(stagedTemps[i]))
                {
                    File.Delete(stagedTemps[i]);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"failed to clean temp '{Path.GetFileName(stagedTemps[i])}': {ex.Message}");
            }
        }

        return errors;
    }
}
