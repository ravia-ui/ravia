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

    private sealed partial class ComponentBuilder
    {
        public bool HasStylePublicClassParameter;
    }
}
