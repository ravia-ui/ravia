using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal enum DiConstructorStatus : byte
{
    Parameterless = 0,
    Valid = 1,
    AmbiguousMultipleCtors = 2,
    AmbiguousMultipleActivators = 3,
    UnsupportedParameterModifier = 4,
}

internal readonly struct DiConstructorParamDescriptor : IEquatable<DiConstructorParamDescriptor>
{
    public readonly string Name;
    public readonly string TypeName;
    public readonly bool IsNullable;
    public readonly bool IsNullableValueType;
    public readonly bool HasDefaultValue;
    public readonly string? DefaultValueExpr;

    public DiConstructorParamDescriptor(
        string name,
        string typeName,
        bool isNullable,
        bool hasDefaultValue,
        string? defaultValueExpr,
        bool isNullableValueType = false)
    {
        Name = name;
        TypeName = typeName;
        IsNullable = isNullable;
        IsNullableValueType = isNullableValueType;
        HasDefaultValue = hasDefaultValue;
        DefaultValueExpr = defaultValueExpr;
    }

    public bool Equals(DiConstructorParamDescriptor other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
        IsNullable == other.IsNullable &&
        IsNullableValueType == other.IsNullableValueType &&
        HasDefaultValue == other.HasDefaultValue &&
        string.Equals(DefaultValueExpr, other.DefaultValueExpr, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is DiConstructorParamDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
            h = (h * 397) ^ (IsNullable ? 1 : 0);
            h = (h * 397) ^ (IsNullableValueType ? 1 : 0);
            h = (h * 397) ^ (HasDefaultValue ? 1 : 0);
            h = (h * 397) ^ (DefaultValueExpr is null ? 0 : StringComparer.Ordinal.GetHashCode(DefaultValueExpr));
            return h;
        }
    }
}

internal readonly struct ConstructorDiDescriptor : IEquatable<ConstructorDiDescriptor>
{
    public static ConstructorDiDescriptor Default => default;

    public readonly DiConstructorStatus Status;
    public readonly EquatableArray<DiConstructorParamDescriptor> Parameters;
    public readonly string? ErrorDetail;

    public ConstructorDiDescriptor(
        DiConstructorStatus status,
        EquatableArray<DiConstructorParamDescriptor> parameters,
        string? errorDetail = null)
    {
        Status = status;
        Parameters = parameters;
        ErrorDetail = errorDetail;
    }

    public bool Equals(ConstructorDiDescriptor other) =>
        Status == other.Status &&
        Parameters.Equals(other.Parameters) &&
        string.Equals(ErrorDetail, other.ErrorDetail, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ConstructorDiDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Status;
            h = (h * 397) ^ Parameters.GetHashCode();
            h = (h * 397) ^ (ErrorDetail is null ? 0 : StringComparer.Ordinal.GetHashCode(ErrorDetail));
            return h;
        }
    }
}

internal readonly struct InjectPropertyDescriptor : IEquatable<InjectPropertyDescriptor>
{
    public readonly string PropertyName;
    public readonly string TypeName;
    public readonly bool IsOptional;
    public readonly bool IsNullableValueType;
    public readonly bool IsLocalization;
    public readonly bool IsInaccessibleSetter;

    public InjectPropertyDescriptor(
        string propertyName,
        string typeName,
        bool isOptional,
        bool isLocalization,
        bool isInaccessibleSetter = false,
        bool isNullableValueType = false)
    {
        PropertyName = propertyName;
        TypeName = typeName;
        IsOptional = isOptional;
        IsNullableValueType = isNullableValueType;
        IsLocalization = isLocalization;
        IsInaccessibleSetter = isInaccessibleSetter;
    }

    public bool Equals(InjectPropertyDescriptor other) =>
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
        IsOptional == other.IsOptional &&
        IsNullableValueType == other.IsNullableValueType &&
        IsLocalization == other.IsLocalization &&
        IsInaccessibleSetter == other.IsInaccessibleSetter;

    public override bool Equals(object? obj) => obj is InjectPropertyDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
            h = (h * 397) ^ (IsOptional ? 1 : 0);
            h = (h * 397) ^ (IsNullableValueType ? 1 : 0);
            h = (h * 397) ^ (IsLocalization ? 1 : 0);
            h = (h * 397) ^ (IsInaccessibleSetter ? 1 : 0);
            return h;
        }
    }
}

internal readonly struct ComponentDiDescriptor : IEquatable<ComponentDiDescriptor>
{
    public static ComponentDiDescriptor Empty => default;

    public readonly ConstructorDiDescriptor Constructor;
    public readonly bool IsScoped;
    public readonly bool HasBaseInjectServicesOverride;
    public readonly EquatableArray<InjectPropertyDescriptor> InjectProperties;

    public ComponentDiDescriptor(
        ConstructorDiDescriptor constructor,
        bool isScoped,
        bool hasBaseInjectServicesOverride,
        EquatableArray<InjectPropertyDescriptor> injectProperties)
    {
        Constructor = constructor;
        IsScoped = isScoped;
        HasBaseInjectServicesOverride = hasBaseInjectServicesOverride;
        InjectProperties = injectProperties;
    }

    public bool Equals(ComponentDiDescriptor other) =>
        Constructor.Equals(other.Constructor) &&
        IsScoped == other.IsScoped &&
        HasBaseInjectServicesOverride == other.HasBaseInjectServicesOverride &&
        InjectProperties.Equals(other.InjectProperties);

    public override bool Equals(object? obj) => obj is ComponentDiDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = Constructor.GetHashCode();
            h = (h * 397) ^ (IsScoped ? 1 : 0);
            h = (h * 397) ^ (HasBaseInjectServicesOverride ? 1 : 0);
            h = (h * 397) ^ InjectProperties.GetHashCode();
            return h;
        }
    }
}

internal readonly partial struct ComponentMetadataTable
{
    private readonly struct DiCandidateCtor
    {
        public readonly bool HasActivator;
        public readonly bool IsImplicitlyDeclared;
        public readonly string? UnsupportedParamName;
        public readonly List<DiConstructorParamDescriptor> Params;

        public DiCandidateCtor(
            bool hasActivator,
            bool isImplicitlyDeclared,
            string? unsupportedParamName,
            List<DiConstructorParamDescriptor> parameters)
        {
            HasActivator = hasActivator;
            IsImplicitlyDeclared = isImplicitlyDeclared;
            UnsupportedParamName = unsupportedParamName;
            Params = parameters;
        }
    }

    private static void ExtractDiFromDocument(
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder,
        CancellationToken ct,
        EquatableArray<string> generatedLocalizationTypes = default)
    {
        // 1. Check @attribute [RaviaScoped] on the .ravia file.
        for (int i = 0; i < doc.Attributes.Length; i++)
        {
            string list = doc.Attributes[i].AttributeList;
            if (list.IndexOf("RaviaScoped", StringComparison.Ordinal) >= 0)
            {
                builder.IsScoped = true;
            }
        }

        // 2. Collect @inject directives (including those merged from _Imports.ravia).
        for (int i = 0; i < doc.Injects.Length; i++)
        {
            RazorInjectDirective inj = doc.Injects[i];
            bool explicitNullable = TryUnwrapNullableSyntaxName(inj.TypeName, out string nonNullType) || inj.IsNullable;
            string resolvedType = ResolveContextTypeName(nonNullType, doc, compilation, generatedLocalizationTypes);
            bool isNullableValueType = explicitNullable && IsValueTypeName(resolvedType, nonNullType, compilation);
            if (explicitNullable && !resolvedType.EndsWith("?", StringComparison.Ordinal))
            {
                resolvedType += "?";
            }

            bool isLoc = IsLocalizationTypeName(nonNullType, compilation, doc, generatedLocalizationTypes);
            builder.AddInjectProperty(
                new InjectPropertyDescriptor(inj.PropertyName, resolvedType, explicitNullable, isLoc, isNullableValueType: isNullableValueType),
                preferExisting: false);
        }

        // 3. Inspect @code blocks for [Inject] properties and explicit constructors.
        for (int i = 0; i < doc.CodeBlocks.Length; i++)
        {
            string code = doc.CodeBlocks[i].Code;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            string wrapped = "class " + doc.ComponentName + " {\n" + code + "\n}";
            SyntaxTree tree = CSharpSyntaxTree.ParseText(wrapped, cancellationToken: ct);
            SyntaxNode root = tree.GetRoot(ct);

            foreach (MemberDeclarationSyntax member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
            {
                if (member.Parent is not ClassDeclarationSyntax parentCls ||
                    !string.Equals(parentCls.Identifier.ValueText, doc.ComponentName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (member is PropertyDeclarationSyntax prop &&
                    !prop.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                    TryGetInjectAttributeSyntax(prop, out bool attrOptional))
                {
                    string rawType = prop.Type.ToString().Trim();
                    bool isNullable = TryUnwrapNullableSyntaxName(rawType, out string nonNullType);
                    string resolvedType = ResolveContextTypeName(nonNullType, doc, compilation, generatedLocalizationTypes);
                    bool isNullableValueType = isNullable && IsValueTypeName(resolvedType, nonNullType, compilation);
                    if (isNullable && !resolvedType.EndsWith("?", StringComparison.Ordinal))
                    {
                        resolvedType += "?";
                    }

                    bool isLoc = IsLocalizationTypeName(nonNullType, compilation, doc, generatedLocalizationTypes);
                    builder.AddInjectProperty(
                        new InjectPropertyDescriptor(
                            prop.Identifier.ValueText,
                            resolvedType,
                            attrOptional || isNullable,
                            isLoc,
                            isNullableValueType: isNullableValueType),
                        preferExisting: false);
                }
                else if (member is ConstructorDeclarationSyntax ctor &&
                         !ctor.Modifiers.Any(SyntaxKind.StaticKeyword) &&
                         IsAccessibleSyntaxConstructor(ctor))
                {
                    bool hasActivator = HasRaviaActivatorSyntax(ctor);
                    string? unsupportedParam = null;
                    var ctorParams = new List<DiConstructorParamDescriptor>(ctor.ParameterList.Parameters.Count);
                    for (int p = 0; p < ctor.ParameterList.Parameters.Count; p++)
                    {
                        ParameterSyntax ps = ctor.ParameterList.Parameters[p];
                        if (HasUnsupportedCtorModifierSyntax(ps))
                        {
                            unsupportedParam ??= ps.Identifier.ValueText;
                            continue;
                        }

                        string pRawType = ps.Type?.ToString().Trim() ?? "object";
                        bool pNullable = TryUnwrapNullableSyntaxName(pRawType, out string pNonNull);
                        string pResolved = ResolveContextTypeName(pNonNull, doc, compilation, generatedLocalizationTypes);
                        bool pNullableValue = pNullable && IsValueTypeName(pResolved, pNonNull, compilation);
                        if (pNullable && !pResolved.EndsWith("?", StringComparison.Ordinal))
                        {
                            pResolved += "?";
                        }

                        bool hasDefault = ps.Default is not null;
                        string? defaultExpr = ps.Default?.Value.ToString().Trim();
                        ctorParams.Add(new DiConstructorParamDescriptor(
                            ps.Identifier.ValueText,
                            pResolved,
                            pNullable,
                            hasDefault,
                            defaultExpr,
                            pNullableValue));
                    }

                    builder.AddCodeBlockConstructor(new DiCandidateCtor(hasActivator, isImplicitlyDeclared: false, unsupportedParam, ctorParams));
                }
            }
        }
    }

    private static void ExtractDiFromTypeSymbol(
        INamedTypeSymbol type,
        Compilation compilation,
        in KnownMetadataSymbols symbols,
        HashSet<(string Namespace, string Name)> knownRaviaPartials,
        HashSet<(string Namespace, string Name)> peerRaviaInjectOwners,
        ComponentBuilder builder)
    {
        // 1. [RaviaScoped] check on type and base classes.
        if (symbols.RaviaScopedAttr is not null)
        {
            for (INamedTypeSymbol? cur = type; cur is not null && !SymbolEqualityComparer.Default.Equals(cur, symbols.RaviaComponent); cur = cur.BaseType)
            {
                if (HasAttribute(cur, symbols.RaviaScopedAttr))
                {
                    builder.IsScoped = true;
                    break;
                }
            }
        }

        // 2. Constructors on target type (including C# primary constructors).
        var symbolCtors = new List<DiCandidateCtor>();
        foreach (IMethodSymbol ctor in type.InstanceConstructors)
        {
            if (ctor.IsStatic || !compilation.IsSymbolAccessibleWithin(ctor, compilation.Assembly))
            {
                continue;
            }

            bool hasActivator = symbols.RaviaActivatorAttr is not null && HasAttribute(ctor, symbols.RaviaActivatorAttr);
            string? unsupportedParam = null;
            var ctorParams = new List<DiConstructorParamDescriptor>(ctor.Parameters.Length);
            for (int p = 0; p < ctor.Parameters.Length; p++)
            {
                IParameterSymbol ps = ctor.Parameters[p];
                if (ps.RefKind != RefKind.None || ps.IsParams)
                {
                    unsupportedParam ??= ps.Name;
                    continue;
                }

                string typeName = Ravia.Compiler.Localization.GeneratedLocalizationTypeResolver.ResolveSymbolTypeName(
                    ps.Type, ps.NullableAnnotation == NullableAnnotation.Annotated, symbols.GeneratedLocalizationTypes, FullyQualifiedWithNullability, out _);
                bool isNullableValueType = ps.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                bool isNullable = ps.NullableAnnotation == NullableAnnotation.Annotated || isNullableValueType;
                bool hasDefault = ps.HasExplicitDefaultValue;
                string? defaultExpr = hasDefault ? FormatDefaultValueLiteral(ps) : null;
                ctorParams.Add(new DiConstructorParamDescriptor(ps.Name, typeName, isNullable, hasDefault, defaultExpr, isNullableValueType));
            }

            symbolCtors.Add(new DiCandidateCtor(hasActivator, ctor.IsImplicitlyDeclared, unsupportedParam, ctorParams));
        }

        builder.ResolveConstructors(symbolCtors);

        // 3. [Inject] properties on self & intermediate C# base classes (stopping at explicit InjectServices override or peer .ravia base with @inject/[Inject]).
        if (symbols.InjectAttr is null)
        {
            return;
        }

        IAssemblySymbol selfAssembly = type.ContainingAssembly;
        string selfNs = type.ContainingNamespace is { IsGlobalNamespace: false } sns
            ? sns.ToDisplayString()
            : string.Empty;
        for (INamedTypeSymbol? cur = type; cur is not null && !SymbolEqualityComparer.Default.Equals(cur, symbols.RaviaComponent); cur = cur.BaseType)
        {
            bool isSelfType = SymbolEqualityComparer.Default.Equals(cur, type);
            if (!isSelfType)
            {
                if (DeclaresInjectServicesOverride(cur))
                {
                    builder.HasBaseInjectServicesOverride = true;
                    break;
                }

                string baseNs = cur.ContainingNamespace is { IsGlobalNamespace: false } bns
                    ? bns.ToDisplayString()
                    : string.Empty;
                if (peerRaviaInjectOwners.Contains((baseNs, cur.Name)) ||
                    (knownRaviaPartials.Contains((baseNs, cur.Name)) && DeclaresAnyInjectProperty(cur, symbols.InjectAttr)) ||
                    (cur.TypeKind == TypeKind.Error &&
                     (peerRaviaInjectOwners.Contains((selfNs, cur.Name)) ||
                      HasPeerInjectOwnerByName(peerRaviaInjectOwners, cur.Name))))
                {
                    builder.HasBaseInjectServicesOverride = true;
                    break;
                }
            }

            bool sameAssembly = SymbolEqualityComparer.Default.Equals(cur.ContainingAssembly, selfAssembly);
            foreach (ISymbol member in cur.GetMembers())
            {
                if (member is not IPropertySymbol prop || prop.IsStatic || prop.IsIndexer)
                {
                    continue;
                }

                if (!TryGetInjectAttribute(prop, symbols.InjectAttr, out bool attrOptional))
                {
                    continue;
                }

                bool isNullableValueType = prop.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                bool isNullable = prop.NullableAnnotation == NullableAnnotation.Annotated || isNullableValueType;
                string typeName = Ravia.Compiler.Localization.GeneratedLocalizationTypeResolver.ResolveSymbolTypeName(
                    prop.Type, isNullable, symbols.GeneratedLocalizationTypes, FullyQualifiedWithNullability, out bool isResolvedGenLoc);
                bool isLoc = isResolvedGenLoc || IsLocalizationTypeSymbol(prop.Type, symbols.ILocalization);

                bool setterAccessible;
                if (prop.SetMethod is null)
                {
                    setterAccessible = false;
                }
                else if (isSelfType)
                {
                    setterAccessible = true;
                }
                else
                {
                    Accessibility acc = prop.SetMethod.DeclaredAccessibility;
                    setterAccessible = acc is Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal ||
                        (acc == Accessibility.Internal && sameAssembly);
                }

                builder.AddInjectProperty(
                    new InjectPropertyDescriptor(
                        prop.Name,
                        typeName,
                        attrOptional || isNullable,
                        isLoc,
                        isInaccessibleSetter: !setterAccessible,
                        isNullableValueType: isNullableValueType),
                    preferExisting: !isSelfType);
            }
        }
    }

    private static bool DeclaresInjectServicesOverride(INamedTypeSymbol type)
    {
        foreach (ISymbol member in type.GetMembers("InjectServices"))
        {
            if (member is IMethodSymbol m &&
                !m.IsStatic &&
                m.MethodKind == MethodKind.Ordinary &&
                m.Parameters.Length == 1 &&
                string.Equals(m.Parameters[0].Type.ToDisplayString(), "System.IServiceProvider", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAttribute(ISymbol symbol, INamedTypeSymbol attrSymbol)
    {
        foreach (AttributeData attr in symbol.GetAttributes())
        {
            if (attr.AttributeClass is not null &&
                SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attrSymbol))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryGetInjectAttribute(IPropertySymbol prop, INamedTypeSymbol? injectAttrSymbol, out bool optional)
    {
        optional = false;
        if (injectAttrSymbol is null)
        {
            return false;
        }

        foreach (AttributeData attr in prop.GetAttributes())
        {
            if (attr.AttributeClass is null ||
                !SymbolEqualityComparer.Default.Equals(attr.AttributeClass, injectAttrSymbol))
            {
                continue;
            }

            foreach (KeyValuePair<string, TypedConstant> named in attr.NamedArguments)
            {
                if (string.Equals(named.Key, "Optional", StringComparison.Ordinal) &&
                    named.Value.Value is bool b)
                {
                    optional = b;
                }
            }

            return true;
        }

        return false;
    }

    internal static bool TryGetInjectAttributeSyntax(PropertyDeclarationSyntax prop, out bool optional)
    {
        optional = false;
        for (int i = 0; i < prop.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = prop.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (string.Equals(name, "Inject", StringComparison.Ordinal) ||
                    string.Equals(name, "InjectAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".Inject", StringComparison.Ordinal) ||
                    name.EndsWith(".InjectAttribute", StringComparison.Ordinal))
                {
                    if (attrs[j].ArgumentList is { } argList)
                    {
                        for (int a = 0; a < argList.Arguments.Count; a++)
                        {
                            AttributeArgumentSyntax arg = argList.Arguments[a];
                            if (arg.NameEquals is not null &&
                                string.Equals(arg.NameEquals.Name.Identifier.ValueText, "Optional", StringComparison.Ordinal) &&
                                string.Equals(arg.Expression.ToString().Trim(), "true", StringComparison.Ordinal))
                            {
                                optional = true;
                            }
                        }
                    }

                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsAccessibleSyntaxConstructor(ConstructorDeclarationSyntax ctor)
    {
        for (int i = 0; i < ctor.Modifiers.Count; i++)
        {
            SyntaxKind kind = ctor.Modifiers[i].Kind();
            if (kind is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasRaviaActivatorSyntax(ConstructorDeclarationSyntax ctor)
    {
        for (int i = 0; i < ctor.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = ctor.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (string.Equals(name, "RaviaActivator", StringComparison.Ordinal) ||
                    string.Equals(name, "RaviaActivatorAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".RaviaActivator", StringComparison.Ordinal) ||
                    name.EndsWith(".RaviaActivatorAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasUnsupportedCtorModifierSyntax(ParameterSyntax ps)
    {
        for (int i = 0; i < ps.Modifiers.Count; i++)
        {
            SyntaxKind k = ps.Modifiers[i].Kind();
            if (k is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword or SyntaxKind.ParamsKeyword)
            {
                return true;
            }
        }

        return false;
    }

    private static bool DeclaresAnyInjectProperty(INamedTypeSymbol type, INamedTypeSymbol? injectAttr)
    {
        if (injectAttr is null)
        {
            return false;
        }

        foreach (ISymbol member in type.GetMembers())
        {
            if (member is IPropertySymbol prop &&
                !prop.IsStatic &&
                !prop.IsIndexer &&
                TryGetInjectAttribute(prop, injectAttr, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryUnwrapNullableSyntaxName(string rawType, out string unwrapped)
    {
        string trimmed = rawType.Trim();
        if (trimmed.EndsWith("?", StringComparison.Ordinal))
        {
            unwrapped = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();
            return true;
        }

        string candidate = trimmed;
        if (candidate.StartsWith("global::", StringComparison.Ordinal))
        {
            candidate = candidate.Substring("global::".Length);
        }

        if (candidate.StartsWith("System.", StringComparison.Ordinal))
        {
            candidate = candidate.Substring("System.".Length);
        }

        if (candidate.StartsWith("Nullable<", StringComparison.Ordinal) &&
            candidate.EndsWith(">", StringComparison.Ordinal))
        {
            unwrapped = candidate.Substring("Nullable<".Length, candidate.Length - "Nullable<".Length - 1).Trim();
            return true;
        }

        unwrapped = trimmed;
        return false;
    }

    private static bool IsValueTypeName(string resolvedType, string nonNullType, Compilation? compilation)
    {
        switch (nonNullType)
        {
            case "bool":
            case "byte":
            case "sbyte":
            case "short":
            case "ushort":
            case "int":
            case "uint":
            case "long":
            case "ulong":
            case "float":
            case "double":
            case "decimal":
            case "char":
            case "nint":
            case "nuint":
                return true;
        }

        if (compilation is not null)
        {
            string metaName = resolvedType.StartsWith("global::", StringComparison.Ordinal)
                ? resolvedType.Substring("global::".Length)
                : resolvedType;
            INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(metaName);
            if (sym is not null)
            {
                return sym.IsValueType;
            }
        }

        return false;
    }

    private static bool HasPeerInjectOwnerByName(
        HashSet<(string Namespace, string Name)> peerOwners,
        string name)
    {
        foreach ((string _, string ownerName) in peerOwners)
        {
            if (string.Equals(ownerName, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLocalizationTypeSymbol(ITypeSymbol type, INamedTypeSymbol? iLocalizationSymbol)
    {
        if (iLocalizationSymbol is null)
        {
            return false;
        }

        ITypeSymbol unwrapped = UnwrapNullable(type);
        if (SymbolEqualityComparer.Default.Equals(unwrapped, iLocalizationSymbol))
        {
            return true;
        }

        if (unwrapped is INamedTypeSymbol named)
        {
            foreach (INamedTypeSymbol iface in named.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(iface, iLocalizationSymbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsLocalizationTypeName(string nonNullType, Compilation? compilation, RazorDocumentModel doc, EquatableArray<string> generatedLocalizationTypes = default)
    {
        if (Ravia.Compiler.Localization.GeneratedLocalizationTypeResolver.IsGeneratedLocalizationTypeName(nonNullType, doc, generatedLocalizationTypes)) return true;

        if (string.Equals(nonNullType, "ILocalization", StringComparison.Ordinal) ||
            string.Equals(nonNullType, "Ravia.ILocalization", StringComparison.Ordinal) ||
            string.Equals(nonNullType, "global::Ravia.ILocalization", StringComparison.Ordinal) ||
            string.Equals(nonNullType, "RaviaLocalization", StringComparison.Ordinal) ||
            string.Equals(nonNullType, "Ravia.RaviaLocalization", StringComparison.Ordinal) ||
            string.Equals(nonNullType, "global::Ravia.RaviaLocalization", StringComparison.Ordinal))
        {
            return true;
        }

        if (compilation is not null)
        {
            INamedTypeSymbol? locSym = compilation.GetTypeByMetadataName("Ravia.ILocalization");
            if (locSym is not null)
            {
                string resolved = ResolveContextTypeName(nonNullType, doc, compilation);
                string metaName = resolved.StartsWith("global::", StringComparison.Ordinal)
                    ? resolved.Substring("global::".Length)
                    : resolved;
                INamedTypeSymbol? resolvedSym = compilation.GetTypeByMetadataName(metaName);
                if (resolvedSym is not null)
                {
                    return IsLocalizationTypeSymbol(resolvedSym, locSym);
                }
            }
        }

        return false;
    }

    private static string FormatDefaultValueLiteral(IParameterSymbol param)
    {
        string typeName = param.Type.ToDisplayString(FullyQualifiedWithNullability);
        object? val = param.ExplicitDefaultValue;
        if (val is null)
        {
            return $"default({typeName})";
        }

        ITypeSymbol underlying = UnwrapNullable(param.Type);
        if (underlying.TypeKind == TypeKind.Enum)
        {
            string enumType = underlying.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            string rawNum = Convert.ToString(val, CultureInfo.InvariantCulture) ?? "0";
            return $"({enumType})({rawNum})";
        }

        return val switch
        {
            bool b => b ? "true" : "false",
            string s => SymbolDisplay.FormatLiteral(s, quote: true),
            char c => SymbolDisplay.FormatLiteral(c, quote: true),
            float f => float.IsNaN(f) ? "float.NaN"
                : float.IsPositiveInfinity(f) ? "float.PositiveInfinity"
                : float.IsNegativeInfinity(f) ? "float.NegativeInfinity"
                : f.ToString("R", CultureInfo.InvariantCulture) + "f",
            double d => double.IsNaN(d) ? "double.NaN"
                : double.IsPositiveInfinity(d) ? "double.PositiveInfinity"
                : double.IsNegativeInfinity(d) ? "double.NegativeInfinity"
                : d.ToString("R", CultureInfo.InvariantCulture) + "d",
            decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
            long l => l.ToString(CultureInfo.InvariantCulture) + "L",
            ulong ul => ul.ToString(CultureInfo.InvariantCulture) + "UL",
            uint ui => ui.ToString(CultureInfo.InvariantCulture) + "u",
            byte by => "(byte)" + by.ToString(CultureInfo.InvariantCulture),
            sbyte sb => "(sbyte)" + sb.ToString(CultureInfo.InvariantCulture),
            short sh => "(short)" + sh.ToString(CultureInfo.InvariantCulture),
            ushort us => "(ushort)" + us.ToString(CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            _ => $"default({typeName})",
        };
    }

    private sealed partial class ComponentBuilder
    {
        private readonly Dictionary<string, InjectPropertyDescriptor> _injectProperties = new(StringComparer.Ordinal);
        private readonly List<DiCandidateCtor> _codeBlockCtors = new();
        private ConstructorDiDescriptor _constructorDi;

        public bool IsScoped;
        public bool HasBaseInjectServicesOverride;
        public bool HasInjectProperties => _injectProperties.Count > 0;

        public void AddInjectProperty(InjectPropertyDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_injectProperties.ContainsKey(desc.PropertyName))
            {
                _injectProperties[desc.PropertyName] = desc;
            }
        }

        public void AddCodeBlockConstructor(DiCandidateCtor ctor)
        {
            _codeBlockCtors.Add(ctor);
        }

        public void ResolveConstructors(List<DiCandidateCtor> symbolCtors)
        {
            // Combine symbol ctors and @code block ctors; drop implicit parameterless ctor if any explicit ctor exists.
            var combined = new List<DiCandidateCtor>(symbolCtors.Count + _codeBlockCtors.Count);
            bool hasExplicit = _codeBlockCtors.Count > 0;
            for (int i = 0; i < symbolCtors.Count; i++)
            {
                if (!symbolCtors[i].IsImplicitlyDeclared)
                {
                    hasExplicit = true;
                }
            }

            for (int i = 0; i < symbolCtors.Count; i++)
            {
                if (hasExplicit && symbolCtors[i].IsImplicitlyDeclared)
                {
                    continue;
                }

                combined.Add(symbolCtors[i]);
            }

            for (int i = 0; i < _codeBlockCtors.Count; i++)
            {
                combined.Add(_codeBlockCtors[i]);
            }

            _constructorDi = SelectDiConstructor(combined);
        }

        private static ConstructorDiDescriptor SelectDiConstructor(List<DiCandidateCtor> candidates)
        {
            if (candidates.Count == 0)
            {
                return ConstructorDiDescriptor.Default;
            }

            var activators = new List<DiCandidateCtor>(2);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].HasActivator)
                {
                    activators.Add(candidates[i]);
                }
            }

            DiCandidateCtor chosen;
            if (activators.Count > 1)
            {
                return new ConstructorDiDescriptor(
                    DiConstructorStatus.AmbiguousMultipleActivators,
                    EquatableArray<DiConstructorParamDescriptor>.Empty,
                    "multiple constructors marked with '[RaviaActivator]'");
            }

            if (activators.Count == 1)
            {
                chosen = activators[0];
            }
            else if (candidates.Count > 1)
            {
                return new ConstructorDiDescriptor(
                    DiConstructorStatus.AmbiguousMultipleCtors,
                    EquatableArray<DiConstructorParamDescriptor>.Empty,
                    $"{candidates.Count} accessible constructors");
            }
            else
            {
                chosen = candidates[0];
            }

            if (chosen.UnsupportedParamName is not null)
            {
                return new ConstructorDiDescriptor(
                    DiConstructorStatus.UnsupportedParameterModifier,
                    EquatableArray<DiConstructorParamDescriptor>.Empty,
                    chosen.UnsupportedParamName);
            }

            if (chosen.Params.Count == 0)
            {
                return ConstructorDiDescriptor.Default;
            }

            return new ConstructorDiDescriptor(
                DiConstructorStatus.Valid,
                EquatableArray<DiConstructorParamDescriptor>.FromList(chosen.Params));
        }

        private ComponentDiDescriptor BuildDiDescriptor()
        {
            if (_constructorDi.Status == DiConstructorStatus.Parameterless && _codeBlockCtors.Count > 0)
            {
                ResolveConstructors(new List<DiCandidateCtor>(0));
            }

            var list = new List<InjectPropertyDescriptor>(_injectProperties.Count);
            foreach (InjectPropertyDescriptor p in _injectProperties.Values)
            {
                list.Add(p);
            }

            list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));
            return new ComponentDiDescriptor(
                _constructorDi,
                IsScoped,
                HasBaseInjectServicesOverride,
                EquatableArray<InjectPropertyDescriptor>.FromList(list));
        }
    }
}
