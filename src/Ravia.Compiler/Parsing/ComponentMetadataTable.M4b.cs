using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal enum LiteralParameterKind : byte
{
    Bool = 0,
    Int32 = 1,
    Int64 = 2,
    Single = 3,
    Double = 4,
    Decimal = 5,
    Enum = 6,
}

internal readonly struct LiteralParameterDescriptor : IEquatable<LiteralParameterDescriptor>
{
    public readonly string PropertyName;
    public readonly LiteralParameterKind Kind;
    public readonly string? EnumTypeName;

    public LiteralParameterDescriptor(string propertyName, LiteralParameterKind kind, string? enumTypeName = null)
    {
        PropertyName = propertyName;
        Kind = kind;
        EnumTypeName = enumTypeName;
    }

    public bool Equals(LiteralParameterDescriptor other) =>
        Kind == other.Kind &&
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(EnumTypeName, other.EnumTypeName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is LiteralParameterDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ (int)Kind;
            h = (h * 397) ^ (EnumTypeName is null ? 0 : StringComparer.Ordinal.GetHashCode(EnumTypeName));
            return h;
        }
    }
}

internal readonly partial struct ComponentMetadataTable
{
    private static bool TryCreateLiteralParameterDescriptor(
        string propName,
        ITypeSymbol unwrappedType,
        out LiteralParameterDescriptor descriptor)
    {
        switch (unwrappedType.SpecialType)
        {
            case SpecialType.System_Boolean:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Bool);
                return true;
            case SpecialType.System_Int32:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Int32);
                return true;
            case SpecialType.System_Int64:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Int64);
                return true;
            case SpecialType.System_Single:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Single);
                return true;
            case SpecialType.System_Double:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Double);
                return true;
            case SpecialType.System_Decimal:
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Decimal);
                return true;
        }

        if (unwrappedType is INamedTypeSymbol named && named.TypeKind == TypeKind.Enum)
        {
            descriptor = new LiteralParameterDescriptor(
                propName,
                LiteralParameterKind.Enum,
                named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            return true;
        }

        descriptor = default;
        return false;
    }

    private static bool TryCreateLiteralParameterDescriptorFromSyntax(
        string propName,
        TypeSyntax unwrappedSyntax,
        RazorDocumentModel doc,
        Compilation? compilation,
        out LiteralParameterDescriptor descriptor)
    {
        string raw = unwrappedSyntax.ToString().Trim();
        switch (raw)
        {
            case "bool" or "System.Boolean" or "global::System.Boolean":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Bool);
                return true;
            case "int" or "System.Int32" or "global::System.Int32":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Int32);
                return true;
            case "long" or "System.Int64" or "global::System.Int64":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Int64);
                return true;
            case "float" or "System.Single" or "global::System.Single":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Single);
                return true;
            case "double" or "System.Double" or "global::System.Double":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Double);
                return true;
            case "decimal" or "System.Decimal" or "global::System.Decimal":
                descriptor = new LiteralParameterDescriptor(propName, LiteralParameterKind.Decimal);
                return true;
        }

        if (compilation is not null)
        {
            INamedTypeSymbol? enumSym = ResolveNamedTypeSymbol(raw, doc, compilation);
            if (enumSym is not null && enumSym.TypeKind == TypeKind.Enum)
            {
                descriptor = new LiteralParameterDescriptor(
                    propName,
                    LiteralParameterKind.Enum,
                    enumSym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                return true;
            }
        }

        descriptor = default;
        return false;
    }

    private static INamedTypeSymbol? ResolveNamedTypeSymbol(
        string rawTypeName,
        RazorDocumentModel doc,
        Compilation compilation)
    {
        string lookup = rawTypeName.StartsWith("global::", StringComparison.Ordinal)
            ? rawTypeName.Substring("global::".Length)
            : rawTypeName;

        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(lookup);
        if (sym is not null)
        {
            return sym;
        }

        string nsProbe = doc.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            sym = compilation.GetTypeByMetadataName(nsProbe + "." + lookup);
            if (sym is not null)
            {
                return sym;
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

            sym = compilation.GetTypeByMetadataName(u + "." + lookup);
            if (sym is not null)
            {
                return sym;
            }
        }

        sym = compilation.GetTypeByMetadataName("Ravia." + lookup);
        if (sym is not null)
        {
            return sym;
        }

        return compilation.GetTypeByMetadataName("System." + lookup);
    }

    private sealed partial class ComponentBuilder
    {
        private readonly Dictionary<string, LiteralParameterDescriptor> _literalParams = new(StringComparer.Ordinal);

        public void AddLiteralParameter(LiteralParameterDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_literalParams.ContainsKey(desc.PropertyName))
            {
                _literalParams[desc.PropertyName] = desc;
            }
        }

        private EquatableArray<LiteralParameterDescriptor> BuildLiteralParameters()
        {
            if (_literalParams.Count == 0)
            {
                return EquatableArray<LiteralParameterDescriptor>.Empty;
            }

            var list = new List<LiteralParameterDescriptor>(_literalParams.Count);
            foreach (LiteralParameterDescriptor lp in _literalParams.Values)
            {
                list.Add(lp);
            }

            list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));
            return EquatableArray<LiteralParameterDescriptor>.FromList(list);
        }
    }
}
