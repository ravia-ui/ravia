using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Sqlite.Generators;

/// <summary>
/// Incremental Roslyn source generator discovering <c>[RaviaSqlRow]</c> types and emitting
/// reflection-free NativeAOT <c>ISqlRowReader&lt;T&gt;</c> implementations.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class SqliteRowGenerator : IIncrementalGenerator
{
    private const string RowAttrFqn = "Ravia.Sqlite.RaviaSqlRowAttribute";
    private const string ColumnAttrFqn = "Ravia.Sqlite.RaviaSqlColumnAttribute";
    private const string IgnoreAttrFqn = "Ravia.Sqlite.RaviaSqlIgnoreAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<SqliteRowModel?> rows = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                RowAttrFqn,
                predicate: static (node, _) => node is TypeDeclarationSyntax,
                transform: static (ctx, _) => TransformRow(ctx))
            .Where(static m => m is not null);

        context.RegisterSourceOutput(rows, static (spc, model) =>
        {
            if (model is null)
            {
                return;
            }

            for (int i = 0; i < model.Diagnostics.Length; i++)
            {
                spc.ReportDiagnostic(model.Diagnostics[i].ToDiagnostic());
            }

            if (model.HasErrors)
            {
                return;
            }

            spc.AddSource(model.HintName, SqliteRowEmitter.Emit(model));
        });

        IncrementalValuesProvider<SqliteDiagInfo> razorCodeDiags = context.AdditionalTextsProvider
            .Where(static t =>
                t.Path.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase) ||
                t.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .SelectMany(static (text, ct) => SqliteRazorCodeScanner.ScanRazorCodeBlocks(text, ct));

        context.RegisterSourceOutput(razorCodeDiags, static (spc, diag) =>
        {
            spc.ReportDiagnostic(diag.ToDiagnostic());
        });
    }

    private static SqliteRowModel? TransformRow(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol ||
            ctx.TargetNode is not TypeDeclarationSyntax typeDecl)
        {
            return null;
        }

        var diagnostics = ImmutableArray.CreateBuilder<SqliteDiagInfo>();
        string fullDisplayName = typeSymbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        Location typeLoc = typeDecl.Identifier.GetLocation();

        bool isPartialChainValid = IsPartialDeclaration(typeDecl);
        var enclosingList = new List<SqliteEnclosingTypeModel>();
        SyntaxNode? parent = typeDecl.Parent;
        INamedTypeSymbol? enclosingSymbol = typeSymbol.ContainingType;
        while (parent is TypeDeclarationSyntax enclosingDecl)
        {
            if (!IsPartialDeclaration(enclosingDecl))
            {
                isPartialChainValid = false;
            }

            if (enclosingSymbol is not null)
            {
                if (enclosingSymbol.TypeParameters.Length > 0 ||
                    enclosingSymbol.IsRefLikeType ||
                    enclosingSymbol.TypeKind is not (TypeKind.Class or TypeKind.Struct))
                {
                    isPartialChainValid = false;
                }

                enclosingList.Add(new SqliteEnclosingTypeModel(BuildDeclarationHeader(enclosingSymbol, enclosingDecl)));
                enclosingSymbol = enclosingSymbol.ContainingType;
            }
            else
            {
                enclosingList.Add(new SqliteEnclosingTypeModel(BuildDeclarationHeaderFromSyntax(enclosingDecl)));
            }

            parent = enclosingDecl.Parent;
        }

        enclosingList.Reverse();

        if (!isPartialChainValid ||
            typeSymbol.IsAbstract ||
            typeSymbol.IsStatic ||
            typeSymbol.IsRefLikeType ||
            typeSymbol.TypeParameters.Length > 0 ||
            typeSymbol.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            diagnostics.Add(CreateDiag("RSQL001", typeLoc, fullDisplayName));
            return BuildErrorModel(typeSymbol, typeDecl, enclosingList, diagnostics);
        }

        IMethodSymbol? primaryCtor = FindPrimaryConstructor(typeSymbol);
        bool hasUsableParameterlessCtor = HasAccessibleParameterlessConstructor(typeSymbol);

        if (primaryCtor is null && !hasUsableParameterlessCtor)
        {
            diagnostics.Add(CreateDiag(
                "RSQL002",
                typeLoc,
                fullDisplayName,
                "declare either a primary constructor or an accessible parameterless constructor"));
            return BuildErrorModel(typeSymbol, typeDecl, enclosingList, diagnostics);
        }

        var columns = ImmutableArray.CreateBuilder<SqliteColumnModel>();
        var seenColumnNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var primaryParamNames = new HashSet<string>(StringComparer.Ordinal);
        bool hasErrors = false;

        // Build lookup of properties (derived-first across base types) for positional-record attribute merging.
        var propsByName = new Dictionary<string, IPropertySymbol>(StringComparer.Ordinal);
        for (INamedTypeSymbol? current = typeSymbol;
             current is not null &&
             current.SpecialType != SpecialType.System_Object &&
             current.SpecialType != SpecialType.System_ValueType;
             current = current.BaseType)
        {
            foreach (ISymbol member in current.GetMembers())
            {
                if (member is IPropertySymbol prop && !prop.IsStatic && !prop.IsIndexer && !propsByName.ContainsKey(prop.Name))
                {
                    propsByName[prop.Name] = prop;
                }
            }
        }

        if (primaryCtor is not null)
        {
            for (int i = 0; i < primaryCtor.Parameters.Length; i++)
            {
                IParameterSymbol param = primaryCtor.Parameters[i];
                primaryParamNames.Add(param.Name);
                _ = propsByName.TryGetValue(param.Name, out IPropertySymbol? matchingProp);

                bool ignored = HasAttribute(param, IgnoreAttrFqn) ||
                    (matchingProp is not null && HasAttribute(matchingProp, IgnoreAttrFqn));
                if (ignored)
                {
                    hasErrors = true;
                    diagnostics.Add(CreateDiag(
                        "RSQL002",
                        GetSymbolLocation(param, typeLoc),
                        fullDisplayName,
                        $"primary constructor parameter '{param.Name}' cannot be marked [RaviaSqlIgnore]"));
                    continue;
                }

                string? explicitCol = TryGetExplicitColumnName(param) ??
                    (matchingProp is not null ? TryGetExplicitColumnName(matchingProp) : null);
                if (explicitCol is not null && string.IsNullOrWhiteSpace(explicitCol))
                {
                    hasErrors = true;
                    diagnostics.Add(CreateDiag(
                        "RSQL002",
                        GetSymbolLocation(param, typeLoc),
                        fullDisplayName,
                        $"column name on '{param.Name}' cannot be empty or whitespace"));
                    continue;
                }

                if (!TryMapColumn(
                    param.Name,
                    param.Type,
                    explicitCol,
                    isConstructorParameter: true,
                    GetSymbolLocation(param, typeLoc),
                    fullDisplayName,
                    seenColumnNames,
                    diagnostics,
                    out SqliteColumnModel colModel))
                {
                    hasErrors = true;
                    continue;
                }

                columns.Add(colModel);
            }
        }

        // Map accessible settable/init properties (including inherited base-class properties)
        // and reject required fields or `new`-hidden base required properties.
        var visitedProperties = new HashSet<string>(StringComparer.Ordinal);
        var overriddenBaseProperties = new HashSet<IPropertySymbol>(SymbolEqualityComparer.Default);
        var visitedFields = new HashSet<string>(StringComparer.Ordinal);
        Compilation compilation = ctx.SemanticModel.Compilation;

        for (INamedTypeSymbol? current = typeSymbol;
             current is not null &&
             current.SpecialType != SpecialType.System_Object &&
             current.SpecialType != SpecialType.System_ValueType;
             current = current.BaseType)
        {
            foreach (ISymbol member in current.GetMembers())
            {
                if (member is IFieldSymbol field &&
                    !field.IsStatic &&
                    !field.IsImplicitlyDeclared &&
                    visitedFields.Add(field.Name))
                {
                    if (field.IsRequired)
                    {
                        hasErrors = true;
                        diagnostics.Add(CreateDiag(
                            "RSQL002",
                            GetSymbolLocation(field, typeLoc),
                            fullDisplayName,
                            $"required field '{field.Name}' is not supported; declare a required property instead"));
                    }

                    continue;
                }

                if (member is not IPropertySymbol prop ||
                    prop.IsStatic ||
                    prop.IsIndexer ||
                    prop.IsImplicitlyDeclared)
                {
                    continue;
                }

                if (prop.IsOverride)
                {
                    for (IPropertySymbol? ov = prop.OverriddenProperty; ov is not null; ov = ov.OverriddenProperty)
                    {
                        overriddenBaseProperties.Add(ov);
                    }
                }

                if (!visitedProperties.Add(prop.Name))
                {
                    if (prop.IsRequired && !overriddenBaseProperties.Contains(prop))
                    {
                        hasErrors = true;
                        diagnostics.Add(CreateDiag(
                            "RSQL002",
                            GetSymbolLocation(prop, typeLoc),
                            fullDisplayName,
                            $"required base property '{prop.Name}' is hidden by a derived member and cannot be initialized"));
                    }

                    continue;
                }

                if (!prop.IsRequired && primaryParamNames.Contains(prop.Name))
                {
                    continue;
                }

                bool isIgnored = HasAttribute(prop, IgnoreAttrFqn);
                bool hasAccessibleSetter = prop.SetMethod is not null &&
                    prop.SetMethod.DeclaredAccessibility != Accessibility.Private &&
                    compilation.IsSymbolAccessibleWithin(prop.SetMethod, typeSymbol);

                if (isIgnored)
                {
                    if (prop.IsRequired)
                    {
                        hasErrors = true;
                        diagnostics.Add(CreateDiag(
                            "RSQL002",
                            GetSymbolLocation(prop, typeLoc),
                            fullDisplayName,
                            $"required property '{prop.Name}' cannot be marked [RaviaSqlIgnore]"));
                    }

                    continue;
                }

                if (!hasAccessibleSetter)
                {
                    if (prop.IsRequired)
                    {
                        hasErrors = true;
                        diagnostics.Add(CreateDiag(
                            "RSQL002",
                            GetSymbolLocation(prop, typeLoc),
                            fullDisplayName,
                            $"required property '{prop.Name}' must have an accessible setter or init accessor"));
                    }

                    continue;
                }

                string? explicitCol = TryGetExplicitColumnName(prop);
                if (explicitCol is not null && string.IsNullOrWhiteSpace(explicitCol))
                {
                    hasErrors = true;
                    diagnostics.Add(CreateDiag(
                        "RSQL002",
                        GetSymbolLocation(prop, typeLoc),
                        fullDisplayName,
                        $"column name on '{prop.Name}' cannot be empty or whitespace"));
                    continue;
                }

                if (!TryMapColumn(
                    prop.Name,
                    prop.Type,
                    explicitCol,
                    isConstructorParameter: false,
                    GetSymbolLocation(prop, typeLoc),
                    fullDisplayName,
                    seenColumnNames,
                    diagnostics,
                    out SqliteColumnModel colModel))
                {
                    hasErrors = true;
                    continue;
                }

                columns.Add(colModel);
            }
        }

        // Suppress snake_case fallback whenever another member claims that column name as its
        // primary column or when two unattributed members would collide on the same snake_case fallback.
        if (columns.Count > 1)
        {
            var primaryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fallbackCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < columns.Count; i++)
            {
                primaryNames.Add(columns[i].PrimaryColumnName);
                if (columns[i].FallbackColumnName is string fb)
                {
                    fallbackCounts[fb] = fallbackCounts.TryGetValue(fb, out int count) ? count + 1 : 1;
                }
            }

            for (int i = 0; i < columns.Count; i++)
            {
                SqliteColumnModel col = columns[i];
                if (col.FallbackColumnName is string fb &&
                    (primaryNames.Contains(fb) || (fallbackCounts.TryGetValue(fb, out int count) && count > 1)))
                {
                    columns[i] = new SqliteColumnModel(
                        col.MemberName,
                        col.PrimaryColumnName,
                        fallbackColumnName: null,
                        col.Kind,
                        col.IsNullable,
                        col.IsConstructorParameter,
                        col.EnumFullTypeName,
                        col.EnumUnderlyingCastType);
                }
            }
        }

        if (!hasErrors && columns.Count == 0)
        {
            hasErrors = true;
            diagnostics.Add(CreateDiag("RSQL005", typeLoc, fullDisplayName));
        }

        string? ns = typeSymbol.ContainingNamespace is { IsGlobalNamespace: false }
            ? typeSymbol.ContainingNamespace.ToDisplayString()
            : null;
        string hintName = BuildHintName(typeSymbol);
        string declHeader = BuildDeclarationHeader(typeSymbol, typeDecl);

        return new SqliteRowModel(
            ns,
            typeSymbol.Name,
            declHeader,
            hintName,
            enclosingList.ToImmutableArray(),
            columns.ToImmutable(),
            diagnostics.ToImmutable(),
            hasErrors);
    }

    private static bool TryMapColumn(
        string memberName,
        ITypeSymbol rawType,
        string? explicitColumnName,
        bool isConstructorParameter,
        Location loc,
        string ownerTypeName,
        HashSet<string> seenColumnNames,
        ImmutableArray<SqliteDiagInfo>.Builder diagnostics,
        out SqliteColumnModel model)
    {
        model = default;
        if (!TryClassifyType(rawType, out SqliteMappedKind kind, out bool isNullable, out string? enumFqn, out string? enumUnderlying))
        {
            diagnostics.Add(CreateDiag(
                "RSQL003",
                loc,
                ownerTypeName,
                memberName,
                rawType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            return false;
        }

        string primaryCol = explicitColumnName is not null ? explicitColumnName.Trim() : memberName;
        string? fallbackCol = null;
        if (explicitColumnName is null)
        {
            string snake = ToSnakeCase(memberName);
            if (!string.Equals(snake, primaryCol, StringComparison.OrdinalIgnoreCase))
            {
                fallbackCol = snake;
            }
        }

        if (!seenColumnNames.Add(primaryCol))
        {
            diagnostics.Add(CreateDiag("RSQL004", loc, ownerTypeName, primaryCol));
            return false;
        }

        model = new SqliteColumnModel(
            memberName,
            primaryCol,
            fallbackCol,
            kind,
            isNullable,
            isConstructorParameter,
            enumFqn,
            enumUnderlying);
        return true;
    }

    private static bool TryClassifyType(
        ITypeSymbol rawType,
        out SqliteMappedKind kind,
        out bool isNullable,
        out string? enumFullTypeName,
        out string? enumUnderlyingCastType)
    {
        kind = default;
        isNullable = false;
        enumFullTypeName = null;
        enumUnderlyingCastType = null;

        ITypeSymbol target = rawType;
        if (rawType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullableNamed &&
            nullableNamed.TypeArguments.Length == 1)
        {
            isNullable = true;
            target = nullableNamed.TypeArguments[0];
        }
        else if (rawType.IsReferenceType)
        {
            isNullable = rawType.NullableAnnotation == NullableAnnotation.Annotated;
        }

        switch (target.SpecialType)
        {
            case SpecialType.System_Int64:
                kind = SqliteMappedKind.Int64;
                return true;
            case SpecialType.System_Int32:
                kind = SqliteMappedKind.Int32;
                return true;
            case SpecialType.System_Int16:
                kind = SqliteMappedKind.Int16;
                return true;
            case SpecialType.System_Byte:
                kind = SqliteMappedKind.Byte;
                return true;
            case SpecialType.System_Boolean:
                kind = SqliteMappedKind.Boolean;
                return true;
            case SpecialType.System_Double:
                kind = SqliteMappedKind.Double;
                return true;
            case SpecialType.System_Single:
                kind = SqliteMappedKind.Single;
                return true;
            case SpecialType.System_String:
                kind = SqliteMappedKind.String;
                return true;
        }

        if (target is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
        {
            kind = SqliteMappedKind.ByteArray;
            return true;
        }

        if (target is INamedTypeSymbol named)
        {
            if (named.TypeKind == TypeKind.Enum)
            {
                kind = SqliteMappedKind.Enum;
                enumFullTypeName = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                enumUnderlyingCastType = named.EnumUnderlyingType?.SpecialType switch
                {
                    SpecialType.System_Byte => "byte",
                    SpecialType.System_SByte => "sbyte",
                    SpecialType.System_Int16 => "short",
                    SpecialType.System_UInt16 => "ushort",
                    SpecialType.System_Int32 => "int",
                    SpecialType.System_UInt32 => "uint",
                    SpecialType.System_UInt64 => "ulong",
                    _ => "long",
                };
                return true;
            }

            string fqn = named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (string.Equals(fqn, "global::System.DateTimeOffset", StringComparison.Ordinal))
            {
                kind = SqliteMappedKind.DateTimeOffset;
                return true;
            }

            if (string.Equals(fqn, "global::System.Guid", StringComparison.Ordinal))
            {
                kind = SqliteMappedKind.Guid;
                return true;
            }
        }

        return false;
    }

    private static IMethodSymbol? FindPrimaryConstructor(INamedTypeSymbol typeSymbol)
    {
        foreach (SyntaxReference typeSyntaxRef in typeSymbol.DeclaringSyntaxReferences)
        {
            if (typeSyntaxRef.GetSyntax() is not TypeDeclarationSyntax decl ||
                decl.ParameterList is null ||
                decl.ParameterList.Parameters.Count == 0)
            {
                continue;
            }

            int paramCount = decl.ParameterList.Parameters.Count;
            foreach (IMethodSymbol ctor in typeSymbol.InstanceConstructors)
            {
                if (ctor.Parameters.Length != paramCount)
                {
                    continue;
                }

                foreach (SyntaxReference syntaxRef in ctor.DeclaringSyntaxReferences)
                {
                    SyntaxNode node = syntaxRef.GetSyntax();
                    if (node == decl || node == decl.ParameterList)
                    {
                        return ctor;
                    }
                }
            }
        }

        return null;
    }

    private static bool HasAccessibleParameterlessConstructor(INamedTypeSymbol typeSymbol)
    {
        if (typeSymbol.TypeKind == TypeKind.Struct)
        {
            return true;
        }

        foreach (IMethodSymbol ctor in typeSymbol.InstanceConstructors)
        {
            if (ctor.Parameters.Length == 0 &&
                ctor.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPartialDeclaration(TypeDeclarationSyntax decl)
    {
        for (int i = 0; i < decl.Modifiers.Count; i++)
        {
            if (decl.Modifiers[i].IsKind(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    internal static string EscapeIdentifier(string identifier) =>
        SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None
            ? "@" + identifier
            : identifier;

    private static string BuildDeclarationHeader(INamedTypeSymbol symbol, TypeDeclarationSyntax decl)
    {
        var sb = new StringBuilder();
        if (symbol.IsReadOnly && symbol.TypeKind == TypeKind.Struct)
        {
            sb.Append("readonly ");
        }

        sb.Append("partial ");
        if (symbol.IsRecord)
        {
            sb.Append("record ");
            if (symbol.TypeKind == TypeKind.Struct)
            {
                sb.Append("struct ");
            }
            else if (decl is RecordDeclarationSyntax recDecl && recDecl.ClassOrStructKeyword.IsKind(SyntaxKind.ClassKeyword))
            {
                sb.Append("class ");
            }
        }
        else if (symbol.TypeKind == TypeKind.Struct)
        {
            sb.Append("struct ");
        }
        else
        {
            sb.Append("class ");
        }

        sb.Append(EscapeIdentifier(symbol.Name));
        return sb.ToString();
    }

    private static string BuildDeclarationHeaderFromSyntax(TypeDeclarationSyntax decl)
    {
        var sb = new StringBuilder();
        bool isReadOnly = false;
        for (int i = 0; i < decl.Modifiers.Count; i++)
        {
            if (decl.Modifiers[i].IsKind(SyntaxKind.ReadOnlyKeyword))
            {
                isReadOnly = true;
            }
        }

        if (isReadOnly)
        {
            sb.Append("readonly ");
        }

        sb.Append("partial ");
        if (decl is RecordDeclarationSyntax recDecl)
        {
            sb.Append("record ");
            if (recDecl.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword))
            {
                sb.Append("struct ");
            }
            else if (recDecl.ClassOrStructKeyword.IsKind(SyntaxKind.ClassKeyword))
            {
                sb.Append("class ");
            }
        }
        else if (decl is StructDeclarationSyntax)
        {
            sb.Append("struct ");
        }
        else
        {
            sb.Append("class ");
        }

        sb.Append(EscapeIdentifier(decl.Identifier.ValueText));
        return sb.ToString();
    }

    private static string BuildHintName(INamedTypeSymbol typeSymbol)
    {
        var parts = new List<string>();
        INamedTypeSymbol? curr = typeSymbol;
        while (curr is not null)
        {
            parts.Add(curr.Name);
            curr = curr.ContainingType;
        }

        if (typeSymbol.ContainingNamespace is { IsGlobalNamespace: false })
        {
            parts.Add(typeSymbol.ContainingNamespace.ToDisplayString());
        }

        parts.Reverse();
        var sb = new StringBuilder();
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('_');
            }

            string part = parts[i];
            for (int c = 0; c < part.Length; c++)
            {
                char ch = part[c];
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
            }
        }

        sb.Append(".RaviaSqlRow.g.cs");
        return sb.ToString();
    }

    private static bool HasAttribute(ISymbol symbol, string attributeFqn)
    {
        ImmutableArray<AttributeData> attrs = symbol.GetAttributes();
        for (int i = 0; i < attrs.Length; i++)
        {
            if (string.Equals(attrs[i].AttributeClass?.ToDisplayString(), attributeFqn, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryGetExplicitColumnName(ISymbol symbol)
    {
        ImmutableArray<AttributeData> attrs = symbol.GetAttributes();
        for (int i = 0; i < attrs.Length; i++)
        {
            if (string.Equals(attrs[i].AttributeClass?.ToDisplayString(), ColumnAttrFqn, StringComparison.Ordinal) &&
                attrs[i].ConstructorArguments.Length == 1 &&
                attrs[i].ConstructorArguments[0].Value is string name)
            {
                return name;
            }
        }

        return null;
    }

    private static string ToSnakeCase(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var sb = new StringBuilder(input.Length + 4);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && (char.IsLower(input[i - 1]) || char.IsDigit(input[i - 1]) ||
                    (i + 1 < input.Length && char.IsLower(input[i + 1]) && char.IsUpper(input[i - 1]))))
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static SqliteRowModel BuildErrorModel(
        INamedTypeSymbol typeSymbol,
        TypeDeclarationSyntax typeDecl,
        List<SqliteEnclosingTypeModel> enclosingList,
        ImmutableArray<SqliteDiagInfo>.Builder diagnostics)
    {
        string? ns = typeSymbol.ContainingNamespace is { IsGlobalNamespace: false }
            ? typeSymbol.ContainingNamespace.ToDisplayString()
            : null;
        return new SqliteRowModel(
            ns,
            typeSymbol.Name,
            BuildDeclarationHeader(typeSymbol, typeDecl),
            BuildHintName(typeSymbol),
            enclosingList.ToImmutableArray(),
            ImmutableArray<SqliteColumnModel>.Empty,
            diagnostics.ToImmutable(),
            hasErrors: true);
    }

    private static Location GetSymbolLocation(ISymbol symbol, Location fallback)
    {
        ImmutableArray<Location> locs = symbol.Locations;
        return locs.Length > 0 ? locs[0] : fallback;
    }

    private static SqliteDiagInfo CreateDiag(string id, Location location, params string[] args)
    {
        FileLinePositionSpan mapped = location.GetLineSpan();
        return new SqliteDiagInfo(
            id,
            mapped.Path ?? string.Empty,
            location.SourceSpan,
            mapped.Span,
            args.ToImmutableArray());
    }
}
