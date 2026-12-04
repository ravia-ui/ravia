using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal enum InspectableMemberKind : byte
{
    Parameter = 0,
    CascadingParameter = 1,
    Property = 2,
    Field = 3,
}

internal enum InspectableCollectionMode : byte
{
    None = 0,
    CountProperty = 1,
    LengthProperty = 2,
}

internal readonly struct InspectableMemberDescriptor : IEquatable<InspectableMemberDescriptor>
{
    public readonly string Name;
    public readonly InspectableMemberKind Kind;
    public readonly string TypeDisplay;
    public readonly bool IsProperty;
    public readonly bool IsMaskedSecret;
    public readonly InspectableCollectionMode CollectionMode;
    public readonly bool IsReferenceOrNullable;

    public InspectableMemberDescriptor(
        string name,
        InspectableMemberKind kind,
        string typeDisplay,
        bool isProperty,
        bool isMaskedSecret,
        InspectableCollectionMode collectionMode,
        bool isReferenceOrNullable)
    {
        Name = name;
        Kind = kind;
        TypeDisplay = typeDisplay;
        IsProperty = isProperty;
        IsMaskedSecret = isMaskedSecret;
        CollectionMode = collectionMode;
        IsReferenceOrNullable = isReferenceOrNullable;
    }

    public bool Equals(InspectableMemberDescriptor other) =>
        Kind == other.Kind &&
        IsProperty == other.IsProperty &&
        IsMaskedSecret == other.IsMaskedSecret &&
        CollectionMode == other.CollectionMode &&
        IsReferenceOrNullable == other.IsReferenceOrNullable &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(TypeDisplay, other.TypeDisplay, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is InspectableMemberDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (int)Kind;
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TypeDisplay);
            h = (h * 397) ^ (IsProperty ? 1 : 0);
            h = (h * 397) ^ (IsMaskedSecret ? 1 : 0);
            h = (h * 397) ^ (int)CollectionMode;
            h = (h * 397) ^ (IsReferenceOrNullable ? 1 : 0);
            return h;
        }
    }
}

internal readonly partial struct ComponentMetadataTable
{
    private static readonly SymbolDisplayFormat ShortTypeFormat =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static void ExtractDiagnosticsTypeMembers(
        INamedTypeSymbol cur,
        bool isSelfType,
        IAssemblySymbol selfAssembly,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        if (cur.SpecialType == SpecialType.System_Object)
        {
            return;
        }

        bool sameAssembly = SymbolEqualityComparer.Default.Equals(cur.ContainingAssembly, selfAssembly);
        foreach (ISymbol member in cur.GetMembers())
        {
            if (member.IsStatic || member.IsImplicitlyDeclared)
            {
                continue;
            }

            if (!isSelfType &&
                (member.DeclaredAccessibility is Accessibility.Private or Accessibility.ProtectedAndInternal ||
                 (member.DeclaredAccessibility == Accessibility.Internal && !sameAssembly)))
            {
                continue;
            }

            if (member is IPropertySymbol prop)
            {
                if (prop.IsIndexer || prop.Parameters.Length > 0 || prop.GetMethod is null || !prop.ExplicitInterfaceImplementations.IsEmpty)
                {
                    continue;
                }

                if (!isSelfType &&
                    (prop.GetMethod.DeclaredAccessibility is Accessibility.Private or Accessibility.ProtectedAndInternal ||
                     (prop.GetMethod.DeclaredAccessibility == Accessibility.Internal && !sameAssembly)))
                {
                    continue;
                }

                if (TryGetInjectAttribute(prop, symbols.InjectAttr, out _))
                {
                    continue;
                }

                if (ShouldSkipInspectableTypeSymbol(prop.Type, in symbols))
                {
                    continue;
                }

                InspectableMemberKind kind = InspectableMemberKind.Property;
                if (HasParameterAttribute(prop, symbols.ParameterAttr))
                {
                    kind = InspectableMemberKind.Parameter;
                }
                else if (symbols.CascadingAttr is not null && TryGetCascadingAttribute(prop, symbols.CascadingAttr, out _))
                {
                    kind = InspectableMemberKind.CascadingParameter;
                }

                string typeDisplay = prop.Type.ToDisplayString(ShortTypeFormat);
                InspectableCollectionMode colMode = ClassifySymbolCollectionMode(prop.Type);
                bool isRefOrNull = prop.Type.IsReferenceType ||
                    prop.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                builder.AddInspectableMember(
                    new InspectableMemberDescriptor(
                        prop.Name,
                        kind,
                        typeDisplay,
                        isProperty: true,
                        isMaskedSecret: IsSecretMemberName(prop.Name),
                        colMode,
                        isRefOrNull),
                    preferExisting: !isSelfType);
            }
            else if (member is IFieldSymbol field)
            {
                if (field.IsConst || field.AssociatedSymbol is not null)
                {
                    continue;
                }

                if (ShouldSkipInspectableTypeSymbol(field.Type, in symbols))
                {
                    continue;
                }

                string typeDisplay = field.Type.ToDisplayString(ShortTypeFormat);
                InspectableCollectionMode colMode = ClassifySymbolCollectionMode(field.Type);
                bool isRefOrNull = field.Type.IsReferenceType ||
                    field.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                builder.AddInspectableMember(
                    new InspectableMemberDescriptor(
                        field.Name,
                        InspectableMemberKind.Field,
                        typeDisplay,
                        isProperty: false,
                        isMaskedSecret: IsSecretMemberName(field.Name),
                        colMode,
                        isRefOrNull),
                    preferExisting: !isSelfType);
            }
        }
    }

    private static void ExtractDiagnosticsFromCodeBlockSyntax(SyntaxNode root, ComponentBuilder builder)
    {
        foreach (MemberDeclarationSyntax member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            // Only direct members of the synthetic __RaviaProbe wrapper (never nested helper classes/structs).
            if (member.Parent is not ClassDeclarationSyntax parentCls ||
                !string.Equals(parentCls.Identifier.ValueText, "__RaviaProbe", StringComparison.Ordinal))
            {
                continue;
            }

            if (member.Modifiers.Any(SyntaxKind.StaticKeyword) ||
                member.Modifiers.Any(SyntaxKind.ConstKeyword))
            {
                continue;
            }

            if (member is PropertyDeclarationSyntax prop)
            {
                if (prop.ExplicitInterfaceSpecifier is not null ||
                    !IsReadablePropertySyntax(prop) ||
                    TryGetInjectAttributeSyntax(prop, out _) ||
                    ShouldSkipInspectableTypeSyntax(prop.Type))
                {
                    continue;
                }

                InspectableMemberKind kind = InspectableMemberKind.Property;
                if (HasParameterAttributeSyntax(prop))
                {
                    kind = InspectableMemberKind.Parameter;
                }
                else if (HasCascadingParameterAttributeSyntax(prop))
                {
                    kind = InspectableMemberKind.CascadingParameter;
                }

                string name = prop.Identifier.ValueText;
                string typeText = prop.Type.ToString().Trim();
                ClassifySyntaxCollectionMode(prop.Type, typeText, out InspectableCollectionMode colMode, out bool isRefOrNull);
                builder.AddInspectableMember(
                    new InspectableMemberDescriptor(
                        name,
                        kind,
                        typeText,
                        isProperty: true,
                        isMaskedSecret: IsSecretMemberName(name),
                        colMode,
                        isRefOrNull),
                    preferExisting: false);
            }
            else if (member is FieldDeclarationSyntax fieldDecl)
            {
                TypeSyntax fieldType = fieldDecl.Declaration.Type;
                if (ShouldSkipInspectableTypeSyntax(fieldType))
                {
                    continue;
                }

                string typeText = fieldType.ToString().Trim();
                ClassifySyntaxCollectionMode(fieldType, typeText, out InspectableCollectionMode colMode, out bool isRefOrNull);
                SeparatedSyntaxList<VariableDeclaratorSyntax> vars = fieldDecl.Declaration.Variables;
                for (int i = 0; i < vars.Count; i++)
                {
                    string name = vars[i].Identifier.ValueText;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    builder.AddInspectableMember(
                        new InspectableMemberDescriptor(
                            name,
                            InspectableMemberKind.Field,
                            typeText,
                            isProperty: false,
                            isMaskedSecret: IsSecretMemberName(name),
                            colMode,
                            isRefOrNull),
                        preferExisting: false);
                }
            }
        }
    }

    private static bool ShouldSkipInspectableTypeSymbol(ITypeSymbol type, in KnownMetadataSymbols symbols)
    {
        if (type.IsRefLikeType ||
            type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Delegate or TypeKind.Error)
        {
            return true;
        }

        ITypeSymbol unwrapped = type;
        if (unwrapped is INamedTypeSymbol nullable &&
            nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            nullable.TypeArguments.Length == 1)
        {
            unwrapped = nullable.TypeArguments[0];
        }

        if (symbols.RenderFragment is not null && SymbolEqualityComparer.Default.Equals(unwrapped, symbols.RenderFragment))
        {
            return true;
        }

        if (symbols.RaviaCallback is not null && SymbolEqualityComparer.Default.Equals(unwrapped, symbols.RaviaCallback))
        {
            return true;
        }

        if (unwrapped is INamedTypeSymbol named)
        {
            if (named.IsGenericType)
            {
                if (symbols.RenderFragmentGeneric is not null &&
                    SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, symbols.RenderFragmentGeneric))
                {
                    return true;
                }

                if (symbols.RaviaCallbackGeneric is not null &&
                    SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, symbols.RaviaCallbackGeneric))
                {
                    return true;
                }
            }

            if (string.Equals(named.Name, "UiCommand", StringComparison.Ordinal) ||
                string.Equals(named.Name, "CancellationTokenSource", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static InspectableCollectionMode ClassifySymbolCollectionMode(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String)
        {
            return InspectableCollectionMode.None;
        }

        if (type.TypeKind == TypeKind.Array)
        {
            return InspectableCollectionMode.LengthProperty;
        }

        if (type is INamedTypeSymbol named)
        {
            if (HasPublicIntCountProperty(named))
            {
                foreach (INamedTypeSymbol iface in named.AllInterfaces)
                {
                    if (iface.Name is "IEnumerable" or "ICollection" or "IReadOnlyCollection")
                    {
                        return InspectableCollectionMode.CountProperty;
                    }
                }

                if (named.Name is "ICollection" or "IReadOnlyCollection" or "IList" or "IReadOnlyList" or "IDictionary" or "IReadOnlyDictionary" or "ISet" or "IReadOnlySet")
                {
                    return InspectableCollectionMode.CountProperty;
                }
            }
        }

        return InspectableCollectionMode.None;
    }

    private static bool HasPublicIntCountProperty(INamedTypeSymbol named)
    {
        for (INamedTypeSymbol? cur = named; cur is not null; cur = cur.BaseType)
        {
            foreach (ISymbol m in cur.GetMembers("Count"))
            {
                if (m is IPropertySymbol { IsStatic: false, GetMethod.DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_Int32 })
                {
                    return true;
                }
            }
        }

        foreach (INamedTypeSymbol iface in named.AllInterfaces)
        {
            foreach (ISymbol m in iface.GetMembers("Count"))
            {
                if (m is IPropertySymbol { IsStatic: false, GetMethod.DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_Int32 })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsReadablePropertySyntax(PropertyDeclarationSyntax prop)
    {
        if (prop.ExpressionBody is not null)
        {
            return true;
        }

        if (prop.AccessorList is null)
        {
            return false;
        }

        AccessorListSyntax accessors = prop.AccessorList;
        for (int i = 0; i < accessors.Accessors.Count; i++)
        {
            if (accessors.Accessors[i].IsKind(SyntaxKind.GetAccessorDeclaration))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCascadingParameterAttributeSyntax(PropertyDeclarationSyntax prop)
    {
        for (int i = 0; i < prop.AttributeLists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = prop.AttributeLists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (string.Equals(name, "CascadingParameter", StringComparison.Ordinal) ||
                    string.Equals(name, "CascadingParameterAttribute", StringComparison.Ordinal) ||
                    name.EndsWith(".CascadingParameter", StringComparison.Ordinal) ||
                    name.EndsWith(".CascadingParameterAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ShouldSkipInspectableTypeSyntax(TypeSyntax typeSyntax)
    {
        if (typeSyntax is PointerTypeSyntax or FunctionPointerTypeSyntax or RefTypeSyntax)
        {
            return true;
        }

        TypeSyntax core = typeSyntax is NullableTypeSyntax n ? n.ElementType : typeSyntax;
        string raw = core.ToString().Trim();
        string shortName = ExtractShortGenericOrSimpleName(raw);
        return shortName is "Span"
            or "ReadOnlySpan"
            or "FrameBuilder"
            or "ArenaInterpolatedStringHandler"
            or "Utf8JsonReader"
            or "RenderFragment"
            or "RaviaCallback"
            or "UiCommand"
            or "Action"
            or "Func"
            or "EventHandler"
            or "PropertyChangedEventHandler"
            or "CancellationTokenSource";
    }

    private static void ClassifySyntaxCollectionMode(
        TypeSyntax typeSyntax,
        string typeText,
        out InspectableCollectionMode mode,
        out bool isRefOrNullable)
    {
        isRefOrNullable = typeSyntax is NullableTypeSyntax;
        TypeSyntax core = typeSyntax is NullableTypeSyntax n ? n.ElementType : typeSyntax;
        if (core is ArrayTypeSyntax)
        {
            mode = InspectableCollectionMode.LengthProperty;
            isRefOrNullable = true;
            return;
        }

        string shortName = ExtractShortGenericOrSimpleName(typeText);
        if (shortName is "List" or "IList" or "IReadOnlyList" or "ICollection" or "IReadOnlyCollection"
            or "HashSet" or "ISet" or "IReadOnlySet" or "Dictionary" or "IDictionary" or "IReadOnlyDictionary"
            or "Queue" or "Stack" or "LinkedList" or "ObservableCollection")
        {
            mode = InspectableCollectionMode.CountProperty;
            isRefOrNullable = true;
            return;
        }

        mode = InspectableCollectionMode.None;
    }

    private static string ExtractShortGenericOrSimpleName(string typeText)
    {
        string s = typeText;
        if (s.EndsWith("?", StringComparison.Ordinal))
        {
            s = s.Substring(0, s.Length - 1).TrimEnd();
        }

        int lt = s.IndexOf('<');
        if (lt >= 0)
        {
            s = s.Substring(0, lt);
        }

        int colon = s.LastIndexOf("::", StringComparison.Ordinal);
        if (colon >= 0)
        {
            s = s.Substring(colon + 2);
        }

        int dot = s.LastIndexOf('.');
        if (dot >= 0)
        {
            s = s.Substring(dot + 1);
        }

        return s.Trim();
    }

    internal static bool IsSecretMemberName(string memberName) =>
        memberName.IndexOf("Password", StringComparison.OrdinalIgnoreCase) >= 0 ||
        memberName.IndexOf("Secret", StringComparison.OrdinalIgnoreCase) >= 0 ||
        memberName.IndexOf("Token", StringComparison.OrdinalIgnoreCase) >= 0;

    private sealed partial class ComponentBuilder
    {
        private readonly Dictionary<string, InspectableMemberDescriptor> _inspectableMembers = new(StringComparer.Ordinal);

        public void AddInspectableMember(InspectableMemberDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_inspectableMembers.ContainsKey(desc.Name))
            {
                _inspectableMembers[desc.Name] = desc;
            }
        }

        private EquatableArray<InspectableMemberDescriptor> BuildInspectableMembers()
        {
            if (_inspectableMembers.Count == 0)
            {
                return EquatableArray<InspectableMemberDescriptor>.Empty;
            }

            var list = new List<InspectableMemberDescriptor>(_inspectableMembers.Count);
            foreach (InspectableMemberDescriptor m in _inspectableMembers.Values)
            {
                list.Add(m);
            }

            list.Sort(static (a, b) =>
            {
                int kindCmp = ((int)a.Kind).CompareTo((int)b.Kind);
                return kindCmp != 0 ? kindCmp : StringComparer.Ordinal.Compare(a.Name, b.Name);
            });
            return EquatableArray<InspectableMemberDescriptor>.FromList(list);
        }
    }
}
