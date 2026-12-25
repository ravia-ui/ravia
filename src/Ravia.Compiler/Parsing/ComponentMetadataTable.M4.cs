using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal readonly struct CascadingParameterDescriptor : IEquatable<CascadingParameterDescriptor>
{
    public readonly string PropertyName;
    public readonly string TypeName;
    public readonly string? CascadingName;

    public CascadingParameterDescriptor(string propertyName, string typeName, string? cascadingName)
    {
        PropertyName = propertyName;
        TypeName = typeName;
        CascadingName = cascadingName;
    }

    public bool Equals(CascadingParameterDescriptor other) =>
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
        string.Equals(CascadingName, other.CascadingName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is CascadingParameterDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
            h = (h * 397) ^ (CascadingName is null ? 0 : StringComparer.Ordinal.GetHashCode(CascadingName));
            return h;
        }
    }
}

internal readonly struct TypedCallbackDescriptor : IEquatable<TypedCallbackDescriptor>
{
    public readonly string PropertyName;
    public readonly string ValueTypeName;

    public TypedCallbackDescriptor(string propertyName, string valueTypeName)
    {
        PropertyName = propertyName;
        ValueTypeName = valueTypeName;
    }

    public bool Equals(TypedCallbackDescriptor other) =>
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(ValueTypeName, other.ValueTypeName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is TypedCallbackDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (StringComparer.Ordinal.GetHashCode(PropertyName) * 397) ^
                   StringComparer.Ordinal.GetHashCode(ValueTypeName);
        }
    }
}

internal readonly struct BindableCallbackDescriptor : IEquatable<BindableCallbackDescriptor>
{
    public readonly string PropertyName;
    public readonly string ValueTypeName;
    public readonly string CallbackPropertyName;

    public BindableCallbackDescriptor(string propertyName, string valueTypeName, string callbackPropertyName)
    {
        PropertyName = propertyName;
        ValueTypeName = valueTypeName;
        CallbackPropertyName = callbackPropertyName;
    }

    public bool Equals(BindableCallbackDescriptor other) =>
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(ValueTypeName, other.ValueTypeName, StringComparison.Ordinal) &&
        string.Equals(CallbackPropertyName, other.CallbackPropertyName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is BindableCallbackDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(ValueTypeName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(CallbackPropertyName);
            return h;
        }
    }
}

internal enum KeyedMethodStatus : byte
{
    Valid = 0,
    AmbiguousOverload = 1,
    ReturnsTask = 2,
}

internal readonly struct KeyedMethodDescriptor : IEquatable<KeyedMethodDescriptor>
{
    public readonly string TargetPath;
    public readonly byte ArgCount;
    public readonly bool TakesEvent;
    public readonly bool IsInEvent;
    public readonly string ArgTypeName;
    public readonly EquatableArray<string> ArgTypeNames;
    public readonly KeyedMethodStatus Status;

    public KeyedMethodDescriptor(
        string targetPath,
        bool takesEvent,
        bool isInEvent,
        string argTypeName,
        KeyedMethodStatus status,
        byte argCount = 1,
        EquatableArray<string> argTypeNames = default)
    {
        TargetPath = targetPath;
        ArgCount = argCount;
        TakesEvent = takesEvent;
        IsInEvent = isInEvent;
        ArgTypeName = argTypeName;
        ArgTypeNames = argTypeNames.IsEmpty && !string.IsNullOrEmpty(argTypeName)
            ? EquatableArray<string>.FromList(new List<string>(1) { argTypeName })
            : argTypeNames;
        Status = status;
    }

    public bool Equals(KeyedMethodDescriptor other) =>
        ArgCount == other.ArgCount &&
        TakesEvent == other.TakesEvent &&
        IsInEvent == other.IsInEvent &&
        Status == other.Status &&
        string.Equals(TargetPath, other.TargetPath, StringComparison.Ordinal) &&
        string.Equals(ArgTypeName, other.ArgTypeName, StringComparison.Ordinal) &&
        ArgTypeNames.Equals(other.ArgTypeNames);

    public override bool Equals(object? obj) => obj is KeyedMethodDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(TargetPath);
            h = (h * 397) ^ ArgCount;
            h = (h * 397) ^ (TakesEvent ? 1 : 0);
            h = (h * 397) ^ (IsInEvent ? 1 : 0);
            h = (h * 397) ^ (int)Status;
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(ArgTypeName);
            h = (h * 397) ^ ArgTypeNames.GetHashCode();
            return h;
        }
    }
}

internal readonly partial struct ComponentMetadataTable
{
    internal static readonly SymbolDisplayFormat FullyQualifiedWithNullability =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private readonly struct KnownMetadataSymbols
    {
        public readonly INamedTypeSymbol RaviaComponent;
        public readonly INamedTypeSymbol ParameterAttr;
        public readonly INamedTypeSymbol? CascadingAttr;
        public readonly INamedTypeSymbol? StyleOverride;
        public readonly INamedTypeSymbol? RenderFragment;
        public readonly INamedTypeSymbol? RenderFragmentGeneric;
        public readonly INamedTypeSymbol? RaviaCallbackGeneric;
        public readonly INamedTypeSymbol? UiEvent;
        public readonly INamedTypeSymbol? RaviaCallback;
        public readonly INamedTypeSymbol? InjectAttr;
        public readonly INamedTypeSymbol? RaviaActivatorAttr;
        public readonly INamedTypeSymbol? RaviaScopedAttr;
        public readonly INamedTypeSymbol? ILocalization;
        public readonly EquatableArray<string> GeneratedLocalizationTypes;
        public readonly INamedTypeSymbol? StyleClassId;
        public readonly INamedTypeSymbol? StyleVariantId;
        public readonly INamedTypeSymbol? StyleTargetAttr;
        public readonly INamedTypeSymbol? StyleLibraryAliasAttr;

        public KnownMetadataSymbols(
            INamedTypeSymbol raviaComponent,
            INamedTypeSymbol parameterAttr,
            INamedTypeSymbol? cascadingAttr,
            INamedTypeSymbol? styleOverride,
            INamedTypeSymbol? renderFragment,
            INamedTypeSymbol? renderFragmentGeneric,
            INamedTypeSymbol? raviaCallbackGeneric,
            INamedTypeSymbol? uiEvent,
            INamedTypeSymbol? raviaCallback = null,
            INamedTypeSymbol? injectAttr = null,
            INamedTypeSymbol? raviaActivatorAttr = null,
            INamedTypeSymbol? raviaScopedAttr = null,
            INamedTypeSymbol? iLocalization = null,
            EquatableArray<string> generatedLocalizationTypes = default,
            INamedTypeSymbol? styleClassId = null,
            INamedTypeSymbol? styleVariantId = null,
            INamedTypeSymbol? styleTargetAttr = null,
            INamedTypeSymbol? styleLibraryAliasAttr = null)
        {
            RaviaComponent = raviaComponent;
            ParameterAttr = parameterAttr;
            CascadingAttr = cascadingAttr;
            StyleOverride = styleOverride;
            RenderFragment = renderFragment;
            RenderFragmentGeneric = renderFragmentGeneric;
            RaviaCallbackGeneric = raviaCallbackGeneric;
            UiEvent = uiEvent;
            RaviaCallback = raviaCallback;
            InjectAttr = injectAttr;
            RaviaActivatorAttr = raviaActivatorAttr;
            RaviaScopedAttr = raviaScopedAttr;
            ILocalization = iLocalization;
            GeneratedLocalizationTypes = generatedLocalizationTypes;
            StyleClassId = styleClassId;
            StyleVariantId = styleVariantId;
            StyleTargetAttr = styleTargetAttr;
            StyleLibraryAliasAttr = styleLibraryAliasAttr;
        }
    }

    private static void ExtractM4TypeMembers(
        INamedTypeSymbol cur,
        bool isSelfType,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        foreach (ISymbol member in cur.GetMembers())
        {
            if (!isSelfType && member.DeclaredAccessibility == Accessibility.Private)
            {
                continue;
            }

            if (member is IPropertySymbol prop && !prop.IsStatic)
            {
                RecordSelfMemberFromSymbol(prop.Name, prop.Type, builder);
                if (prop.SetMethod is not null &&
                    symbols.CascadingAttr is not null &&
                    TryGetCascadingAttribute(prop, symbols.CascadingAttr, out string? cascadingName))
                {
                    if (isSelfType ||
                        (!cur.GetMembers("ApplyCascadingParameters").Any(static m => m is IMethodSymbol) &&
                         prop.SetMethod.DeclaredAccessibility != Accessibility.Private))
                    {
                        string propTypeName = prop.Type.ToDisplayString(FullyQualifiedWithNullability);
                        builder.AddCascadingParameter(new CascadingParameterDescriptor(prop.Name, propTypeName, cascadingName), preferExisting: false);
                    }
                    else
                    {
                        builder.HasInheritedCascadingParameters = true;
                    }
                }

                // 1-level member property methods (e.g., Vm.Select(id)).
                ScanMemberTypeKeyedMethods(prop.Name, prop.Type, in symbols, builder);
            }
            else if (member is IFieldSymbol field && !field.IsStatic && !field.IsImplicitlyDeclared)
            {
                RecordSelfMemberFromSymbol(field.Name, field.Type, builder);
                ScanMemberTypeKeyedMethods(field.Name, field.Type, in symbols, builder);
            }
            else if (member is IMethodSymbol method && method.MethodKind == MethodKind.Ordinary)
            {
                if (method.IsStatic)
                {
                    if (method.Parameters.Length == 0 && !method.ReturnsVoid)
                    {
                        builder.AddAsyncZeroArgMethod(method.Name);
                    }
                }
                else
                {
                    if (!isSelfType && string.Equals(method.Name, "ApplyCascadingParameters", StringComparison.Ordinal))
                    {
                        builder.HasInheritedCascadingParameters = true;
                    }

                    RecordKeyedMethodSymbol(method.Name, method, in symbols, builder);
                }
            }
        }
    }

    private static void ScanMemberTypeKeyedMethods(
        string memberName,
        ITypeSymbol memberType,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        ITypeSymbol unwrapped = UnwrapNullable(memberType);
        if (unwrapped.SpecialType != SpecialType.None)
        {
            return;
        }

        if (unwrapped is not INamedTypeSymbol named)
        {
            return;
        }

        var visitedTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        CollectMethodsOnTypeAndBases(memberName, named, in symbols, builder, visitedTypes);
    }

    private static void CollectMethodsOnTypeAndBases(
        string memberName,
        INamedTypeSymbol type,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder,
        HashSet<INamedTypeSymbol> visited)
    {
        for (INamedTypeSymbol? cur = type; cur is not null && cur.SpecialType != SpecialType.System_Object; cur = cur.BaseType)
        {
            if (!visited.Add(cur))
            {
                break;
            }

            foreach (ISymbol m in cur.GetMembers())
            {
                if (m is IMethodSymbol method &&
                    !method.IsStatic &&
                    method.MethodKind == MethodKind.Ordinary &&
                    method.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
                {
                    RecordKeyedMethodSymbol(memberName + "." + method.Name, method, in symbols, builder);
                }
            }
        }

        if (type.TypeKind == TypeKind.Interface)
        {
            foreach (INamedTypeSymbol iface in type.AllInterfaces)
            {
                if (!visited.Add(iface))
                {
                    continue;
                }

                foreach (ISymbol m in iface.GetMembers())
                {
                    if (m is IMethodSymbol method &&
                        !method.IsStatic &&
                        method.MethodKind == MethodKind.Ordinary)
                    {
                        RecordKeyedMethodSymbol(memberName + "." + method.Name, method, in symbols, builder);
                    }
                }
            }
        }
    }

    private static void RecordKeyedMethodSymbol(
        string targetPath,
        IMethodSymbol method,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder) =>
        RecordKeyedMethodSymbolMulti(targetPath, method, in symbols, builder);

    private static void ExtractM4FromCodeBlockSyntax(
        SyntaxNode root,
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder)
    {
        var knownSymbols = compilation is not null
            ? new KnownMetadataSymbols(
                compilation.GetTypeByMetadataName("Ravia.RaviaComponent")!,
                compilation.GetTypeByMetadataName("Ravia.ParameterAttribute")!,
                compilation.GetTypeByMetadataName("Ravia.CascadingParameterAttribute"),
                compilation.GetTypeByMetadataName("Ravia.StyleOverride"),
                compilation.GetTypeByMetadataName("Ravia.RenderFragment"),
                compilation.GetTypeByMetadataName("Ravia.RenderFragment`1"),
                compilation.GetTypeByMetadataName("Ravia.RaviaCallback`1"),
                compilation.GetTypeByMetadataName("Ravia.UiEvent"))
            : default;

        foreach (MemberDeclarationSyntax member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            if (member is PropertyDeclarationSyntax prop)
            {
                string propName = prop.Identifier.ValueText;
                if (!prop.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    RecordSelfMemberFromSyntax(propName, prop.Type, doc, compilation, builder);
                }

                if (TryGetCascadingAttributeSyntax(prop, out string? cascadingName))
                {
                    string resolvedType = ResolveTypeSyntaxWithTypeParams(prop.Type, doc, compilation);
                    builder.AddCascadingParameter(new CascadingParameterDescriptor(propName, resolvedType, cascadingName), preferExisting: true);
                }

                if (HasParameterAttributeSyntax(prop) &&
                    TryExtractGenericTypeArg(prop.Type, "RaviaCallback", out TypeSyntax? cbArgSyntax) &&
                    cbArgSyntax is not null)
                {
                    string resolvedValType = ResolveTypeSyntaxWithTypeParams(cbArgSyntax, doc, compilation);
                    builder.AddTypedCallback(new TypedCallbackDescriptor(propName, resolvedValType), preferExisting: true);
                    if (propName.EndsWith("Changed", StringComparison.Ordinal) &&
                        propName.Length > "Changed".Length)
                    {
                        string boundProp = propName.Substring(0, propName.Length - "Changed".Length);
                        builder.AddBindableCallback(new BindableCallbackDescriptor(boundProp, resolvedValType, propName), preferExisting: true);
                    }
                }

                if (compilation is not null && knownSymbols.RaviaComponent is not null)
                {
                    ITypeSymbol? memberType = ResolveTypeSymbol(prop.Type, doc, compilation);
                    if (memberType is not null)
                    {
                        ScanMemberTypeKeyedMethods(propName, memberType, in knownSymbols, builder);
                    }
                }
            }
            else if (member is FieldDeclarationSyntax field)
            {
                if (!field.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    foreach (VariableDeclaratorSyntax v in field.Declaration.Variables)
                    {
                        RecordSelfMemberFromSyntax(v.Identifier.ValueText, field.Declaration.Type, doc, compilation, builder);
                    }
                }

                if (compilation is not null && knownSymbols.RaviaComponent is not null)
                {
                    ITypeSymbol? memberType = ResolveTypeSymbol(field.Declaration.Type, doc, compilation);
                    if (memberType is not null)
                    {
                        foreach (VariableDeclaratorSyntax v in field.Declaration.Variables)
                        {
                            ScanMemberTypeKeyedMethods(v.Identifier.ValueText, memberType, in knownSymbols, builder);
                        }
                    }
                }
            }
            else if (member is MethodDeclarationSyntax method && method.TypeParameterList is null)
            {
                if (method.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    if (method.ParameterList.Parameters.Count == 0 &&
                        method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword })
                    {
                        builder.AddAsyncZeroArgMethod(method.Identifier.ValueText);
                    }
                }
                else
                {
                    RecordKeyedMethodSyntax(method, doc, compilation, builder);
                }
            }
        }
    }

    private static void RecordKeyedMethodSyntax(
        MethodDeclarationSyntax method,
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder) =>
        RecordKeyedMethodSyntaxMulti(method, doc, compilation, builder);

    private static bool TryGetCascadingAttribute(
        IPropertySymbol prop,
        INamedTypeSymbol cascadingAttrSymbol,
        out string? cascadingName)
    {
        foreach (AttributeData attr in prop.GetAttributes())
        {
            if (attr.AttributeClass is not null &&
                SymbolEqualityComparer.Default.Equals(attr.AttributeClass, cascadingAttrSymbol))
            {
                cascadingName = null;
                foreach (KeyValuePair<string, TypedConstant> named in attr.NamedArguments)
                {
                    if (string.Equals(named.Key, "Name", StringComparison.Ordinal) &&
                        named.Value.Value is string s)
                    {
                        cascadingName = s;
                    }
                }

                return true;
            }
        }

        cascadingName = null;
        return false;
    }

    private static bool TryGetCascadingAttributeSyntax(PropertyDeclarationSyntax prop, out string? cascadingName)
    {
        cascadingName = null;
        for (int i = 0; i < prop.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = prop.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                AttributeSyntax attr = attrs[j];
                string name = attr.Name.ToString();
                if (string.Equals(name, "CascadingParameter", StringComparison.Ordinal) ||
                    string.Equals(name, "CascadingParameterAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".CascadingParameter", StringComparison.Ordinal) ||
                    name.EndsWith(".CascadingParameterAttribute", StringComparison.Ordinal))
                {
                    if (attr.ArgumentList is not null)
                    {
                        foreach (AttributeArgumentSyntax arg in attr.ArgumentList.Arguments)
                        {
                            if (arg.NameEquals is not null &&
                                string.Equals(arg.NameEquals.Name.Identifier.ValueText, "Name", StringComparison.Ordinal) &&
                                arg.Expression is LiteralExpressionSyntax lit &&
                                lit.IsKind(SyntaxKind.StringLiteralExpression))
                            {
                                cascadingName = lit.Token.ValueText;
                            }
                        }
                    }

                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryExtractGenericTypeArg(TypeSyntax typeSyntax, string targetGenericName, out TypeSyntax? argTypeSyntax)
    {
        if (typeSyntax is NullableTypeSyntax nullable)
        {
            typeSyntax = nullable.ElementType;
        }

        GenericNameSyntax? generic = typeSyntax switch
        {
            GenericNameSyntax g => g,
            QualifiedNameSyntax { Right: GenericNameSyntax g } => g,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g,
            _ => null,
        };

        if (generic is not null &&
            string.Equals(generic.Identifier.ValueText, targetGenericName, StringComparison.Ordinal) &&
            generic.TypeArgumentList.Arguments.Count == 1)
        {
            argTypeSyntax = generic.TypeArgumentList.Arguments[0];
            return true;
        }

        argTypeSyntax = null;
        return false;
    }

    private static string ResolveTypeSyntax(TypeSyntax typeSyntax, RazorDocumentModel doc, Compilation? compilation)
    {
        ITypeSymbol? sym = ResolveTypeSymbol(typeSyntax, doc, compilation);
        if (sym is not null)
        {
            return sym.ToDisplayString(FullyQualifiedWithNullability);
        }

        return typeSyntax.ToString().Trim();
    }

    private static ITypeSymbol? ResolveTypeSymbol(TypeSyntax typeSyntax, RazorDocumentModel doc, Compilation? compilation)
    {
        if (compilation is null)
        {
            return null;
        }

        if (typeSyntax is NullableTypeSyntax nullable)
        {
            ITypeSymbol? inner = ResolveTypeSymbol(nullable.ElementType, doc, compilation);
            if (inner is null)
            {
                return null;
            }

            if (inner.IsValueType)
            {
                INamedTypeSymbol nullableDef = compilation.GetSpecialType(SpecialType.System_Nullable_T);
                return nullableDef.Construct(inner);
            }

            return inner.WithNullableAnnotation(NullableAnnotation.Annotated);
        }

        if (typeSyntax is PredefinedTypeSyntax predefined)
        {
            return predefined.Keyword.Kind() switch
            {
                SyntaxKind.IntKeyword => compilation.GetSpecialType(SpecialType.System_Int32),
                SyntaxKind.UIntKeyword => compilation.GetSpecialType(SpecialType.System_UInt32),
                SyntaxKind.LongKeyword => compilation.GetSpecialType(SpecialType.System_Int64),
                SyntaxKind.ULongKeyword => compilation.GetSpecialType(SpecialType.System_UInt64),
                SyntaxKind.ShortKeyword => compilation.GetSpecialType(SpecialType.System_Int16),
                SyntaxKind.UShortKeyword => compilation.GetSpecialType(SpecialType.System_UInt16),
                SyntaxKind.ByteKeyword => compilation.GetSpecialType(SpecialType.System_Byte),
                SyntaxKind.SByteKeyword => compilation.GetSpecialType(SpecialType.System_SByte),
                SyntaxKind.BoolKeyword => compilation.GetSpecialType(SpecialType.System_Boolean),
                SyntaxKind.CharKeyword => compilation.GetSpecialType(SpecialType.System_Char),
                SyntaxKind.FloatKeyword => compilation.GetSpecialType(SpecialType.System_Single),
                SyntaxKind.DoubleKeyword => compilation.GetSpecialType(SpecialType.System_Double),
                SyntaxKind.DecimalKeyword => compilation.GetSpecialType(SpecialType.System_Decimal),
                SyntaxKind.StringKeyword => compilation.GetSpecialType(SpecialType.System_String),
                SyntaxKind.ObjectKeyword => compilation.GetSpecialType(SpecialType.System_Object),
                _ => null,
            };
        }

        if (typeSyntax is ArrayTypeSyntax arrayType)
        {
            ITypeSymbol? elem = ResolveTypeSymbol(arrayType.ElementType, doc, compilation);
            if (elem is null)
            {
                return null;
            }

            ITypeSymbol cur = elem;
            for (int i = arrayType.RankSpecifiers.Count - 1; i >= 0; i--)
            {
                cur = compilation.CreateArrayTypeSymbol(cur, arrayType.RankSpecifiers[i].Rank);
            }

            return cur;
        }

        if (typeSyntax is TupleTypeSyntax tupleType && tupleType.Elements.Count >= 2)
        {
            var elemTypes = System.Collections.Immutable.ImmutableArray.CreateBuilder<ITypeSymbol>(tupleType.Elements.Count);
            var elemNames = System.Collections.Immutable.ImmutableArray.CreateBuilder<string?>(tupleType.Elements.Count);
            bool anyName = false;
            for (int i = 0; i < tupleType.Elements.Count; i++)
            {
                ITypeSymbol? elemSym = ResolveTypeSymbol(tupleType.Elements[i].Type, doc, compilation);
                if (elemSym is null)
                {
                    return null;
                }

                elemTypes.Add(elemSym);
                string? name = tupleType.Elements[i].Identifier.IsKind(SyntaxKind.IdentifierToken)
                    ? tupleType.Elements[i].Identifier.ValueText
                    : null;
                if (name is not null) anyName = true;
                elemNames.Add(name);
            }

            return anyName
                ? compilation.CreateTupleTypeSymbol(elemTypes.MoveToImmutable(), elemNames.MoveToImmutable())
                : compilation.CreateTupleTypeSymbol(elemTypes.MoveToImmutable());
        }

        if (typeSyntax is GenericNameSyntax genericName)
        {
            return ResolveGenericTypeSymbol(null, genericName, doc, compilation);
        }

        if (typeSyntax is QualifiedNameSyntax { Right: GenericNameSyntax qualifiedGeneric } qualified)
        {
            string prefix = qualified.Left.ToString().Trim();
            if (prefix.StartsWith("global::", StringComparison.Ordinal))
            {
                prefix = prefix.Substring("global::".Length);
            }

            return ResolveGenericTypeSymbol(prefix, qualifiedGeneric, doc, compilation);
        }

        string raw = typeSyntax.ToString().Trim();
        if (raw.StartsWith("global::", StringComparison.Ordinal))
        {
            raw = raw.Substring("global::".Length);
        }

        return ResolveMetadataTypeByName(raw, doc, compilation);
    }

    private static ITypeSymbol? ResolveGenericTypeSymbol(
        string? qualifierPrefix,
        GenericNameSyntax genericName,
        RazorDocumentModel doc,
        Compilation compilation)
    {
        int arity = genericName.TypeArgumentList.Arguments.Count;
        string metaName = (qualifierPrefix is null ? string.Empty : qualifierPrefix + ".") +
            genericName.Identifier.ValueText + "`" + arity;
        INamedTypeSymbol? def = ResolveMetadataTypeByName(metaName, doc, compilation);
        if (def is null || def.Arity != arity)
        {
            return null;
        }

        var args = new ITypeSymbol[arity];
        for (int i = 0; i < arity; i++)
        {
            ITypeSymbol? resolvedArg = ResolveTypeSymbol(genericName.TypeArgumentList.Arguments[i], doc, compilation);
            if (resolvedArg is null)
            {
                return null;
            }

            args[i] = resolvedArg;
        }

        return def.Construct(args);
    }

    private static INamedTypeSymbol? ResolveMetadataTypeByName(string metadataName, RazorDocumentModel doc, Compilation compilation)
    {
        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(metadataName);
        if (sym is not null)
        {
            return sym;
        }

        string nsProbe = doc.Namespace;
        while (!string.IsNullOrEmpty(nsProbe))
        {
            sym = compilation.GetTypeByMetadataName(nsProbe + "." + metadataName);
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

            sym = compilation.GetTypeByMetadataName(u + "." + metadataName);
            if (sym is not null)
            {
                return sym;
            }
        }

        sym = compilation.GetTypeByMetadataName("Ravia." + metadataName);
        if (sym is not null)
        {
            return sym;
        }

        sym = compilation.GetTypeByMetadataName("System.Collections.Generic." + metadataName);
        if (sym is not null)
        {
            return sym;
        }

        return compilation.GetTypeByMetadataName("System." + metadataName);
    }

    private static ITypeSymbol UnwrapNullable(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1)
        {
            return named.TypeArguments[0];
        }

        return type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
    }

    private static bool IsUiEventSymbol(ITypeSymbol type, INamedTypeSymbol? uiEventSymbol) =>
        (uiEventSymbol is not null && SymbolEqualityComparer.Default.Equals(type, uiEventSymbol)) ||
        string.Equals(type.Name, "UiEvent", StringComparison.Ordinal);

    private static bool IsTaskLikeReturnType(ITypeSymbol returnType)
    {
        if (returnType is not INamedTypeSymbol named)
        {
            return false;
        }

        string ns = named.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return string.Equals(ns, "System.Threading.Tasks", StringComparison.Ordinal) &&
               (string.Equals(named.Name, "Task", StringComparison.Ordinal) ||
                string.Equals(named.Name, "ValueTask", StringComparison.Ordinal));
    }

    private static bool IsTaskLikeReturnSyntax(string returnTypeText) =>
        string.Equals(returnTypeText, "Task", StringComparison.Ordinal) ||
        string.Equals(returnTypeText, "ValueTask", StringComparison.Ordinal) ||
        returnTypeText.StartsWith("Task<", StringComparison.Ordinal) ||
        returnTypeText.StartsWith("ValueTask<", StringComparison.Ordinal) ||
        returnTypeText.EndsWith(".Task", StringComparison.Ordinal) ||
        returnTypeText.EndsWith(".ValueTask", StringComparison.Ordinal) ||
        returnTypeText.Contains(".Task<", StringComparison.Ordinal) ||
        returnTypeText.Contains(".ValueTask<", StringComparison.Ordinal);

    private sealed partial class ComponentBuilder
    {
        private readonly Dictionary<string, CascadingParameterDescriptor> _cascading = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BindableCallbackDescriptor> _bindables = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TypedCallbackDescriptor> _typedCallbacks = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Path, byte ArgCount, bool TakesEvent), KeyedMethodDescriptor> _keyedMethods = new();
        private readonly HashSet<string> _callbackProperties = new(StringComparer.Ordinal);

        public void AddCallbackProperty(string propertyName) => _callbackProperties.Add(propertyName);

        public void AddTypedCallback(TypedCallbackDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_typedCallbacks.ContainsKey(desc.PropertyName))
            {
                _typedCallbacks[desc.PropertyName] = desc;
            }
        }

        public void AddCascadingParameter(CascadingParameterDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_cascading.ContainsKey(desc.PropertyName))
            {
                _cascading[desc.PropertyName] = desc;
            }
        }

        public void AddBindableCallback(BindableCallbackDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_bindables.ContainsKey(desc.PropertyName))
            {
                _bindables[desc.PropertyName] = desc;
            }
        }

        public void AddKeyedMethod(KeyedMethodDescriptor desc)
        {
            var key = (desc.TargetPath, desc.ArgCount, desc.TakesEvent);
            if (_keyedMethods.TryGetValue(key, out KeyedMethodDescriptor existing))
            {
                if (existing.ArgTypeNames.Equals(desc.ArgTypeNames) &&
                    existing.IsInEvent == desc.IsInEvent)
                {
                    // Same overload discovered in both @code and Compilation: keep highest-fidelity status.
                    if (desc.Status != KeyedMethodStatus.Valid)
                    {
                        _keyedMethods[key] = desc;
                    }

                    return;
                }

                // Distinct overloads on the same (TargetPath, ArgCount, TakesEvent) -> ambiguous (RAV028).
                _keyedMethods[key] = new KeyedMethodDescriptor(
                    desc.TargetPath,
                    desc.TakesEvent,
                    desc.IsInEvent,
                    existing.ArgTypeName,
                    KeyedMethodStatus.AmbiguousOverload,
                    desc.ArgCount,
                    existing.ArgTypeNames);
                return;
            }

            _keyedMethods[key] = desc;
        }

        private ComponentDescriptor BuildWithM4(string assemblyName, string ns, string name, List<FragmentSlotDescriptor> frags)
        {
            var casc = new List<CascadingParameterDescriptor>(_cascading.Count);
            foreach (CascadingParameterDescriptor c in _cascading.Values) casc.Add(c);
            casc.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));

            var binds = new List<BindableCallbackDescriptor>(_bindables.Count);
            foreach (BindableCallbackDescriptor b in _bindables.Values) binds.Add(b);
            binds.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));

            var keyed = new List<KeyedMethodDescriptor>(_keyedMethods.Count);
            foreach (KeyedMethodDescriptor k in _keyedMethods.Values) keyed.Add(k);
            keyed.Sort(static (a, b) =>
            {
                int cmp = StringComparer.Ordinal.Compare(a.TargetPath, b.TargetPath);
                if (cmp != 0) return cmp;
                cmp = a.ArgCount.CompareTo(b.ArgCount);
                return cmp != 0 ? cmp : a.TakesEvent.CompareTo(b.TakesEvent);
            });

            var callbacks = new List<string>(_callbackProperties.Count);
            foreach (string cb in _callbackProperties) callbacks.Add(cb);
            callbacks.Sort(StringComparer.Ordinal);

            var typedCallbacks = new List<TypedCallbackDescriptor>(_typedCallbacks.Count);
            foreach (TypedCallbackDescriptor tc in _typedCallbacks.Values) typedCallbacks.Add(tc);
            typedCallbacks.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));

            return new ComponentDescriptor(
                ns,
                name,
                HasStyleOverrideParameter,
                EquatableArray<FragmentSlotDescriptor>.FromList(frags),
                HasInheritedCascadingParameters,
                EquatableArray<CascadingParameterDescriptor>.FromList(casc),
                EquatableArray<BindableCallbackDescriptor>.FromList(binds),
                EquatableArray<KeyedMethodDescriptor>.FromList(keyed),
                HasCustomBaseClass,
                EquatableArray<string>.FromList(callbacks),
                EquatableArray<TypedCallbackDescriptor>.FromList(typedCallbacks),
                BuildLiteralParameters(),
                BuildInspectableMembers(),
                BuildDiDescriptor(),
                BuildTypeParameters(),
                BuildGenericParameters(),
                BuildSelfMemberTypes(),
                BuildAsyncZeroArgMethods(),
                InheritsError,
                assemblyName,
                IsExternAliasOnly,
                HasStylePublicClassParameter,
                HasStyleVariantParameter,
                HasVariantAsStyleVariantParameter,
                HasNonStyleVariantParameter,
                HasUnstyledParameter,
                StyleTargetKey);
        }
    }
}
