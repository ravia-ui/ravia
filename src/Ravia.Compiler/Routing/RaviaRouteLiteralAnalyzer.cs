using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

/// <summary>
/// Compile-time Roslyn <see cref="DiagnosticAnalyzer"/> validating hardcoded navigation path string literals
/// passed to <c>INavigator</c>, <c>NavigationController</c>, <c>ShellNavigationController</c>,
/// <c>new NavigationController(...)</c>, and <c>new ShellBranch(...)</c> against discovered <c>@page</c>
/// directives, referenced <c>AssemblyMetadata("Ravia.Route")</c>, and local <c>RouteRegistry.Map</c> literals.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RaviaRouteLiteralAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableArray<DiagnosticDescriptor> Supported =
        ImmutableArray.Create(RaviaDiagnostics.InvalidPageRoute);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Supported;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext startContext)
    {
        if (startContext.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                "build_property.RaviaValidateRouteLiterals",
                out string? validateRaw) &&
            string.Equals(validateRaw?.Trim(), "false", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Compilation compilation = startContext.Compilation;
        INamedTypeSymbol? routeRegistrySym = compilation.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry");
        if (routeRegistrySym is null)
        {
            return;
        }

        INamedTypeSymbol? iNavigatorSym = compilation.GetTypeByMetadataName("Ravia.Navigation.INavigator");
        INamedTypeSymbol? navControllerSym = compilation.GetTypeByMetadataName("Ravia.Navigation.NavigationController");
        INamedTypeSymbol? shellNavSym = compilation.GetTypeByMetadataName("Ravia.Navigation.ShellNavigationController");
        INamedTypeSymbol? shellBranchSym = compilation.GetTypeByMetadataName("Ravia.Navigation.ShellBranch");

        CancellationToken ct = startContext.CancellationToken;

        // 1. Collect @page routes (assembly metadata + AdditionalFiles + referenced assemblies).
        var pageEntries = new List<AnalyzedRouteEntry>();
        var seenPageKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        bool hasAnyPageRoute = false;

        // Local AssemblyMetadata("Ravia.Route") emitted by RaviaRazorGenerator (carries canonical resolved constraints).
        CollectAssemblyRouteMetadata(compilation.Assembly, requireRouteModule: false, compilation, pageEntries, seenPageKeys, ref hasAnyPageRoute);

        // Referenced assemblies' AssemblyMetadata("Ravia.Route"): ONLY from assemblies also advertising public Ravia.RouteModule.
        foreach (IAssemblySymbol refAsm in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            ct.ThrowIfCancellationRequested();
            CollectAssemblyRouteMetadata(refAsm, requireRouteModule: true, compilation, pageEntries, seenPageKeys, ref hasAnyPageRoute);
        }

        // Local AdditionalFiles (.ravia / .razor) in case the analyzer runs without prior generator metadata.
        ImmutableArray<AdditionalText> additionalFiles = startContext.Options.AdditionalFiles;
        for (int i = 0; i < additionalFiles.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            AdditionalText file = additionalFiles[i];
            if (!RaviaRazorGenerator.IsRaviaMarkupFile(file.Path) || RazorParser.IsImportsFilePath(file.Path))
            {
                continue;
            }

            string? text = file.GetText(ct)?.ToString();
            if (string.IsNullOrEmpty(text) || text!.IndexOf("@page", StringComparison.Ordinal) < 0)
            {
                continue;
            }

            RazorDocumentModel parsedDoc = RazorParser.Parse(file.Path, text, rootNamespace: null, projectDir: null);
            for (int p = 0; p < parsedDoc.Pages.Length; p++)
            {
                if (RouteTemplateParser.TryParse(parsedDoc.Pages[p].RawTemplate, out ParsedRouteTemplate? tpl, out _) &&
                    tpl is not null)
                {
                    hasAnyPageRoute = true;
                    AddOrUpgradeRouteEntry(tpl, parsedDoc, compilation, pageEntries, seenPageKeys);
                }
            }
        }

        // Exit early when zero @page routes exist in this compilation or referenced assemblies.
        if (!hasAnyPageRoute)
        {
            return;
        }

        // 2. Synchronously pre-scan compilation.SyntaxTrees ONCE for manual RouteRegistry.Map("literal", ...) calls
        // using pure syntax inspection (avoiding RS1030 Compilation.GetSemanticModel in analyzers).
        CollectManualMapRoutes(compilation, pageEntries, seenPageKeys, ct);

        ImmutableArray<AnalyzedRouteEntry> knownRoutes = pageEntries.ToImmutableArray();
        var templatesForSuggestions = new ParsedRouteTemplate[knownRoutes.Length];
        for (int i = 0; i < knownRoutes.Length; i++)
        {
            templatesForSuggestions[i] = knownRoutes[i].Template;
        }

        startContext.RegisterOperationAction(
            ctx => AnalyzeInvocation(ctx, iNavigatorSym, navControllerSym, shellNavSym, knownRoutes, templatesForSuggestions),
            OperationKind.Invocation);

        startContext.RegisterOperationAction(
            ctx => AnalyzeObjectCreation(ctx, navControllerSym, shellBranchSym, knownRoutes, templatesForSuggestions),
            OperationKind.ObjectCreation);
    }

    private static void AnalyzeInvocation(
        OperationAnalysisContext ctx,
        INamedTypeSymbol? iNavigatorSym,
        INamedTypeSymbol? navControllerSym,
        INamedTypeSymbol? shellNavSym,
        ImmutableArray<AnalyzedRouteEntry> knownRoutes,
        ParsedRouteTemplate[] suggestionTemplates)
    {
        if (ShouldSkipOperation(ctx))
        {
            return;
        }

        var invocation = (IInvocationOperation)ctx.Operation;
        IMethodSymbol target = invocation.TargetMethod;
        INamedTypeSymbol? containingType = target.ContainingType;
        if (containingType is null)
        {
            return;
        }

        bool isNavCall =
            (iNavigatorSym is not null && SymbolEqualityComparer.Default.Equals(containingType, iNavigatorSym) &&
             IsNavigatorPathMethod(target.Name)) ||
            (navControllerSym is not null && SymbolEqualityComparer.Default.Equals(containingType, navControllerSym) &&
             IsNavControllerPathMethod(target.Name)) ||
            (shellNavSym is not null && SymbolEqualityComparer.Default.Equals(containingType, shellNavSym) &&
             string.Equals(target.Name, "NavigateDeepLinkAsync", StringComparison.Ordinal));

        if (!isNavCall)
        {
            return;
        }

        IArgumentOperation? pathArg = FindArgumentByParameterName(invocation.Arguments, "path");
        if (pathArg is null)
        {
            return;
        }

        ValidatePathArgument(ctx, pathArg.Value, knownRoutes, suggestionTemplates);
    }

    private static void AnalyzeObjectCreation(
        OperationAnalysisContext ctx,
        INamedTypeSymbol? navControllerSym,
        INamedTypeSymbol? shellBranchSym,
        ImmutableArray<AnalyzedRouteEntry> knownRoutes,
        ParsedRouteTemplate[] suggestionTemplates)
    {
        if (ShouldSkipOperation(ctx))
        {
            return;
        }

        var creation = (IObjectCreationOperation)ctx.Operation;
        INamedTypeSymbol? type = creation.Type as INamedTypeSymbol;
        if (type is null)
        {
            return;
        }

        bool isNavCtor = navControllerSym is not null && SymbolEqualityComparer.Default.Equals(type, navControllerSym);
        bool isBranchCtor = shellBranchSym is not null && SymbolEqualityComparer.Default.Equals(type, shellBranchSym);
        if (!isNavCtor && !isBranchCtor)
        {
            return;
        }

        IArgumentOperation? initialPathArg = FindArgumentByParameterName(creation.Arguments, "initialPath")
            ?? FindArgumentByParameterName(creation.Arguments, "InitialPath");
        if (initialPathArg is null || initialPathArg.ArgumentKind == ArgumentKind.DefaultValue)
        {
            return;
        }

        ValidatePathArgument(ctx, initialPathArg.Value, knownRoutes, suggestionTemplates);
    }

    private static bool ShouldSkipOperation(OperationAnalysisContext ctx)
    {
        SyntaxTree? tree = ctx.Operation.Syntax.SyntaxTree;
        if (tree is not null)
        {
            string filePath = tree.FilePath;
            if (filePath.EndsWith(RaviaRouteEmitter.HintName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Skip RenderWeb and lifted __RenderWeb* fragment lambdas/methods in generated .g.cs
            // to prevent duplicate RAV061 diagnostics when RaviaEmitWeb=true.
            if (filePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase))
            {
                for (ISymbol? s = ctx.ContainingSymbol; s is IMethodSymbol m; s = m.ContainingSymbol)
                {
                    if (string.Equals(m.Name, "RenderWeb", StringComparison.Ordinal) ||
                        m.Name.StartsWith("__RenderWeb", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static void ValidatePathArgument(
        OperationAnalysisContext ctx,
        IOperation valueOp,
        ImmutableArray<AnalyzedRouteEntry> knownRoutes,
        ParsedRouteTemplate[] suggestionTemplates)
    {
        Optional<object?> constant = valueOp.ConstantValue;
        if (!constant.HasValue || constant.Value is not string literal)
        {
            return;
        }

        if (!TryValidateLiteralAgainstKnownRoutes(literal, knownRoutes, suggestionTemplates, out string? errorMessage))
        {
            ctx.ReportDiagnostic(Diagnostic.Create(
                RaviaDiagnostics.InvalidPageRoute,
                valueOp.Syntax.GetLocation(),
                literal,
                errorMessage!));
        }
    }

    internal static bool TryValidateLiteralAgainstKnownRoutes(
        string literal,
        ImmutableArray<AnalyzedRouteEntry> knownRoutes,
        IReadOnlyList<ParsedRouteTemplate> suggestionTemplates,
        out string? errorMessage)
    {
        errorMessage = null;
        if (!RouteTemplateParser.TrySplitNavigationLiteral(literal, out string[] pathSegments, out _))
        {
            string? suggestion = RouteTemplateParser.FindClosestRouteSuggestion(literal, suggestionTemplates);
            errorMessage = suggestion is not null
                ? $"malformed navigation path; did you mean '{suggestion}'?"
                : "navigation path must start with '/' and contain no empty segments.";
            return false;
        }

        int bestIdx = -1;
        int bestScore = -1;
        for (int i = 0; i < knownRoutes.Length; i++)
        {
            int score = RouteTemplateParser.ScoreMatch(knownRoutes[i].Template, pathSegments);
            if (score > bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        if (bestIdx < 0)
        {
            string? suggestion = RouteTemplateParser.FindClosestRouteSuggestion(literal, suggestionTemplates);
            errorMessage = suggestion is not null
                ? $"no matching route found; did you mean '{suggestion}'?"
                : "no matching route found in this compilation.";
            return false;
        }

        AnalyzedRouteEntry best = knownRoutes[bestIdx];
        if (!RouteTemplateParser.TryValidateSegmentConstraints(
            best.Template,
            pathSegments,
            (constraint, unescapedValue) => ValidateCustomConstraint(best, constraint, unescapedValue),
            out string? mismatchError))
        {
            errorMessage = mismatchError ?? $"value does not satisfy constraints on '{best.Template.RawTemplate}'.";
            return false;
        }

        return true;
    }

    private static bool ValidateCustomConstraint(AnalyzedRouteEntry entry, string constraint, string unescapedValue)
    {
        if (entry.EnumConstraints.IsDefaultOrEmpty)
        {
            return true;
        }

        for (int i = 0; i < entry.EnumConstraints.Length; i++)
        {
            AnalyzedEnumConstraint ec = entry.EnumConstraints[i];
            if (!string.Equals(ec.ConstraintKey, constraint, StringComparison.Ordinal))
            {
                continue;
            }

            return ec.IsValidValue(unescapedValue);
        }

        // Custom ISpanParsable<T> types cannot be executed at compile time; accept structurally.
        return true;
    }

    private static void CollectAssemblyRouteMetadata(
        IAssemblySymbol assembly,
        bool requireRouteModule,
        Compilation compilation,
        List<AnalyzedRouteEntry> entries,
        Dictionary<string, int> seenByStructuralKey,
        ref bool hasAnyPageRoute)
    {
        List<string>? templates = null;
        bool hasRouteModule = !requireRouteModule;

        foreach (AttributeData attr in assembly.GetAttributes())
        {
            if (!string.Equals(RouteDiscovery.GetFullMetadataName(attr.AttributeClass), RouteDiscovery.AssemblyMetadataAttrName, StringComparison.Ordinal))
            {
                continue;
            }

            if (attr.ConstructorArguments.Length != 2 ||
                attr.ConstructorArguments[0].Value is not string key ||
                attr.ConstructorArguments[1].Value is not string val)
            {
                continue;
            }

            if (string.Equals(key, "Ravia.RouteModule", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(val))
            {
                hasRouteModule = true;
            }
            else if (string.Equals(key, "Ravia.Route", StringComparison.Ordinal))
            {
                templates ??= new List<string>(4);
                templates.Add(val);
            }
        }

        if (!hasRouteModule || templates is null)
        {
            return;
        }

        for (int i = 0; i < templates.Count; i++)
        {
            if (RouteTemplateParser.TryParse(templates[i], out ParsedRouteTemplate? parsed, out _, allowNestedMetadataSeparator: true) &&
                parsed is not null)
            {
                hasAnyPageRoute = true;
                AddOrUpgradeRouteEntry(parsed, razorDoc: null, compilation, entries, seenByStructuralKey);
            }
        }
    }

    private static void CollectManualMapRoutes(
        Compilation compilation,
        List<AnalyzedRouteEntry> entries,
        Dictionary<string, int> seenByStructuralKey,
        CancellationToken ct)
    {
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            ct.ThrowIfCancellationRequested();
            if (tree.FilePath.EndsWith(RaviaRouteEmitter.HintName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            SyntaxNode root = tree.GetRoot(ct);
            Dictionary<string, string>? localStringConsts = null;

            foreach (InvocationExpressionSyntax inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                string? methodName = inv.Expression switch
                {
                    MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                    IdentifierNameSyntax id => id.Identifier.ValueText,
                    _ => null,
                };

                if (!string.Equals(methodName, "Map", StringComparison.Ordinal) ||
                    inv.ArgumentList.Arguments.Count is < 2 or > 3)
                {
                    continue;
                }

                ExpressionSyntax firstArgExpr = inv.ArgumentList.Arguments[0].Expression;
                string? rawPattern = TryExtractSyntaxStringLiteral(firstArgExpr, root, ref localStringConsts);
                if (string.IsNullOrWhiteSpace(rawPattern) || rawPattern![0] != '/')
                {
                    continue;
                }

                string normalizedPattern = NormalizeManualMapPattern(rawPattern);
                if (RouteTemplateParser.TryParse(normalizedPattern, out ParsedRouteTemplate? parsed, out _) && parsed is not null)
                {
                    // Manual RouteRegistry.Map entries never override a typed @page constraint on the same structural key.
                    if (!seenByStructuralKey.ContainsKey(parsed.StructuralKey))
                    {
                        seenByStructuralKey[parsed.StructuralKey] = entries.Count;
                        entries.Add(new AnalyzedRouteEntry(parsed, ImmutableArray<AnalyzedEnumConstraint>.Empty));
                    }
                }
            }
        }
    }

    private static string? TryExtractSyntaxStringLiteral(
        ExpressionSyntax expr,
        SyntaxNode root,
        ref Dictionary<string, string>? localStringConsts)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return lit.Token.ValueText;
        }

        if (expr is IdentifierNameSyntax id)
        {
            if (localStringConsts is null)
            {
                localStringConsts = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (FieldDeclarationSyntax field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
                {
                    if (!field.Modifiers.Any(SyntaxKind.ConstKeyword)) continue;
                    foreach (VariableDeclaratorSyntax v in field.Declaration.Variables)
                    {
                        if (v.Initializer?.Value is LiteralExpressionSyntax initLit &&
                            initLit.IsKind(SyntaxKind.StringLiteralExpression))
                        {
                            localStringConsts[v.Identifier.ValueText] = initLit.Token.ValueText;
                        }
                    }
                }

                foreach (LocalDeclarationStatementSyntax local in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
                {
                    if (!local.IsConst) continue;
                    foreach (VariableDeclaratorSyntax v in local.Declaration.Variables)
                    {
                        if (v.Initializer?.Value is LiteralExpressionSyntax initLit &&
                            initLit.IsKind(SyntaxKind.StringLiteralExpression))
                        {
                            localStringConsts[v.Identifier.ValueText] = initLit.Token.ValueText;
                        }
                    }
                }
            }

            if (localStringConsts.TryGetValue(id.Identifier.ValueText, out string? constVal))
            {
                return constVal;
            }
        }

        return null;
    }

    private static string NormalizeManualMapPattern(string raw)
    {
        string trimmed = raw.Trim();
        int qIdx = trimmed.IndexOf('?');
        if (qIdx >= 0) trimmed = trimmed.Substring(0, qIdx);
        trimmed = trimmed.Trim('/');
        return trimmed.Length == 0 ? "/" : "/" + trimmed;
    }

    private static void AddOrUpgradeRouteEntry(
        ParsedRouteTemplate template,
        RazorDocumentModel? razorDoc,
        Compilation compilation,
        List<AnalyzedRouteEntry> entries,
        Dictionary<string, int> seenByStructuralKey)
    {
        AnalyzedRouteEntry entry = BuildAnalyzedEntry(template, razorDoc, compilation);
        if (seenByStructuralKey.TryGetValue(template.StructuralKey, out int existingIdx))
        {
            if (CountConstraints(template) > CountConstraints(entries[existingIdx].Template))
            {
                entries[existingIdx] = entry;
            }

            return;
        }

        seenByStructuralKey[template.StructuralKey] = entries.Count;
        entries.Add(entry);
    }

    private static int CountConstraints(ParsedRouteTemplate template)
    {
        int count = 0;
        for (int i = 0; i < template.Segments.Length; i++)
        {
            if (!string.IsNullOrEmpty(template.Segments[i].Constraint))
            {
                count++;
            }
        }

        return count;
    }

    private static AnalyzedRouteEntry BuildAnalyzedEntry(
        ParsedRouteTemplate template,
        RazorDocumentModel? razorDoc,
        Compilation compilation)
    {
        List<AnalyzedEnumConstraint>? enumConstraints = null;
        for (int i = 0; i < template.Segments.Length; i++)
        {
            RouteTemplateSegment seg = template.Segments[i];
            if (!seg.IsParam || string.IsNullOrEmpty(seg.Constraint))
            {
                continue;
            }

            string constraint = seg.Constraint!;
            if (RouteTemplateParser.TryGetBuiltInConstraint(constraint, out _))
            {
                continue;
            }

            INamedTypeSymbol? enumSym = ResolveConstraintEnumSymbol(constraint, razorDoc, compilation);
            if (enumSym is not null && enumSym.TypeKind == TypeKind.Enum)
            {
                enumConstraints ??= new List<AnalyzedEnumConstraint>(2);
                enumConstraints.Add(AnalyzedEnumConstraint.FromEnumSymbol(constraint, enumSym));
            }
        }

        return new AnalyzedRouteEntry(
            template,
            enumConstraints is null ? ImmutableArray<AnalyzedEnumConstraint>.Empty : enumConstraints.ToImmutableArray());
    }

    private static INamedTypeSymbol? ResolveConstraintEnumSymbol(
        string constraint,
        RazorDocumentModel? razorDoc,
        Compilation compilation)
    {
        string clean = constraint.StartsWith("global::", StringComparison.Ordinal)
            ? constraint.Substring("global::".Length)
            : constraint;

        INamedTypeSymbol? sym = compilation.GetTypeByMetadataName(clean);
        if (sym is not null)
        {
            return sym;
        }

        int lastDot = clean.LastIndexOf('.');
        if (lastDot > 0)
        {
            sym = compilation.GetTypeByMetadataName(clean.Substring(0, lastDot) + "+" + clean.Substring(lastDot + 1));
            if (sym is not null)
            {
                return sym;
            }
        }

        if (razorDoc is not null)
        {
            PageComponentInput probe = PageComponentInput.FromDocument(razorDoc);
            return RouteDiscovery.ResolveTypeSymbol(clean, probe, componentSymbol: null, compilation) as INamedTypeSymbol;
        }

        return null;
    }

    private static bool IsNavigatorPathMethod(string name) =>
        string.Equals(name, "Push", StringComparison.Ordinal) ||
        string.Equals(name, "PushAsync", StringComparison.Ordinal) ||
        string.Equals(name, "Replace", StringComparison.Ordinal) ||
        string.Equals(name, "TryReplaceAsync", StringComparison.Ordinal);

    private static bool IsNavControllerPathMethod(string name) =>
        IsNavigatorPathMethod(name) ||
        string.Equals(name, "ResetTo", StringComparison.Ordinal);

    private static IArgumentOperation? FindArgumentByParameterName(
        ImmutableArray<IArgumentOperation> args,
        string paramName)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Parameter is { } p &&
                string.Equals(p.Name, paramName, StringComparison.Ordinal))
            {
                return args[i];
            }
        }

        return null;
    }

    internal readonly struct AnalyzedEnumConstraint
    {
        public readonly string ConstraintKey;
        public readonly bool IsFlags;
        public readonly ImmutableHashSet<string> MemberNames;
        public readonly ImmutableHashSet<long> NumericValues;

        private AnalyzedEnumConstraint(
            string constraintKey,
            bool isFlags,
            ImmutableHashSet<string> memberNames,
            ImmutableHashSet<long> numericValues)
        {
            ConstraintKey = constraintKey;
            IsFlags = isFlags;
            MemberNames = memberNames;
            NumericValues = numericValues;
        }

        public static AnalyzedEnumConstraint FromEnumSymbol(string constraintKey, INamedTypeSymbol enumSym)
        {
            bool isFlags = false;
            foreach (AttributeData attr in enumSym.GetAttributes())
            {
                if (string.Equals(RouteDiscovery.GetFullMetadataName(attr.AttributeClass), RouteDiscovery.FlagsAttrMetadataName, StringComparison.Ordinal))
                {
                    isFlags = true;
                    break;
                }
            }

            ImmutableHashSet<string>.Builder names = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);
            ImmutableHashSet<long>.Builder nums = ImmutableHashSet.CreateBuilder<long>();
            foreach (ISymbol member in enumSym.GetMembers())
            {
                if (member is IFieldSymbol field && field.HasConstantValue)
                {
                    names.Add(field.Name);
                    if (TryConvertToInt64(field.ConstantValue, out long val))
                    {
                        nums.Add(val);
                    }
                }
            }

            return new AnalyzedEnumConstraint(constraintKey, isFlags, names.ToImmutable(), nums.ToImmutable());
        }

        public bool IsValidValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (IsFlags)
            {
                string[] parts = trimmed.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i].Trim();
                    if (part.Length == 0) return false;
                    if (MemberNames.Contains(part)) continue;
                    if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) continue;
                    return false;
                }

                return parts.Length > 0;
            }

            if (MemberNames.Contains(trimmed))
            {
                return true;
            }

            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numVal))
            {
                return NumericValues.Contains(numVal);
            }

            return false;
        }

        private static bool TryConvertToInt64(object? raw, out long value)
        {
            switch (raw)
            {
                case sbyte v: value = v; return true;
                case byte v: value = v; return true;
                case short v: value = v; return true;
                case ushort v: value = v; return true;
                case int v: value = v; return true;
                case uint v: value = v; return true;
                case long v: value = v; return true;
                case ulong v when v <= long.MaxValue: value = (long)v; return true;
                default: value = 0; return false;
            }
        }
    }

    internal readonly struct AnalyzedRouteEntry
    {
        public readonly ParsedRouteTemplate Template;
        public readonly ImmutableArray<AnalyzedEnumConstraint> EnumConstraints;

        public AnalyzedRouteEntry(
            ParsedRouteTemplate template,
            ImmutableArray<AnalyzedEnumConstraint> enumConstraints)
        {
            Template = template;
            EnumConstraints = enumConstraints;
        }
    }
}
