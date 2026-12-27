using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ravia.Cli.Commands;

/// <summary>
/// Roslyn syntax-aware <c>App.cs</c> wiring helper for <c>ravia styles init</c>.
/// Selects <c>App.Configure(RaviaAppBuilder)</c> unambiguously, inspects only invocations rooted at its
/// builder parameter, avoids unreachable code or illegal <c>using</c> prepends, preserves verbatim
/// identifiers such as <c>@class</c>, and verifies zero syntax diagnostics on the edited result.
/// </summary>
internal static class StylesAppWiring
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly Lazy<MetadataReference[]> ControlFlowProbeReferences = new(CreateControlFlowProbeReferences);

    public static bool TryWireAppCs(
        string source,
        string rootNamespace,
        IReadOnlyList<string> requestedSystems,
        bool omitsDefault,
        List<string> notes,
        out string updated)
    {
        updated = source;

        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, ParseOptions);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot();

        MethodDeclarationSyntax? configureMethod = FindConfigureMethod(root, out string? findDiagnostic);
        if (configureMethod is null)
        {
            notes.Add(findDiagnostic ?? "Could not locate Configure(RaviaAppBuilder ...) in App.cs; wire UseTheme(...) and UseStyleProviders(...) manually.");
            return false;
        }

        if (configureMethod.Body is not { } body || body.CloseBraceToken.IsMissing)
        {
            notes.Add("Could not safely edit non-block or malformed Configure(RaviaAppBuilder ...) body in App.cs; wire UseTheme(...) and UseStyleProviders(...) manually.");
            return false;
        }

        ParameterSyntax builderParam = configureMethod.ParameterList.Parameters[0];
        string paramValueText = builderParam.Identifier.ValueText;
        string paramEmitText = builderParam.Identifier.Text;

        InspectBuilderRegistrations(
            body,
            paramValueText,
            out bool hasThemeCall,
            out bool hasStyleWiring,
            out bool hasColorSchemeCall);

        if (hasThemeCall)
        {
            notes.Add("Preserved existing UseTheme(...) call in App.cs.");
        }

        if (hasStyleWiring)
        {
            notes.Add("Preserved existing style provider registration in App.cs.");
        }

        if (hasColorSchemeCall && !hasStyleWiring)
        {
            notes.Add("Preserved existing UseColorScheme(...) call in App.cs.");
        }

        if (hasThemeCall && hasStyleWiring)
        {
            return false;
        }

        if (MayEndPointBeUnreachable(tree, body))
        {
            notes.Add("Declined automatic App.cs wiring because Configure(RaviaAppBuilder ...) ends with a terminating control-flow statement (e.g., return/throw); wire UseTheme(...) and UseStyleProviders(...) manually before returning.");
            return false;
        }

        int openBraceIdx = body.OpenBraceToken.SpanStart;
        int closeBraceIdx = body.CloseBraceToken.SpanStart;
        string nl = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        string qualifier = DetermineGeneratedTypeQualifier(configureMethod, rootNamespace);
        var providerNames = new List<string>(requestedSystems.Count + 1);
        if (omitsDefault)
        {
            providerNames.Add("Default");
        }

        for (int i = 0; i < requestedSystems.Count; i++)
        {
            if (!providerNames.Contains(requestedSystems[i], StringComparer.Ordinal))
            {
                providerNames.Add(requestedSystems[i]);
            }
        }

        string initialSystem = omitsDefault
            ? requestedSystems[0]
            : (requestedSystems.Contains("Glass", StringComparer.Ordinal) ? "Glass" : requestedSystems[0]);

        string indent = DetectMethodBodyIndent(source, openBraceIdx, closeBraceIdx);
        var insert = new StringBuilder(256);

        if (!hasThemeCall)
        {
            insert.Append(indent)
                .Append(paramEmitText)
                .Append(".UseTheme(light: ")
                .Append(qualifier).Append("RaviaThemeTokens.Light, dark: ")
                .Append(qualifier).Append("RaviaThemeTokens.Dark);")
                .Append(nl);
        }

        if (!hasStyleWiring)
        {
            string providerArgs = string.Join(", ", providerNames.Select(p => $"{qualifier}RaviaStyleProviders.{p}"));
            insert.Append(indent)
                .Append(paramEmitText)
                .Append(".UseStyleProviders(").Append(providerArgs).Append(')')
                .Append(nl)
                .Append(indent).Append("    .UseDesignSystem(").Append(qualifier).Append("DesignSystems.").Append(initialSystem).Append(')');
            if (!hasColorSchemeCall)
            {
                insert.Append(nl)
                    .Append(indent).Append("    .UseColorScheme(global::Ravia.ColorScheme.System)");
            }

            insert.Append(';').Append(nl);
        }

        // Find start of the closing brace line so indentation stays clean.
        int insertPos = closeBraceIdx;
        while (insertPos > openBraceIdx && source[insertPos - 1] is ' ' or '\t')
        {
            insertPos--;
        }

        string prefixSpacing = insertPos > 0 && source[insertPos - 1] != '\n' ? nl : string.Empty;
        string candidate = source.Insert(insertPos, prefixSpacing + insert.ToString());

        // Re-parse candidate App.cs and guarantee zero syntax diagnostics before accepting the edit.
        SyntaxTree reparsed = CSharpSyntaxTree.ParseText(candidate, ParseOptions);
        if (reparsed.GetDiagnostics().Any(static d => d.Severity == DiagnosticSeverity.Error))
        {
            notes.Add("Declined automatic App.cs wiring because the candidate edit did not parse cleanly; wire UseTheme(...) and UseStyleProviders(...) manually.");
            return false;
        }

        updated = candidate;
        return true;
    }

    private static MethodDeclarationSyntax? FindConfigureMethod(CompilationUnitSyntax root, out string? diagnostic)
    {
        diagnostic = null;
        var appCandidates = new List<MethodDeclarationSyntax>();
        var otherCandidates = new List<MethodDeclarationSyntax>();
        bool hasAnyAppConfigureMethod = false;

        foreach (MethodDeclarationSyntax method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (!string.Equals(method.Identifier.ValueText, "Configure", StringComparison.Ordinal))
            {
                continue;
            }

            bool isTopLevelApp =
                method.Parent is TypeDeclarationSyntax enclosingType &&
                string.Equals(enclosingType.Identifier.ValueText, "App", StringComparison.Ordinal) &&
                enclosingType.Parent is not TypeDeclarationSyntax;

            if (isTopLevelApp)
            {
                hasAnyAppConfigureMethod = true;
            }

            if (method.ParameterList.Parameters.Count != 1)
            {
                continue;
            }

            TypeSyntax? paramType = method.ParameterList.Parameters[0].Type;
            if (paramType is null || !IsRaviaAppBuilderType(paramType, method))
            {
                continue;
            }

            if (isTopLevelApp)
            {
                appCandidates.Add(method);
            }
            else
            {
                otherCandidates.Add(method);
            }
        }

        if (appCandidates.Count == 1)
        {
            return appCandidates[0];
        }

        if (appCandidates.Count > 1)
        {
            diagnostic = "Multiple App.Configure(RaviaAppBuilder ...) declarations found in App.cs; wire UseTheme(...) and UseStyleProviders(...) manually.";
            return null;
        }

        if (hasAnyAppConfigureMethod)
        {
            diagnostic = "Found App.Configure(...) in App.cs with an unsupported or unrecognized parameter signature; declined falling back to helper Configure(...) methods. Wire UseTheme(...) and UseStyleProviders(...) manually.";
            return null;
        }

        if (otherCandidates.Count == 1)
        {
            return otherCandidates[0];
        }

        if (otherCandidates.Count > 1)
        {
            diagnostic = "Multiple ambiguous Configure(RaviaAppBuilder ...) declarations found in App.cs (and none on top-level class App); wire UseTheme(...) and UseStyleProviders(...) manually.";
            return null;
        }

        return null;
    }

    private static void InspectBuilderRegistrations(
        BlockSyntax body,
        string builderParamValueText,
        out bool hasThemeCall,
        out bool hasStyleWiring,
        out bool hasColorSchemeCall)
    {
        hasThemeCall = false;
        hasStyleWiring = false;
        hasColorSchemeCall = false;

        foreach (SyntaxNode node in body.DescendantNodes(descendIntoChildren: static n =>
                     n is not AnonymousFunctionExpressionSyntax and
                     not LocalFunctionStatementSyntax and
                     not BaseTypeDeclarationSyntax))
        {
            if (node is not InvocationExpressionSyntax invocation ||
                invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
            {
                continue;
            }

            if (!IsRootedAtParameter(memberAccess.Expression, builderParamValueText))
            {
                continue;
            }

            string name = memberAccess.Name.Identifier.ValueText;
            if (string.Equals(name, "UseTheme", StringComparison.Ordinal))
            {
                hasThemeCall = true;
            }
            else if (string.Equals(name, "UseStyleProvider", StringComparison.Ordinal) ||
                     string.Equals(name, "UseStyleProviders", StringComparison.Ordinal) ||
                     string.Equals(name, "UseAppearance", StringComparison.Ordinal))
            {
                hasStyleWiring = true;
            }
            else if (string.Equals(name, "UseColorScheme", StringComparison.Ordinal))
            {
                hasColorSchemeCall = true;
            }
        }
    }

    private static bool IsRootedAtParameter(ExpressionSyntax expr, string paramValueText)
    {
        ExpressionSyntax current = expr;
        while (true)
        {
            switch (current)
            {
                case ParenthesizedExpressionSyntax paren:
                    current = paren.Expression;
                    continue;
                case IdentifierNameSyntax id:
                    return string.Equals(id.Identifier.ValueText, paramValueText, StringComparison.Ordinal);
                case InvocationExpressionSyntax inv when inv.Expression is MemberAccessExpressionSyntax ma:
                    current = ma.Expression;
                    continue;
                case ConditionalAccessExpressionSyntax cond:
                    current = cond.Expression;
                    continue;
                default:
                    return false;
            }
        }
    }

    private static MetadataReference[] CreateControlFlowProbeReferences()
    {
        var refs = new List<MetadataReference>(2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa && !string.IsNullOrWhiteSpace(tpa))
        {
            foreach (string path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string fileName = Path.GetFileName(path);
                if ((string.Equals(fileName, "System.Private.CoreLib.dll", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(fileName, "System.Runtime.dll", StringComparison.OrdinalIgnoreCase)) &&
                    File.Exists(path) &&
                    seen.Add(path))
                {
                    refs.Add(MetadataReference.CreateFromFile(path));
                }
            }
        }

        if (refs.Count == 0)
        {
            string coreLib = typeof(object).Assembly.Location;
            if (!string.IsNullOrEmpty(coreLib) && File.Exists(coreLib) && seen.Add(coreLib))
            {
                refs.Add(MetadataReference.CreateFromFile(coreLib));
            }
        }

        return refs.ToArray();
    }

    private static bool MayEndPointBeUnreachable(SyntaxTree tree, BlockSyntax body) =>
        IsSemanticEndPointUnreachable(tree, body) ||
        MayStatementListEndPointBeUnreachable(body.Statements);

    private static bool IsSemanticEndPointUnreachable(SyntaxTree tree, BlockSyntax body)
    {
        if (body.Statements.Count == 0)
        {
            return false;
        }

        try
        {
            CSharpCompilation compilation = CSharpCompilation.Create(
                "RaviaStylesWiringControlFlowProbe",
                [tree],
                ControlFlowProbeReferences.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            SemanticModel model = compilation.GetSemanticModel(tree);
            ControlFlowAnalysis? flow = model.AnalyzeControlFlow(body.Statements[0], body.Statements[^1]);
            return flow is { Succeeded: true, EndPointIsReachable: false };
        }
        catch
        {
            return false;
        }
    }

    private static bool MayStatementListEndPointBeUnreachable(SyntaxList<StatementSyntax> statements)
    {
        bool endReachable = true;
        for (int i = 0; i < statements.Count; i++)
        {
            StatementSyntax stmt = statements[i];
            if (stmt is LocalFunctionStatementSyntax or EmptyStatementSyntax)
            {
                continue;
            }

            if (stmt is LabeledStatementSyntax labeled)
            {
                endReachable = true;
                StatementSyntax inner = labeled.Statement;
                while (inner is LabeledStatementSyntax nestedLabel)
                {
                    inner = nestedLabel.Statement;
                }

                if (inner is not LocalFunctionStatementSyntax and not EmptyStatementSyntax &&
                    IsUnconditionallyTerminating(inner))
                {
                    endReachable = false;
                }

                continue;
            }

            if (!endReachable)
            {
                continue;
            }

            if (IsUnconditionallyTerminating(stmt))
            {
                endReachable = false;
            }
        }

        return !endReachable;
    }

    private static bool IsUnconditionallyTerminating(StatementSyntax statement) => statement switch
    {
        ReturnStatementSyntax => true,
        ThrowStatementSyntax => true,
        GotoStatementSyntax => true,
        BlockSyntax block => MayStatementListEndPointBeUnreachable(block.Statements),
        LabeledStatementSyntax labeled => IsUnconditionallyTerminating(labeled.Statement),
        LockStatementSyntax lck => IsUnconditionallyTerminating(lck.Statement),
        UsingStatementSyntax usg => IsUnconditionallyTerminating(usg.Statement),
        CheckedStatementSyntax chk => IsUnconditionallyTerminating(chk.Block),
        UnsafeStatementSyntax uns => IsUnconditionallyTerminating(uns.Block),
        IfStatementSyntax ifStmt => IsIfUnconditionallyTerminating(ifStmt),
        TryStatementSyntax tryStmt =>
            (tryStmt.Finally is not null && IsUnconditionallyTerminating(tryStmt.Finally.Block)) ||
            (IsUnconditionallyTerminating(tryStmt.Block) &&
             tryStmt.Catches.All(static c => IsUnconditionallyTerminating(c.Block))),
        SwitchStatementSyntax sw =>
            sw.Sections.Any(static s => s.Labels.Any(static l => l is DefaultSwitchLabelSyntax)) &&
            sw.Sections.All(static s => MayStatementListEndPointBeUnreachable(s.Statements)),
        DoStatementSyntax doStmt =>
            !ContainsDirectBreak(doStmt.Statement) &&
            (IsUnconditionallyTerminating(doStmt.Statement) ||
             TryEvaluateConstantBool(doStmt.Condition) == true),
        WhileStatementSyntax wh =>
            TryEvaluateConstantBool(wh.Condition) == true &&
            !ContainsDirectBreak(wh.Statement),
        ForStatementSyntax fr =>
            (fr.Condition is null || TryEvaluateConstantBool(fr.Condition) == true) &&
            !ContainsDirectBreak(fr.Statement),
        _ => false,
    };

    private static bool IsIfUnconditionallyTerminating(IfStatementSyntax ifStmt)
    {
        bool? constCond = TryEvaluateConstantBool(ifStmt.Condition);
        if (constCond == true)
        {
            return IsUnconditionallyTerminating(ifStmt.Statement);
        }

        if (constCond == false)
        {
            return ifStmt.Else is not null && IsUnconditionallyTerminating(ifStmt.Else.Statement);
        }

        return ifStmt.Else is not null &&
               IsUnconditionallyTerminating(ifStmt.Statement) &&
               IsUnconditionallyTerminating(ifStmt.Else.Statement);
    }

    private static bool? TryEvaluateConstantBool(ExpressionSyntax expr)
    {
        switch (expr)
        {
            case ParenthesizedExpressionSyntax paren:
                return TryEvaluateConstantBool(paren.Expression);
            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.TrueLiteralExpression):
                return true;
            case LiteralExpressionSyntax lit when lit.IsKind(SyntaxKind.FalseLiteralExpression):
                return false;
            case PrefixUnaryExpressionSyntax unary when unary.IsKind(SyntaxKind.LogicalNotExpression):
                bool? operand = TryEvaluateConstantBool(unary.Operand);
                return operand.HasValue ? !operand.Value : null;
            case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.LogicalAndExpression):
                {
                    bool? left = TryEvaluateConstantBool(bin.Left);
                    if (left == false)
                    {
                        return false;
                    }

                    bool? right = TryEvaluateConstantBool(bin.Right);
                    return left == true && right == true ? true : right == false ? false : null;
                }

            case BinaryExpressionSyntax bin when bin.IsKind(SyntaxKind.LogicalOrExpression):
                {
                    bool? left = TryEvaluateConstantBool(bin.Left);
                    if (left == true)
                    {
                        return true;
                    }

                    bool? right = TryEvaluateConstantBool(bin.Right);
                    return left == false && right == false ? false : right == true ? true : null;
                }

            default:
                return null;
        }
    }

    private static bool ContainsDirectBreak(StatementSyntax loopBody) =>
        loopBody.DescendantNodesAndSelf(descendIntoChildren: static n =>
            n is not WhileStatementSyntax and
            not DoStatementSyntax and
            not ForStatementSyntax and
            not ForEachStatementSyntax and
            not SwitchStatementSyntax and
            not AnonymousFunctionExpressionSyntax and
            not LocalFunctionStatementSyntax)
        .OfType<BreakStatementSyntax>()
        .Any();

    private static bool IsRaviaAppBuilderType(TypeSyntax typeSyntax, MethodDeclarationSyntax contextMethod)
    {
        Dictionary<string, TypeSyntax> aliases = CollectInScopeUsingAliases(contextMethod);
        return IsRaviaAppBuilderTypeCore(typeSyntax, aliases, depth: 0);
    }

    private static bool IsRaviaAppBuilderTypeCore(
        TypeSyntax typeSyntax,
        Dictionary<string, TypeSyntax> aliases,
        int depth)
    {
        if (depth > 4)
        {
            return false;
        }

        switch (typeSyntax)
        {
            case IdentifierNameSyntax id:
                string idName = id.Identifier.ValueText;
                if (aliases.TryGetValue(idName, out TypeSyntax? aliased))
                {
                    return IsRaviaAppBuilderTypeCore(aliased, aliases, depth + 1);
                }

                return string.Equals(idName, "RaviaAppBuilder", StringComparison.Ordinal);

            case QualifiedNameSyntax qn:
                return string.Equals(qn.Right.Identifier.ValueText, "RaviaAppBuilder", StringComparison.Ordinal) &&
                       IsRaviaNamespacePrefix(qn.Left, aliases, depth + 1);

            case AliasQualifiedNameSyntax aqn:
                if (!string.Equals(aqn.Name.Identifier.ValueText, "RaviaAppBuilder", StringComparison.Ordinal))
                {
                    return false;
                }

                string aliasId = aqn.Alias.Identifier.ValueText;
                if (string.Equals(aliasId, "global", StringComparison.Ordinal))
                {
                    return false;
                }

                return aliases.TryGetValue(aliasId, out TypeSyntax? nsAlias) &&
                       nsAlias is NameSyntax nsName &&
                       IsRaviaNamespacePrefix(nsName, aliases, depth + 1);

            default:
                return false;
        }
    }

    private static bool IsRaviaNamespacePrefix(
        NameSyntax left,
        Dictionary<string, TypeSyntax> aliases,
        int depth)
    {
        if (depth > 4)
        {
            return false;
        }

        switch (left)
        {
            case IdentifierNameSyntax id:
                string idName = id.Identifier.ValueText;
                if (aliases.TryGetValue(idName, out TypeSyntax? aliased) && aliased is NameSyntax aliasedName)
                {
                    return IsRaviaNamespacePrefix(aliasedName, aliases, depth + 1);
                }

                return string.Equals(idName, "Ravia", StringComparison.Ordinal);

            case AliasQualifiedNameSyntax aqn:
                return string.Equals(aqn.Alias.Identifier.ValueText, "global", StringComparison.Ordinal) &&
                       string.Equals(aqn.Name.Identifier.ValueText, "Ravia", StringComparison.Ordinal);

            default:
                return false;
        }
    }

    private static Dictionary<string, TypeSyntax> CollectInScopeUsingAliases(SyntaxNode node)
    {
        var aliases = new Dictionary<string, TypeSyntax>(StringComparer.Ordinal);
        SyntaxNode? current = node.Parent;
        while (current is not null)
        {
            SyntaxList<UsingDirectiveSyntax> usings = current switch
            {
                BaseNamespaceDeclarationSyntax ns => ns.Usings,
                CompilationUnitSyntax cu => cu.Usings,
                _ => default,
            };

            for (int i = 0; i < usings.Count; i++)
            {
                UsingDirectiveSyntax u = usings[i];
                if (u.Alias is not null && u.NamespaceOrType is not null)
                {
                    string aliasName = u.Alias.Name.Identifier.ValueText;
                    aliases.TryAdd(aliasName, u.NamespaceOrType);
                }
            }

            current = current.Parent;
        }

        return aliases;
    }

    private static string DetermineGeneratedTypeQualifier(
        MethodDeclarationSyntax configureMethod,
        string rootNamespace)
    {
        if (string.IsNullOrWhiteSpace(rootNamespace))
        {
            return string.Empty;
        }

        string declaredNs = GetEnclosingNamespace(configureMethod);
        return string.Equals(declaredNs, rootNamespace, StringComparison.Ordinal)
            ? string.Empty
            : $"global::{rootNamespace}.";
    }

    private static string GetEnclosingNamespace(SyntaxNode node)
    {
        var parts = new Stack<string>();
        SyntaxNode? current = node.Parent;
        while (current is not null)
        {
            if (current is BaseNamespaceDeclarationSyntax ns)
            {
                parts.Push(ns.Name.ToString());
            }

            current = current.Parent;
        }

        return parts.Count == 0 ? string.Empty : string.Join(".", parts);
    }

    private static string DetectMethodBodyIndent(string source, int openBraceIdx, int closeBraceIdx)
    {
        int lineStart = openBraceIdx;
        while (lineStart < closeBraceIdx && source[lineStart] != '\n')
        {
            lineStart++;
        }

        while (lineStart + 1 < closeBraceIdx)
        {
            lineStart++;
            int cur = lineStart;
            while (cur < closeBraceIdx && source[cur] is ' ' or '\t')
            {
                cur++;
            }

            if (cur < closeBraceIdx && source[cur] is not '\r' and not '\n' and not '}')
            {
                return source[lineStart..cur];
            }

            while (lineStart < closeBraceIdx && source[lineStart] != '\n')
            {
                lineStart++;
            }
        }

        return "        ";
    }
}
