using Microsoft.CodeAnalysis;

namespace Ravia.Compiler.Routing;

internal static partial class RouteDiscovery
{
    private readonly struct ClassifiedRouteType
    {
        public readonly string UnderlyingGlobalTypeName;
        public readonly string? MetadataTypeName;
        public readonly bool IsValueType;
        public readonly bool IsNullableValueType;
        public readonly bool IsFlagsEnum;
        public readonly bool IsPublicType;
        public readonly RouteParamValueKind ValueKind;
        public readonly RouteParamFormatKind FormatKind;

        public ClassifiedRouteType(
            string underlyingGlobalTypeName,
            string? metadataTypeName,
            bool isValueType,
            bool isNullableValueType,
            bool isFlagsEnum,
            bool isPublicType,
            RouteParamValueKind valueKind,
            RouteParamFormatKind formatKind)
        {
            UnderlyingGlobalTypeName = underlyingGlobalTypeName;
            MetadataTypeName = metadataTypeName;
            IsValueType = isValueType;
            IsNullableValueType = isNullableValueType;
            IsFlagsEnum = isFlagsEnum;
            IsPublicType = isPublicType;
            ValueKind = valueKind;
            FormatKind = formatKind;
        }
    }

    private static ClassifiedRouteType ClassifyTypeSymbol(ITypeSymbol type, bool explicitNullableSyntax, Compilation compilation)
    {
        bool isNullableValueType = false;
        ITypeSymbol underlying = type;

        if (type is INamedTypeSymbol namedNull &&
            namedNull.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            namedNull.TypeArguments.Length == 1)
        {
            isNullableValueType = true;
            underlying = namedNull.TypeArguments[0];
        }
        else if (explicitNullableSyntax && type.IsValueType)
        {
            isNullableValueType = true;
        }

        underlying = underlying.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        string globalName = underlying.ToDisplayString(GlobalFormat);
        string? metadataName = GetFullMetadataName(underlying as INamedTypeSymbol);
        bool isPublic = IsTypePublic(underlying);

        if (underlying.SpecialType == SpecialType.System_String)
        {
            return new ClassifiedRouteType(
                "global::System.String",
                "System.String",
                isValueType: false,
                isNullableValueType: false,
                isFlagsEnum: false,
                isPublicType: true,
                RouteParamValueKind.String,
                RouteParamFormatKind.UriEscapedString);
        }

        if (underlying.SpecialType == SpecialType.System_Boolean)
        {
            return new ClassifiedRouteType(
                "global::System.Boolean",
                "System.Boolean",
                isValueType: true,
                isNullableValueType: isNullableValueType,
                isFlagsEnum: false,
                isPublicType: true,
                RouteParamValueKind.Bool,
                RouteParamFormatKind.LowercaseBool);
        }

        if (underlying.TypeKind == TypeKind.Enum)
        {
            bool isFlags = false;
            foreach (AttributeData attr in underlying.GetAttributes())
            {
                if (string.Equals(GetFullMetadataName(attr.AttributeClass), FlagsAttrMetadataName, StringComparison.Ordinal))
                {
                    isFlags = true;
                    break;
                }
            }

            return new ClassifiedRouteType(
                globalName,
                metadataName,
                isValueType: true,
                isNullableValueType: isNullableValueType,
                isFlagsEnum: isFlags,
                isPublicType: isPublic,
                RouteParamValueKind.Enum,
                RouteParamFormatKind.EnumEscaped);
        }

        switch (underlying.SpecialType)
        {
            case SpecialType.System_Int32:
            case SpecialType.System_Int64:
            case SpecialType.System_Int16:
            case SpecialType.System_Byte:
            case SpecialType.System_UInt32:
            case SpecialType.System_UInt64:
                return new ClassifiedRouteType(
                    globalName,
                    metadataName,
                    isValueType: true,
                    isNullableValueType: isNullableValueType,
                    isFlagsEnum: false,
                    isPublicType: true,
                    RouteParamValueKind.SpanParsable,
                    RouteParamFormatKind.InvariantInteger);
            case SpecialType.System_Decimal:
            case SpecialType.System_Double:
            case SpecialType.System_Single:
                return new ClassifiedRouteType(
                    globalName,
                    metadataName,
                    isValueType: true,
                    isNullableValueType: isNullableValueType,
                    isFlagsEnum: false,
                    isPublicType: true,
                    RouteParamValueKind.SpanParsable,
                    RouteParamFormatKind.InvariantEscaped);
            case SpecialType.System_DateTime:
                return new ClassifiedRouteType(
                    "global::System.DateTime",
                    "System.DateTime",
                    isValueType: true,
                    isNullableValueType: isNullableValueType,
                    isFlagsEnum: false,
                    isPublicType: true,
                    RouteParamValueKind.SpanParsable,
                    RouteParamFormatKind.Iso8601O);
        }

        if (string.Equals(metadataName, "System.Guid", StringComparison.Ordinal))
        {
            return new ClassifiedRouteType(
                "global::System.Guid",
                "System.Guid",
                isValueType: true,
                isNullableValueType: isNullableValueType,
                isFlagsEnum: false,
                isPublicType: true,
                RouteParamValueKind.SpanParsable,
                RouteParamFormatKind.GuidD);
        }

        if (string.Equals(metadataName, "System.DateOnly", StringComparison.Ordinal) ||
            string.Equals(metadataName, "System.TimeOnly", StringComparison.Ordinal) ||
            string.Equals(metadataName, "System.DateTimeOffset", StringComparison.Ordinal))
        {
            return new ClassifiedRouteType(
                "global::" + metadataName,
                metadataName,
                isValueType: true,
                isNullableValueType: isNullableValueType,
                isFlagsEnum: false,
                isPublicType: true,
                RouteParamValueKind.SpanParsable,
                RouteParamFormatKind.Iso8601O);
        }

        // Check custom ISpanParsable<T> implementation.
        if (ImplementsSpanParsableSelf(underlying, compilation))
        {
            bool implementsFormattable = ImplementsFormattable(underlying);
            return new ClassifiedRouteType(
                globalName,
                metadataName,
                isValueType: underlying.IsValueType,
                isNullableValueType: isNullableValueType,
                isFlagsEnum: false,
                isPublicType: isPublic,
                RouteParamValueKind.SpanParsable,
                implementsFormattable ? RouteParamFormatKind.FormattableEscaped : RouteParamFormatKind.ToStringEscaped);
        }

        return new ClassifiedRouteType(
            globalName,
            metadataName,
            isValueType: underlying.IsValueType,
            isNullableValueType: isNullableValueType,
            isFlagsEnum: false,
            isPublicType: isPublic,
            RouteParamValueKind.Unsupported,
            RouteParamFormatKind.ToStringEscaped);
    }

    private static ClassifiedRouteType ClassifyUnresolvedSyntaxType(string rawType) =>
        new(
            rawType,
            metadataTypeName: null,
            isValueType: false,
            isNullableValueType: false,
            isFlagsEnum: false,
            isPublicType: false,
            RouteParamValueKind.Unsupported,
            RouteParamFormatKind.ToStringEscaped);

    private static bool ImplementsSpanParsableSelf(ITypeSymbol type, Compilation compilation)
    {
        INamedTypeSymbol? spanParsableDef = compilation.GetTypeByMetadataName("System.ISpanParsable`1");
        if (spanParsableDef is null)
        {
            return false;
        }

        foreach (INamedTypeSymbol iface in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, spanParsableDef) &&
                iface.TypeArguments.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(iface.TypeArguments[0].WithNullableAnnotation(NullableAnnotation.None), type.WithNullableAnnotation(NullableAnnotation.None)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ImplementsFormattable(ITypeSymbol type)
    {
        foreach (INamedTypeSymbol iface in type.AllInterfaces)
        {
            string? meta = GetFullMetadataName(iface.OriginalDefinition);
            if (string.Equals(meta, "System.IFormattable", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTypePublic(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named)
        {
            for (INamedTypeSymbol? cur = named; cur is not null; cur = cur.ContainingType)
            {
                if (cur.DeclaredAccessibility != Accessibility.Public)
                {
                    return false;
                }
            }

            for (int i = 0; i < named.TypeArguments.Length; i++)
            {
                if (!IsTypePublic(named.TypeArguments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return type.DeclaredAccessibility == Accessibility.Public || type.SpecialType != SpecialType.None;
    }

    internal static ITypeSymbol? ResolveTypeSymbol(
        string rawTypeName,
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation)
    {
        string trimmed = rawTypeName.Trim();
        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("global::".Length);
        }

        switch (trimmed)
        {
            case "string": return compilation.GetSpecialType(SpecialType.System_String);
            case "bool": return compilation.GetSpecialType(SpecialType.System_Boolean);
            case "int": return compilation.GetSpecialType(SpecialType.System_Int32);
            case "long": return compilation.GetSpecialType(SpecialType.System_Int64);
            case "short": return compilation.GetSpecialType(SpecialType.System_Int16);
            case "byte": return compilation.GetSpecialType(SpecialType.System_Byte);
            case "sbyte": return compilation.GetSpecialType(SpecialType.System_SByte);
            case "uint": return compilation.GetSpecialType(SpecialType.System_UInt32);
            case "ulong": return compilation.GetSpecialType(SpecialType.System_UInt64);
            case "ushort": return compilation.GetSpecialType(SpecialType.System_UInt16);
            case "decimal": return compilation.GetSpecialType(SpecialType.System_Decimal);
            case "double": return compilation.GetSpecialType(SpecialType.System_Double);
            case "float": return compilation.GetSpecialType(SpecialType.System_Single);
            case "char": return compilation.GetSpecialType(SpecialType.System_Char);
            case "object": return compilation.GetSpecialType(SpecialType.System_Object);
        }

        INamedTypeSymbol? sym = LookupTypeByNameOrNested(compilation, trimmed);
        if (sym is not null) return sym;

        if (componentSymbol is not null)
        {
            string? compMeta = GetFullMetadataName(componentSymbol);
            if (compMeta is not null)
            {
                sym = compilation.GetTypeByMetadataName(compMeta + "+" + trimmed);
                if (sym is not null) return sym;
            }
        }

        string nsProbe = input.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            sym = LookupTypeByNameOrNested(compilation, nsProbe + "." + trimmed);
            if (sym is not null) return sym;

            int dot = nsProbe.LastIndexOf('.');
            nsProbe = dot > 0 ? nsProbe.Substring(0, dot) : string.Empty;
        }

        for (int i = 0; i < input.Usings.Length; i++)
        {
            string u = input.Usings[i];
            if (u.StartsWith("global::", StringComparison.Ordinal))
            {
                u = u.Substring("global::".Length);
            }

            sym = LookupTypeByNameOrNested(compilation, u + "." + trimmed);
            if (sym is not null) return sym;
        }

        sym = LookupTypeByNameOrNested(compilation, "System." + trimmed);
        if (sym is not null) return sym;

        return LookupTypeByNameOrNested(compilation, "Ravia." + trimmed);
    }

    private static INamedTypeSymbol? LookupTypeByNameOrNested(Compilation compilation, string candidate)
    {
        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(candidate);
        if (sym is not null)
        {
            return sym;
        }

        string probe = candidate;
        while (true)
        {
            int lastDot = probe.LastIndexOf('.');
            if (lastDot <= 0)
            {
                return null;
            }

            probe = probe.Substring(0, lastDot) + "+" + probe.Substring(lastDot + 1);
            sym = compilation.GetTypeByMetadataName(probe);
            if (sym is not null)
            {
                return sym;
            }
        }
    }
}
