using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class ComponentStyleEmitter
{
    public const string SelectorsHintName = "RaviaStyleSelectors.g.cs";

    /// <summary>
    /// Emits <c>RaviaStyleSelectors.g.cs</c> containing typed zero-GC selector classes
    /// (<c>RaviaStyleTargets</c>, <c>RaviaStyleParts</c>, <c>RaviaStyleVariants</c>, <c>RaviaStyleScopes</c>).
    /// Returns <c>null</c> when diagnostics are present (T3), when neither local targets nor stylesheets
    /// exist (zero-style fast path), or when all four selector classes would be empty.
    /// </summary>
    public static string? EmitSelectors(
        string? rootNamespace,
        StyleManifestTable manifestTable,
        ResolvedStylesheetCatalog catalog,
        bool hasManifestErrors,
        bool internalVisibility = false)
    {
        if (hasManifestErrors || !catalog.Diagnostics.IsEmpty)
        {
            return null;
        }

        bool hasLocalTargets = false;
        for (int i = 0; i < manifestTable.AllTargets.Length; i++)
        {
            if (manifestTable.AllTargets[i].IsCurrentAssembly)
            {
                hasLocalTargets = true;
                break;
            }
        }

        if (!hasLocalTargets && catalog.Systems.IsEmpty)
        {
            return null;
        }

        // Collect built-in primitives referenced in stylesheets, non-primitive targets (local + styled), and parts.
        var primitiveTargetKeys = new HashSet<string>(StringComparer.Ordinal);
        var nonPrimitiveTargets = new Dictionary<string, (string Alias, string LocalName)>(StringComparer.Ordinal);
        var partNames = new HashSet<string>(StringComparer.Ordinal);

        var manifestByKey = new Dictionary<string, StyleManifestEntry>(StringComparer.Ordinal);
        for (int i = 0; i < manifestTable.AllTargets.Length; i++)
        {
            StyleManifestEntry entry = manifestTable.AllTargets[i];
            if (!manifestByKey.ContainsKey(entry.TargetKey) || entry.IsCurrentAssembly)
            {
                manifestByKey[entry.TargetKey] = entry;
            }

            if (entry.IsCurrentAssembly)
            {
                nonPrimitiveTargets[entry.TargetKey] = (entry.LibraryAlias, entry.LocalTargetName);
                for (int p = 0; p < entry.Parts.Length; p++)
                {
                    if (!string.IsNullOrEmpty(entry.Parts[p]))
                    {
                        partNames.Add(entry.Parts[p]);
                    }
                }
            }
        }

        for (int s = 0; s < catalog.Systems.Length; s++)
        {
            ResolvedStyleSystem sys = catalog.Systems[s];
            for (int r = 0; r < sys.Rules.Length; r++)
            {
                ResolvedStyleRule rule = sys.Rules[r];
                if (rule.TargetName.StartsWith("ravia/", StringComparison.Ordinal))
                {
                    primitiveTargetKeys.Add(rule.TargetName);
                }
                else if (rule.LibraryAlias is null && !string.IsNullOrEmpty(rule.LocalTargetName))
                {
                    primitiveTargetKeys.Add("ravia/" + rule.LocalTargetName);
                }
                else if (!string.IsNullOrEmpty(rule.TargetName))
                {
                    if (manifestByKey.TryGetValue(rule.TargetName, out StyleManifestEntry me))
                    {
                        nonPrimitiveTargets[me.TargetKey] = (me.LibraryAlias, me.LocalTargetName);
                        for (int p = 0; p < me.Parts.Length; p++)
                        {
                            if (!string.IsNullOrEmpty(me.Parts[p]))
                            {
                                partNames.Add(me.Parts[p]);
                            }
                        }
                    }
                    else
                    {
                        int slash = rule.TargetName.IndexOf('/');
                        if (slash > 0 && slash < rule.TargetName.Length - 1)
                        {
                            nonPrimitiveTargets[rule.TargetName] = (
                                rule.TargetName.Substring(0, slash),
                                rule.TargetName.Substring(slash + 1));
                        }
                    }
                }

                if (!string.IsNullOrEmpty(rule.PartName))
                {
                    partNames.Add(rule.PartName!);
                }
            }
        }

        bool hasTargets = primitiveTargetKeys.Count > 0 || nonPrimitiveTargets.Count > 0;
        bool hasParts = partNames.Count > 0;
        bool hasVariants = !catalog.PublicVariantNames.IsEmpty;
        bool hasScopes = !catalog.PublicScopeNames.IsEmpty;

        if (!hasTargets && !hasParts && !hasVariants && !hasScopes)
        {
            return null;
        }

        string ns = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        var sb = new StringBuilder(2048);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.Append("namespace ").Append(ns).AppendLine(";");
        sb.AppendLine();

        string visibility = internalVisibility ? "internal" : "public";
        if (hasTargets)
        {
            EmitTargetsClass(sb, primitiveTargetKeys, nonPrimitiveTargets, visibility);
        }

        if (hasParts)
        {
            EmitPartsClass(sb, partNames, visibility);
        }

        if (hasVariants)
        {
            EmitVariantsClass(sb, catalog.PublicVariantNames, visibility);
        }

        if (hasScopes)
        {
            EmitScopesClass(sb, catalog.PublicScopeNames, visibility);
        }

        return sb.ToString();
    }

    private static HashSet<string> CreateReservedMemberSet(string className) => new(StringComparer.Ordinal)
    {
        className,
        "Equals",
        "ReferenceEquals",
        "GetHashCode",
        "GetType",
        "ToString",
    };

    private static void EmitTargetsClass(
        StringBuilder sb,
        HashSet<string> primitiveTargetKeys,
        Dictionary<string, (string Alias, string LocalName)> nonPrimitiveTargets,
        string visibility)
    {
        var usedNames = CreateReservedMemberSet("RaviaStyleTargets");

        var sortedPrims = new List<string>(primitiveTargetKeys);
        sortedPrims.Sort(StringComparer.Ordinal);

        var sortedNonPrims = new List<(string Key, string Alias, string LocalName, string PascalLocal)>(nonPrimitiveTargets.Count);
        var pascalLocalCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, (string Alias, string LocalName)> kv in nonPrimitiveTargets)
        {
            string pascalLocal = ToPascalCandidate(kv.Value.LocalName, "Target");
            sortedNonPrims.Add((kv.Key, kv.Value.Alias, kv.Value.LocalName, pascalLocal));
            pascalLocalCounts[pascalLocal] = pascalLocalCounts.TryGetValue(pascalLocal, out int c) ? c + 1 : 1;
        }

        sortedNonPrims.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Key, b.Key));

        var emittedMembers = new List<(string PropName, string TargetKey, ulong Hash)>(sortedPrims.Count + sortedNonPrims.Count);

        // Pass 1: Built-in primitives (sorted ordinally by canonical key).
        for (int i = 0; i < sortedPrims.Count; i++)
        {
            string key = sortedPrims[i];
            string primName = key.Substring("ravia/".Length);
            string propName = ToUniquePascalIdentifier(primName, "Target", usedNames);
            ulong hash = StyleIdentityHash.ForPrimitiveTarget(primName);
            emittedMembers.Add((propName, key, hash));
        }

        // Pass 2: Non-primitive targets whose PascalCase LocalTargetName is unique among included non-primitives
        // and does not collide with any built-in primitive name or reserved member (sorted ordinally by TargetKey).
        var pass3 = new List<(string Key, string Alias, string LocalName)>();
        for (int i = 0; i < sortedNonPrims.Count; i++)
        {
            (string key, string alias, string localName, string pascalLocal) = sortedNonPrims[i];
            bool uniquePascalLocal = pascalLocalCounts[pascalLocal] == 1;
            bool collidesPrimitive = StyleManifestTable.TryResolveBuiltInPrimitive(localName, out _) ||
                                     StyleManifestTable.TryResolveBuiltInPrimitive(pascalLocal, out _);
            if (uniquePascalLocal && !collidesPrimitive && !usedNames.Contains(pascalLocal))
            {
                string propName = ToUniquePascalIdentifier(localName, "Target", usedNames);
                ulong hash = StyleIdentityHash.ForQualifiedTarget(key);
                emittedMembers.Add((propName, key, hash));
            }
            else
            {
                pass3.Add((key, alias, localName));
            }
        }

        // Pass 3: Remaining colliding or qualified non-primitive targets as <Alias><LocalName> (sorted ordinally by TargetKey).
        for (int i = 0; i < pass3.Count; i++)
        {
            (string key, string alias, string localName) = pass3[i];
            string propName = ToUniquePascalIdentifier(alias + "/" + localName, "Target", usedNames);
            ulong hash = StyleIdentityHash.ForQualifiedTarget(key);
            emittedMembers.Add((propName, key, hash));
        }

        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time generated <see cref=\"global::Ravia.StyleTargetId\"/> selectors for local and styled targets.");
        sb.AppendLine("/// </summary>");
        sb.Append(visibility).AppendLine(" static partial class RaviaStyleTargets");
        sb.AppendLine("{");
        for (int i = 0; i < emittedMembers.Count; i++)
        {
            (string propName, string targetKey, ulong hash) = emittedMembers[i];
            sb.Append("    /// <summary>Style target <c>").Append(EscapeXml(targetKey)).AppendLine("</c>.</summary>");
            sb.Append("    public static global::Ravia.StyleTargetId ").Append(propName)
                .Append(" => new global::Ravia.StyleTargetId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .AppendLine("UL);");
            if (i + 1 < emittedMembers.Count)
            {
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitPartsClass(StringBuilder sb, HashSet<string> partNames, string visibility)
    {
        var usedNames = CreateReservedMemberSet("RaviaStyleParts");
        var sorted = new List<string>(partNames);
        sorted.Sort(StringComparer.Ordinal);

        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time generated <see cref=\"global::Ravia.StylePartId\"/> selectors for declared component parts.");
        sb.AppendLine("/// </summary>");
        sb.Append(visibility).AppendLine(" static partial class RaviaStyleParts");
        sb.AppendLine("{");
        for (int i = 0; i < sorted.Count; i++)
        {
            string partName = sorted[i];
            string propName = ToUniquePascalIdentifier(partName, "Part", usedNames);
            ulong hash = StyleIdentityHash.ForPart(partName);
            sb.Append("    /// <summary>Declared component part <c>@part ").Append(EscapeXml(partName)).AppendLine("</c>.</summary>");
            sb.Append("    public static global::Ravia.StylePartId ").Append(propName)
                .Append(" => new global::Ravia.StylePartId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .AppendLine("UL);");
            if (i + 1 < sorted.Count)
            {
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitVariantsClass(StringBuilder sb, Parsing.EquatableArray<string> publicVariantNames, string visibility)
    {
        var usedNames = CreateReservedMemberSet("RaviaStyleVariants");

        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time generated <see cref=\"global::Ravia.StyleVariantId\"/> selectors for cross-system public variants.");
        sb.AppendLine("/// </summary>");
        sb.Append(visibility).AppendLine(" static partial class RaviaStyleVariants");
        sb.AppendLine("{");
        for (int i = 0; i < publicVariantNames.Length; i++)
        {
            string variantName = publicVariantNames[i];
            string propName = ToUniquePascalIdentifier(variantName, "Variant", usedNames);
            ulong hash = StyleIdentityHash.ForVariant(variantName);
            sb.Append("    /// <summary>Cross-system public variant <c>.").Append(EscapeXml(variantName)).AppendLine("</c>.</summary>");
            sb.Append("    public static global::Ravia.StyleVariantId ").Append(propName)
                .Append(" => new global::Ravia.StyleVariantId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .AppendLine("UL);");
            if (i + 1 < publicVariantNames.Length)
            {
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitScopesClass(StringBuilder sb, Parsing.EquatableArray<string> publicScopeNames, string visibility)
    {
        var usedNames = CreateReservedMemberSet("RaviaStyleScopes");

        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time generated <see cref=\"global::Ravia.StyleScopeId\"/> selectors for cross-system public scopes.");
        sb.AppendLine("/// </summary>");
        sb.Append(visibility).AppendLine(" static partial class RaviaStyleScopes");
        sb.AppendLine("{");
        for (int i = 0; i < publicScopeNames.Length; i++)
        {
            string scopeName = publicScopeNames[i];
            string propName = ToUniquePascalIdentifier(scopeName, "Scope", usedNames);
            ulong hash = StyleIdentityHash.ForScope(scopeName);
            sb.Append("    /// <summary>Cross-system public scope <c>@scope ").Append(EscapeXml(scopeName)).AppendLine("</c>.</summary>");
            sb.Append("    public static global::Ravia.StyleScopeId ").Append(propName)
                .Append(" => new global::Ravia.StyleScopeId(0x")
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .AppendLine("UL);");
            if (i + 1 < publicScopeNames.Length)
            {
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }
}
