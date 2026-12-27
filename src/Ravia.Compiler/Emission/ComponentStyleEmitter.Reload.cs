using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class ComponentStyleEmitter
{
    /// <summary>
    /// Computes a deterministic 64-bit FNV-1a hash across all 7 sorted public stylesheet manifest shape
    /// surfaces: normalized system names, public <c>.class</c> names, <see cref="StyleManifestTable"/>
    /// targets &amp; published parts, emitted <c>RaviaStyleTargets</c>/<c>RaviaStyleParts</c> member sets,
    /// target-scoped public variants, public scopes, and per-system non-color <c>@theme</c> token names.
    /// Rule body and token value edits do not change this hash; shape edits require a full rebuild.
    /// </summary>
    private static ulong ComputeManifestShapeHash(
        List<EmittedSystemInfo> systems,
        StyleManifestTable manifestTable,
        ResolvedStylesheetCatalog catalog)
    {
        ulong hash = StyleIdentityHash.FnvOffsetBasis;

        // 1. Normalized system names & emitted member names.
        HashShapeField(ref hash, "systems");
        for (int i = 0; i < systems.Count; i++)
        {
            EmittedSystemInfo s = systems[i];
            HashShapeField(ref hash, s.IsImplicitDefault ? "default:implicit" : "sys:" + s.System.NormalizedName);
            HashShapeField(ref hash, s.MemberName);
            HashUInt64(ref hash, s.SystemIdHash);
        }

        // 2. Public .class names.
        HashShapeField(ref hash, "classes");
        for (int i = 0; i < catalog.PublicClassNames.Length; i++)
        {
            HashShapeField(ref hash, catalog.PublicClassNames[i]);
        }

        // 3. StyleManifestTable target keys & published parts.
        HashShapeField(ref hash, "manifest");
        for (int i = 0; i < manifestTable.AllTargets.Length; i++)
        {
            StyleManifestEntry entry = manifestTable.AllTargets[i];
            HashShapeField(ref hash, entry.TargetKey);
            HashShapeField(ref hash, entry.AssemblyName);
            for (int p = 0; p < entry.Parts.Length; p++)
            {
                HashShapeField(ref hash, "part:" + entry.Parts[p]);
            }
        }

        // 4. Emitted RaviaStyleTargets & RaviaStyleParts member sets.
        HashShapeField(ref hash, "selectors");
        CollectEmittedSelectorSets(
            manifestTable,
            catalog,
            out HashSet<string> primitiveTargetKeys,
            out Dictionary<string, (string Alias, string LocalName)> nonPrimitiveTargets,
            out HashSet<string> partNames);
        List<(string PropName, string TargetKey, ulong Hash)> emittedTargets =
            ComputeEmittedTargetMembers(primitiveTargetKeys, nonPrimitiveTargets);
        for (int i = 0; i < emittedTargets.Count; i++)
        {
            HashShapeField(ref hash, "t:" + emittedTargets[i].PropName + "=" + emittedTargets[i].TargetKey);
            HashUInt64(ref hash, emittedTargets[i].Hash);
        }

        List<(string PropName, string PartName, ulong Hash)> emittedParts = ComputeEmittedPartMembers(partNames);
        for (int i = 0; i < emittedParts.Count; i++)
        {
            HashShapeField(ref hash, "p:" + emittedParts[i].PropName + "=" + emittedParts[i].PartName);
            HashUInt64(ref hash, emittedParts[i].Hash);
        }

        // 5. Target-scoped public variants (and public variant names).
        HashShapeField(ref hash, "variants");
        for (int i = 0; i < catalog.PublicVariantNames.Length; i++)
        {
            HashShapeField(ref hash, "v:" + catalog.PublicVariantNames[i]);
        }

        var targetVariants = new HashSet<string>(StringComparer.Ordinal);
        for (int s = 0; s < catalog.Systems.Length; s++)
        {
            ResolvedStyleSystem sys = catalog.Systems[s];
            for (int r = 0; r < sys.Rules.Length; r++)
            {
                ResolvedStyleRule rule = sys.Rules[r];
                if (!string.IsNullOrEmpty(rule.VariantName))
                {
                    targetVariants.Add(rule.TargetName + "." + rule.VariantName);
                }
            }
        }

        var sortedTargetVariants = new List<string>(targetVariants);
        sortedTargetVariants.Sort(StringComparer.Ordinal);
        for (int i = 0; i < sortedTargetVariants.Count; i++)
        {
            HashShapeField(ref hash, "tv:" + sortedTargetVariants[i]);
        }

        // 6. Public scopes & declared scopes across systems.
        HashShapeField(ref hash, "scopes");
        for (int i = 0; i < catalog.PublicScopeNames.Length; i++)
        {
            HashShapeField(ref hash, "sc:" + catalog.PublicScopeNames[i]);
        }

        var allDeclaredScopes = new HashSet<string>(StringComparer.Ordinal);
        for (int s = 0; s < catalog.Systems.Length; s++)
        {
            ResolvedStyleSystem sys = catalog.Systems[s];
            for (int i = 0; i < sys.DeclaredScopes.Length; i++)
            {
                if (!string.IsNullOrEmpty(sys.DeclaredScopes[i]))
                {
                    allDeclaredScopes.Add(sys.DeclaredScopes[i]);
                }
            }
        }

        var sortedScopes = new List<string>(allDeclaredScopes);
        sortedScopes.Sort(StringComparer.Ordinal);
        for (int i = 0; i < sortedScopes.Count; i++)
        {
            HashShapeField(ref hash, "dsc:" + sortedScopes[i]);
        }

        // 7. Per-system non-color @theme token names (names & kinds only; value edits stay hot-reloadable).
        HashShapeField(ref hash, "tokens");
        for (int i = 0; i < systems.Count; i++)
        {
            EmittedSystemInfo s = systems[i];
            HashShapeField(ref hash, "sysTok:" + s.MemberName);
            EquatableArray<CustomThemeTokenEntry> tokens = s.IsImplicitDefault
                ? catalog.RootNonColorTokens
                : s.System.ResolvedTokens;
            var tokenNames = new List<string>(tokens.Length);
            for (int t = 0; t < tokens.Length; t++)
            {
                tokenNames.Add(((byte)tokens[t].Kind).ToString(CultureInfo.InvariantCulture) + ":" + tokens[t].TokenName);
            }

            tokenNames.Sort(StringComparer.Ordinal);
            for (int t = 0; t < tokenNames.Count; t++)
            {
                HashShapeField(ref hash, tokenNames[t]);
            }
        }

        return hash == 0UL ? 1UL : hash;
    }

    private static ulong ComputeRulePatchIdentityHash(ResolvedStyleRule rule, ResolvedStyleBucket bucket)
    {
        ulong hash = StyleIdentityHash.FnvOffsetBasis;
        HashUInt64(ref hash, rule.IdentityHash);
        HashUInt64(ref hash, rule.PartHash);
        HashUInt64(ref hash, rule.ScopeHash);
        HashUInt64(ref hash, rule.VariantHash);
        HashByte(ref hash, (byte)bucket.Condition);
        HashByte(ref hash, (byte)bucket.Breakpoint);
        return hash == 0UL ? 1UL : hash;
    }

    private static ulong ComputeClassPatchIdentityHash(ResolvedStyleRule cls, ResolvedStyleBucket bucket)
    {
        ulong hash = StyleIdentityHash.FnvOffsetBasis;
        HashUInt64(ref hash, cls.IdentityHash);
        HashByte(ref hash, (byte)bucket.Condition);
        HashByte(ref hash, (byte)bucket.Breakpoint);
        return hash == 0UL ? 1UL : hash;
    }

    private static string AllocateDeterministicPatchName(string prefix, ulong hash, HashSet<string> usedNames)
    {
        string baseName = prefix + hash.ToString("X16", CultureInfo.InvariantCulture);
        string unique = baseName;
        int suffix = 2;
        while (!usedNames.Add(unique))
        {
            unique = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }

        return unique;
    }

    private static void EmitReloadHeaderMembers(StringBuilder sb, ulong manifestShapeHash, List<EmittedSystemInfo> systems)
    {
        string hexHash = "0x" + manifestShapeHash.ToString("X16", CultureInfo.InvariantCulture) + "UL";

        sb.AppendLine("    private sealed class __Generation");
        sb.AppendLine("    {");
        sb.AppendLine("        public readonly uint Version;");
        for (int i = 0; i < systems.Count; i++)
        {
            sb.Append("        public readonly global::Ravia.ImmutableStyleProvider F")
                .Append(i.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
        }

        sb.AppendLine();
        sb.Append("        public __Generation(uint version");
        for (int i = 0; i < systems.Count; i++)
        {
            sb.Append(", global::Ravia.ImmutableStyleProvider f").Append(i.ToString(CultureInfo.InvariantCulture));
        }

        sb.AppendLine(")");
        sb.AppendLine("        {");
        sb.AppendLine("            Version = version;");
        for (int i = 0; i < systems.Count; i++)
        {
            string idx = i.ToString(CultureInfo.InvariantCulture);
            sb.Append("            F").Append(idx).Append(" = f").Append(idx).AppendLine(";");
        }

        sb.AppendLine("        }");
        sb.AppendLine();
        sb.Append("        public global::Ravia.ImmutableStyleProvider[] CopyAll() => new global::Ravia.ImmutableStyleProvider[] { ");
        for (int i = 0; i < systems.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append('F').Append(i.ToString(CultureInfo.InvariantCulture));
        }

        sb.AppendLine(" };");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.AppendLine("    /// <summary>64-bit hash of the public stylesheet manifest shape (systems, classes, targets, parts, variants, scopes, and non-color token names).</summary>");
        sb.Append("    public const ulong ManifestShapeHash = ").Append(hexHash).AppendLine(";");
        sb.AppendLine();
        sb.AppendLine("    private static readonly global::System.Threading.Lock s_reloadLock = new();");
        sb.AppendLine("    private static readonly ulong s_reloadOriginId = global::Ravia.RaviaStyleReloadRegistry.AllocateOriginId();");
        sb.AppendLine("    private static readonly ulong s_initialManifestShapeHash = __ComputeManifestShapeHash();");
        sb.AppendLine("    private static __Generation? s_generation;");
        sb.AppendLine("    private static uint s_lastCommittedVersion = 1u;");
        sb.AppendLine("    private static string? s_lastReloadError;");
        sb.AppendLine("    private static int s_lastReloadFailureKind;");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>Monotonic active provider version committed by startup or Debug Hot Reload (lock-free, 0 B GC).</summary>");
        sb.AppendLine("    public static uint CurrentVersion => global::System.Threading.Volatile.Read(ref s_generation)?.Version ?? global::System.Threading.Volatile.Read(ref s_lastCommittedVersion);");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>Error message from the most recent failed reload attempt, or <see langword=\"null\"/> if the last attempt succeeded.</summary>");
        sb.AppendLine("    public static string? LastReloadError => global::System.Threading.Volatile.Read(ref s_lastReloadError);");
        sb.AppendLine();
        sb.AppendLine("    /// <summary>Structured failure category from the most recent reload attempt (lock-free, 0 B GC).</summary>");
        sb.AppendLine("    public static global::Ravia.StyleReloadFailureKind LastReloadFailureKind => (global::Ravia.StyleReloadFailureKind)global::System.Threading.Volatile.Read(ref s_lastReloadFailureKind);");
        sb.AppendLine();
        sb.Append("    private static ulong __ComputeManifestShapeHash() => ").Append(hexHash).AppendLine(";");
        sb.AppendLine();
    }

    private static void EmitReloadMethods(StringBuilder sb, List<EmittedSystemInfo> systems, bool hasStyleTokens)
    {
        string tokensRootExpr = hasStyleTokens ? "typeof(RaviaStyleTokens)" : "null";

        sb.AppendLine("    private static __Generation __GetOrInitGeneration() =>");
        sb.AppendLine("        global::System.Threading.Volatile.Read(ref s_generation) ?? __InitGeneration();");
        sb.AppendLine();
        sb.AppendLine("    private static __Generation __InitGeneration()");
        sb.AppendLine("    {");
        sb.AppendLine("        lock (s_reloadLock)");
        sb.AppendLine("        {");
        sb.AppendLine("            __Generation? existing = global::System.Threading.Volatile.Read(ref s_generation);");
        sb.AppendLine("            if (existing is not null) return existing;");
        sb.AppendLine("            uint version = global::System.Threading.Volatile.Read(ref s_lastCommittedVersion);");
        sb.Append("            var created = new __Generation(version");
        for (int i = 0; i < systems.Count; i++)
        {
            sb.Append(", Create").Append(systems[i].MemberName).Append("(version, false)");
        }

        sb.AppendLine(");");
        sb.AppendLine("            global::System.Threading.Volatile.Write(ref s_generation, created);");
        sb.AppendLine("            return created;");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// Atomically validates and rebuilds all generated <see cref=\"global::Ravia.ImmutableStyleProvider\"/> instances");
        sb.AppendLine("    /// at the next monotonic version, committing and publishing <see cref=\"global::Ravia.RaviaStyleReloadRegistry.ProvidersReloaded\"/>");
        sb.AppendLine("    /// only when shape checks and full provider construction succeed. On failure, last-good providers remain active.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    public static bool TryReload(");
        sb.AppendLine("        out uint activeVersion,");
        sb.AppendLine("        out string? error,");
        sb.AppendLine("        global::System.Func<uint, global::Ravia.ImmutableStyleProvider[]>? candidateFactory = null,");
        sb.AppendLine("        ulong? candidateShapeHash = null) =>");
        sb.AppendLine("        __TryReloadCore(out activeVersion, out error, candidateFactory, candidateShapeHash, publishImmediately: true);");
        sb.AppendLine();

        sb.AppendLine("    private static bool __TryReloadCore(");
        sb.AppendLine("        out uint activeVersion,");
        sb.AppendLine("        out string? error,");
        sb.AppendLine("        global::System.Func<uint, global::Ravia.ImmutableStyleProvider[]>? candidateFactory,");
        sb.AppendLine("        ulong? candidateShapeHash,");
        sb.AppendLine("        bool publishImmediately)");
        sb.AppendLine("    {");
        sb.AppendLine("        global::Ravia.StyleReloadSnapshot committedSnapshot = default;");
        sb.AppendLine("        lock (s_reloadLock)");
        sb.AppendLine("        {");
        sb.Append("            global::Ravia.RaviaStyleReloadRegistry.RegisterTrackedProviderType(typeof(RaviaStyleProviders), ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("            _ = __GetOrInitGeneration();");
        sb.AppendLine("            uint retainedVersion = global::System.Threading.Volatile.Read(ref s_lastCommittedVersion);");
        sb.AppendLine("            ulong effectiveShape = candidateShapeHash ?? __ComputeManifestShapeHash();");
        sb.AppendLine("            if (effectiveShape != s_initialManifestShapeHash)");
        sb.AppendLine("            {");
        sb.AppendLine("                const string shapeErr = \"Stylesheet manifest shape changed (rebuild required).\";");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadError, shapeErr);");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadFailureKind, (int)global::Ravia.StyleReloadFailureKind.ManifestShapeChanged);");
        sb.AppendLine("                if (publishImmediately)");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordFailedReload(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.ManifestShapeChanged, shapeErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine("                else");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordClearCacheFailure(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.ManifestShapeChanged, shapeErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine();
        sb.AppendLine("                activeVersion = retainedVersion;");
        sb.AppendLine("                error = shapeErr;");
        sb.AppendLine("                return false;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            uint nextVersion = unchecked(retainedVersion + 1u);");
        sb.AppendLine("            if (nextVersion == 0u) nextVersion = 1u;");
        sb.AppendLine();
        sb.AppendLine("            global::Ravia.ImmutableStyleProvider[]? built;");
        sb.AppendLine("            try");
        sb.AppendLine("            {");
        sb.AppendLine("                built = candidateFactory is not null ? candidateFactory(nextVersion) : CreateAll(nextVersion, isRtl: false);");
        sb.AppendLine("            }");
        sb.AppendLine("            catch (global::System.Exception ex)");
        sb.AppendLine("            {");
        sb.AppendLine("                string buildErr = \"Stylesheet reload build failed: \" + ex.Message;");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadError, buildErr);");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadFailureKind, (int)global::Ravia.StyleReloadFailureKind.BuildFailed);");
        sb.AppendLine("                if (publishImmediately)");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordFailedReload(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.BuildFailed, buildErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine("                else");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordClearCacheFailure(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.BuildFailed, buildErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine();
        sb.AppendLine("                activeVersion = retainedVersion;");
        sb.AppendLine("                error = buildErr;");
        sb.AppendLine("                return false;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            string? valErr;");
        sb.AppendLine("            bool valid = global::Ravia.RaviaStyleReloadRegistry.TryValidateProviderSet(built, DesignSystems.AllIds, out valErr);");
        sb.AppendLine("            if (valid && built is not null)");
        sb.AppendLine("            {");
        sb.AppendLine("                for (int i = 0; i < built.Length; i++)");
        sb.AppendLine("                {");
        sb.AppendLine("                    if (built[i].Version != nextVersion)");
        sb.AppendLine("                    {");
        sb.AppendLine("                        valid = false;");
        sb.AppendLine("                        valErr = \"Reloaded provider version mismatch.\";");
        sb.AppendLine("                        break;");
        sb.AppendLine("                    }");
        sb.AppendLine("                }");
        sb.AppendLine();
        sb.AppendLine("                if (valid)");
        sb.AppendLine("                {");
        sb.AppendLine("                    valid = global::Ravia.RaviaStyleReloadRegistry.TryValidateAndClaimReloadProviders(built, s_reloadOriginId, expectedIsFixedRtl: false, out valErr);");
        sb.AppendLine("                }");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            if (!valid || built is null)");
        sb.AppendLine("            {");
        sb.AppendLine("                string effectiveValErr = valErr ?? \"Stylesheet reload validation failed.\";");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadError, effectiveValErr);");
        sb.AppendLine("                global::System.Threading.Volatile.Write(ref s_lastReloadFailureKind, (int)global::Ravia.StyleReloadFailureKind.ValidationFailed);");
        sb.AppendLine("                if (publishImmediately)");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordFailedReload(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.ValidationFailed, effectiveValErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine("                else");
        sb.AppendLine("                {");
        sb.Append("                    global::Ravia.RaviaStyleReloadRegistry.RecordClearCacheFailure(typeof(RaviaStyleProviders), retainedVersion, global::Ravia.StyleReloadFailureKind.ValidationFailed, effectiveValErr, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("                }");
        sb.AppendLine();
        sb.AppendLine("                activeVersion = retainedVersion;");
        sb.AppendLine("                error = effectiveValErr;");
        sb.AppendLine("                return false;");
        sb.AppendLine("            }");
        sb.AppendLine();
        for (int i = 0; i < systems.Count; i++)
        {
            sb.Append("            global::Ravia.ImmutableStyleProvider? f").Append(i.ToString(CultureInfo.InvariantCulture)).AppendLine(" = null;");
        }

        sb.AppendLine("            for (int i = 0; i < built.Length; i++)");
        sb.AppendLine("            {");
        sb.AppendLine("                global::Ravia.ImmutableStyleProvider p = built[i];");
        sb.AppendLine("                switch (p.Id.Value)");
        sb.AppendLine("                {");
        for (int i = 0; i < systems.Count; i++)
        {
            EmittedSystemInfo s = systems[i];
            sb.Append("                    case 0x").Append(s.SystemIdHash.ToString("X16", CultureInfo.InvariantCulture))
                .Append("UL: f").Append(i.ToString(CultureInfo.InvariantCulture)).AppendLine(" = p; break;");
        }

        sb.AppendLine("                }");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.Append("            var nextGen = new __Generation(nextVersion");
        for (int i = 0; i < systems.Count; i++)
        {
            sb.Append(", f").Append(i.ToString(CultureInfo.InvariantCulture)).Append('!');
        }

        sb.AppendLine(");");
        sb.AppendLine("            global::System.Threading.Volatile.Write(ref s_lastCommittedVersion, nextVersion);");
        sb.AppendLine("            global::System.Threading.Volatile.Write(ref s_generation, nextGen);");
        sb.AppendLine("            global::System.Threading.Volatile.Write(ref s_lastReloadError, null);");
        sb.AppendLine("            global::System.Threading.Volatile.Write(ref s_lastReloadFailureKind, (int)global::Ravia.StyleReloadFailureKind.None);");
        sb.AppendLine("            committedSnapshot = new global::Ravia.StyleReloadSnapshot(nextVersion, nextGen.CopyAll(), effectiveShape, s_reloadOriginId);");
        sb.AppendLine("            if (publishImmediately)");
        sb.AppendLine("            {");
        sb.Append("                global::Ravia.RaviaStyleReloadRegistry.RecordCommittedReload(typeof(RaviaStyleProviders), committedSnapshot, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("            }");
        sb.AppendLine("            else");
        sb.AppendLine("            {");
        sb.Append("                global::Ravia.RaviaStyleReloadRegistry.RecordClearCacheCommit(typeof(RaviaStyleProviders), committedSnapshot, ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            activeVersion = nextVersion;");
        sb.AppendLine("            error = null;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        if (publishImmediately)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::Ravia.RaviaStyleReloadRegistry.RaiseProvidersReloaded(committedSnapshot);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        return true;");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.AppendLine("#if DEBUG");
        sb.AppendLine("    internal static void ClearCache(global::System.Type[]? updatedTypes)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (!global::System.Reflection.Metadata.MetadataUpdater.IsSupported)");
        sb.AppendLine("        {");
        sb.AppendLine("            return;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        __ClearCacheCore(updatedTypes);");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    internal static void __ClearCacheCore(global::System.Type[]? updatedTypes)");
        sb.AppendLine("    {");
        sb.Append("        global::Ravia.RaviaStyleReloadRegistry.RegisterTrackedProviderType(typeof(RaviaStyleProviders), ").Append(tokensRootExpr).AppendLine(");");
        sb.AppendLine("        if (updatedTypes is not null && !__ContainsTrackedStyleType(updatedTypes))");
        sb.AppendLine("        {");
        sb.AppendLine("            return;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        _ = __TryReloadCore(out uint ignoredVersion, out string? ignoredError, candidateFactory: null, candidateShapeHash: null, publishImmediately: false);");
        sb.AppendLine("        _ = ignoredVersion;");
        sb.AppendLine("        _ = ignoredError;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    internal static bool __TryReloadForClearCache(");
        sb.AppendLine("        out uint activeVersion,");
        sb.AppendLine("        out string? error,");
        sb.AppendLine("        global::System.Func<uint, global::Ravia.ImmutableStyleProvider[]>? candidateFactory = null,");
        sb.AppendLine("        ulong? candidateShapeHash = null) =>");
        sb.AppendLine("        __TryReloadCore(out activeVersion, out error, candidateFactory, candidateShapeHash, publishImmediately: false);");
        sb.AppendLine();
        sb.AppendLine("    internal static void UpdateApplication(global::System.Type[]? updatedTypes)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (!global::System.Reflection.Metadata.MetadataUpdater.IsSupported)");
        sb.AppendLine("        {");
        sb.AppendLine("            return;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        __UpdateApplicationCore(updatedTypes);");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    internal static void __UpdateApplicationCore(global::System.Type[]? updatedTypes)");
        sb.AppendLine("    {");
        sb.AppendLine("        if (updatedTypes is not null && !__ContainsTrackedStyleType(updatedTypes))");
        sb.AppendLine("        {");
        sb.AppendLine("            return;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        _ = global::Ravia.RaviaStyleReloadRegistry.PublishPendingUpdate(typeof(RaviaStyleProviders));");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    private static bool __ContainsTrackedStyleType(global::System.Type[] updatedTypes)");
        sb.AppendLine("    {");
        sb.AppendLine("        global::System.Type self = typeof(RaviaStyleProviders);");
        if (hasStyleTokens)
        {
            sb.AppendLine("        global::System.Type tokensRoot = typeof(RaviaStyleTokens);");
        }

        sb.AppendLine("        for (int i = 0; i < updatedTypes.Length; i++)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::System.Type? t = updatedTypes[i];");
        sb.AppendLine("            if (t is null) continue;");
        sb.AppendLine("            if (t == self) return true;");
        if (hasStyleTokens)
        {
            sb.AppendLine("            global::System.Type root = t;");
            sb.AppendLine("            while (root.DeclaringType is not null) root = root.DeclaringType;");
            sb.AppendLine("            if (root == tokensRoot) return true;");
        }

        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        return false;");
        sb.AppendLine("    }");
        sb.AppendLine("#endif");
        sb.AppendLine();
    }

    private static void HashShapeField(ref ulong hash, string text)
    {
        HashByte(ref hash, 0x1F);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            HashByte(ref hash, (byte)(c & 0xFF));
            if (c > 0x7F)
            {
                HashByte(ref hash, (byte)(c >> 8));
            }
        }
    }

    private static void HashUInt64(ref ulong hash, ulong value)
    {
        for (int shift = 0; shift < 64; shift += 8)
        {
            HashByte(ref hash, (byte)((value >> shift) & 0xFFUL));
        }
    }

    private static void HashByte(ref ulong hash, byte b)
    {
        hash ^= b;
        hash *= StyleIdentityHash.FnvPrime;
    }
}
