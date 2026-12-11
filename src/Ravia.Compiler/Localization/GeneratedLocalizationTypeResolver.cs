using Microsoft.CodeAnalysis;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

/// <summary>
/// Resolves same-compilation source-generated localization catalog types before Roslyn adds them
/// to <see cref="Compilation"/>, ensuring <c>@inject AppStrings L</c> across <c>@using</c> namespaces,
/// <c>.ravia.cs</c> <c>[Inject]</c> properties (<see cref="IErrorTypeSymbol"/>), and <c>.ravia.cs</c>
/// DI constructors resolve to qualified catalog FQNs and emit <c>Observe(L)</c>.
/// </summary>
internal static class GeneratedLocalizationTypeResolver
{
    public static bool TryResolveTypeName(
        string nonNullType,
        RazorDocumentModel doc,
        EquatableArray<string> generatedCatalogFqns,
        out string fullyQualifiedName)
    {
        fullyQualifiedName = string.Empty;
        if (generatedCatalogFqns.IsEmpty || string.IsNullOrWhiteSpace(nonNullType))
        {
            return false;
        }

        string candidate = StripGlobalPrefix(nonNullType.Trim());

        // 1. Direct FQN match (e.g. "MyApp.Localization.AppStrings").
        for (int i = 0; i < generatedCatalogFqns.Length; i++)
        {
            if (string.Equals(generatedCatalogFqns[i], candidate, StringComparison.Ordinal))
            {
                fullyQualifiedName = "global::" + generatedCatalogFqns[i];
                return true;
            }
        }

        // 2. Relative to doc.Namespace (including nested prefixes) or doc.Usings.
        if (!string.IsNullOrEmpty(doc.Namespace))
        {
            string? nsCursor = doc.Namespace;
            while (!string.IsNullOrEmpty(nsCursor))
            {
                string probe = nsCursor + "." + candidate;
                if (ContainsExact(generatedCatalogFqns, probe))
                {
                    fullyQualifiedName = "global::" + probe;
                    return true;
                }

                int dot = nsCursor!.LastIndexOf('.');
                nsCursor = dot > 0 ? nsCursor.Substring(0, dot) : null;
            }
        }

        for (int u = 0; u < doc.Usings.Length; u++)
        {
            string usingNs = StripGlobalPrefix(doc.Usings[u].Trim());
            if (usingNs.Length == 0)
            {
                continue;
            }

            string probe = usingNs + "." + candidate;
            if (ContainsExact(generatedCatalogFqns, probe))
            {
                fullyQualifiedName = "global::" + probe;
                return true;
            }
        }

        return false;
    }

    public static bool IsGeneratedLocalizationTypeName(
        string nonNullType,
        RazorDocumentModel doc,
        EquatableArray<string> generatedCatalogFqns) =>
        TryResolveTypeName(nonNullType, doc, generatedCatalogFqns, out _);

    public static string ResolveSymbolTypeName(
        ITypeSymbol type,
        bool isNullable,
        EquatableArray<string> generatedCatalogFqns,
        SymbolDisplayFormat fallbackFormat,
        out bool isGeneratedLocalization)
    {
        if (TryResolveErrorTypeSymbol(type, generatedCatalogFqns, out string fqn))
        {
            isGeneratedLocalization = true;
            return isNullable ? fqn + "?" : fqn;
        }

        isGeneratedLocalization = false;
        return type.ToDisplayString(fallbackFormat);
    }

    public static bool TryResolveErrorTypeSymbol(
        ITypeSymbol type,
        EquatableArray<string> generatedCatalogFqns,
        out string fullyQualifiedName)
    {
        fullyQualifiedName = string.Empty;
        if (generatedCatalogFqns.IsEmpty)
        {
            return false;
        }

        ITypeSymbol unwrapped = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
                                type is INamedTypeSymbol nullableNamed &&
                                nullableNamed.TypeArguments.Length == 1
            ? nullableNamed.TypeArguments[0]
            : type;

        if (unwrapped.TypeKind != TypeKind.Error)
        {
            return false;
        }

        string display = StripGlobalPrefix(unwrapped.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat).TrimEnd('?'));
        if (ContainsExact(generatedCatalogFqns, display))
        {
            fullyQualifiedName = "global::" + display;
            return true;
        }

        string shortName = unwrapped.Name;
        string? uniqueMatch = null;
        for (int i = 0; i < generatedCatalogFqns.Length; i++)
        {
            string fqn = generatedCatalogFqns[i];
            int dot = fqn.LastIndexOf('.');
            string catalogShort = dot >= 0 ? fqn.Substring(dot + 1) : fqn;
            if (string.Equals(catalogShort, shortName, StringComparison.Ordinal))
            {
                if (uniqueMatch is not null)
                {
                    return false; // Ambiguous short name across multiple catalogs.
                }

                uniqueMatch = fqn;
            }
        }

        if (uniqueMatch is not null)
        {
            fullyQualifiedName = "global::" + uniqueMatch;
            return true;
        }

        return false;
    }

    private static bool ContainsExact(EquatableArray<string> fqns, string candidate)
    {
        for (int i = 0; i < fqns.Length; i++)
        {
            if (string.Equals(fqns[i], candidate, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string StripGlobalPrefix(string s) =>
        s.StartsWith("global::", StringComparison.Ordinal) ? s.Substring("global::".Length) : s;
}
