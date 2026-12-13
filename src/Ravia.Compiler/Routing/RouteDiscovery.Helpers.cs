using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

internal static partial class RouteDiscovery
{
    private sealed class DiscoveredPageProperty
    {
        public string Name { get; }
        public bool HasParameterAttribute { get; set; }
        public bool HasSupplyFromQuery { get; set; }
        public string? ExplicitQueryName { get; set; }
        public bool IsWritable { get; }
        public string? NonWritableReason { get; }
        public string DisplayTypeName { get; }
        public string UnderlyingGlobalTypeName { get; }
        public string? MetadataTypeName { get; }
        public bool IsValueType { get; }
        public bool IsNullableValueType { get; }
        public bool IsFlagsEnum { get; }
        public bool IsPublicType { get; }
        public RouteParamValueKind ValueKind { get; }
        public RouteParamFormatKind FormatKind { get; }
        public string? DeclaringFilePath { get; }
        public SourceSpan ExplicitSpan { get; }

        public DiscoveredPageProperty(
            string name,
            bool hasParameterAttribute,
            bool hasSupplyFromQuery,
            string? explicitQueryName,
            bool isWritable,
            string? nonWritableReason,
            string displayTypeName,
            string underlyingGlobalTypeName,
            string? metadataTypeName,
            bool isValueType,
            bool isNullableValueType,
            bool isFlagsEnum,
            bool isPublicType,
            RouteParamValueKind valueKind,
            RouteParamFormatKind formatKind,
            string? declaringFilePath,
            SourceSpan explicitSpan)
        {
            Name = name;
            HasParameterAttribute = hasParameterAttribute;
            HasSupplyFromQuery = hasSupplyFromQuery;
            ExplicitQueryName = explicitQueryName;
            IsWritable = isWritable;
            NonWritableReason = nonWritableReason;
            DisplayTypeName = displayTypeName;
            UnderlyingGlobalTypeName = underlyingGlobalTypeName;
            MetadataTypeName = metadataTypeName;
            IsValueType = isValueType;
            IsNullableValueType = isNullableValueType;
            IsFlagsEnum = isFlagsEnum;
            IsPublicType = isPublicType;
            ValueKind = valueKind;
            FormatKind = formatKind;
            DeclaringFilePath = declaringFilePath;
            ExplicitSpan = explicitSpan;
        }
    }

    private readonly struct ParsedRouteOptionsEntry
    {
        public readonly string FilePath;
        public readonly RouteDiagnosticAnchorKind AnchorKind;
        public readonly int AnchorIndex;
        public readonly SourceSpan ExplicitSpan;
        public readonly string? RawParentPath;
        public readonly string? NormalizedParentPath;
        public readonly ParsedRouteTemplate? ParsedParentPath;
        public readonly string? BranchId;
        public readonly string? RawPattern;
        public readonly string? NormalizedPattern;
        public readonly bool HasParseError;

        public ParsedRouteOptionsEntry(
            string filePath,
            RouteDiagnosticAnchorKind anchorKind,
            int anchorIndex,
            SourceSpan explicitSpan,
            string? rawParentPath,
            string? normalizedParentPath,
            ParsedRouteTemplate? parsedParentPath,
            string? branchId,
            string? rawPattern,
            string? normalizedPattern,
            bool hasParseError)
        {
            FilePath = filePath;
            AnchorKind = anchorKind;
            AnchorIndex = anchorIndex;
            ExplicitSpan = explicitSpan;
            RawParentPath = rawParentPath;
            NormalizedParentPath = normalizedParentPath;
            ParsedParentPath = parsedParentPath;
            BranchId = branchId;
            RawPattern = rawPattern;
            NormalizedPattern = normalizedPattern;
            HasParseError = hasParseError;
        }
    }

    private static void CollectReferencedAssemblyRoutingMetadata(
        Compilation compilation,
        CancellationToken ct,
        out List<ParsedRouteTemplate> referencedRoutes,
        out List<string> referencedModules)
    {
        referencedRoutes = new List<ParsedRouteTemplate>();
        referencedModules = new List<string>();
        var seenModules = new HashSet<string>(StringComparer.Ordinal);
        var seenRoutes = new HashSet<string>(StringComparer.Ordinal);

        foreach (IAssemblySymbol refAsm in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            ct.ThrowIfCancellationRequested();
            List<string>? asmRoutes = null;
            bool hasRouteModule = false;

            foreach (AttributeData attr in refAsm.GetAttributes())
            {
                if (!string.Equals(GetFullMetadataName(attr.AttributeClass), AssemblyMetadataAttrName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (attr.ConstructorArguments.Length != 2 ||
                    attr.ConstructorArguments[0].Value is not string key ||
                    attr.ConstructorArguments[1].Value is not string val)
                {
                    continue;
                }

                if (string.Equals(key, "Ravia.RouteModule", StringComparison.Ordinal))
                {
                    string trimmed = val.Trim();
                    if (trimmed.Length > 0)
                    {
                        hasRouteModule = true;
                        if (seenModules.Add(trimmed))
                        {
                            referencedModules.Add(trimmed);
                        }
                    }
                }
                else if (string.Equals(key, "Ravia.Route", StringComparison.Ordinal))
                {
                    asmRoutes ??= new List<string>(4);
                    asmRoutes.Add(val);
                }
            }

            // Only ingest Ravia.Route metadata from referenced assemblies that also advertise a public Ravia.RouteModule
            // (so internal-only library routes cannot drift between compile-time validation and UseGeneratedRoutes()).
            if (hasRouteModule && asmRoutes is not null)
            {
                for (int r = 0; r < asmRoutes.Count; r++)
                {
                    string routeTemplate = asmRoutes[r];
                    if (seenRoutes.Add(routeTemplate) &&
                        RouteTemplateParser.TryParse(routeTemplate, out ParsedRouteTemplate? parsed, out _, allowNestedMetadataSeparator: true) &&
                        parsed is not null)
                    {
                        referencedRoutes.Add(parsed);
                    }
                }
            }
        }

        referencedModules.Sort(StringComparer.Ordinal);
    }

    internal static string ResolveRoutesNamespace(string? explicitRoutesNamespace, string? rootNamespace, string? assemblyName)
    {
        string raw = !string.IsNullOrWhiteSpace(explicitRoutesNamespace)
            ? explicitRoutesNamespace!.Trim()
            : !string.IsNullOrWhiteSpace(rootNamespace)
                ? rootNamespace!.Trim()
                : !string.IsNullOrWhiteSpace(assemblyName)
                    ? assemblyName!.Trim()
                    : "Ravia.Generated";

        string[] segments = raw.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < segments.Length; i++)
        {
            if (i > 0) sb.Append('.');
            string seg = segments[i].Trim();
            for (int c = 0; c < seg.Length; c++)
            {
                char ch = seg[c];
                if (c == 0)
                {
                    sb.Append(char.IsLetter(ch) || ch == '_' ? ch : '_');
                }
                else
                {
                    sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
                }
            }
        }

        return sb.Length > 0 ? sb.ToString() : "Ravia.Generated";
    }

    internal static string? GetFullMetadataName(INamedTypeSymbol? symbol)
    {
        if (symbol is null)
        {
            return null;
        }

        if (symbol.ContainingType is not null)
        {
            string? outer = GetFullMetadataName(symbol.ContainingType);
            return outer is null ? symbol.MetadataName : outer + "+" + symbol.MetadataName;
        }

        if (symbol.ContainingNamespace is { IsGlobalNamespace: false } ns)
        {
            return ns.ToDisplayString() + "." + symbol.MetadataName;
        }

        return symbol.MetadataName;
    }

    private static bool IsComponentRaviaScoped(
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation,
        out int scopedAttrIndex)
    {
        scopedAttrIndex = -1;
        for (int i = 0; i < input.AttributeLists.Length; i++)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(input.AttributeLists[i] + "\npartial class __P {}", ParseOptions);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            if (root.Members.Count > 0 && root.Members[0] is ClassDeclarationSyntax cls)
            {
                foreach (AttributeListSyntax list in cls.AttributeLists)
                {
                    foreach (AttributeSyntax attr in list.Attributes)
                    {
                        if (IsAttributeNameMatch(attr.Name, "RaviaScoped"))
                        {
                            scopedAttrIndex = i;
                            return true;
                        }
                    }
                }
            }
        }

        if (HasScopedOnTypeChain(componentSymbol, skipGeneratedOnType: componentSymbol))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(input.InheritsTypeName))
        {
            ITypeSymbol? baseSym = ResolveTypeSymbol(input.InheritsTypeName!, input, componentSymbol, compilation);
            if (HasScopedOnTypeChain(baseSym as INamedTypeSymbol, skipGeneratedOnType: componentSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasScopedOnTypeChain(INamedTypeSymbol? type, INamedTypeSymbol? skipGeneratedOnType)
    {
        for (INamedTypeSymbol? cur = type; cur is not null; cur = cur.BaseType)
        {
            if (string.Equals(GetFullMetadataName(cur), "Ravia.RaviaComponent", StringComparison.Ordinal))
            {
                break;
            }

            bool skipGenerated = skipGeneratedOnType is not null &&
                SymbolEqualityComparer.Default.Equals(cur, skipGeneratedOnType);
            foreach (AttributeData attr in cur.GetAttributes())
            {
                if (skipGenerated && IsGeneratedAttribute(attr))
                {
                    continue;
                }

                if (string.Equals(GetFullMetadataName(attr.AttributeClass), RaviaScopedAttrMetadataName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static List<DiscoveredPageProperty> CollectPageProperties(
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation,
        CancellationToken ct)
    {
        var byName = new Dictionary<string, DiscoveredPageProperty>(StringComparer.Ordinal);

        // 1. Walk Roslyn symbols on code-behind & base classes (cross-assembly safe via full metadata name!).
        CollectPropertiesFromTypeChain(componentSymbol, compilation, byName);

        // Also walk explicit `@inherits` base class if `.ravia.g.cs` is not yet in `Compilation`.
        if (!string.IsNullOrWhiteSpace(input.InheritsTypeName))
        {
            ITypeSymbol? baseSym = ResolveTypeSymbol(input.InheritsTypeName!, input, componentSymbol, compilation);
            if (baseSym is INamedTypeSymbol baseNamed)
            {
                CollectPropertiesFromTypeChain(baseNamed, compilation, byName);
            }
        }

        // 2. Parse `@code` blocks in the `.ravia` file.
        for (int b = 0; b < input.TrimmedCodeBlocks.Length; b++)
        {
            string code = input.TrimmedCodeBlocks[b];
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class " + input.ComponentName + " {\n" + code + "\n}", ParseOptions, cancellationToken: ct);
            SyntaxNode root = tree.GetRoot(ct);
            foreach (PropertyDeclarationSyntax prop in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if (prop.Parent is not ClassDeclarationSyntax parentCls ||
                    !string.Equals(parentCls.Identifier.ValueText, input.ComponentName, StringComparison.Ordinal) ||
                    prop.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    continue;
                }

                bool hasParam = HasAttributeSyntax(prop.AttributeLists, "Parameter");
                bool hasQuery = TryGetSupplyFromQuerySyntax(prop.AttributeLists, out string? explicitQueryName);
                if (!hasParam && !hasQuery)
                {
                    continue;
                }

                string propName = prop.Identifier.ValueText;
                (bool isWritable, string? nonWritableReason) = AnalyzeSyntaxPropertySetter(prop);
                string rawType = prop.Type.ToString().Trim();
                bool syntaxNullable = TryUnwrapNullableSyntax(rawType, out string unwrappedRaw);
                ITypeSymbol? resolvedSym = ResolveTypeSymbol(unwrappedRaw, input, componentSymbol, compilation);

                ClassifiedRouteType classified = resolvedSym is not null
                    ? ClassifyTypeSymbol(resolvedSym, explicitNullableSyntax: syntaxNullable, compilation)
                    : ClassifyUnresolvedSyntaxType(rawType);

                var discovered = new DiscoveredPageProperty(
                    name: propName,
                    hasParameterAttribute: hasParam,
                    hasSupplyFromQuery: hasQuery,
                    explicitQueryName: explicitQueryName,
                    isWritable: isWritable,
                    nonWritableReason: nonWritableReason,
                    displayTypeName: rawType,
                    underlyingGlobalTypeName: classified.UnderlyingGlobalTypeName,
                    metadataTypeName: classified.MetadataTypeName,
                    isValueType: classified.IsValueType,
                    isNullableValueType: classified.IsNullableValueType,
                    isFlagsEnum: classified.IsFlagsEnum,
                    isPublicType: classified.IsPublicType,
                    valueKind: classified.ValueKind,
                    formatKind: classified.FormatKind,
                    declaringFilePath: input.FilePath,
                    explicitSpan: default);

                byName[propName] = discovered;
            }
        }

        var result = new List<DiscoveredPageProperty>(byName.Values);
        result.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
        return result;
    }

    private static void CollectPropertiesFromTypeChain(
        INamedTypeSymbol? startType,
        Compilation compilation,
        Dictionary<string, DiscoveredPageProperty> byName)
    {
        for (INamedTypeSymbol? cur = startType; cur is not null; cur = cur.BaseType)
        {
            string? curMeta = GetFullMetadataName(cur);
            if (string.Equals(curMeta, "Ravia.RaviaComponent", StringComparison.Ordinal) ||
                string.Equals(curMeta, "System.Object", StringComparison.Ordinal))
            {
                break;
            }

            foreach (ISymbol member in cur.GetMembers())
            {
                if (member is not IPropertySymbol prop || prop.IsStatic || prop.IsIndexer)
                {
                    continue;
                }

                if (byName.ContainsKey(prop.Name))
                {
                    continue;
                }

                bool hasParam = false;
                bool hasQuery = false;
                string? explicitQueryName = null;

                foreach (AttributeData attr in prop.GetAttributes())
                {
                    string? meta = GetFullMetadataName(attr.AttributeClass);
                    if (string.Equals(meta, ParameterAttrMetadataName, StringComparison.Ordinal))
                    {
                        hasParam = true;
                    }
                    else if (string.Equals(meta, QueryAttrMetadataName, StringComparison.Ordinal))
                    {
                        hasQuery = true;
                        foreach (KeyValuePair<string, TypedConstant> named in attr.NamedArguments)
                        {
                            if (string.Equals(named.Key, "Name", StringComparison.Ordinal) &&
                                named.Value.Value is string n)
                            {
                                explicitQueryName = n;
                            }
                        }
                    }
                    else if (attr.AttributeClass is { TypeKind: TypeKind.Error } &&
                             attr.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax attrSyntax &&
                             IsAttributeNameMatch(attrSyntax.Name, "SupplyParameterFromQuery"))
                    {
                        hasQuery = true;
                        if (attrSyntax.ArgumentList is { } argList)
                        {
                            for (int a = 0; a < argList.Arguments.Count; a++)
                            {
                                AttributeArgumentSyntax arg = argList.Arguments[a];
                                if (arg.NameEquals is not null &&
                                    string.Equals(arg.NameEquals.Name.Identifier.ValueText, "Name", StringComparison.Ordinal) &&
                                    TryEvaluateAttributeStringArg(arg.Expression, compilation, out string? evaluatedName))
                                {
                                    explicitQueryName = evaluatedName;
                                }
                            }
                        }
                    }
                }

                if (!hasParam && !hasQuery)
                {
                    continue;
                }

                (bool isWritable, string? nonWritableReason) = AnalyzeSymbolPropertySetter(prop, compilation);
                ClassifiedRouteType classified = ClassifyTypeSymbol(prop.Type, explicitNullableSyntax: false, compilation);

                string? declPath = null;
                SourceSpan explicitSpan = default;
                if (prop.Locations.Length > 0 && prop.Locations[0].IsInSource && prop.Locations[0].SourceTree is { } tree)
                {
                    declPath = tree.FilePath;
                    FileLinePositionSpan lineSpan = prop.Locations[0].GetLineSpan();
                    explicitSpan = new SourceSpan(
                        prop.Locations[0].SourceSpan.Start,
                        Math.Max(1, prop.Locations[0].SourceSpan.Length),
                        lineSpan.StartLinePosition.Line + 1,
                        lineSpan.StartLinePosition.Character + 1);
                }

                byName[prop.Name] = new DiscoveredPageProperty(
                    name: prop.Name,
                    hasParameterAttribute: hasParam,
                    hasSupplyFromQuery: hasQuery,
                    explicitQueryName: explicitQueryName,
                    isWritable: isWritable,
                    nonWritableReason: nonWritableReason,
                    displayTypeName: prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    underlyingGlobalTypeName: classified.UnderlyingGlobalTypeName,
                    metadataTypeName: classified.MetadataTypeName,
                    isValueType: classified.IsValueType,
                    isNullableValueType: classified.IsNullableValueType,
                    isFlagsEnum: classified.IsFlagsEnum,
                    isPublicType: classified.IsPublicType,
                    valueKind: classified.ValueKind,
                    formatKind: classified.FormatKind,
                    declaringFilePath: declPath,
                    explicitSpan: explicitSpan);
            }
        }
    }

    private static (bool IsWritable, string? Reason) AnalyzeSymbolPropertySetter(IPropertySymbol prop, Compilation compilation)
    {
        if (prop.SetMethod is null)
        {
            return (false, $"property '{prop.Name}' does not have a setter.");
        }

        if (prop.SetMethod.IsInitOnly)
        {
            return (false, $"property '{prop.Name}' has an 'init'-only setter; '@page' and '[SupplyParameterFromQuery]' parameters require a mutable 'set;' accessor.");
        }

        if (!compilation.IsSymbolAccessibleWithin(prop.SetMethod, compilation.Assembly))
        {
            return (false, $"setter on property '{prop.Name}' is not accessible from GeneratedRouteModule.");
        }

        return (true, null);
    }

    private static (bool IsWritable, string? Reason) AnalyzeSyntaxPropertySetter(PropertyDeclarationSyntax prop)
    {
        bool propAccessible = prop.Modifiers.Any(SyntaxKind.PublicKeyword) || prop.Modifiers.Any(SyntaxKind.InternalKeyword);
        if (!propAccessible)
        {
            return (false, $"property '{prop.Identifier.ValueText}' must be 'public' or 'internal' to be bound by GeneratedRouteModule.");
        }

        if (prop.AccessorList is null)
        {
            return (false, $"property '{prop.Identifier.ValueText}' does not have a 'set;' accessor.");
        }

        for (int i = 0; i < prop.AccessorList.Accessors.Count; i++)
        {
            AccessorDeclarationSyntax acc = prop.AccessorList.Accessors[i];
            if (acc.IsKind(SyntaxKind.InitAccessorDeclaration))
            {
                return (false, $"property '{prop.Identifier.ValueText}' has an 'init'-only setter; '@page' and '[SupplyParameterFromQuery]' parameters require a mutable 'set;' accessor.");
            }

            if (acc.IsKind(SyntaxKind.SetAccessorDeclaration))
            {
                bool hasPrivate = acc.Modifiers.Any(SyntaxKind.PrivateKeyword);
                bool hasProtected = acc.Modifiers.Any(SyntaxKind.ProtectedKeyword);
                bool hasInternal = acc.Modifiers.Any(SyntaxKind.InternalKeyword);
                if (hasPrivate || (hasProtected && !hasInternal))
                {
                    return (false, $"setter on property '{prop.Identifier.ValueText}' is not accessible from GeneratedRouteModule.");
                }

                return (true, null);
            }
        }

        return (false, $"property '{prop.Identifier.ValueText}' does not have a 'set;' accessor.");
    }

    private static bool TryUnwrapNullableSyntax(string rawType, out string unwrapped)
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

    private static bool HasAttributeSyntax(SyntaxList<AttributeListSyntax> lists, string shortName)
    {
        for (int i = 0; i < lists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = lists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                if (IsAttributeNameMatch(attrs[j].Name, shortName))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryGetSupplyFromQuerySyntax(SyntaxList<AttributeListSyntax> lists, out string? name)
    {
        name = null;
        for (int i = 0; i < lists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = lists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                if (!IsAttributeNameMatch(attrs[j].Name, "SupplyParameterFromQuery"))
                {
                    continue;
                }

                if (attrs[j].ArgumentList is { } argList)
                {
                    for (int a = 0; a < argList.Arguments.Count; a++)
                    {
                        AttributeArgumentSyntax arg = argList.Arguments[a];
                        if (arg.NameEquals is not null &&
                            string.Equals(arg.NameEquals.Name.Identifier.ValueText, "Name", StringComparison.Ordinal) &&
                            arg.Expression is LiteralExpressionSyntax lit &&
                            lit.IsKind(SyntaxKind.StringLiteralExpression))
                        {
                            name = lit.Token.ValueText;
                        }
                    }
                }

                return true;
            }
        }

        return false;
    }

    private static bool IsAttributeNameMatch(NameSyntax nameSyntax, string shortName)
    {
        string text = nameSyntax.ToString();
        string full = shortName + "Attribute";
        return string.Equals(text, shortName, StringComparison.Ordinal) ||
               string.Equals(text, full, StringComparison.Ordinal) ||
               text.EndsWith("." + shortName, StringComparison.Ordinal) ||
               text.EndsWith("." + full, StringComparison.Ordinal) ||
               text.EndsWith("::" + shortName, StringComparison.Ordinal) ||
               text.EndsWith("::" + full, StringComparison.Ordinal);
    }

    internal static string ToCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        if (char.IsLower(name[0]))
        {
            return name;
        }

        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    internal static string EscapeCSharpIdentifier(string ident) =>
        SyntaxFacts.GetKeywordKind(ident) != SyntaxKind.None ? "@" + ident : ident;

    internal static bool IsGeneratedFilePath(string? filePath) =>
        !string.IsNullOrEmpty(filePath) &&
        filePath!.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase);

    internal static bool IsGeneratedAttribute(AttributeData attr) =>
        attr.ApplicationSyntaxReference?.SyntaxTree is { } tree &&
        IsGeneratedFilePath(tree.FilePath);

    internal static bool TryEvaluateAttributeStringArg(
        ExpressionSyntax expr,
        Compilation compilation,
        out string? value)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            value = lit.Token.ValueText;
            return true;
        }

        SyntaxTree? tree = expr.SyntaxTree;
        if (tree is not null && compilation.ContainsSyntaxTree(tree))
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            Optional<object?> constant = model.GetConstantValue(expr);
            if (constant.HasValue && constant.Value is string s)
            {
                value = s;
                return true;
            }
        }

        value = null;
        return false;
    }
}
