using Ravia.Compiler;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

internal static partial class StylesheetRenameHandler
{
    private const int InternalErrorCode = -32603;

    private static Dictionary<string, string> BuildConsistentOpenSnapshot(
        OpenDocument activeDoc,
        IReadOnlyDictionary<string, string> openDocumentTexts,
        bool rejectConflictingAliases)
    {
        var snapshot = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);
        var byIgnoreCase = new Dictionary<string, List<(string Path, string Text)>>(StringComparer.OrdinalIgnoreCase);

        void RecordAccepted(string path, string text)
        {
            snapshot[path] = text;
            string fullKey = StylesheetPathComparer.NormalizeFullForFileComparison(path);
            if (!byIgnoreCase.TryGetValue(fullKey, out List<(string Path, string Text)>? bucket))
            {
                bucket = new List<(string Path, string Text)>(1);
                byIgnoreCase[fullKey] = bucket;
            }

            bucket.Add((path, text));
        }

        RecordAccepted(activeDoc.FilePath, activeDoc.Text);

        foreach (KeyValuePair<string, string> kvp in openDocumentTexts)
        {
            if (StylesheetPathComparer.FilePathsEqual(kvp.Key, activeDoc.FilePath))
            {
                continue;
            }

            string fullKey = StylesheetPathComparer.NormalizeFullForFileComparison(kvp.Key);
            if (byIgnoreCase.TryGetValue(fullKey, out List<(string Path, string Text)>? bucket))
            {
                bool aliased = false;
                for (int i = 0; i < bucket.Count; i++)
                {
                    (string existingPath, string existingText) = bucket[i];
                    if (!StylesheetPathComparer.AreSameFilePath(existingPath, kvp.Key))
                    {
                        continue;
                    }

                    aliased = true;
                    if (rejectConflictingAliases &&
                        !string.Equals(existingText, kvp.Value, StringComparison.Ordinal) &&
                        IsRelevantToActiveProject(activeDoc, kvp.Key))
                    {
                        throw new LspRequestException(
                            InvalidParamsErrorCode,
                            $"Cannot complete rename because multiple open buffers with conflicting content refer to the same physical file ('{existingPath}' and '{kvp.Key}').");
                    }

                    break;
                }

                if (aliased)
                {
                    continue;
                }
            }

            RecordAccepted(kvp.Key, kvp.Value);
        }

        return snapshot;
    }

    private static bool IsRelevantToActiveProject(OpenDocument activeDoc, string candidatePath)
    {
        if (StylesheetPathComparer.AreSameFilePath(candidatePath, activeDoc.FilePath))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(activeDoc.ProjectDirectory))
        {
            return true;
        }

        if (ProjectItemMembership.IsWithinDirectory(candidatePath, activeDoc.ProjectDirectory))
        {
            return true;
        }

        string candidateProjDir = ProjectDiscovery.ResolveProjectDirectory(candidatePath);
        return StylesheetPathComparer.DirectoryPathsEqual(candidateProjDir, activeDoc.ProjectDirectory);
    }

    private static bool IsInitiatingDocumentExcluded(
        OpenDocument document,
        StylesheetIdeContext ctx,
        bool throwOnIoError)
    {
        string effectiveProjectDir = !string.IsNullOrWhiteSpace(ctx.ProjectDirectory)
            ? ctx.ProjectDirectory
            : document.ProjectDirectory;
        string? projectFile = !string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir)
            ? ProjectDiscovery.FindOwningCsproj(effectiveProjectDir)
            : null;

        if (projectFile is not null)
        {
            try
            {
                ProjectItemMembership membership = document.Kind switch
                {
                    OpenDocumentKind.Stylesheet => StylesheetProjectItemFilter.EvaluateStylesheetMembership(projectFile, effectiveProjectDir, throwOnIoError),
                    OpenDocumentKind.ThemeCss => StylesheetProjectItemFilter.EvaluateThemeMembership(projectFile, effectiveProjectDir, throwOnIoError),
                    _ => StylesheetProjectItemFilter.EvaluateMarkupMembership(projectFile, effectiveProjectDir, throwOnIoError),
                };

                if (!membership.IsIncluded(document.FilePath))
                {
                    return true;
                }
            }
            catch (Exception ex) when (throwOnIoError && ex is IOException or UnauthorizedAccessException)
            {
                throw new LspRequestException(
                    InternalErrorCode,
                    $"Cannot complete rename because project file '{projectFile}' could not be read: {ex.Message}");
            }
        }

        if (document.Kind == OpenDocumentKind.Stylesheet)
        {
            bool foundInContext = false;
            for (int i = 0; i < ctx.SourceFiles.Count; i++)
            {
                if (PathsMatch(ctx.SourceFiles[i].Path, document.FilePath))
                {
                    foundInContext = true;
                    break;
                }
            }

            if (!foundInContext)
            {
                return true;
            }
        }
        else if (document.Kind == OpenDocumentKind.ThemeCss)
        {
            bool foundInContext = false;
            for (int i = 0; i < ctx.ThemeFiles.Count; i++)
            {
                if (ctx.ThemeFiles[i].IsCss && PathsMatch(ctx.ThemeFiles[i].Path, document.FilePath))
                {
                    foundInContext = true;
                    break;
                }
            }

            if (!foundInContext)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryResolveCustomColorUtility(
        string fullToken,
        CustomThemeModel customTheme,
        out string variantPrefix,
        out string colorPrefix,
        out string stem,
        out string opacityPart,
        out int stemOffsetInToken)
    {
        variantPrefix = string.Empty;
        colorPrefix = string.Empty;
        stem = string.Empty;
        opacityPart = string.Empty;
        stemOffsetInToken = 0;

        if (string.IsNullOrEmpty(fullToken) || !customTheme.HasColors)
        {
            return false;
        }

        int lastColon = fullToken.LastIndexOf(':');
        if (lastColon >= 0)
        {
            if (lastColon == 0 || lastColon == fullToken.Length - 1)
            {
                return false;
            }

            if (!AreAllValidVariantPrefixes(fullToken, lastColon))
            {
                return false;
            }

            variantPrefix = fullToken.Substring(0, lastColon + 1);
        }

        int bodyStart = lastColon >= 0 ? lastColon + 1 : 0;
        string body = fullToken.Substring(bodyStart);
        if (body.Length == 0)
        {
            return false;
        }

        int slash = body.IndexOf('/');
        opacityPart = slash >= 0 ? body.Substring(slash) : string.Empty;
        string core = slash >= 0 ? body.Substring(0, slash) : body;

        // 1. Built-in Tailwind utility precedence check: if `body` parses with CustomThemeModel.Empty
        //    (e.g. text-sm, shadow-sm, shadow-inner-sm, ring-glow-sm, border-2, bg-none, text-center),
        //    it is a built-in utility and NEVER resolves to a custom @theme color.
        var diags = new List<RazorDiagnosticInfo>(2);
        _ = TailwindParser.ParseTokenList(body, default, diags, CustomThemeModel.Empty);
        if (diags.Count == 0)
        {
            return false;
        }

        // 2. Parse with the real custom theme and inspect which channel bound to a custom slot.
        diags.Clear();
        CompiledStyleSpec spec = TailwindParser.ParseTokenList(body, default, diags, customTheme);
        if (diags.Count > 0)
        {
            return false;
        }

        if (!TryExtractCustomColorChannel(spec.Base, out string matchedPrefix, out ushort slotIndex))
        {
            return false;
        }

        string? resolvedName = FindCustomColorTokenBySlot(customTheme, slotIndex);
        if (resolvedName is null ||
            !core.StartsWith(matchedPrefix, StringComparison.Ordinal) ||
            !string.Equals(core.Substring(matchedPrefix.Length), resolvedName, StringComparison.Ordinal))
        {
            return false;
        }

        colorPrefix = matchedPrefix;
        stem = resolvedName;
        stemOffsetInToken = bodyStart + matchedPrefix.Length;
        return true;
    }

    internal static bool TryReplaceColorUtilityStem(
        string fullToken,
        string oldStem,
        string newStem,
        CustomThemeModel currentTheme,
        CustomThemeModel renamedTheme,
        out string replaced)
    {
        replaced = string.Empty;
        if (!TryResolveCustomColorUtility(
                fullToken,
                currentTheme,
                out string variantPrefix,
                out string colorPrefix,
                out string resolvedStem,
                out string opacityPart,
                out _))
        {
            return false;
        }

        if (!string.Equals(resolvedStem, oldStem, StringComparison.Ordinal))
        {
            return false;
        }

        string candidate = variantPrefix + colorPrefix + newStem + opacityPart;
        if (!TryResolveCustomColorUtility(
                candidate,
                renamedTheme,
                out _,
                out string postColorPrefix,
                out string postStem,
                out _,
                out _) ||
            !string.Equals(postColorPrefix, colorPrefix, StringComparison.Ordinal) ||
            !string.Equals(postStem, newStem, StringComparison.Ordinal))
        {
            throw new LspRequestException(
                InvalidParamsErrorCode,
                $"Renaming '--color-{oldStem}' to '--color-{newStem}' would change the meaning of utility '{fullToken}' ('{candidate}' collides with a built-in or higher-precedence Tailwind utility).");
        }

        replaced = candidate;
        return true;
    }

    private static CustomThemeModel BuildRenamedColorTheme(CustomThemeModel original, string oldStem, string newStem)
    {
        var colors = new List<CustomThemeColorEntry>(original.Colors.Length);
        for (int i = 0; i < original.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = original.Colors[i];
            if (!entry.IsBuiltInOverride && string.Equals(entry.TokenName, oldStem, StringComparison.Ordinal))
            {
                colors.Add(new CustomThemeColorEntry(
                    newStem,
                    entry.SlotIndex,
                    entry.IsBuiltInOverride,
                    entry.BuiltInEnumMember,
                    entry.LightRgba8,
                    entry.DarkRgba8,
                    entry.HasExplicitLight,
                    entry.HasExplicitDark));
            }
            else
            {
                colors.Add(entry);
            }
        }

        return new CustomThemeModel(
            EquatableArray<CustomThemeColorEntry>.FromList(colors),
            EquatableArray<CustomThemeDiagnostic>.Empty,
            original.NonColorTokens,
            original.RawNonColorTokens);
    }

    private static bool AreAllValidVariantPrefixes(string token, int lastColon)
    {
        int segStart = 0;
        while (segStart <= lastColon)
        {
            int nextColon = token.IndexOf(':', segStart);
            if (nextColon < 0 || nextColon > lastColon)
            {
                break;
            }

            string seg = token.Substring(segStart, nextColon - segStart);
            if (seg is not ("sm" or "md" or "lg" or "xl" or "hover" or "focus" or "active" or "disabled"))
            {
                return false;
            }

            segStart = nextColon + 1;
        }

        return true;
    }

    private static bool TryExtractCustomColorChannel(StyleDelta d, out string colorPrefix, out ushort slotIndex)
    {
        if (d.InnerShadowColor is { CustomSlotIndex: ushort innerSlot }) { colorPrefix = "shadow-inner-"; slotIndex = innerSlot; return true; }
        if (d.RingGlowColor is { CustomSlotIndex: ushort glowSlot }) { colorPrefix = "ring-glow-"; slotIndex = glowSlot; return true; }
        if (d.ShimmerColor is { CustomSlotIndex: ushort shimmerSlot }) { colorPrefix = "shimmer-"; slotIndex = shimmerSlot; return true; }
        if (d.RingColor is { CustomSlotIndex: ushort ringSlot }) { colorPrefix = "ring-"; slotIndex = ringSlot; return true; }
        if (d.GradientFrom is { CustomSlotIndex: ushort fromSlot }) { colorPrefix = "from-"; slotIndex = fromSlot; return true; }
        if (d.GradientVia is { CustomSlotIndex: ushort viaSlot }) { colorPrefix = "via-"; slotIndex = viaSlot; return true; }
        if (d.GradientTo is { CustomSlotIndex: ushort toSlot }) { colorPrefix = "to-"; slotIndex = toSlot; return true; }
        if (d.Background is { CustomSlotIndex: ushort bgSlot }) { colorPrefix = "bg-"; slotIndex = bgSlot; return true; }
        if (d.TextColor is { CustomSlotIndex: ushort textSlot }) { colorPrefix = "text-"; slotIndex = textSlot; return true; }
        if (d.BorderColor is { CustomSlotIndex: ushort borderSlot }) { colorPrefix = "border-"; slotIndex = borderSlot; return true; }
        if (d.ShadowColor is { CustomSlotIndex: ushort shadowSlot }) { colorPrefix = "shadow-"; slotIndex = shadowSlot; return true; }

        colorPrefix = string.Empty;
        slotIndex = 0;
        return false;
    }

    private static string? FindCustomColorTokenBySlot(CustomThemeModel customTheme, ushort slotIndex)
    {
        for (int i = 0; i < customTheme.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = customTheme.Colors[i];
            if (!entry.IsBuiltInOverride && entry.SlotIndex == slotIndex)
            {
                return entry.TokenName;
            }
        }

        return null;
    }

    private static bool TryMatchCustomColorUtility(
        string fullToken,
        CustomThemeModel customTheme,
        out int stemOffsetInToken,
        out string stem)
    {
        return TryResolveCustomColorUtility(
            fullToken,
            customTheme,
            out _,
            out _,
            out stem,
            out _,
            out stemOffsetInToken);
    }

    private static Dictionary<string, string> CollectProjectMarkupFiles(
        string projectDir,
        OpenDocument activeDoc,
        IReadOnlyDictionary<string, string> openDocumentTexts,
        out ProjectItemMembership membership)
    {
        string effectiveProjectDir = !string.IsNullOrWhiteSpace(projectDir) ? projectDir : activeDoc.ProjectDirectory;
        string normalizedEffectiveDir = NormalizeDir(effectiveProjectDir);
        var map = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);

        // Build ONE consistent live open-document snapshot (activeDoc is authoritative for its own path)
        // preserving case-distinct paths (e.g. Pages/Home.ravia vs Pages/home.ravia).
        var liveOpenByPath = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);
        foreach (KeyValuePair<string, string> kvp in openDocumentTexts)
        {
            if (activeDoc.Kind == OpenDocumentKind.RaviaMarkup &&
                StylesheetPathComparer.AreSameFilePath(kvp.Key, activeDoc.FilePath))
            {
                continue;
            }

            liveOpenByPath[kvp.Key] = kvp.Value;
        }

        if (activeDoc.Kind == OpenDocumentKind.RaviaMarkup)
        {
            liveOpenByPath[activeDoc.FilePath] = activeDoc.Text;
        }

        string? projectFile = !string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir)
            ? ProjectDiscovery.FindOwningCsproj(effectiveProjectDir)
            : null;
        try
        {
            membership = StylesheetProjectItemFilter.EvaluateMarkupMembership(projectFile, effectiveProjectDir, throwOnIoError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LspRequestException(
                InternalErrorCode,
                $"Cannot complete rename because project file '{projectFile}' could not be read: {ex.Message}");
        }

        var matchedOpenKeys = new HashSet<string>(StylesheetPathComparer.ExactComparer);
        if (!string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir))
        {
            List<string> includedDiskFiles;
            try
            {
                includedDiskFiles = membership.EnumerateIncludedFilesOnDisk(throwOnIoError: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new LspRequestException(
                    InternalErrorCode,
                    $"Cannot complete rename because project directory '{effectiveProjectDir}' could not be enumerated: {ex.Message}");
            }

            // EnumerateIncludedFilesOnDisk already deduplicates physical aliases.
            var claimedDiskPaths = new HashSet<string>(StylesheetPathComparer.ExactComparer);
            for (int i = 0; i < includedDiskFiles.Count; i++)
            {
                claimedDiskPaths.Add(includedDiskFiles[i]);
                claimedDiskPaths.Add(StylesheetPathComparer.NormalizeFullForFileComparison(includedDiskFiles[i]));
            }

            for (int i = 0; i < includedDiskFiles.Count; i++)
            {
                string file = includedDiskFiles[i];
                if (StylesheetPathComparer.TryGetValue(liveOpenByPath, file, out string? openText, out string? matchedKey, claimedDiskPaths))
                {
                    if (matchedKey is not null)
                    {
                        matchedOpenKeys.Add(matchedKey);
                    }

                    map[matchedKey ?? file] = openText!;
                    continue;
                }

                try
                {
                    map[file] = File.ReadAllText(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new LspRequestException(
                        InternalErrorCode,
                        $"Cannot complete rename because project file '{file}' could not be read: {ex.Message}");
                }
            }
        }

        // Overlay unsaved open markup buffers belonging to this project and included by project membership.
        foreach (KeyValuePair<string, string> kvp in liveOpenByPath)
        {
            if (matchedOpenKeys.Contains(kvp.Key) ||
                StylesheetPathComparer.ContainsSameFilePath(matchedOpenKeys, kvp.Key) ||
                StylesheetPathComparer.ContainsSameFilePath(map.Keys, kvp.Key) ||
                !RaviaRazorGenerator.IsRaviaMarkupFile(kvp.Key))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(normalizedEffectiveDir))
            {
                string openProjDir = NormalizeDir(ProjectDiscovery.ResolveProjectDirectory(kvp.Key));
                if (!StylesheetPathComparer.DirectoryPathsEqual(openProjDir, normalizedEffectiveDir))
                {
                    continue;
                }

                if (membership.HasProjectFile && !membership.IsIncluded(kvp.Key))
                {
                    continue;
                }
            }
            else if (!PathsMatch(kvp.Key, activeDoc.FilePath))
            {
                continue;
            }

            map[kvp.Key] = kvp.Value;
        }

        if (activeDoc.Kind == OpenDocumentKind.RaviaMarkup &&
            (!membership.HasProjectFile || membership.IsIncluded(activeDoc.FilePath)) &&
            !matchedOpenKeys.Contains(activeDoc.FilePath) &&
            !StylesheetPathComparer.ContainsSameFilePath(map.Keys, activeDoc.FilePath))
        {
            map[activeDoc.FilePath] = activeDoc.Text;
        }

        return map;
    }

    private static RazorDocumentModel ParseInitiatingDocumentWithIncludedImports(
        OpenDocument document,
        StylesheetIdeContext ctx,
        IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
        bool throwOnIoError)
    {
        string effectiveProjectDir = !string.IsNullOrWhiteSpace(ctx.ProjectDirectory)
            ? ctx.ProjectDirectory
            : document.ProjectDirectory;
        string? effectiveRootNs = ctx.RootNamespace ?? document.RootNamespace;
        string? projectFile = !string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir)
            ? ProjectDiscovery.FindOwningCsproj(effectiveProjectDir)
            : null;

        ProjectItemMembership membership;
        try
        {
            membership = StylesheetProjectItemFilter.EvaluateMarkupMembership(projectFile, effectiveProjectDir, throwOnIoError);
        }
        catch (Exception ex) when (throwOnIoError && ex is IOException or UnauthorizedAccessException)
        {
            throw new LspRequestException(
                InternalErrorCode,
                $"Cannot complete rename because project file '{projectFile}' could not be read: {ex.Message}");
        }

        DiscoveredProjectInfo? projectInfo = !string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir)
            ? ProjectDiscovery.DiscoverForFile(Path.Combine(effectiveProjectDir, "_"))
            : null;
        if (string.IsNullOrWhiteSpace(effectiveRootNs))
        {
            effectiveRootNs = projectInfo?.RootNamespace;
        }

        var importTexts = new Dictionary<string, string>(StylesheetPathComparer.ExactComparer);
        if (openDocumentTextsOverride is not null)
        {
            foreach (KeyValuePair<string, string> kvp in openDocumentTextsOverride)
            {
                if (RazorParser.IsImportsFilePath(kvp.Key))
                {
                    importTexts[kvp.Key] = kvp.Value;
                }
            }
        }

        if (projectInfo is not null)
        {
            for (int i = 0; i < projectInfo.ImportsFiles.Count; i++)
            {
                string impPath = projectInfo.ImportsFiles[i];
                if (membership.HasProjectFile && !membership.IsIncluded(impPath))
                {
                    continue;
                }

                if (StylesheetPathComparer.TryGetValue(importTexts, impPath, out string? existingImportText))
                {
                    _ = existingImportText;
                    continue;
                }

                if (File.Exists(impPath))
                {
                    try
                    {
                        importTexts[impPath] = File.ReadAllText(impPath);
                    }
                    catch (Exception ex) when (throwOnIoError && ex is IOException or UnauthorizedAccessException)
                    {
                        throw new LspRequestException(
                            InternalErrorCode,
                            $"Cannot complete rename because imports file '{impPath}' could not be read: {ex.Message}");
                    }
                    catch when (!throwOnIoError)
                    {
                        // Ignore transient IO failures when browsing prepareRename.
                    }
                }
            }
        }

        return ParsePageWithIncludedImports(
            document.FilePath,
            document.Text,
            effectiveProjectDir,
            effectiveRootNs,
            projectInfo,
            membership,
            importTexts);
    }

    private static RazorDocumentModel ParsePageWithIncludedImports(
        string filePath,
        string fileText,
        string effectiveProjectDir,
        string? effectiveRootNs,
        DiscoveredProjectInfo? projectInfo,
        ProjectItemMembership? membership,
        IReadOnlyDictionary<string, string> snapshotMarkupFiles)
    {
        RazorDocumentModel raw = RazorParser.Parse(filePath, fileText, effectiveRootNs, effectiveProjectDir);
        Func<string, bool>? filter = membership is not null && membership.HasProjectFile
            ? membership.IsIncluded
            : null;

        if (projectInfo is not null)
        {
            return ProjectDiscovery.MergeImportsForDocument(
                raw,
                projectInfo,
                snapshotMarkupFiles,
                isImportIncluded: filter,
                readFromDiskIfMissing: false);
        }

        var parsedImports = new List<RazorDocumentModel>(2);
        foreach (KeyValuePair<string, string> kvp in snapshotMarkupFiles)
        {
            if (!RazorParser.IsImportsFilePath(kvp.Key))
            {
                continue;
            }

            if (filter is not null && !filter(kvp.Key))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(effectiveProjectDir) &&
                !ProjectItemMembership.IsWithinDirectory(kvp.Key, effectiveProjectDir))
            {
                continue;
            }

            parsedImports.Add(RazorParser.Parse(kvp.Key, kvp.Value, effectiveRootNs, effectiveProjectDir));
        }

        return parsedImports.Count == 0
            ? raw
            : RazorImportsResolver.MergeForDocument(
                raw,
                EquatableArray<RazorDocumentModel>.FromList(parsedImports),
                EquatableArray<string>.Empty,
                effectiveProjectDir);
    }
}
