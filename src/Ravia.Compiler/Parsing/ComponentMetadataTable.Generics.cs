using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Compiler.Parsing;

internal readonly struct ComponentTypeParamDescriptor : IEquatable<ComponentTypeParamDescriptor>
{
    public readonly string Name;
    public readonly string? ConstraintClause;

    public ComponentTypeParamDescriptor(string name, string? constraintClause)
    {
        Name = name;
        ConstraintClause = constraintClause;
    }

    public bool Equals(ComponentTypeParamDescriptor other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(ConstraintClause, other.ConstraintClause, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ComponentTypeParamDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (ConstraintClause is null ? 0 : StringComparer.Ordinal.GetHashCode(ConstraintClause));
            return h;
        }
    }
}

internal readonly struct ComponentGenericParamDescriptor : IEquatable<ComponentGenericParamDescriptor>
{
    public readonly string PropertyName;
    public readonly string TypeTemplate;

    public ComponentGenericParamDescriptor(string propertyName, string typeTemplate)
    {
        PropertyName = propertyName;
        TypeTemplate = typeTemplate;
    }

    public bool Equals(ComponentGenericParamDescriptor other) =>
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(TypeTemplate, other.TypeTemplate, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ComponentGenericParamDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (StringComparer.Ordinal.GetHashCode(PropertyName) * 397) ^
                   StringComparer.Ordinal.GetHashCode(TypeTemplate);
        }
    }
}

internal readonly struct MemberTypeDescriptor : IEquatable<MemberTypeDescriptor>
{
    public readonly string MemberName;
    public readonly string TypeName;
    public readonly EquatableArray<string> ImplementedInterfaces;

    public MemberTypeDescriptor(
        string memberName,
        string typeName,
        EquatableArray<string> implementedInterfaces = default)
    {
        MemberName = memberName;
        TypeName = typeName;
        ImplementedInterfaces = implementedInterfaces;
    }

    public bool Equals(MemberTypeDescriptor other) =>
        string.Equals(MemberName, other.MemberName, StringComparison.Ordinal) &&
        string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
        ImplementedInterfaces.Equals(other.ImplementedInterfaces);

    public override bool Equals(object? obj) => obj is MemberTypeDescriptor other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(MemberName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
            h = (h * 397) ^ ImplementedInterfaces.GetHashCode();
            return h;
        }
    }
}

internal readonly partial struct ComponentMetadataTable
{
    internal static string FormatProbeClassHeader(string className, EquatableArray<RazorTypeParamDirective> typeParams)
    {
        if (typeParams.IsEmpty)
        {
            return "class " + className;
        }

        var sb = new StringBuilder(className.Length + 24);
        sb.Append("class ").Append(className).Append('<');
        for (int i = 0; i < typeParams.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(typeParams[i].Name);
        }

        sb.Append('>');
        return sb.ToString();
    }

    internal static bool IsDeclaredTypeParameter(string rawName, RazorDocumentModel doc)
    {
        if (doc.TypeParams.IsEmpty)
        {
            return false;
        }

        string trimmed = rawName.Trim();
        if (trimmed.EndsWith("?", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();
        }

        for (int i = 0; i < doc.TypeParams.Length; i++)
        {
            if (string.Equals(doc.TypeParams[i].Name, trimmed, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Replaces whole C# identifier tokens matching keys in <paramref name="map"/> simultaneously in a single pass,
    /// avoiding substring corruption and recursive re-substitution when parent and child share type parameter names.
    /// </summary>
    internal static string SubstituteTypeParameters(string typeExpr, IReadOnlyDictionary<string, string> map)
    {
        if (string.IsNullOrEmpty(typeExpr) || map.Count == 0)
        {
            return typeExpr;
        }

        StringBuilder? sb = null;
        int i = 0;
        int len = typeExpr.Length;
        while (i < len)
        {
            char c = typeExpr[i];
            if (c == '"' || c == '\'')
            {
                char quote = c;
                int start = i++;
                while (i < len && typeExpr[i] != quote)
                {
                    if (typeExpr[i] == '\\' && i + 1 < len) i++;
                    i++;
                }

                if (i < len) i++;
                sb?.Append(typeExpr, start, i - start);
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                bool qualified = start > 0 && (typeExpr[start - 1] == '.' || typeExpr[start - 1] == ':');
                while (i < len && (char.IsLetterOrDigit(typeExpr[i]) || typeExpr[i] == '_'))
                {
                    i++;
                }

                if (!qualified)
                {
                    string ident = typeExpr.Substring(start, i - start);
                    if (map.TryGetValue(ident, out string? replacement) && replacement is not null)
                    {
                        if (sb is null)
                        {
                            sb = new StringBuilder(typeExpr.Length + 32);
                            sb.Append(typeExpr, 0, start);
                        }

                        sb.Append(replacement);
                        continue;
                    }
                }

                sb?.Append(typeExpr, start, i - start);
                continue;
            }

            sb?.Append(c);
            i++;
        }

        return sb is null ? typeExpr : sb.ToString();
    }

    internal static bool ContainsAnyTypeParameter(string? typeExpr, IReadOnlyCollection<string> typeParamNames)
    {
        if (string.IsNullOrEmpty(typeExpr) || typeParamNames.Count == 0)
        {
            return false;
        }

        int i = 0;
        int len = typeExpr!.Length;
        while (i < len)
        {
            char c = typeExpr[i];
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                bool qualified = start > 0 && (typeExpr[start - 1] == '.' || typeExpr[start - 1] == ':');
                while (i < len && (char.IsLetterOrDigit(typeExpr[i]) || typeExpr[i] == '_'))
                {
                    i++;
                }

                if (!qualified)
                {
                    string ident = typeExpr.Substring(start, i - start);
                    if (typeParamNames.Contains(ident))
                    {
                        return true;
                    }
                }
            }
            else
            {
                i++;
            }
        }

        return false;
    }

    private static string? FormatTypeParameterConstraintClause(ITypeParameterSymbol tp)
    {
        var parts = new List<string>(4);
        if (tp.HasReferenceTypeConstraint)
        {
            parts.Add(tp.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
        }
        else if (tp.HasUnmanagedTypeConstraint)
        {
            parts.Add("unmanaged");
        }
        else if (tp.HasValueTypeConstraint)
        {
            parts.Add("struct");
        }
        else if (tp.HasNotNullConstraint)
        {
            parts.Add("notnull");
        }

        for (int i = 0; i < tp.ConstraintTypes.Length; i++)
        {
            parts.Add(tp.ConstraintTypes[i].ToDisplayString(FullyQualifiedWithNullability));
        }

        if (tp.HasConstructorConstraint)
        {
            parts.Add("new()");
        }

        return parts.Count == 0 ? null : $"where {tp.Name} : {string.Join(", ", parts)}";
    }

    private static void RecordSelfMemberFromSymbol(string memberName, ITypeSymbol type, ComponentBuilder builder)
    {
        string typeName = type.ToDisplayString(FullyQualifiedWithNullability);
        var ifaces = CollectImplementedInterfaces(type);
        builder.AddSelfMemberType(new MemberTypeDescriptor(memberName, typeName, ifaces), preferExisting: false);
    }

    private static void RecordSelfMemberFromSyntax(
        string memberName,
        TypeSyntax typeSyntax,
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder)
    {
        ITypeSymbol? sym = compilation is not null ? ResolveTypeSymbol(typeSyntax, doc, compilation) : null;
        if (sym is not null)
        {
            RecordSelfMemberFromSymbol(memberName, sym, builder);
            return;
        }

        string resolved = ResolveTypeSyntaxWithTypeParams(typeSyntax, doc, compilation);
        EquatableArray<string> synthIfaces = SynthesizeInterfacesForTypeText(resolved);
        builder.AddSelfMemberType(new MemberTypeDescriptor(memberName, resolved, synthIfaces), preferExisting: true);
    }

    private static EquatableArray<string> CollectImplementedInterfaces(ITypeSymbol type)
    {
        ITypeSymbol unwrapped = UnwrapNullable(type);
        var list = new List<string>(6);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (unwrapped is IArrayTypeSymbol arr && arr.Rank == 1)
        {
            string elem = arr.ElementType.ToDisplayString(FullyQualifiedWithNullability);
            AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyList<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyCollection<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IList<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.ICollection<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IEnumerable<{elem}>");
        }
        else if (unwrapped is INamedTypeSymbol named)
        {
            foreach (INamedTypeSymbol iface in named.AllInterfaces)
            {
                if (iface.IsGenericType)
                {
                    AddUnique(list, seen, iface.ToDisplayString(FullyQualifiedWithNullability));
                }
            }

            for (INamedTypeSymbol? b = named.BaseType; b is not null && b.SpecialType != SpecialType.System_Object; b = b.BaseType)
            {
                if (b.IsGenericType)
                {
                    AddUnique(list, seen, b.ToDisplayString(FullyQualifiedWithNullability));
                }
            }
        }

        return EquatableArray<string>.FromList(list);
    }

    internal static EquatableArray<string> SynthesizeInterfacesForTypeText(string typeText)
    {
        string trimmed = StripTrailingNullable(typeText);
        var list = new List<string>(5);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (trimmed.EndsWith("[]", StringComparison.Ordinal))
        {
            string elem = trimmed.Substring(0, trimmed.Length - 2).Trim();
            AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyList<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyCollection<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IList<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.ICollection<{elem}>");
            AddUnique(list, seen, $"global::System.Collections.Generic.IEnumerable<{elem}>");
        }
        else if (TrySplitGenericType(trimmed, out string head, out List<string> args) && args.Count == 1)
        {
            string simple = GetSimpleTypeName(head);
            string elem = args[0];
            if (simple is "List" or "IList" or "ObservableCollection" or "ImmutableArray" or "ImmutableList" or "ReadOnlyCollection")
            {
                AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyList<{elem}>");
                AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyCollection<{elem}>");
                AddUnique(list, seen, $"global::System.Collections.Generic.IEnumerable<{elem}>");
            }
            else if (simple is "IReadOnlyList")
            {
                AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyCollection<{elem}>");
                AddUnique(list, seen, $"global::System.Collections.Generic.IEnumerable<{elem}>");
            }
            else if (simple is "HashSet" or "ISet" or "ICollection" or "IReadOnlyCollection" or "Queue" or "Stack")
            {
                AddUnique(list, seen, $"global::System.Collections.Generic.IReadOnlyCollection<{elem}>");
                AddUnique(list, seen, $"global::System.Collections.Generic.IEnumerable<{elem}>");
            }
        }

        return EquatableArray<string>.FromList(list);
    }

    private static void AddUnique(List<string> list, HashSet<string> seen, string item)
    {
        if (seen.Add(item))
        {
            list.Add(item);
        }
    }

    internal static string ResolveTypeSyntaxWithTypeParams(
        TypeSyntax typeSyntax,
        RazorDocumentModel doc,
        Compilation? compilation)
    {
        if (typeSyntax is NullableTypeSyntax nullable)
        {
            string inner = ResolveTypeSyntaxWithTypeParams(nullable.ElementType, doc, compilation);
            return inner.EndsWith("?", StringComparison.Ordinal) ? inner : inner + "?";
        }

        if (typeSyntax is IdentifierNameSyntax id && IsDeclaredTypeParameter(id.Identifier.ValueText, doc))
        {
            return id.Identifier.ValueText;
        }

        if (typeSyntax is ArrayTypeSyntax arr)
        {
            string elem = ResolveTypeSyntaxWithTypeParams(arr.ElementType, doc, compilation);
            var sb = new StringBuilder(elem);
            for (int i = 0; i < arr.RankSpecifiers.Count; i++)
            {
                sb.Append(arr.RankSpecifiers[i].ToString());
            }

            return sb.ToString();
        }

        if (typeSyntax is GenericNameSyntax gen)
        {
            return ResolveGenericTypeSyntaxWithTypeParams(null, gen, doc, compilation);
        }

        if (typeSyntax is QualifiedNameSyntax { Right: GenericNameSyntax qGen } qual)
        {
            string prefix = qual.Left.ToString().Trim();
            if (prefix.StartsWith("global::", StringComparison.Ordinal))
            {
                prefix = prefix.Substring("global::".Length);
            }

            return ResolveGenericTypeSyntaxWithTypeParams(prefix, qGen, doc, compilation);
        }

        if (typeSyntax is TupleTypeSyntax tup && tup.Elements.Count >= 2)
        {
            var sb = new StringBuilder("(");
            for (int i = 0; i < tup.Elements.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ResolveTypeSyntaxWithTypeParams(tup.Elements[i].Type, doc, compilation));
            }

            sb.Append(')');
            return sb.ToString();
        }

        return ResolveTypeSyntax(typeSyntax, doc, compilation);
    }

    private static string ResolveGenericTypeSyntaxWithTypeParams(
        string? qualifierPrefix,
        GenericNameSyntax genericName,
        RazorDocumentModel doc,
        Compilation? compilation)
    {
        int arity = genericName.TypeArgumentList.Arguments.Count;
        string headDisplay;
        if (compilation is not null)
        {
            string metaName = (qualifierPrefix is null ? string.Empty : qualifierPrefix + ".") +
                genericName.Identifier.ValueText + "`" + arity;
            INamedTypeSymbol? def = ResolveMetadataTypeByName(metaName, doc, compilation);
            if (def is not null)
            {
                string fullNs = def.ContainingNamespace is { IsGlobalNamespace: false } ns
                    ? "global::" + ns.ToDisplayString() + "."
                    : "global::";
                headDisplay = fullNs + def.Name;
            }
            else
            {
                headDisplay = (qualifierPrefix is null ? string.Empty : qualifierPrefix + ".") + genericName.Identifier.ValueText;
            }
        }
        else
        {
            headDisplay = (qualifierPrefix is null ? string.Empty : qualifierPrefix + ".") + genericName.Identifier.ValueText;
        }

        var sb = new StringBuilder(headDisplay.Length + 32);
        sb.Append(headDisplay).Append('<');
        for (int i = 0; i < arity; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(ResolveTypeSyntaxWithTypeParams(genericName.TypeArgumentList.Arguments[i], doc, compilation));
        }

        sb.Append('>');
        return sb.ToString();
    }

    private static void RecordKeyedMethodSymbolMulti(
        string targetPath,
        IMethodSymbol method,
        in KnownMetadataSymbols symbols,
        ComponentBuilder builder)
    {
        if (method.Arity > 0)
        {
            return;
        }

        int paramCount = method.Parameters.Length;
        if (paramCount == 0)
        {
            if (!method.ReturnsVoid)
            {
                builder.AddAsyncZeroArgMethod(targetPath);
            }

            return;
        }

        if (paramCount > 4)
        {
            return;
        }

        bool takesEvent = false;
        bool isInEvent = false;
        int argCount = paramCount;
        if (paramCount >= 2)
        {
            IParameterSymbol last = method.Parameters[paramCount - 1];
            if (IsUiEventSymbol(last.Type, symbols.UiEvent))
            {
                takesEvent = true;
                isInEvent = last.RefKind == RefKind.In;
                argCount = paramCount - 1;
            }
        }

        if (argCount is < 1 or > 3)
        {
            return;
        }

        var argTypes = new List<string>(argCount);
        for (int i = 0; i < argCount; i++)
        {
            IParameterSymbol p = method.Parameters[i];
            if (p.RefKind is RefKind.Out or RefKind.Ref)
            {
                return;
            }

            argTypes.Add(p.Type.ToDisplayString(FullyQualifiedWithNullability));
        }

        KeyedMethodStatus status = IsTaskLikeReturnType(method.ReturnType)
            ? KeyedMethodStatus.ReturnsTask
            : KeyedMethodStatus.Valid;
        builder.AddKeyedMethod(new KeyedMethodDescriptor(
            targetPath,
            takesEvent,
            isInEvent,
            argTypes[0],
            status,
            (byte)argCount,
            EquatableArray<string>.FromList(argTypes)));
    }

    private static void RecordKeyedMethodSyntaxMulti(
        MethodDeclarationSyntax method,
        RazorDocumentModel doc,
        Compilation? compilation,
        ComponentBuilder builder)
    {
        SeparatedSyntaxList<ParameterSyntax> parameters = method.ParameterList.Parameters;
        int paramCount = parameters.Count;
        string retText = method.ReturnType.ToString().Trim();
        if (paramCount == 0)
        {
            if (!string.Equals(retText, "void", StringComparison.Ordinal))
            {
                builder.AddAsyncZeroArgMethod(method.Identifier.ValueText);
            }

            return;
        }

        if (paramCount > 4)
        {
            return;
        }

        bool takesEvent = false;
        bool isInEvent = false;
        int argCount = paramCount;
        if (paramCount >= 2)
        {
            ParameterSyntax last = parameters[paramCount - 1];
            string lastType = last.Type?.ToString().Trim() ?? string.Empty;
            if (IsSimpleOrQualifiedType(lastType, "UiEvent"))
            {
                takesEvent = true;
                isInEvent = last.Modifiers.Any(SyntaxKind.InKeyword);
                argCount = paramCount - 1;
            }
        }

        if (argCount is < 1 or > 3)
        {
            return;
        }

        var argTypes = new List<string>(argCount);
        for (int i = 0; i < argCount; i++)
        {
            ParameterSyntax p = parameters[i];
            if (p.Type is null || p.Modifiers.Any(SyntaxKind.OutKeyword) || p.Modifiers.Any(SyntaxKind.RefKeyword))
            {
                return;
            }

            argTypes.Add(ResolveTypeSyntaxWithTypeParams(p.Type, doc, compilation));
        }

        KeyedMethodStatus status = IsTaskLikeReturnSyntax(retText)
            ? KeyedMethodStatus.ReturnsTask
            : KeyedMethodStatus.Valid;
        builder.AddKeyedMethod(new KeyedMethodDescriptor(
            method.Identifier.ValueText,
            takesEvent,
            isInEvent,
            argTypes[0],
            status,
            (byte)argCount,
            EquatableArray<string>.FromList(argTypes)));
    }

    /// <summary>
    /// Unifies a generic child component's parameter type template (e.g. <c>IReadOnlyList&lt;TItem&gt;</c>)
    /// against an actual caller expression type (and its implemented generic interfaces).
    /// </summary>
    internal static bool TryUnifyTypeTemplate(
        string template,
        string actualType,
        EquatableArray<string> actualInterfaces,
        HashSet<string> childTypeParams,
        Dictionary<string, string> bindings)
    {
        if (TryUnifySinglePair(template, actualType, childTypeParams, bindings))
        {
            return true;
        }

        for (int i = 0; i < actualInterfaces.Length; i++)
        {
            if (TryUnifySinglePair(template, actualInterfaces[i], childTypeParams, bindings))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryUnifySinglePair(
        string template,
        string actual,
        HashSet<string> childTypeParams,
        Dictionary<string, string> bindings)
    {
        string t = StripTrailingNullable(template);
        string a = StripTrailingNullable(actual);
        if (t.Length == 0 || a.Length == 0)
        {
            return false;
        }

        if (childTypeParams.Contains(t))
        {
            string normalizedActual = NormalizeCanonicalTypeName(a);
            if (bindings.TryGetValue(t, out string? existing) && existing is not null)
            {
                return string.Equals(NormalizeCanonicalTypeName(existing), normalizedActual, StringComparison.Ordinal);
            }

            bindings[t] = a;
            return true;
        }

        if (t.EndsWith("[]", StringComparison.Ordinal) && a.EndsWith("[]", StringComparison.Ordinal))
        {
            return TryUnifySinglePair(
                t.Substring(0, t.Length - 2).Trim(),
                a.Substring(0, a.Length - 2).Trim(),
                childTypeParams,
                bindings);
        }

        if (TrySplitGenericType(t, out string tHead, out List<string> tArgs) &&
            TrySplitGenericType(a, out string aHead, out List<string> aArgs) &&
            tArgs.Count == aArgs.Count &&
            string.Equals(GetSimpleTypeName(tHead), GetSimpleTypeName(aHead), StringComparison.Ordinal))
        {
            bool anyBound = false;
            for (int i = 0; i < tArgs.Count; i++)
            {
                if (TryUnifySinglePair(tArgs[i], aArgs[i], childTypeParams, bindings))
                {
                    anyBound = true;
                }
                else if (ContainsAnyTypeParameter(tArgs[i], childTypeParams))
                {
                    return false;
                }
            }

            return anyBound;
        }

        return false;
    }

    internal static string StripTrailingNullable(string typeText)
    {
        string trimmed = typeText.Trim();
        while (trimmed.EndsWith("?", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();
        }

        return trimmed;
    }

    internal static string NormalizeCanonicalTypeName(string typeText)
    {
        string t = typeText.Trim();
        if (t.StartsWith("global::", StringComparison.Ordinal))
        {
            t = t.Substring("global::".Length);
        }

        return t switch
        {
            "string" or "System.String" => "System.String",
            "int" or "System.Int32" => "System.Int32",
            "uint" or "System.UInt32" => "System.UInt32",
            "long" or "System.Int64" => "System.Int64",
            "ulong" or "System.UInt64" => "System.UInt64",
            "short" or "System.Int16" => "System.Int16",
            "ushort" or "System.UInt16" => "System.UInt16",
            "byte" or "System.Byte" => "System.Byte",
            "sbyte" or "System.SByte" => "System.SByte",
            "bool" or "System.Boolean" => "System.Boolean",
            "char" or "System.Char" => "System.Char",
            "float" or "System.Single" => "System.Single",
            "double" or "System.Double" => "System.Double",
            "decimal" or "System.Decimal" => "System.Decimal",
            "object" or "System.Object" => "System.Object",
            _ => t,
        };
    }

    internal static bool TrySplitGenericType(string typeText, out string head, out List<string> args)
    {
        head = string.Empty;
        args = new List<string>(2);
        int open = typeText.IndexOf('<');
        if (open <= 0 || !typeText.EndsWith(">", StringComparison.Ordinal))
        {
            return false;
        }

        // Verify the opening '<' matches the final '>' (not e.g. Outer<T>.Inner).
        int depth = 0;
        for (int i = open; i < typeText.Length; i++)
        {
            if (typeText[i] == '<') depth++;
            else if (typeText[i] == '>')
            {
                depth--;
                if (depth == 0 && i != typeText.Length - 1)
                {
                    return false;
                }
            }
        }

        if (depth != 0)
        {
            return false;
        }

        head = typeText.Substring(0, open).Trim();
        int segStart = open + 1;
        int end = typeText.Length - 1;
        int nested = 0;
        for (int i = segStart; i < end; i++)
        {
            char c = typeText[i];
            if (c is '<' or '(' or '[') nested++;
            else if (c is '>' or ')' or ']') nested--;
            else if (c == ',' && nested == 0)
            {
                args.Add(typeText.Substring(segStart, i - segStart).Trim());
                segStart = i + 1;
            }
        }

        if (segStart <= end)
        {
            string last = typeText.Substring(segStart, end - segStart).Trim();
            if (last.Length > 0)
            {
                args.Add(last);
            }
        }

        return args.Count > 0;
    }

    internal static string GetSimpleTypeName(string typeHead)
    {
        int dot = typeHead.LastIndexOf('.');
        int colon = typeHead.LastIndexOf(':');
        int cut = Math.Max(dot, colon);
        return cut >= 0 ? typeHead.Substring(cut + 1) : typeHead;
    }

    private sealed partial class ComponentBuilder
    {
        private readonly List<ComponentTypeParamDescriptor> _typeParams = new();
        private readonly Dictionary<string, ComponentGenericParamDescriptor> _genericParams = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MemberTypeDescriptor> _selfMemberTypes = new(StringComparer.Ordinal);
        private readonly HashSet<string> _asyncZeroArgMethods = new(StringComparer.Ordinal);

        public string? InheritsError;
        public bool HasAnyCascadingParameters => _cascading.Count > 0;

        public void SetTypeParameters(List<ComponentTypeParamDescriptor> typeParams)
        {
            if (_typeParams.Count == 0 && typeParams.Count > 0)
            {
                _typeParams.AddRange(typeParams);
            }
        }

        public void AddGenericParameter(ComponentGenericParamDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_genericParams.ContainsKey(desc.PropertyName))
            {
                _genericParams[desc.PropertyName] = desc;
            }
        }

        public void AddSelfMemberType(MemberTypeDescriptor desc, bool preferExisting)
        {
            if (!preferExisting || !_selfMemberTypes.ContainsKey(desc.MemberName))
            {
                _selfMemberTypes[desc.MemberName] = desc;
            }
        }

        public void AddAsyncZeroArgMethod(string targetPath) => _asyncZeroArgMethods.Add(targetPath);

        public void CopyInheritedMembersTo(ComponentBuilder target, Func<string, string> sub, bool copyCascadingParams = false)
        {
            if (copyCascadingParams)
            {
                foreach (CascadingParameterDescriptor cp in _cascading.Values)
                {
                    target.AddCascadingParameter(new CascadingParameterDescriptor(cp.PropertyName, sub(cp.TypeName), cp.CascadingName), preferExisting: true);
                }
            }
            foreach (FragmentSlotDescriptor f in _fragments.Values)
            {
                string? ctx = f.ContextTypeName is null ? null : sub(f.ContextTypeName);
                target.AddFragment(new FragmentSlotDescriptor(f.Name, f.IsTyped, ctx), preferExisting: true);
            }

            foreach (string cb in _callbackProperties)
            {
                target.AddCallbackProperty(cb);
            }

            foreach (TypedCallbackDescriptor tc in _typedCallbacks.Values)
            {
                target.AddTypedCallback(new TypedCallbackDescriptor(tc.PropertyName, sub(tc.ValueTypeName)), preferExisting: true);
            }

            foreach (BindableCallbackDescriptor bc in _bindables.Values)
            {
                target.AddBindableCallback(new BindableCallbackDescriptor(bc.PropertyName, sub(bc.ValueTypeName), bc.CallbackPropertyName), preferExisting: true);
            }

            foreach (ComponentGenericParamDescriptor gp in _genericParams.Values)
            {
                target.AddGenericParameter(new ComponentGenericParamDescriptor(gp.PropertyName, sub(gp.TypeTemplate)), preferExisting: true);
            }

            foreach (MemberTypeDescriptor mt in _selfMemberTypes.Values)
            {
                var subIfaces = new List<string>(mt.ImplementedInterfaces.Length);
                for (int i = 0; i < mt.ImplementedInterfaces.Length; i++)
                {
                    subIfaces.Add(sub(mt.ImplementedInterfaces[i]));
                }

                target.AddSelfMemberType(new MemberTypeDescriptor(mt.MemberName, sub(mt.TypeName), EquatableArray<string>.FromList(subIfaces)), preferExisting: true);
            }

            foreach (KeyedMethodDescriptor km in _keyedMethods.Values)
            {
                var subArgs = new List<string>(km.ArgTypeNames.Length);
                for (int i = 0; i < km.ArgTypeNames.Length; i++)
                {
                    subArgs.Add(sub(km.ArgTypeNames[i]));
                }

                string arg0 = subArgs.Count > 0 ? subArgs[0] : sub(km.ArgTypeName);
                target.AddKeyedMethod(new KeyedMethodDescriptor(km.TargetPath, km.TakesEvent, km.IsInEvent, arg0, km.Status, km.ArgCount, EquatableArray<string>.FromList(subArgs)));
            }

            foreach (string asyncMethod in _asyncZeroArgMethods)
            {
                target.AddAsyncZeroArgMethod(asyncMethod);
            }

            foreach (LiteralParameterDescriptor lp in BuildLiteralParameters())
            {
                target.AddLiteralParameter(lp, preferExisting: true);
            }

            if (!target.HasBaseInjectServicesOverride)
            {
                foreach (InjectPropertyDescriptor inj in _injectProperties.Values)
                {
                    target.AddInjectProperty(
                        new InjectPropertyDescriptor(inj.PropertyName, sub(inj.TypeName), inj.IsOptional, inj.IsLocalization, inj.IsInaccessibleSetter, inj.IsNullableValueType),
                        preferExisting: true);
                }
            }
        }

        private EquatableArray<ComponentTypeParamDescriptor> BuildTypeParameters() =>
            EquatableArray<ComponentTypeParamDescriptor>.FromList(_typeParams);

        private EquatableArray<ComponentGenericParamDescriptor> BuildGenericParameters()
        {
            var list = new List<ComponentGenericParamDescriptor>(_genericParams.Count);
            foreach (ComponentGenericParamDescriptor gp in _genericParams.Values) list.Add(gp);
            list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.PropertyName, b.PropertyName));
            return EquatableArray<ComponentGenericParamDescriptor>.FromList(list);
        }

        private EquatableArray<MemberTypeDescriptor> BuildSelfMemberTypes()
        {
            var list = new List<MemberTypeDescriptor>(_selfMemberTypes.Count);
            foreach (MemberTypeDescriptor m in _selfMemberTypes.Values) list.Add(m);
            list.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.MemberName, b.MemberName));
            return EquatableArray<MemberTypeDescriptor>.FromList(list);
        }

        private EquatableArray<string> BuildAsyncZeroArgMethods()
        {
            var list = new List<string>(_asyncZeroArgMethods.Count);
            foreach (string m in _asyncZeroArgMethods) list.Add(m);
            list.Sort(StringComparer.Ordinal);
            return EquatableArray<string>.FromList(list);
        }
    }
}
