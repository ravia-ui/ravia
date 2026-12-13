using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

internal static partial class RouteDiscovery
{
    private sealed class PendingRouteCandidate
    {
        public int PageIndex { get; }
        public string FilePath { get; }
        public string Namespace { get; }
        public string ComponentName { get; }
        public string ComponentFullTypeName { get; }
        public string ComponentGlobalTypeName { get; }
        public bool IsComponentPublic { get; }
        public bool IsBuilderPublic { get; }
        public ParsedRouteTemplate ParsedTemplate { get; }
        public string CanonicalMetadataTemplate { get; }
        public string? NormalizedParentPath { get; }
        public ParsedRouteTemplate? ParsedParentPath { get; }
        public ParsedRouteOptionsEntry? ParentOptionsSource { get; }
        public string? BranchId { get; }
        public ConstructorDiDescriptor Constructor { get; }
        public List<RouteSegmentEmitModel> Segments { get; }
        public List<BoundRouteParam> PathParams { get; }
        public List<BoundQueryParam> QueryParams { get; }
        public bool Invalidated { get; set; }

        public PendingRouteCandidate(
            int pageIndex,
            string filePath,
            string @namespace,
            string componentName,
            string componentFullTypeName,
            string componentGlobalTypeName,
            bool isComponentPublic,
            bool isBuilderPublic,
            ParsedRouteTemplate parsedTemplate,
            string canonicalMetadataTemplate,
            string? normalizedParentPath,
            ParsedRouteTemplate? parsedParentPath,
            ParsedRouteOptionsEntry? parentOptionsSource,
            string? branchId,
            ConstructorDiDescriptor constructor,
            List<RouteSegmentEmitModel> segments,
            List<BoundRouteParam> pathParams,
            List<BoundQueryParam> queryParams)
        {
            PageIndex = pageIndex;
            FilePath = filePath;
            Namespace = @namespace;
            ComponentName = componentName;
            ComponentFullTypeName = componentFullTypeName;
            ComponentGlobalTypeName = componentGlobalTypeName;
            IsComponentPublic = isComponentPublic;
            IsBuilderPublic = isBuilderPublic;
            ParsedTemplate = parsedTemplate;
            CanonicalMetadataTemplate = canonicalMetadataTemplate;
            NormalizedParentPath = normalizedParentPath;
            ParsedParentPath = parsedParentPath;
            ParentOptionsSource = parentOptionsSource;
            BranchId = branchId;
            Constructor = constructor;
            Segments = segments;
            PathParams = pathParams;
            QueryParams = queryParams;
        }
    }

    private static List<ParsedRouteOptionsEntry> CollectRouteOptions(
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation,
        List<RouteDiagnosticModel> diagnostics)
    {
        var entries = new List<ParsedRouteOptionsEntry>();

        // 1. `@attribute [RouteOptions(...)]` directives on the `.ravia` file.
        for (int i = 0; i < input.AttributeLists.Length; i++)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(input.AttributeLists[i] + "\npartial class __P {}", ParseOptions);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            if (root.Members.Count == 0 || root.Members[0] is not ClassDeclarationSyntax cls)
            {
                continue;
            }

            foreach (AttributeListSyntax list in cls.AttributeLists)
            {
                foreach (AttributeSyntax attr in list.Attributes)
                {
                    if (!IsAttributeNameMatch(attr.Name, "RouteOptions"))
                    {
                        continue;
                    }

                    string? rawParent = null;
                    string? rawBranch = null;
                    string? rawPattern = null;
                    if (attr.ArgumentList is { } argList)
                    {
                        for (int a = 0; a < argList.Arguments.Count; a++)
                        {
                            AttributeArgumentSyntax arg = argList.Arguments[a];
                            if (arg.NameEquals is null ||
                                arg.Expression is not LiteralExpressionSyntax lit ||
                                !lit.IsKind(SyntaxKind.StringLiteralExpression))
                            {
                                continue;
                            }

                            string propName = arg.NameEquals.Name.Identifier.ValueText;
                            if (string.Equals(propName, "ParentPath", StringComparison.Ordinal)) rawParent = lit.Token.ValueText;
                            else if (string.Equals(propName, "BranchId", StringComparison.Ordinal)) rawBranch = lit.Token.ValueText;
                            else if (string.Equals(propName, "Pattern", StringComparison.Ordinal)) rawPattern = lit.Token.ValueText;
                        }
                    }

                    entries.Add(BuildRouteOptionsEntry(
                        input.FilePath,
                        RouteDiagnosticAnchorKind.AttributeDirective,
                        i,
                        default,
                        rawParent,
                        rawBranch,
                        rawPattern,
                        diagnostics));
                }
            }
        }

        // 2. `[RouteOptions(...)]` on C# code-behind partial class (matched by full metadata name, with syntax fallback for same-assembly source output).
        if (componentSymbol is not null)
        {
            foreach (AttributeData attr in componentSymbol.GetAttributes())
            {
                if (IsGeneratedAttribute(attr))
                {
                    continue;
                }

                bool isResolvedMatch = string.Equals(GetFullMetadataName(attr.AttributeClass), RouteOptionsAttrMetadataName, StringComparison.Ordinal);
                AttributeSyntax? fallbackSyntax = !isResolvedMatch &&
                    attr.AttributeClass is { TypeKind: TypeKind.Error } &&
                    attr.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax s &&
                    IsAttributeNameMatch(s.Name, "RouteOptions")
                        ? s
                        : null;
                if (!isResolvedMatch && fallbackSyntax is null)
                {
                    continue;
                }

                string? rawParent = null;
                string? rawBranch = null;
                string? rawPattern = null;
                if (isResolvedMatch)
                {
                    foreach (KeyValuePair<string, TypedConstant> named in attr.NamedArguments)
                    {
                        if (named.Value.Value is not string sVal) continue;
                        if (string.Equals(named.Key, "ParentPath", StringComparison.Ordinal)) rawParent = sVal;
                        else if (string.Equals(named.Key, "BranchId", StringComparison.Ordinal)) rawBranch = sVal;
                        else if (string.Equals(named.Key, "Pattern", StringComparison.Ordinal)) rawPattern = sVal;
                    }
                }
                else if (fallbackSyntax?.ArgumentList is { } argList)
                {
                    for (int a = 0; a < argList.Arguments.Count; a++)
                    {
                        AttributeArgumentSyntax arg = argList.Arguments[a];
                        if (arg.NameEquals is null ||
                            !TryEvaluateAttributeStringArg(arg.Expression, compilation, out string? evalVal))
                        {
                            continue;
                        }

                        string propName = arg.NameEquals.Name.Identifier.ValueText;
                        if (string.Equals(propName, "ParentPath", StringComparison.Ordinal)) rawParent = evalVal;
                        else if (string.Equals(propName, "BranchId", StringComparison.Ordinal)) rawBranch = evalVal;
                        else if (string.Equals(propName, "Pattern", StringComparison.Ordinal)) rawPattern = evalVal;
                    }
                }

                string attrFile = input.FilePath;
                SourceSpan attrSpan = default;
                if (attr.ApplicationSyntaxReference?.GetSyntax() is { } syntax && syntax.SyntaxTree is { } tree)
                {
                    attrFile = tree.FilePath;
                    FileLinePositionSpan lineSpan = tree.GetLineSpan(syntax.Span);
                    attrSpan = new SourceSpan(
                        syntax.Span.Start,
                        Math.Max(1, syntax.Span.Length),
                        lineSpan.StartLinePosition.Line + 1,
                        lineSpan.StartLinePosition.Character + 1);
                }

                entries.Add(BuildRouteOptionsEntry(
                    attrFile,
                    attrSpan.Length > 0 ? RouteDiagnosticAnchorKind.ExplicitSpan : RouteDiagnosticAnchorKind.PageDirective,
                    0,
                    attrSpan,
                    rawParent,
                    rawBranch,
                    rawPattern,
                    diagnostics));
            }
        }

        return entries;
    }

    private static ParsedRouteOptionsEntry BuildRouteOptionsEntry(
        string filePath,
        RouteDiagnosticAnchorKind anchorKind,
        int anchorIndex,
        SourceSpan explicitSpan,
        string? rawParent,
        string? rawBranch,
        string? rawPattern,
        List<RouteDiagnosticModel> diagnostics)
    {
        bool hasError = false;
        ParsedRouteTemplate? parsedParent = null;
        string? normParent = null;
        string? normPattern = null;

        if (!string.IsNullOrWhiteSpace(rawParent))
        {
            if (RouteTemplateParser.TryParse(rawParent!, out parsedParent, out string? pErr) && parsedParent is not null)
            {
                normParent = parsedParent.NormalizedRegistryPattern;
            }
            else
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    filePath,
                    anchorKind,
                    anchorIndex,
                    rawParent,
                    explicitSpan,
                    rawParent!,
                    $"invalid '[RouteOptions(ParentPath = \"{rawParent}\")]': {pErr}"));
                hasError = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(rawPattern))
        {
            if (RouteTemplateParser.TryParse(rawPattern!, out ParsedRouteTemplate? parsedPat, out string? patErr) && parsedPat is not null)
            {
                normPattern = parsedPat.NormalizedRegistryPattern;
            }
            else
            {
                diagnostics.Add(new RouteDiagnosticModel(
                    "RAV061",
                    filePath,
                    anchorKind,
                    anchorIndex,
                    rawPattern,
                    explicitSpan,
                    rawPattern!,
                    $"invalid '[RouteOptions(Pattern = \"{rawPattern}\")]': {patErr}"));
                hasError = true;
            }
        }

        string? branchId = string.IsNullOrWhiteSpace(rawBranch) ? null : rawBranch!.Trim();
        return new ParsedRouteOptionsEntry(
            filePath,
            anchorKind,
            anchorIndex,
            explicitSpan,
            rawParent,
            normParent,
            parsedParent,
            branchId,
            rawPattern,
            normPattern,
            hasError);
    }

    private static bool ValidateParentPlaceholders(
        ParsedRouteTemplate route,
        ParsedRouteTemplate parent,
        out string? missingPlaceholder)
    {
        for (int i = 0; i < parent.Segments.Length; i++)
        {
            if (!parent.Segments[i].IsParam)
            {
                continue;
            }

            string required = parent.Segments[i].Text;
            bool found = false;
            for (int r = 0; r < route.Segments.Length; r++)
            {
                if (route.Segments[r].IsParam &&
                    string.Equals(route.Segments[r].Text, required, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                missingPlaceholder = required;
                return false;
            }
        }

        missingPlaceholder = null;
        return true;
    }

    private static void ValidateParentPathsAndCycles(
        List<PendingRouteCandidate> localRoutes,
        List<ParsedRouteTemplate> referencedRoutes,
        List<RouteDiagnosticModel> diagnostics)
    {
        // Build unified route table (local + referenced) for ScoreMatch parity with RouteRegistry.
        var allTemplates = new List<(ParsedRouteTemplate Template, ParsedRouteTemplate? ParentTemplate)>(localRoutes.Count + referencedRoutes.Count);
        for (int i = 0; i < localRoutes.Count; i++)
        {
            allTemplates.Add((localRoutes[i].ParsedTemplate, localRoutes[i].ParsedParentPath));
        }

        for (int i = 0; i < referencedRoutes.Count; i++)
        {
            allTemplates.Add((referencedRoutes[i], null));
        }

        // 1. Verify every declared ParentPath resolves to at least one known local or referenced route.
        for (int i = 0; i < localRoutes.Count; i++)
        {
            PendingRouteCandidate route = localRoutes[i];
            if (route.ParsedParentPath is null)
            {
                continue;
            }

            string sampleParent = BuildSamplePath(route.ParsedParentPath.Segments);
            if (!TryMatchHighestScore(sampleParent, allTemplates, out _, out _))
            {
                ReportParentOptionDiag(
                    route,
                    route.NormalizedParentPath!,
                    $"ParentPath '{route.NormalizedParentPath}' does not match any declared '@page' route in this compilation or referenced assemblies.",
                    diagnostics);
                route.Invalidated = true;
            }
        }

        // 2. Port RouteRegistry.HasCycleFromRoute (sample-path __ravia_p<i> + ScoreMatch walk).
        int maxHops = allTemplates.Count + 2;
        string[] visited = new string[maxHops];

        for (int i = 0; i < localRoutes.Count; i++)
        {
            PendingRouteCandidate route = localRoutes[i];
            if (route.Invalidated || route.ParsedParentPath is null)
            {
                continue;
            }

            if (HasCycleFromRoute(route.ParsedTemplate, allTemplates, visited, out string? cycleVia))
            {
                ReportParentOptionDiag(
                    route,
                    route.ParsedTemplate.NormalizedRegistryPattern,
                    $"route '{route.ParsedTemplate.NormalizedRegistryPattern}' creates a cyclic ParentPath chain via '{cycleVia}'.",
                    diagnostics);
                route.Invalidated = true;
            }
        }
    }

    private static bool HasCycleFromRoute(
        ParsedRouteTemplate startTemplate,
        List<(ParsedRouteTemplate Template, ParsedRouteTemplate? ParentTemplate)> allRoutes,
        string[] visited,
        out string? cycleVia)
    {
        string? cursorPath = BuildSamplePath(startTemplate.Segments);
        int visitedCount = 0;

        for (int hop = 0; hop < visited.Length && !string.IsNullOrEmpty(cursorPath); hop++)
        {
            for (int v = 0; v < visitedCount; v++)
            {
                if (string.Equals(visited[v], cursorPath, StringComparison.Ordinal))
                {
                    cycleVia = cursorPath;
                    return true;
                }
            }

            visited[visitedCount++] = cursorPath!;

            if (!TryMatchHighestScore(cursorPath!, allRoutes, out (ParsedRouteTemplate Template, ParsedRouteTemplate? ParentTemplate) matched, out string[] pathSegments) ||
                matched.ParentTemplate is null)
            {
                cycleVia = null;
                return false;
            }

            cursorPath = SubstituteParentSamplePath(matched.Template, pathSegments, matched.ParentTemplate);
        }

        cycleVia = null;
        return false;
    }

    private static string BuildSamplePath(EquatableArray<RouteTemplateSegment> segments)
    {
        if (segments.IsEmpty)
        {
            return "/";
        }

        var sb = new StringBuilder(segments.Length * 12);
        for (int i = 0; i < segments.Length; i++)
        {
            sb.Append('/');
            if (segments[i].IsParam)
            {
                sb.Append("__ravia_p").Append(i.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(segments[i].Text);
            }
        }

        return sb.ToString();
    }

    private static bool TryMatchHighestScore(
        string samplePath,
        List<(ParsedRouteTemplate Template, ParsedRouteTemplate? ParentTemplate)> allRoutes,
        out (ParsedRouteTemplate Template, ParsedRouteTemplate? ParentTemplate) best,
        out string[] pathSegments)
    {
        if (!RouteTemplateParser.TrySplitNavigationLiteral(samplePath, out pathSegments, out _))
        {
            best = default;
            return false;
        }

        best = default;
        int bestScore = -1;
        for (int i = 0; i < allRoutes.Count; i++)
        {
            int score = RouteTemplateParser.ScoreMatch(allRoutes[i].Template, pathSegments);
            if (score > bestScore)
            {
                bestScore = score;
                best = allRoutes[i];
            }
        }

        return bestScore >= 0;
    }

    private static string? SubstituteParentSamplePath(
        ParsedRouteTemplate matchedTemplate,
        string[] pathSegments,
        ParsedRouteTemplate parentTemplate)
    {
        if (parentTemplate.Segments.IsEmpty)
        {
            return "/";
        }

        var paramValues = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < matchedTemplate.Segments.Length && i < pathSegments.Length; i++)
        {
            if (matchedTemplate.Segments[i].IsParam)
            {
                paramValues[matchedTemplate.Segments[i].Text] = pathSegments[i];
            }
        }

        var sb = new StringBuilder(parentTemplate.NormalizedRegistryPattern.Length + 16);
        for (int i = 0; i < parentTemplate.Segments.Length; i++)
        {
            sb.Append('/');
            RouteTemplateSegment seg = parentTemplate.Segments[i];
            if (seg.IsParam)
            {
                if (!paramValues.TryGetValue(seg.Text, out string? val) || string.IsNullOrEmpty(val))
                {
                    return null;
                }

                sb.Append(val);
            }
            else
            {
                sb.Append(seg.Text);
            }
        }

        return sb.ToString();
    }

    private static void ReportParentOptionDiag(
        PendingRouteCandidate route,
        string subject,
        string message,
        List<RouteDiagnosticModel> diagnostics)
    {
        if (route.ParentOptionsSource.HasValue)
        {
            ParsedRouteOptionsEntry opt = route.ParentOptionsSource.Value;
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV061",
                opt.FilePath,
                opt.AnchorKind,
                opt.AnchorIndex,
                opt.RawParentPath ?? subject,
                opt.ExplicitSpan,
                subject,
                message));
        }
        else
        {
            diagnostics.Add(new RouteDiagnosticModel(
                "RAV061",
                route.FilePath,
                RouteDiagnosticAnchorKind.PageDirective,
                route.PageIndex,
                route.ParsedTemplate.RawTemplate,
                default,
                subject,
                message));
        }
    }

    private static ConstructorDiDescriptor ExtractConstructorDi(
        PageComponentInput input,
        INamedTypeSymbol? componentSymbol,
        Compilation compilation,
        CancellationToken ct)
    {
        var explicitCtors = new List<(bool HasActivator, string? UnsupportedParam, List<DiConstructorParamDescriptor> Params)>();

        if (componentSymbol is not null)
        {
            foreach (IMethodSymbol ctor in componentSymbol.InstanceConstructors)
            {
                if (ctor.IsStatic || ctor.IsImplicitlyDeclared || !compilation.IsSymbolAccessibleWithin(ctor, compilation.Assembly))
                {
                    continue;
                }

                // Skip constructors declared strictly in generated `.ide.g.cs`/`.ravia.g.cs` trees so `@code` constructors are not double-counted.
                if (IsDeclaredStrictlyInGeneratedFiles(ctor))
                {
                    continue;
                }

                bool hasAct = false;
                foreach (AttributeData attr in ctor.GetAttributes())
                {
                    if (string.Equals(GetFullMetadataName(attr.AttributeClass), RaviaActivatorAttrMetadataName, StringComparison.Ordinal))
                    {
                        hasAct = true;
                        break;
                    }
                }

                string? unsupported = null;
                var list = new List<DiConstructorParamDescriptor>(ctor.Parameters.Length);
                for (int p = 0; p < ctor.Parameters.Length; p++)
                {
                    IParameterSymbol ps = ctor.Parameters[p];
                    if (ps.RefKind != RefKind.None || ps.IsParams)
                    {
                        unsupported ??= ps.Name;
                        continue;
                    }

                    bool isNullVal = ps.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
                    bool isNull = ps.NullableAnnotation == NullableAnnotation.Annotated || isNullVal;
                    string typeName = ps.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
                        SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
                        SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers));
                    string? defExpr = ps.HasExplicitDefaultValue ? FormatSymbolDefaultLiteral(ps) : null;
                    list.Add(new DiConstructorParamDescriptor(ps.Name, typeName, isNull, ps.HasExplicitDefaultValue, defExpr, isNullVal));
                }

                explicitCtors.Add((hasAct, unsupported, list));
            }
        }

        for (int b = 0; b < input.TrimmedCodeBlocks.Length; b++)
        {
            string code = input.TrimmedCodeBlocks[b];
            if (string.IsNullOrWhiteSpace(code)) continue;

            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class " + input.ComponentName + " {\n" + code + "\n}", ParseOptions, cancellationToken: ct);
            SyntaxNode root = tree.GetRoot(ct);
            foreach (ConstructorDeclarationSyntax ctor in root.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
            {
                if (ctor.Parent is not ClassDeclarationSyntax parentCls ||
                    !string.Equals(parentCls.Identifier.ValueText, input.ComponentName, StringComparison.Ordinal) ||
                    ctor.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    continue;
                }

                if (!ctor.Modifiers.Any(SyntaxKind.PublicKeyword) && !ctor.Modifiers.Any(SyntaxKind.InternalKeyword))
                {
                    continue;
                }

                bool hasAct = HasAttributeSyntax(ctor.AttributeLists, "RaviaActivator");
                string? unsupported = null;
                var list = new List<DiConstructorParamDescriptor>(ctor.ParameterList.Parameters.Count);
                for (int p = 0; p < ctor.ParameterList.Parameters.Count; p++)
                {
                    ParameterSyntax ps = ctor.ParameterList.Parameters[p];
                    if (ps.Modifiers.Any(SyntaxKind.RefKeyword) || ps.Modifiers.Any(SyntaxKind.OutKeyword) ||
                        ps.Modifiers.Any(SyntaxKind.InKeyword) || ps.Modifiers.Any(SyntaxKind.ParamsKeyword))
                    {
                        unsupported ??= ps.Identifier.ValueText;
                        continue;
                    }

                    string rawType = ps.Type?.ToString().Trim() ?? "object";
                    bool isNull = TryUnwrapNullableSyntax(rawType, out string unwrapped);
                    ITypeSymbol? sym = ResolveTypeSymbol(unwrapped, input, componentSymbol, compilation);
                    bool isNullVal = isNull && sym is { IsValueType: true };
                    string resolved = sym is not null ? sym.ToDisplayString(GlobalFormat) : unwrapped;
                    if (isNull && !resolved.EndsWith("?", StringComparison.Ordinal))
                    {
                        resolved += "?";
                    }

                    bool hasDef = ps.Default is not null;
                    string? defExpr = ps.Default?.Value.ToString().Trim();
                    list.Add(new DiConstructorParamDescriptor(ps.Identifier.ValueText, resolved, isNull, hasDef, defExpr, isNullVal));
                }

                explicitCtors.Add((hasAct, unsupported, list));
            }
        }

        if (explicitCtors.Count == 0)
        {
            return ConstructorDiDescriptor.Default;
        }

        var activators = new List<int>();
        for (int i = 0; i < explicitCtors.Count; i++)
        {
            if (explicitCtors[i].HasActivator) activators.Add(i);
        }

        int selectedIdx;
        if (activators.Count > 1)
        {
            return new ConstructorDiDescriptor(DiConstructorStatus.AmbiguousMultipleActivators, EquatableArray<DiConstructorParamDescriptor>.Empty, "multiple constructors marked with '[RaviaActivator]'");
        }
        else if (activators.Count == 1)
        {
            selectedIdx = activators[0];
        }
        else if (explicitCtors.Count > 1)
        {
            return new ConstructorDiDescriptor(DiConstructorStatus.AmbiguousMultipleCtors, EquatableArray<DiConstructorParamDescriptor>.Empty, "multiple accessible constructors");
        }
        else
        {
            selectedIdx = 0;
        }

        var chosen = explicitCtors[selectedIdx];
        if (chosen.UnsupportedParam is not null)
        {
            return new ConstructorDiDescriptor(DiConstructorStatus.UnsupportedParameterModifier, EquatableArray<DiConstructorParamDescriptor>.Empty, chosen.UnsupportedParam);
        }

        if (chosen.Params.Count == 0)
        {
            return ConstructorDiDescriptor.Default;
        }

        return new ConstructorDiDescriptor(DiConstructorStatus.Valid, EquatableArray<DiConstructorParamDescriptor>.FromList(chosen.Params));
    }

    private static string FormatSymbolDefaultLiteral(IParameterSymbol ps)
    {
        if (ps.ExplicitDefaultValue is null) return "default";
        if (ps.ExplicitDefaultValue is bool b) return b ? "true" : "false";
        if (ps.ExplicitDefaultValue is string s) return SymbolDisplay.FormatLiteral(s, quote: true);
        if (ps.ExplicitDefaultValue is char ch) return SymbolDisplay.FormatLiteral(ch, quote: true);
        if (ps.ExplicitDefaultValue is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
        return "default";
    }

    private static List<BoundQueryParam> DisambiguateBuilderParamNames(
        List<BoundRouteParam> pathParams,
        List<BoundQueryParam> queryParams)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < pathParams.Count; i++)
        {
            used.Add(pathParams[i].BuilderParamName);
        }

        var adjusted = new List<BoundQueryParam>(queryParams.Count);
        for (int i = 0; i < queryParams.Count; i++)
        {
            BoundQueryParam q = queryParams[i];
            string paramName = MakeUniqueBuilderParamName(q.BuilderParamName, used);
            adjusted.Add(new BoundQueryParam(
                q.QueryKey,
                q.PropertyName,
                paramName,
                q.UnderlyingTypeName,
                q.IsValueType,
                q.IsNullableValueType,
                q.IsFlagsEnum,
                q.IsPublicType,
                q.ValueKind,
                q.FormatKind));
        }

        return adjusted;
    }

    private static string MakeUniqueBuilderParamName(string baseName, HashSet<string> used)
    {
        string candidate = baseName;
        int suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = baseName + suffix.ToString(CultureInfo.InvariantCulture);
            suffix++;
        }

        return candidate;
    }

    private static List<ResolvedPageRoute> FinalizeBuilderNamesAndBuildModels(List<PendingRouteCandidate> candidates)
    {
        // Detect cross-namespace component name collisions.
        var namespacesByComponentName = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (!namespacesByComponentName.TryGetValue(candidates[i].ComponentName, out HashSet<string>? set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                namespacesByComponentName[candidates[i].ComponentName] = set;
            }

            set.Add(candidates[i].Namespace);
        }

        var usedSignatures = new HashSet<string>(StringComparer.Ordinal);
        var usedRouteIds = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new List<ResolvedPageRoute>(candidates.Count);

        for (int i = 0; i < candidates.Count; i++)
        {
            PendingRouteCandidate c = candidates[i];
            string baseMethodName = namespacesByComponentName[c.ComponentName].Count > 1 && !string.IsNullOrEmpty(c.Namespace)
                ? SanitizeIdentifier(c.Namespace.Replace('.', '_')) + "_" + c.ComponentName
                : c.ComponentName;

            string sigTuple = BuildSignatureTuple(c.PathParams, c.QueryParams);
            string methodName = baseMethodName;
            if (!usedSignatures.Add(methodName + "|" + sigTuple))
            {
                string literalSuffix = BuildLiteralDisambiguationSuffix(c.ParsedTemplate);
                if (literalSuffix.Length > 0)
                {
                    methodName = baseMethodName + "_" + literalSuffix;
                }

                int counter = 2;
                string candidateName = methodName;
                while (!usedSignatures.Add(candidateName + "|" + sigTuple))
                {
                    candidateName = methodName + "_" + counter.ToString(CultureInfo.InvariantCulture);
                    counter++;
                }

                methodName = candidateName;
            }

            string routeIdBase = SanitizeIdentifier(baseMethodName) + "_" + c.PageIndex.ToString(CultureInfo.InvariantCulture);
            string routeId = routeIdBase;
            int idSuffix = 2;
            while (!usedRouteIds.Add(routeId))
            {
                routeId = routeIdBase + "_" + idSuffix.ToString(CultureInfo.InvariantCulture);
                idSuffix++;
            }

            resolved.Add(new ResolvedPageRoute(
                routeId: routeId,
                filePath: c.FilePath,
                componentFullTypeName: c.ComponentFullTypeName,
                componentGlobalTypeName: c.ComponentGlobalTypeName,
                componentName: c.ComponentName,
                builderMethodName: methodName,
                isComponentPublic: c.IsComponentPublic,
                isBuilderPublic: c.IsBuilderPublic,
                rawTemplate: c.ParsedTemplate.RawTemplate,
                canonicalMetadataTemplate: c.CanonicalMetadataTemplate,
                normalizedRegistryPattern: c.ParsedTemplate.NormalizedRegistryPattern,
                structuralKey: c.ParsedTemplate.StructuralKey,
                normalizedParentPath: c.NormalizedParentPath,
                branchId: c.BranchId,
                constructor: c.Constructor,
                segments: EquatableArray<RouteSegmentEmitModel>.FromList(c.Segments),
                pathParams: EquatableArray<BoundRouteParam>.FromList(c.PathParams),
                queryParams: EquatableArray<BoundQueryParam>.FromList(c.QueryParams)));
        }

        return resolved;
    }

    private static bool IsDeclaredStrictlyInGeneratedFiles(ISymbol symbol)
    {
        if (symbol.DeclaringSyntaxReferences.IsDefaultOrEmpty)
        {
            return false;
        }

        for (int i = 0; i < symbol.DeclaringSyntaxReferences.Length; i++)
        {
            if (!IsGeneratedFilePath(symbol.DeclaringSyntaxReferences[i].SyntaxTree.FilePath))
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildSignatureTuple(List<BoundRouteParam> pathParams, List<BoundQueryParam> queryParams)
    {
        var sb = new StringBuilder();
        int idx = 0;
        for (int i = 0; i < pathParams.Count; i++)
        {
            if (idx++ > 0) sb.Append(',');
            sb.Append(pathParams[i].UnderlyingTypeName);
        }

        for (int i = 0; i < queryParams.Count; i++)
        {
            if (idx++ > 0) sb.Append(',');
            sb.Append(queryParams[i].IsValueType
                ? queryParams[i].UnderlyingTypeName + "?"
                : queryParams[i].UnderlyingTypeName);
        }

        return sb.ToString();
    }

    private static string BuildLiteralDisambiguationSuffix(ParsedRouteTemplate template)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < template.Segments.Length; i++)
        {
            if (template.Segments[i].IsParam) continue;
            string seg = template.Segments[i].Text;
            bool capNext = true;
            for (int c = 0; c < seg.Length; c++)
            {
                char ch = seg[c];
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(capNext ? char.ToUpperInvariant(ch) : ch);
                    capNext = false;
                }
                else
                {
                    capNext = true;
                }
            }
        }

        return sb.Length > 0 && char.IsDigit(sb[0]) ? "Route" + sb : sb.ToString();
    }

    private static string SanitizeIdentifier(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        }

        if (sb.Length == 0 || char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }
}
