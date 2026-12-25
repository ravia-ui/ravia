using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal static partial class TailwindParser
{
    private static bool TryResolvePublicClassToken(
        string fullToken,
        string bareToken,
        bool isPrefixed,
        CompiledStyleSpec spec,
        SourceSpan tokenSpan,
        List<RazorDiagnosticInfo>? diagnostics,
        StylesheetPublicClassCatalog publicClasses)
    {
        if (!publicClasses.HasStylesheets)
        {
            return false;
        }

        if (!publicClasses.TryGetClass(bareToken, out PublicClassCatalogEntry entry))
        {
            return false;
        }

        if (isPrefixed)
        {
            diagnostics?.Add(new RazorDiagnosticInfo(
                "RAV098",
                tokenSpan,
                fullToken,
                $"public stylesheet class '{bareToken}' cannot use variant/breakpoint prefix '{fullToken}' in Razor 'Class'; reference '{bareToken}' without prefixes and declare state/responsive rules inside '.{bareToken}' in 'Styles/*.ravia.css'"));
            return true;
        }

        if (!entry.IsCompleteAcrossAllSystems)
        {
            string missingList = string.Join(", ", entry.MissingSystems.AsImmutableArray());
            string implicitHint = publicClasses.HasImplicitDefault && ContainsOrdinal(entry.MissingSystems, "Default")
                ? " (built-in 'Default' is active because 'Styles/Default.ravia.css' is omitted; add 'Styles/Default.ravia.css' declaring '." + bareToken + "')"
                : string.Empty;
            diagnostics?.Add(new RazorDiagnosticInfo(
                "RAV096",
                tokenSpan,
                bareToken,
                $"public class '{bareToken}' referenced from Razor 'Class' is missing in selectable design system(s): {missingList}{implicitHint}"));
            return true;
        }

        spec.AddPublicClass(new PublicClassRef(
            entry.Name,
            entry.ClassHash,
            entry.HasHover,
            entry.HasFocus,
            entry.HasActive,
            entry.HasDisabled,
            entry.HasResponsive));
        return true;
    }

    private static bool TryInterceptUnsupportedPrefixedPublicClass(
        string fullToken,
        SourceSpan tokenSpan,
        List<RazorDiagnosticInfo>? diagnostics,
        StylesheetPublicClassCatalog publicClasses)
    {
        if (!publicClasses.HasStylesheets)
        {
            return false;
        }

        int lastColon = fullToken.LastIndexOf(':');
        if (lastColon < 0 || lastColon + 1 >= fullToken.Length)
        {
            return false;
        }

        string candidate = fullToken.Substring(lastColon + 1);
        if (!publicClasses.IsDeclaredInAnySystem(candidate))
        {
            return false;
        }

        diagnostics?.Add(new RazorDiagnosticInfo(
            "RAV098",
            tokenSpan,
            fullToken,
            $"public stylesheet class '{candidate}' cannot use variant/breakpoint prefix '{fullToken}' in Razor 'Class'; reference '{candidate}' without prefixes and declare variants inside '.{candidate}' in 'Styles/*.ravia.css'"));
        return true;
    }

    private static bool ContainsOrdinal(EquatableArray<string> arr, string value)
    {
        for (int i = 0; i < arr.Length; i++)
        {
            if (string.Equals(arr[i], value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
