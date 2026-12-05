using System.Text;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Assets;

internal readonly struct FontManifestEntry : IEquatable<FontManifestEntry>
{
    public readonly string Family;
    public readonly string LogicalName;

    public FontManifestEntry(string family, string logicalName)
    {
        Family = family;
        LogicalName = logicalName;
    }

    public bool Equals(FontManifestEntry other) =>
        string.Equals(Family, other.Family, StringComparison.Ordinal) &&
        string.Equals(LogicalName, other.LogicalName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FontManifestEntry other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (StringComparer.Ordinal.GetHashCode(Family) * 397) ^
                StringComparer.Ordinal.GetHashCode(LogicalName);
        }
    }
}

internal readonly struct FontManifestDiagnostic : IEquatable<FontManifestDiagnostic>
{
    public readonly string Subject;
    public readonly string Message;

    public FontManifestDiagnostic(string subject, string message)
    {
        Subject = subject;
        Message = message;
    }

    public bool Equals(FontManifestDiagnostic other) =>
        string.Equals(Subject, other.Subject, StringComparison.Ordinal) &&
        string.Equals(Message, other.Message, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FontManifestDiagnostic other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (StringComparer.Ordinal.GetHashCode(Subject) * 397) ^
                StringComparer.Ordinal.GetHashCode(Message);
        }
    }
}

internal readonly struct ParsedFontManifest : IEquatable<ParsedFontManifest>
{
    public static ParsedFontManifest Empty => default;

    public readonly EquatableArray<FontManifestEntry> Entries;
    public readonly EquatableArray<FontManifestDiagnostic> Diagnostics;

    public ParsedFontManifest(
        EquatableArray<FontManifestEntry> entries,
        EquatableArray<FontManifestDiagnostic> diagnostics)
    {
        Entries = entries;
        Diagnostics = diagnostics;
    }

    public bool Equals(ParsedFontManifest other) =>
        Entries.Equals(other.Entries) && Diagnostics.Equals(other.Diagnostics);

    public override bool Equals(object? obj) => obj is ParsedFontManifest other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (Entries.GetHashCode() * 397) ^ Diagnostics.GetHashCode();
        }
    }
}

internal readonly struct FontPackageEntry : IEquatable<FontPackageEntry>
{
    public readonly string PackageId;
    public readonly string AnchorTypeName;
    public readonly bool IsCurrentProject;
    public readonly EquatableArray<FontManifestEntry> Fonts;

    public FontPackageEntry(
        string packageId,
        string anchorTypeName,
        bool isCurrentProject,
        EquatableArray<FontManifestEntry> fonts)
    {
        PackageId = packageId;
        AnchorTypeName = anchorTypeName;
        IsCurrentProject = isCurrentProject;
        Fonts = fonts;
    }

    public bool Equals(FontPackageEntry other) =>
        string.Equals(PackageId, other.PackageId, StringComparison.Ordinal) &&
        string.Equals(AnchorTypeName, other.AnchorTypeName, StringComparison.Ordinal) &&
        IsCurrentProject == other.IsCurrentProject &&
        Fonts.Equals(other.Fonts);

    public override bool Equals(object? obj) => obj is FontPackageEntry other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PackageId);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(AnchorTypeName);
            h = (h * 397) ^ (IsCurrentProject ? 1 : 0);
            h = (h * 397) ^ Fonts.GetHashCode();
            return h;
        }
    }
}

internal readonly struct FontPackageTable : IEquatable<FontPackageTable>
{
    public static FontPackageTable Empty => default;

    public readonly EquatableArray<FontPackageEntry> Packages;

    public FontPackageTable(EquatableArray<FontPackageEntry> packages)
    {
        Packages = packages;
    }

    public bool IsEmpty => Packages.IsEmpty;

    public static ParsedFontManifest ParseManifest(string? rawManifest)
    {
        if (string.IsNullOrWhiteSpace(rawManifest))
        {
            return ParsedFontManifest.Empty;
        }

        string[] items = rawManifest!.Split('|');
        var entries = new List<FontManifestEntry>(items.Length);
        var diagnostics = new List<FontManifestDiagnostic>();
        var seenPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < items.Length; i++)
        {
            string item = items[i].Trim();
            if (item.Length == 0)
            {
                continue;
            }

            int eq = item.IndexOf('=');
            if (eq < 0)
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    item,
                    "malformed <RaviaFont> manifest entry (expected Family and Include path)."));
                continue;
            }

            string family = item.Substring(0, eq).Trim().Replace('_', ' ');
            string rawPath = item.Substring(eq + 1).Trim();
            string logicalName = RazorCodeEmitter.NormalizeAssetPath(rawPath);

            if (logicalName.Length == 0)
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    item,
                    "missing font file path in <RaviaFont Include=\"...\" />."));
                continue;
            }

            if (family.Length == 0)
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    logicalName,
                    "missing required Family=\"...\" metadata on <RaviaFont>."));
                continue;
            }

            if (family.IndexOf('|') >= 0 || family.IndexOf('=') >= 0)
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    family,
                    "font Family metadata cannot contain '|' or '=' characters."));
                continue;
            }

            if (!HasSupportedFontExtension(logicalName))
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    logicalName,
                    "unsupported font file extension (expected .ttf, .otf, or .ttc)."));
                continue;
            }

            string dedupKey = family + "|" + logicalName;
            if (!seenPairs.Add(dedupKey))
            {
                diagnostics.Add(new FontManifestDiagnostic(
                    logicalName,
                    $"duplicate <RaviaFont> entry for family '{family}'."));
                continue;
            }

            entries.Add(new FontManifestEntry(family, logicalName));
        }

        entries.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Family, b.Family);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.LogicalName, b.LogicalName);
        });

        return new ParsedFontManifest(
            EquatableArray<FontManifestEntry>.FromList(entries),
            EquatableArray<FontManifestDiagnostic>.FromList(diagnostics));
    }

    public static FontPackageTable Build(
        Compilation compilation,
        string? currentPackageId,
        EquatableArray<FontManifestEntry> localFonts,
        CancellationToken ct)
    {
        var packages = new List<FontPackageEntry>(4);
        var seenPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string effectiveCurrentPkg = !string.IsNullOrWhiteSpace(currentPackageId)
            ? currentPackageId!.Trim()
            : (compilation.AssemblyName ?? string.Empty);

        if (!localFonts.IsEmpty && effectiveCurrentPkg.Length > 0)
        {
            seenPackageIds.Add(effectiveCurrentPkg);
            string sanitized = RaviaAssetPackageEmitter.SanitizeIdentifier(effectiveCurrentPkg);
            string anchorName = $"global::Ravia.GeneratedFonts.{sanitized}.__RaviaFontAnchor";
            packages.Add(new FontPackageEntry(
                effectiveCurrentPkg,
                anchorName,
                isCurrentProject: true,
                localFonts));
        }

        INamedTypeSymbol? attrSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaFontPackageAttribute");
        if (attrSymbol is not null)
        {
            foreach (IAssemblySymbol asm in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                ct.ThrowIfCancellationRequested();
                foreach (AttributeData attr in asm.GetAttributes())
                {
                    if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attrSymbol))
                    {
                        continue;
                    }

                    if (attr.ConstructorArguments.Length < 2)
                    {
                        continue;
                    }

                    string? pkgId = attr.ConstructorArguments[0].Value as string;
                    INamedTypeSymbol? anchorType = attr.ConstructorArguments[1].Value as INamedTypeSymbol;
                    if (string.IsNullOrWhiteSpace(pkgId) || anchorType is null)
                    {
                        continue;
                    }

                    string trimmedPkg = pkgId!.Trim();
                    if (!seenPackageIds.Add(trimmedPkg))
                    {
                        continue;
                    }

                    var fontList = new List<FontManifestEntry>();
                    if (attr.ConstructorArguments.Length >= 3)
                    {
                        TypedConstant entriesArg = attr.ConstructorArguments[2];
                        if (entriesArg.Kind == TypedConstantKind.Array && !entriesArg.Values.IsDefault)
                        {
                            for (int i = 0; i < entriesArg.Values.Length; i++)
                            {
                                if (entriesArg.Values[i].Value is string rawEntry)
                                {
                                    int sep = rawEntry.IndexOf('|');
                                    if (sep > 0 && sep + 1 < rawEntry.Length)
                                    {
                                        string fam = rawEntry.Substring(0, sep).Trim();
                                        string path = RazorCodeEmitter.NormalizeAssetPath(rawEntry.Substring(sep + 1));
                                        if (fam.Length > 0 && path.Length > 0)
                                        {
                                            fontList.Add(new FontManifestEntry(fam, path));
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (fontList.Count > 0)
                    {
                        string anchorFullName = anchorType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        packages.Add(new FontPackageEntry(
                            trimmedPkg,
                            anchorFullName,
                            isCurrentProject: false,
                            EquatableArray<FontManifestEntry>.FromList(fontList)));
                    }
                }
            }
        }

        packages.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PackageId, b.PackageId));
        return new FontPackageTable(EquatableArray<FontPackageEntry>.FromList(packages));
    }

    public bool Equals(FontPackageTable other) => Packages.Equals(other.Packages);
    public override bool Equals(object? obj) => obj is FontPackageTable other && Equals(other);
    public override int GetHashCode() => Packages.GetHashCode();

    private static bool HasSupportedFontExtension(string path) =>
        path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase);
}

internal static class RaviaFontPackageEmitter
{
    public const string PackageHintName = "RaviaFontPackage.g.cs";
    public const string BootstrapHintName = "RaviaFontBootstrap.g.cs";

    public static string? EmitPackageManifest(
        string? packageId,
        string? rootNamespace,
        EquatableArray<FontManifestEntry> localFonts)
    {
        if (localFonts.IsEmpty || string.IsNullOrWhiteSpace(packageId))
        {
            return null;
        }

        string trimmedPkg = packageId!.Trim();
        string sanitizedNsSegment = RaviaAssetPackageEmitter.SanitizeIdentifier(trimmedPkg);
        string anchorFullName = $"global::Ravia.GeneratedFonts.{sanitizedNsSegment}.__RaviaFontAnchor";

        var sb = new StringBuilder(1024);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("[assembly: global::Ravia.RaviaFontPackageAttribute(\"")
            .Append(Escape(trimmedPkg))
            .Append("\", typeof(")
            .Append(anchorFullName)
            .Append(')');

        for (int i = 0; i < localFonts.Length; i++)
        {
            string entry = localFonts[i].Family + "|" + localFonts[i].LogicalName;
            sb.Append(", \"").Append(Escape(entry)).Append('"');
        }

        sb.AppendLine(")]");
        sb.AppendLine();
        sb.Append("namespace Ravia.GeneratedFonts.").Append(sanitizedNsSegment).AppendLine();
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>Compile-time assembly anchor for embedded Ravia UI fonts.</summary>");
        sb.AppendLine("    /// <exclude />");
        sb.AppendLine("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        sb.AppendLine("    public static class __RaviaFontAnchor");
        sb.AppendLine("    {");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        string fontsNs = !string.IsNullOrWhiteSpace(rootNamespace)
            ? rootNamespace!.Trim()
            : trimmedPkg;

        sb.AppendLine();
        sb.Append("namespace ").Append(fontsNs).AppendLine();
        sb.AppendLine("{");
        sb.AppendLine("    /// <summary>Compile-time constants for bundled <c>&lt;RaviaFont&gt;</c> families.</summary>");
        sb.AppendLine("    public static class RaviaFonts");
        sb.AppendLine("    {");
        var emittedNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < localFonts.Length; i++)
        {
            string constName = RaviaAssetPackageEmitter.SanitizeIdentifier(localFonts[i].Family);
            if (emittedNames.Add(constName))
            {
                sb.Append("        public const string ").Append(constName).Append(" = \"")
                    .Append(Escape(localFonts[i].Family)).AppendLine("\";");
            }
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    /// <summary>
    /// Emits a consumer-side <c>[ModuleInitializer]</c> that directly references every local and
    /// transitive <c>RaviaFontPackageAttribute</c> anchor type so NativeAOT roots font-only
    /// NuGet libraries with zero reflection.
    /// </summary>
    public static string? EmitConsumerBootstrap(string? packageId, FontPackageTable table)
    {
        if (table.IsEmpty)
        {
            return null;
        }

        string sanitized = RaviaAssetPackageEmitter.SanitizeIdentifier(
            string.IsNullOrWhiteSpace(packageId) ? "App" : packageId!.Trim());

        var sb = new StringBuilder(1024);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("namespace Ravia.GeneratedFonts.").Append(sanitized).AppendLine(";");
        sb.AppendLine();
        sb.AppendLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        sb.AppendLine("internal static class __RaviaFontBootstrap");
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Initialize()");
        sb.AppendLine("    {");
        for (int p = 0; p < table.Packages.Length; p++)
        {
            FontPackageEntry pkg = table.Packages[p];
            for (int f = 0; f < pkg.Fonts.Length; f++)
            {
                FontManifestEntry font = pkg.Fonts[f];
                sb.Append("        _ = global::Ravia.RaviaFontRegistry.RegisterEmbedded(\"")
                    .Append(Escape(font.Family))
                    .Append("\", typeof(")
                    .Append(pkg.AnchorTypeName)
                    .Append(").Assembly, \"")
                    .Append(Escape(font.LogicalName))
                    .AppendLine("\");");
            }
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
