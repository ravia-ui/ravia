using System.Text;
using Microsoft.CodeAnalysis;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Assets;

internal readonly struct AssetPackageEntry : IEquatable<AssetPackageEntry>
{
    public readonly string PackageId;
    public readonly string AnchorTypeName;
    public readonly bool IsCurrentProject;
    public readonly EquatableArray<string> Assets;

    public AssetPackageEntry(
        string packageId,
        string anchorTypeName,
        bool isCurrentProject,
        EquatableArray<string> assets)
    {
        PackageId = packageId;
        AnchorTypeName = anchorTypeName;
        IsCurrentProject = isCurrentProject;
        Assets = assets;
    }

    public bool ContainsAsset(string normalizedPath)
    {
        for (int i = 0; i < Assets.Length; i++)
        {
            if (string.Equals(Assets[i], normalizedPath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool Equals(AssetPackageEntry other) =>
        string.Equals(PackageId, other.PackageId, StringComparison.Ordinal) &&
        string.Equals(AnchorTypeName, other.AnchorTypeName, StringComparison.Ordinal) &&
        IsCurrentProject == other.IsCurrentProject &&
        Assets.Equals(other.Assets);

    public override bool Equals(object? obj) => obj is AssetPackageEntry other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PackageId);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(AnchorTypeName);
            h = (h * 397) ^ (IsCurrentProject ? 1 : 0);
            h = (h * 397) ^ Assets.GetHashCode();
            return h;
        }
    }
}

internal readonly struct AssetPackageTable : IEquatable<AssetPackageTable>
{
    public static AssetPackageTable Empty => default;

    public readonly EquatableArray<string> LocalAssets;
    public readonly EquatableArray<AssetPackageEntry> Packages;

    /// <summary>The project does not generate <c>ModelAssets</c>. False if it does or if nobody asked.</summary>
    public bool ModelResolverMissing { get; init; }

    public AssetPackageTable(
        EquatableArray<string> localAssets,
        EquatableArray<AssetPackageEntry> packages)
    {
        LocalAssets = localAssets;
        Packages = packages;
    }

    public bool IsEmpty => LocalAssets.IsEmpty && Packages.IsEmpty;

    public static AssetPackageTable FromLocalOnly(EquatableArray<string> localAssets, string? packageId = null)
    {
        if (localAssets.IsEmpty)
        {
            return Empty;
        }

        if (string.IsNullOrWhiteSpace(packageId))
        {
            return new AssetPackageTable(localAssets, EquatableArray<AssetPackageEntry>.Empty);
        }

        var entry = new AssetPackageEntry(
            packageId!.Trim(),
            string.Empty,
            isCurrentProject: true,
            localAssets);
        return new AssetPackageTable(localAssets, EquatableArray<AssetPackageEntry>.FromList(new List<AssetPackageEntry> { entry }));
    }

    public static AssetPackageTable Build(
        Compilation compilation,
        string? currentPackageId,
        EquatableArray<string> localAssets,
        CancellationToken ct,
        Action<string>? onDuplicate = null)
    {
        var packages = new List<AssetPackageEntry>(4);
        var seenPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string effectiveCurrentPkg = !string.IsNullOrWhiteSpace(currentPackageId)
            ? currentPackageId!.Trim()
            : (compilation.AssemblyName ?? string.Empty);

        if (!localAssets.IsEmpty && effectiveCurrentPkg.Length > 0)
        {
            seenPackageIds.Add(effectiveCurrentPkg);
            packages.Add(new AssetPackageEntry(
                effectiveCurrentPkg,
                string.Empty,
                isCurrentProject: true,
                localAssets));
        }

        INamedTypeSymbol? attrSymbol = compilation.GetTypeByMetadataName("Ravia.RaviaAssetPackageAttribute");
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
                        onDuplicate?.Invoke(trimmedPkg);
                        continue;
                    }

                    var assetList = new List<string>();
                    if (attr.ConstructorArguments.Length >= 3)
                    {
                        TypedConstant assetsArg = attr.ConstructorArguments[2];
                        if (assetsArg.Kind == TypedConstantKind.Array && !assetsArg.Values.IsDefault)
                        {
                            for (int i = 0; i < assetsArg.Values.Length; i++)
                            {
                                if (assetsArg.Values[i].Value is string rawPath)
                                {
                                    string norm = RazorCodeEmitter.NormalizeAssetPath(rawPath);
                                    if (norm.Length > 0)
                                    {
                                        assetList.Add(norm);
                                    }
                                }
                            }
                        }
                    }

                    assetList.Sort(StringComparer.Ordinal);
                    string anchorFullName = anchorType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    packages.Add(new AssetPackageEntry(
                        trimmedPkg,
                        anchorFullName,
                        isCurrentProject: false,
                        EquatableArray<string>.FromList(assetList)));
                }
            }
        }

        packages.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PackageId, b.PackageId));
        return new AssetPackageTable(localAssets, EquatableArray<AssetPackageEntry>.FromList(packages));
    }

    public bool HasLocalAsset(string normalizedPath)
    {
        for (int i = 0; i < LocalAssets.Length; i++)
        {
            if (string.Equals(LocalAssets[i], normalizedPath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool TryResolveAssetUri(
        string normalizedWithoutScheme,
        string currentComponentName,
        out string? assemblyExpr,
        out string? logicalName,
        out string suggestion)
    {
        assemblyExpr = null;
        logicalName = null;
        suggestion = string.Empty;

        int slash = normalizedWithoutScheme.IndexOf('/');
        if (slash > 0 && slash + 1 < normalizedWithoutScheme.Length)
        {
            string firstSeg = normalizedWithoutScheme.Substring(0, slash);
            string remainder = normalizedWithoutScheme.Substring(slash + 1);
            for (int i = 0; i < Packages.Length; i++)
            {
                AssetPackageEntry pkg = Packages[i];
                if (!string.Equals(pkg.PackageId, firstSeg, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (pkg.ContainsAsset(remainder))
                {
                    assemblyExpr = pkg.IsCurrentProject
                        ? $"typeof({currentComponentName}).Assembly"
                        : $"typeof({pkg.AnchorTypeName}).Assembly";
                    logicalName = remainder;
                    return true;
                }

                // Package matched but path did not — suggest within that package.
                string[] pkgCandidates = new string[pkg.Assets.Length];
                for (int j = 0; j < pkg.Assets.Length; j++)
                {
                    pkgCandidates[j] = pkg.PackageId + "/" + pkg.Assets[j];
                }

                suggestion = TailwindSuggestions.FormatDidYouMeanFromList(normalizedWithoutScheme, pkgCandidates);
                return false;
            }
        }

        // Fallback: current project local asset path (e.g., asset://assets/images/testimg.jpg).
        if (HasLocalAsset(normalizedWithoutScheme))
        {
            assemblyExpr = $"typeof({currentComponentName}).Assembly";
            logicalName = normalizedWithoutScheme;
            return true;
        }

        var allCandidates = new List<string>(LocalAssets.Length + (Packages.Length * 4));
        for (int i = 0; i < LocalAssets.Length; i++)
        {
            allCandidates.Add(LocalAssets[i]);
        }

        for (int i = 0; i < Packages.Length; i++)
        {
            AssetPackageEntry pkg = Packages[i];
            for (int j = 0; j < pkg.Assets.Length; j++)
            {
                allCandidates.Add(pkg.PackageId + "/" + pkg.Assets[j]);
            }
        }

        suggestion = TailwindSuggestions.FormatDidYouMeanFromList(normalizedWithoutScheme, allCandidates.ToArray());
        return false;
    }

    public bool TryResolveAssetPackageAndPath(
        string normalizedWithoutScheme,
        string? defaultPackageId,
        out string? packageId,
        out string? logicalName)
    {
        packageId = null;
        logicalName = null;

        int slash = normalizedWithoutScheme.IndexOf('/');
        if (slash > 0 && slash + 1 < normalizedWithoutScheme.Length)
        {
            string firstSeg = normalizedWithoutScheme.Substring(0, slash);
            string remainder = normalizedWithoutScheme.Substring(slash + 1);
            for (int i = 0; i < Packages.Length; i++)
            {
                AssetPackageEntry pkg = Packages[i];
                if (!string.Equals(pkg.PackageId, firstSeg, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (pkg.ContainsAsset(remainder))
                {
                    packageId = pkg.PackageId;
                    logicalName = remainder;
                    return true;
                }

                return false;
            }
        }

        if (HasLocalAsset(normalizedWithoutScheme))
        {
            for (int i = 0; i < Packages.Length; i++)
            {
                if (Packages[i].IsCurrentProject)
                {
                    packageId = Packages[i].PackageId;
                    logicalName = normalizedWithoutScheme;
                    return true;
                }
            }

            if (!string.IsNullOrWhiteSpace(defaultPackageId))
            {
                packageId = defaultPackageId!.Trim();
                logicalName = normalizedWithoutScheme;
                return true;
            }
        }

        return false;
    }

    public bool Equals(AssetPackageTable other) =>
        LocalAssets.Equals(other.LocalAssets) &&
        Packages.Equals(other.Packages) &&
        ModelResolverMissing == other.ModelResolverMissing;

    public override bool Equals(object? obj) => obj is AssetPackageTable other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (((LocalAssets.GetHashCode() * 397) ^ Packages.GetHashCode()) * 397) ^ (ModelResolverMissing ? 1 : 0);
        }
    }
}

internal static class RaviaAssetPackageEmitter
{
    public const string HintName = "RaviaAssetPackage.g.cs";

    public static string? Emit(string? packageId, EquatableArray<string> assets)
    {
        if (assets.IsEmpty || string.IsNullOrWhiteSpace(packageId))
        {
            return null;
        }

        string trimmedPkg = packageId!.Trim();
        string sanitizedNsSegment = SanitizeIdentifier(trimmedPkg);
        string anchorFullName = $"global::Ravia.GeneratedAssets.{sanitizedNsSegment}.__RaviaAssetAnchor";

        var sb = new StringBuilder(512);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("#pragma warning disable CS1591");
        sb.Append("[assembly: global::Ravia.RaviaAssetPackageAttribute(\"")
            .Append(Escape(trimmedPkg))
            .Append("\", typeof(")
            .Append(anchorFullName)
            .Append(')');

        for (int i = 0; i < assets.Length; i++)
        {
            sb.Append(", \"").Append(Escape(assets[i])).Append('"');
        }

        sb.AppendLine(")]");
        sb.AppendLine();
        sb.Append("namespace Ravia.GeneratedAssets.").Append(sanitizedNsSegment).AppendLine(";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>Compile-time assembly anchor for embedded Ravia UI assets.</summary>");
        sb.AppendLine("/// <exclude />");
        sb.AppendLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        sb.AppendLine("public static class __RaviaAssetAnchor");
        sb.AppendLine("{");
        sb.AppendLine("}");
        sb.AppendLine("#pragma warning restore CS1591");
        return sb.ToString();
    }

    internal static string SanitizeIdentifier(string raw)
    {
        var sb = new StringBuilder(raw.Length + 2);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
            {
                if (sb.Length == 0 && c >= '0' && c <= '9')
                {
                    sb.Append('_');
                }

                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        return sb.Length == 0 ? "_Package" : sb.ToString();
    }

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
