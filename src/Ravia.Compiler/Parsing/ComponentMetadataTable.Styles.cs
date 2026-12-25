using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal readonly partial struct ComponentMetadataTable
{
    private static string ResolveContextTypeName(
        string rawTypeName,
        RazorDocumentModel doc,
        Compilation? compilation,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        if (IsDeclaredTypeParameter(rawTypeName, doc))
        {
            return rawTypeName.Trim();
        }

        if (Ravia.Compiler.Localization.GeneratedLocalizationTypeResolver.TryResolveTypeName(
            rawTypeName, doc, generatedLocalizationTypes, out string generatedFqn))
        {
            return generatedFqn;
        }

        if (compilation is null || rawTypeName.StartsWith("global::", StringComparison.Ordinal))
        {
            return rawTypeName;
        }

        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(rawTypeName);
        if (sym is not null)
        {
            return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        string nsProbe = doc.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            sym = compilation.GetTypeByMetadataName(nsProbe + "." + rawTypeName);
            if (sym is not null)
            {
                return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }

            int dot = nsProbe.LastIndexOf('.');
            nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
        }

        for (int i = 0; i < doc.Usings.Length; i++)
        {
            string u = doc.Usings[i];
            if (u.StartsWith("global::", StringComparison.Ordinal))
            {
                u = u.Substring("global::".Length);
            }

            sym = compilation.GetTypeByMetadataName(u + "." + rawTypeName);
            if (sym is not null)
            {
                return sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }
        }

        sym = compilation.GetTypeByMetadataName("Ravia." + rawTypeName);
        return sym is not null ? sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) : rawTypeName;
    }

    private static bool HasParameterAttributeSyntax(PropertyDeclarationSyntax prop)
    {
        for (int i = 0; i < prop.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = prop.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (string.Equals(name, "Parameter", StringComparison.Ordinal) ||
                    string.Equals(name, "ParameterAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".Parameter", StringComparison.Ordinal) ||
                    name.EndsWith(".ParameterAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsSimpleOrQualifiedType(string typeText, string targetName) =>
        string.Equals(typeText, targetName, StringComparison.Ordinal) ||
        string.Equals(typeText, "Ravia." + targetName, StringComparison.Ordinal) ||
        string.Equals(typeText, "global::Ravia." + targetName, StringComparison.Ordinal);

    private static bool TryExtractGenericRenderFragmentArg(TypeSyntax typeSyntax, out TypeSyntax? argType)
    {
        GenericNameSyntax? generic = typeSyntax switch
        {
            GenericNameSyntax g => g,
            QualifiedNameSyntax { Right: GenericNameSyntax g } => g,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g,
            _ => null,
        };

        if (generic is not null &&
            string.Equals(generic.Identifier.ValueText, "RenderFragment", StringComparison.Ordinal) &&
            generic.TypeArgumentList.Arguments.Count == 1)
        {
            argType = generic.TypeArgumentList.Arguments[0];
            return true;
        }

        argType = null;
        return false;
    }

    private static void ExtractStyleTargetFromTypeSymbol(
        INamedTypeSymbol type,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        if (symbols.StyleTargetAttr is null)
        {
            return;
        }

        string? rawTarget = null;
        foreach (AttributeData attr in type.GetAttributes())
        {
            if (attr.AttributeClass is not null &&
                SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.StyleTargetAttr) &&
                attr.ConstructorArguments.Length >= 1 &&
                attr.ConstructorArguments[0].Value is string targetVal)
            {
                rawTarget = targetVal.Trim();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            return;
        }

        string target = rawTarget!;
        int slash = target.IndexOf('/');
        if (slash >= 0)
        {
            if (target.IndexOf('/', slash + 1) >= 0)
            {
                return;
            }

            string alias = target.Substring(0, slash);
            string local = target.Substring(slash + 1);
            if (!string.Equals(alias, "ravia", StringComparison.OrdinalIgnoreCase) &&
                Styling.ComponentStyleParser.IsValidLibraryAlias(alias) &&
                Styling.ComponentStyleParser.IsValidSimpleIdentifier(local))
            {
                builder.StyleTargetKey = alias + "/" + local;
            }

            return;
        }

        if (!Styling.ComponentStyleParser.IsValidSimpleIdentifier(target))
        {
            return;
        }

        string effectiveAlias = type.ContainingAssembly.Name ?? string.Empty;
        if (symbols.StyleLibraryAliasAttr is not null)
        {
            foreach (AttributeData attr in type.ContainingAssembly.GetAttributes())
            {
                if (attr.AttributeClass is not null &&
                    SymbolEqualityComparer.Default.Equals(attr.AttributeClass, symbols.StyleLibraryAliasAttr) &&
                    attr.ConstructorArguments.Length >= 1 &&
                    attr.ConstructorArguments[0].Value is string rawAlias)
                {
                    string trimmedAlias = rawAlias.Trim();
                    if (!string.Equals(trimmedAlias, "ravia", StringComparison.OrdinalIgnoreCase) &&
                        Styling.ComponentStyleParser.IsValidLibraryAlias(trimmedAlias))
                    {
                        effectiveAlias = trimmedAlias;
                    }
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(effectiveAlias) &&
            Styling.ComponentStyleParser.IsValidLibraryAlias(effectiveAlias))
        {
            builder.StyleTargetKey = effectiveAlias + "/" + target;
        }
    }

    private static void RecordStyleSelectorParameterFromSymbol(
        string propName,
        ITypeSymbol propType,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        if (string.Equals(propName, "StyleVariant", StringComparison.Ordinal) &&
            symbols.StyleVariantId is not null &&
            SymbolEqualityComparer.Default.Equals(propType, symbols.StyleVariantId))
        {
            builder.HasStyleVariantParameter = true;
        }
        else if (string.Equals(propName, "Variant", StringComparison.Ordinal))
        {
            if (symbols.StyleVariantId is not null &&
                SymbolEqualityComparer.Default.Equals(propType, symbols.StyleVariantId))
            {
                builder.HasVariantAsStyleVariantParameter = true;
            }
            else
            {
                builder.HasNonStyleVariantParameter = true;
            }
        }
        else if (string.Equals(propName, "Unstyled", StringComparison.Ordinal) &&
                 propType.SpecialType == SpecialType.System_Boolean)
        {
            builder.HasUnstyledParameter = true;
        }
    }

    private static void RecordStyleSelectorParameterFromSyntax(
        string propName,
        string typeText,
        ComponentBuilder builder)
    {
        if (string.Equals(propName, "StyleVariant", StringComparison.Ordinal) &&
            IsSimpleOrQualifiedType(typeText, "StyleVariantId"))
        {
            builder.HasStyleVariantParameter = true;
        }
        else if (string.Equals(propName, "Variant", StringComparison.Ordinal))
        {
            if (IsSimpleOrQualifiedType(typeText, "StyleVariantId"))
            {
                builder.HasVariantAsStyleVariantParameter = true;
            }
            else
            {
                builder.HasNonStyleVariantParameter = true;
            }
        }
        else if (string.Equals(propName, "Unstyled", StringComparison.Ordinal) &&
                 (string.Equals(typeText, "bool", StringComparison.Ordinal) ||
                  string.Equals(typeText, "Boolean", StringComparison.Ordinal) ||
                  string.Equals(typeText, "System.Boolean", StringComparison.Ordinal) ||
                  string.Equals(typeText, "global::System.Boolean", StringComparison.Ordinal)))
        {
            builder.HasUnstyledParameter = true;
        }
    }

    private sealed partial class ComponentBuilder
    {
        public bool HasStylePublicClassParameter;
        public bool HasStyleVariantParameter;
        public bool HasVariantAsStyleVariantParameter;
        public bool HasNonStyleVariantParameter;
        public bool HasUnstyledParameter;
        public string? StyleTargetKey;
    }
}
