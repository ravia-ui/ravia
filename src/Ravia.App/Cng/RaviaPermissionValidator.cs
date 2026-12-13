namespace Ravia.App.Cng;

/// <summary>
/// Validates declared <c>&lt;RaviaPermission&gt;</c>, plugin-required <c>&lt;RaviaRequiredPermission&gt;</c>,
/// <c>&lt;RaviaDeepLink&gt;</c>, and <c>ApplicationId</c> configuration across Apple, Android, Desktop, and Web targets,
/// emitting <c>RAV060</c> and <c>RAV062</c> diagnostics.
/// </summary>
public static class RaviaPermissionValidator
{
    /// <summary>
    /// Returns true when Apple TCC usage-description validation (<c>RAV060</c>) applies to this build.
    /// Cross-compiled non-Apple RIDs (<c>browser-wasm</c>, <c>linux-*</c>, <c>win-*</c>) on a macOS host return false.
    /// </summary>
    public static bool IsAppleBuild(string? targetPlatform, string? runtimeIdentifier, bool isAppleHost)
    {
        string tp = (targetPlatform ?? string.Empty).Trim().ToLowerInvariant();
        if (tp is "ios" or "macos" or "maccatalyst")
        {
            return true;
        }

        if (tp.Length != 0)
        {
            return false;
        }

        if (!isAppleHost)
        {
            return false;
        }

        string rid = (runtimeIdentifier ?? string.Empty).Trim();
        return rid.Length == 0 || rid.StartsWith("osx", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates and resolves permissions, deep links, and platform identifiers.
    /// </summary>
    public static RaviaResolvedConfig ValidateAndResolve(
        IReadOnlyList<RaviaPermissionSpec> declared,
        IReadOnlyList<RaviaRequiredPermissionSpec> required,
        IReadOnlyList<RaviaDeepLinkSpec> deepLinks,
        string? targetPlatform,
        string? runtimeIdentifier,
        bool isAppleHost,
        bool validateApplePermissions,
        string? applicationId,
        string? assemblyName,
        string? existingUserInfoPlistPath = null,
        ParsedUserInfoPlist? preParsedUserPlist = null)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(deepLinks);

        var diagnostics = new List<RaviaCngDiagnostic>();
        string tp = (targetPlatform ?? string.Empty).Trim().ToLowerInvariant();
        bool isAppleBuild = IsAppleBuild(tp, runtimeIdentifier, isAppleHost);

        ParsedUserInfoPlist userPlist = preParsedUserPlist ?? UserInfoPlistReader.ReadRootDict(existingUserInfoPlistPath);

        // 1. Resolve ApplicationId (Apple verbatim; Android normalized '-' -> '_' with Java keyword check).
        string appleBundleId = string.IsNullOrWhiteSpace(applicationId)
            ? RaviaPermissionCatalog.ResolveFallbackApplicationId(assemblyName)
            : applicationId.Trim();

        string androidPackageName;
        if (RaviaPermissionCatalog.TryNormalizeAndroidPackageName(appleBundleId, out string normalizedPkg, out string? pkgErr))
        {
            androidPackageName = normalizedPkg;
        }
        else
        {
            androidPackageName = RaviaPermissionCatalog.ResolveFallbackApplicationId(assemblyName);
            if (tp == "android")
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    pkgErr ?? $"Invalid Android package identifier '{appleBundleId}'."));
            }
        }

        // 2. Deduplicate declared permissions by canonical key (last declaration wins for UsageDescription).
        var declaredByKey = new Dictionary<string, RaviaPermissionSpec>(StringComparer.OrdinalIgnoreCase);
        var appleUsages = new Dictionary<string, string>(StringComparer.Ordinal);
        var appleBgModes = new HashSet<string>(StringComparer.Ordinal);
        var androidPerms = new Dictionary<string, AndroidPermissionEntry>(StringComparer.Ordinal);

        for (int i = 0; i < declared.Count; i++)
        {
            RaviaPermissionSpec item = declared[i];
            string rawName = (item.Name ?? string.Empty).Trim();
            if (rawName.Length == 0)
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    "RaviaPermission Include cannot be empty."));
                continue;
            }

            if (RaviaPermissionCatalog.TryGetStandard(rawName, out RaviaPermissionDefinition? def))
            {
                declaredByKey[def.Name] = item;
                ApplyStandardPermission(def, item.UsageDescription, appleUsages, appleBgModes, androidPerms);

                // Allow explicit custom overrides/additions on top of a standard permission too.
                ApplyCustomMetadata(item, diagnostics, appleUsages, appleBgModes, androidPerms);
            }
            else
            {
                bool hasCustom = !string.IsNullOrWhiteSpace(item.IosPlistKey) ||
                    !string.IsNullOrWhiteSpace(item.AndroidPermission) ||
                    !string.IsNullOrWhiteSpace(item.IosBackgroundMode);
                if (!hasCustom)
                {
                    diagnostics.Add(new RaviaCngDiagnostic(
                        "RAV062",
                        RaviaCngDiagnosticSeverity.Error,
                        $"Unknown RaviaPermission '{rawName}'. Use a standard catalog name (for example Camera, Microphone, Notifications) or specify IosPlistKey, AndroidPermission, or IosBackgroundMode metadata."));
                    continue;
                }

                declaredByKey[rawName] = item;
                ApplyCustomMetadata(item, diagnostics, appleUsages, appleBgModes, androidPerms);
            }
        }

        // 3. Deduplicate required permissions by canonical name (preserving first contributing source).
        var requiredByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < required.Count; i++)
        {
            RaviaRequiredPermissionSpec req = required[i];
            string rawName = (req.Name ?? string.Empty).Trim();
            if (rawName.Length == 0)
            {
                continue;
            }

            string canonical = RaviaPermissionCatalog.TryGetStandard(rawName, out RaviaPermissionDefinition? stdDef)
                ? stdDef.Name
                : rawName;
            string source = string.IsNullOrWhiteSpace(req.Source) ? "a referenced plugin" : req.Source.Trim();
            if (!requiredByKey.ContainsKey(canonical))
            {
                requiredByKey[canonical] = source;
            }
        }

        // 4. Contribute non-TCC Android permissions & Apple background modes from required permissions,
        //    and validate TCC UsageDescriptions on Apple builds (RAV060).
        var reportedRav060Keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in requiredByKey)
        {
            string permName = kv.Key;
            string source = kv.Value;
            if (!RaviaPermissionCatalog.TryGetStandard(permName, out RaviaPermissionDefinition? def))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"Unknown RaviaRequiredPermission '{permName}' contributed by {source}."));
                continue;
            }

            AddAndroidPermissions(def.AndroidPermissions, androidPerms);
            if (!string.IsNullOrWhiteSpace(def.AppleBackgroundMode))
            {
                appleBgModes.Add(def.AppleBackgroundMode);
            }

            if (isAppleBuild && validateApplePermissions && def.RequiresAppleUsageDescription)
            {
                ValidateAppleUsageKeys(
                    def.Name,
                    source,
                    def.ApplePlistKeys,
                    appleUsages,
                    userPlist,
                    reportedRav060Keys,
                    diagnostics);
            }
        }

        // Also validate declared TCC permissions that omitted UsageDescription (and don't define it in user Info.plist).
        if (isAppleBuild && validateApplePermissions)
        {
            foreach (KeyValuePair<string, RaviaPermissionSpec> kv in declaredByKey)
            {
                RaviaPermissionSpec spec = kv.Value;
                if (RaviaPermissionCatalog.TryGetStandard(kv.Key, out RaviaPermissionDefinition? def) &&
                    def.RequiresAppleUsageDescription)
                {
                    ValidateAppleUsageKeys(
                        def.Name,
                        source: null,
                        def.ApplePlistKeys,
                        appleUsages,
                        userPlist,
                        reportedRav060Keys,
                        diagnostics);
                }
                else if (!string.IsNullOrWhiteSpace(spec.IosPlistKey) &&
                         RaviaPermissionCatalog.IsValidApplePlistKey(spec.IosPlistKey))
                {
                    ValidateAppleUsageKeys(
                        spec.Name.Trim(),
                        source: null,
                        [spec.IosPlistKey.Trim()],
                        appleUsages,
                        userPlist,
                        reportedRav060Keys,
                        diagnostics);
                }
            }
        }

        // 5. Validate and resolve <RaviaDeepLink> items.
        var validDeepLinks = new List<RaviaDeepLinkSpec>(deepLinks.Count);
        var customSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var associatedDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < deepLinks.Count; i++)
        {
            RaviaDeepLinkSpec dl = deepLinks[i];
            string scheme = dl.EffectiveScheme;
            if (!RaviaPermissionCatalog.IsValidUrlScheme(scheme))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaDeepLink '{dl.Identity}' has invalid URI scheme '{scheme}'. Schemes must start with an ASCII letter and contain only letters, digits, '+', '-', or '.'."));
                continue;
            }

            string? host = string.IsNullOrWhiteSpace(dl.Host) ? null : dl.Host.Trim();
            if (host is not null && !RaviaPermissionCatalog.IsValidHost(host))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaDeepLink '{dl.Identity}' has invalid host '{host}'."));
                continue;
            }

            if (dl.IsHttpLink && host is null)
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaDeepLink '{dl.Identity}' with scheme '{scheme}' requires a non-empty Host attribute (for example Host=\"example.com\")."));
                continue;
            }

            string? pathPrefix = string.IsNullOrWhiteSpace(dl.PathPrefix) ? null : dl.PathPrefix.Trim();
            string? path = string.IsNullOrWhiteSpace(dl.Path) ? null : dl.Path.Trim();
            if (pathPrefix is not null && !pathPrefix.StartsWith('/'))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaDeepLink '{dl.Identity}' PathPrefix '{pathPrefix}' must start with '/'."));
                continue;
            }

            if (path is not null && !path.StartsWith('/'))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaDeepLink '{dl.Identity}' Path '{path}' must start with '/'."));
                continue;
            }

            var normalizedLink = new RaviaDeepLinkSpec(
                Identity: dl.Identity.Trim(),
                Scheme: scheme.ToLowerInvariant(),
                Host: host?.ToLowerInvariant(),
                PathPrefix: pathPrefix,
                Path: path,
                AutoVerify: dl.AutoVerify);
            validDeepLinks.Add(normalizedLink);

            if (normalizedLink.IsHttpLink)
            {
                if (normalizedLink.Host is not null)
                {
                    associatedDomains.Add("applinks:" + normalizedLink.Host);
                }
            }
            else
            {
                customSchemes.Add(normalizedLink.EffectiveScheme);
            }
        }

        List<string> sortedBgModes = appleBgModes.OrderBy(static s => s, StringComparer.Ordinal).ToList();
        List<string> sortedSchemes = customSchemes.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToList();
        List<string> sortedDomains = associatedDomains.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToList();
        List<AndroidPermissionEntry> sortedAndroidPerms = androidPerms.Values
            .OrderBy(static p => p.Name, StringComparer.Ordinal)
            .ToList();

        return new RaviaResolvedConfig(
            AppleBundleIdentifier: appleBundleId,
            AndroidPackageName: androidPackageName,
            AppleUsageDescriptions: appleUsages,
            AppleBackgroundModes: sortedBgModes,
            AppleCustomUrlSchemes: sortedSchemes,
            AppleAssociatedDomains: sortedDomains,
            AndroidPermissions: sortedAndroidPerms,
            DeepLinks: validDeepLinks,
            Diagnostics: diagnostics);
    }

    private static void ApplyStandardPermission(
        RaviaPermissionDefinition def,
        string? usageDescription,
        Dictionary<string, string> appleUsages,
        HashSet<string> appleBgModes,
        Dictionary<string, AndroidPermissionEntry> androidPerms)
    {
        AddAndroidPermissions(def.AndroidPermissions, androidPerms);
        if (!string.IsNullOrWhiteSpace(def.AppleBackgroundMode))
        {
            appleBgModes.Add(def.AppleBackgroundMode);
        }

        if (!string.IsNullOrWhiteSpace(usageDescription))
        {
            string trimmedUsage = usageDescription.Trim();
            for (int i = 0; i < def.ApplePlistKeys.Count; i++)
            {
                appleUsages[def.ApplePlistKeys[i]] = trimmedUsage;
            }
        }
    }

    private static void ApplyCustomMetadata(
        RaviaPermissionSpec item,
        List<RaviaCngDiagnostic> diagnostics,
        Dictionary<string, string> appleUsages,
        HashSet<string> appleBgModes,
        Dictionary<string, AndroidPermissionEntry> androidPerms)
    {
        if (!string.IsNullOrWhiteSpace(item.IosPlistKey))
        {
            string key = item.IosPlistKey.Trim();
            if (!RaviaPermissionCatalog.IsValidApplePlistKey(key))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAV062",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaPermission '{item.Name}' specifies invalid IosPlistKey '{key}'."));
            }
            else if (!string.IsNullOrWhiteSpace(item.UsageDescription))
            {
                appleUsages[key] = item.UsageDescription.Trim();
            }
        }

        if (!string.IsNullOrWhiteSpace(item.AndroidPermission))
        {
            string[] perms = item.AndroidPermission.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < perms.Length; i++)
            {
                string p = perms[i];
                if (!RaviaPermissionCatalog.IsValidAndroidPermission(p))
                {
                    diagnostics.Add(new RaviaCngDiagnostic(
                        "RAV062",
                        RaviaCngDiagnosticSeverity.Error,
                        $"RaviaPermission '{item.Name}' specifies invalid AndroidPermission '{p}'."));
                }
                else
                {
                    MergeAndroidPermission(new AndroidPermissionEntry(p, item.AndroidMaxSdkVersion), androidPerms);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(item.IosBackgroundMode))
        {
            string[] modes = item.IosBackgroundMode.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < modes.Length; i++)
            {
                appleBgModes.Add(modes[i]);
            }
        }
    }

    private static void AddAndroidPermissions(
        IReadOnlyList<AndroidPermissionEntry> entries,
        Dictionary<string, AndroidPermissionEntry> target)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            MergeAndroidPermission(entries[i], target);
        }
    }

    private static void MergeAndroidPermission(
        AndroidPermissionEntry entry,
        Dictionary<string, AndroidPermissionEntry> target)
    {
        if (!target.TryGetValue(entry.Name, out AndroidPermissionEntry? existing))
        {
            target[entry.Name] = entry;
            return;
        }

        // If either contributor requests unbounded SDK (null), drop the maxSdkVersion cap; otherwise take the higher cap.
        if (existing.MaxSdkVersion is null || entry.MaxSdkVersion is null)
        {
            target[entry.Name] = new AndroidPermissionEntry(entry.Name, MaxSdkVersion: null);
        }
        else if (entry.MaxSdkVersion.Value > existing.MaxSdkVersion.Value)
        {
            target[entry.Name] = entry;
        }
    }

    private static void ValidateAppleUsageKeys(
        string permissionName,
        string? source,
        IReadOnlyList<string> plistKeys,
        Dictionary<string, string> resolvedUsages,
        ParsedUserInfoPlist userPlist,
        HashSet<string> reportedKeys,
        List<RaviaCngDiagnostic> diagnostics)
    {
        for (int i = 0; i < plistKeys.Count; i++)
        {
            string key = plistKeys[i];
            bool hasResolved = resolvedUsages.TryGetValue(key, out string? usageVal) && !string.IsNullOrWhiteSpace(usageVal);
            bool hasUserPlist = userPlist.RootScalarKeys.TryGetValue(key, out string? plistVal) && !string.IsNullOrWhiteSpace(plistVal);

            if (hasResolved || hasUserPlist || !reportedKeys.Add(key))
            {
                continue;
            }

            string sourceSuffix = string.IsNullOrWhiteSpace(source) ? string.Empty : $" (required by {source})";
            diagnostics.Add(new RaviaCngDiagnostic(
                "RAV060",
                RaviaCngDiagnosticSeverity.Error,
                $"Permission '{permissionName}'{sourceSuffix} requires a non-empty UsageDescription for Apple Info.plist key '{key}'. Add <RaviaPermission Include=\"{permissionName}\" UsageDescription=\"Describe why your app uses {permissionName}\" /> to your .csproj, or define {key} in Platforms/iOS/Info.plist."));
        }
    }
}
