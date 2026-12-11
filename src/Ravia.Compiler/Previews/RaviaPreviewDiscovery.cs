using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Previews;

internal static class RaviaPreviewDiscovery
{
    public const string PreviewAttributeMetadataName = "Ravia.RaviaPreviewAttribute";

    private static readonly SymbolDisplayFormat GlobalTypeFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly SymbolDisplayFormat SourceTypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    public static CSharpPreviewCandidate? ExtractCSharpCandidate(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.Attributes.IsDefaultOrEmpty)
        {
            return null;
        }

        if (ctx.TargetSymbol is INamedTypeSymbol typeSymbol)
        {
            EquatableArray<PreviewAttributeArgs> attrs = ExtractSemanticAttributes(ctx.Attributes);
            (bool hasExplicitCtor, bool hasAccessibleParamlessCtor) = AnalyzeSymbolConstructors(typeSymbol);
            return new CSharpPreviewCandidate(
                isMethod: false,
                sourceTypeName: typeSymbol.ToDisplayString(SourceTypeFormat),
                globalTypeName: typeSymbol.ToDisplayString(GlobalTypeFormat),
                simpleTypeName: typeSymbol.Name,
                methodName: null,
                isAbstract: typeSymbol.IsAbstract || typeSymbol.IsStatic,
                isGeneric: typeSymbol.IsGenericType || HasGenericEnclosingType(typeSymbol),
                isStatic: typeSymbol.IsStatic,
                isAccessible: IsAccessibleFromGeneratedCode(typeSymbol),
                hasExplicitInstanceCtor: hasExplicitCtor,
                hasAccessibleParameterlessCtor: hasAccessibleParamlessCtor,
                inheritsRaviaComponent: InheritsFromRaviaComponent(typeSymbol),
                returnTypeIsRaviaComponent: false,
                parameterCount: 0,
                attributes: attrs);
        }

        if (ctx.TargetSymbol is IMethodSymbol methodSymbol && methodSymbol.ContainingType is not null)
        {
            INamedTypeSymbol owner = methodSymbol.ContainingType;
            EquatableArray<PreviewAttributeArgs> attrs = ExtractSemanticAttributes(ctx.Attributes);
            bool returnOk = methodSymbol.ReturnType is INamedTypeSymbol retType &&
                InheritsFromRaviaComponent(retType);
            return new CSharpPreviewCandidate(
                isMethod: true,
                sourceTypeName: owner.ToDisplayString(SourceTypeFormat),
                globalTypeName: owner.ToDisplayString(GlobalTypeFormat),
                simpleTypeName: owner.Name,
                methodName: methodSymbol.Name,
                isAbstract: methodSymbol.IsAbstract,
                isGeneric: methodSymbol.IsGenericMethod || owner.IsGenericType || HasGenericEnclosingType(owner),
                isStatic: methodSymbol.IsStatic,
                isAccessible: IsAccessibleFromGeneratedCode(owner) && IsAccessibleMember(methodSymbol.DeclaredAccessibility),
                hasExplicitInstanceCtor: false,
                hasAccessibleParameterlessCtor: false,
                inheritsRaviaComponent: false,
                returnTypeIsRaviaComponent: returnOk,
                parameterCount: methodSymbol.Parameters.Length,
                attributes: attrs);
        }

        return null;
    }

    public static PreviewDiscoveryResult Resolve(
        Compilation compilation,
        ImmutableArray<CSharpPreviewCandidate> csharpCandidates,
        ImmutableArray<RazorDocumentModel> razorDocs,
        CancellationToken ct)
    {
        var razorByFullName = new Dictionary<(string FullName, int Arity), RazorDocumentModel>();
        for (int i = 0; i < razorDocs.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            RazorDocumentModel doc = razorDocs[i];
            string fullName = string.IsNullOrEmpty(doc.Namespace)
                ? doc.ComponentName
                : doc.Namespace + "." + doc.ComponentName;
            razorByFullName[(fullName, doc.TypeParams.Length)] = doc;
        }

        var specs = new List<PreviewSpecModel>();
        var diagnostics = new List<PreviewDiagnosticModel>();
        var seenAttrSites = new HashSet<string>(StringComparer.Ordinal);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        // 1. Resolve C# [RaviaPreview] classes & static methods (cross-joined with paired .ravia docs).
        for (int i = 0; i < csharpCandidates.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            CSharpPreviewCandidate candidate = csharpCandidates[i];
            RazorDocumentModel? pairedRazor = null;
            bool hasPairedRazor = !candidate.IsMethod &&
                !candidate.IsGeneric &&
                razorByFullName.TryGetValue((candidate.SourceTypeName, 0), out pairedRazor);

            string? validationError = ValidateCSharpCandidate(candidate, hasPairedRazor, pairedRazor);
            for (int a = 0; a < candidate.Attributes.Length; a++)
            {
                PreviewAttributeArgs attr = candidate.Attributes[a];
                // Deduplicate Roslyn's multi-partial ForAttributeWithMetadataName callbacks by exact attribute source site
                // so distinct duplicate [RaviaPreview] attributes on the same symbol still trigger RAV030.
                string attrSiteKey = $"{candidate.SourceTypeName}|{candidate.MethodName}|{attr.FilePath}|{attr.Span.StartOffset}|{attr.Span.Length}";
                if (!seenAttrSites.Add(attrSiteKey))
                {
                    continue;
                }

                string display = candidate.IsMethod
                    ? candidate.SourceTypeName + "." + candidate.MethodName
                    : candidate.SourceTypeName;
                if (validationError is not null)
                {
                    diagnostics.Add(new PreviewDiagnosticModel(attr.FilePath, attr.Span, display, validationError));
                    continue;
                }

                if (attr.ParseError is not null)
                {
                    diagnostics.Add(new PreviewDiagnosticModel(attr.FilePath, attr.Span, display, attr.ParseError));
                    continue;
                }

                string previewName = ResolvePreviewName(attr.Name, candidate.SimpleTypeName, candidate.MethodName);
                if (!seenNames.Add(previewName))
                {
                    diagnostics.Add(new PreviewDiagnosticModel(
                        attr.FilePath,
                        attr.Span,
                        display,
                        $"Duplicate preview name '{previewName}'; specify a unique Name on [RaviaPreview]."));
                    continue;
                }

                specs.Add(new PreviewSpecModel(
                    previewName,
                    attr.Group,
                    candidate.SourceTypeName,
                    candidate.GlobalTypeName,
                    candidate.MethodName,
                    attr.Viewports,
                    attr.Themes));
            }
        }

        // 2. Resolve .ravia @attribute [RaviaPreview(...)] and @code { [RaviaPreview] static ... } declarations.
        for (int i = 0; i < razorDocs.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            RazorDocumentModel doc = razorDocs[i];
            string sourceTypeName = string.IsNullOrEmpty(doc.Namespace)
                ? doc.ComponentName
                : doc.Namespace + "." + doc.ComponentName;
            string globalTypeName = "global::" + sourceTypeName;
            INamedTypeSymbol? codeBehindSymbol = ResolveCodeBehindSymbol(compilation, sourceTypeName, doc.TypeParams.Length);

            CollectRazorClassPreviews(doc, sourceTypeName, globalTypeName, codeBehindSymbol, specs, diagnostics, seenNames);
            CollectRazorCodeBlockMethodPreviews(doc, sourceTypeName, globalTypeName, codeBehindSymbol, specs, diagnostics, seenNames);
        }

        specs.Sort(static (a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Name, b.Name);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = StringComparer.Ordinal.Compare(a.SourceTypeName, b.SourceTypeName);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.MethodName, b.MethodName);
        });

        return new PreviewDiscoveryResult(
            EquatableArray<PreviewSpecModel>.FromList(specs),
            EquatableArray<PreviewDiagnosticModel>.FromList(diagnostics));
    }

    private static string? ValidateCSharpCandidate(
        CSharpPreviewCandidate c,
        bool hasPairedRazor,
        RazorDocumentModel? pairedRazor)
    {
        if (c.IsMethod)
        {
            if (!c.IsStatic)
            {
                return "Preview factory method must be 'static'.";
            }

            if (c.IsGeneric)
            {
                return "Preview factory method and its declaring type must not be generic.";
            }

            if (c.ParameterCount != 0)
            {
                return "Preview factory method must take zero parameters.";
            }

            if (!c.IsAccessible)
            {
                return "Preview factory method and its declaring type must be 'public' or 'internal'.";
            }

            if (!c.ReturnTypeIsRaviaComponent)
            {
                return "Preview factory method must return 'Ravia.RaviaComponent' or a subclass.";
            }

            return null;
        }

        if (c.IsAbstract)
        {
            return "Preview component type must be a concrete non-abstract class.";
        }

        if (c.IsGeneric)
        {
            return "Preview component type must not be generic.";
        }

        if (!c.IsAccessible)
        {
            return "Preview component type and any enclosing types must be 'public' or 'internal'.";
        }

        if (!c.InheritsRaviaComponent && !hasPairedRazor)
        {
            return "Preview class must inherit from 'Ravia.RaviaComponent' (or move [RaviaPreview] to a static factory method returning RaviaComponent).";
        }

        (bool codeHasExplicitCtor, bool codeHasParamlessCtor) = pairedRazor is not null
            ? AnalyzeCodeBlockConstructors(pairedRazor)
            : (false, false);
        bool ctorOk = c.HasAccessibleParameterlessCtor ||
            codeHasParamlessCtor ||
            !(c.HasExplicitInstanceCtor || codeHasExplicitCtor);
        if (!ctorOk)
        {
            return "Preview component class must declare an accessible ('public' or 'internal') parameterless constructor, or use a static [RaviaPreview] factory method.";
        }

        return null;
    }

    private static void CollectRazorClassPreviews(
        RazorDocumentModel doc,
        string sourceTypeName,
        string globalTypeName,
        INamedTypeSymbol? codeBehindSymbol,
        List<PreviewSpecModel> specs,
        List<PreviewDiagnosticModel> diagnostics,
        HashSet<string> seenNames)
    {
        if (doc.Attributes.IsEmpty)
        {
            return;
        }

        for (int i = 0; i < doc.Attributes.Length; i++)
        {
            RazorAttributeDirective dir = doc.Attributes[i];
            SyntaxTree tree = CSharpSyntaxTree.ParseText(dir.AttributeList + "\npartial class __RaviaPreviewHost {}", ParseOptions);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            if (root.Members.Count == 0 || root.Members[0] is not ClassDeclarationSyntax cls)
            {
                continue;
            }

            foreach (AttributeListSyntax list in cls.AttributeLists)
            {
                foreach (AttributeSyntax attrSyntax in list.Attributes)
                {
                    if (!IsRaviaPreviewAttributeName(attrSyntax.Name))
                    {
                        continue;
                    }

                    PreviewAttributeArgs args = ExtractSyntaxAttributeArgs(attrSyntax, doc.FilePath, dir.Span);
                    string? error = ValidateRazorClassPreview(doc, codeBehindSymbol);
                    if (error is not null)
                    {
                        diagnostics.Add(new PreviewDiagnosticModel(doc.FilePath, dir.Span, sourceTypeName, error));
                        continue;
                    }

                    if (args.ParseError is not null)
                    {
                        diagnostics.Add(new PreviewDiagnosticModel(doc.FilePath, dir.Span, sourceTypeName, args.ParseError));
                        continue;
                    }

                    string previewName = ResolvePreviewName(args.Name, doc.ComponentName, methodName: null);
                    if (!seenNames.Add(previewName))
                    {
                        diagnostics.Add(new PreviewDiagnosticModel(
                            doc.FilePath,
                            dir.Span,
                            sourceTypeName,
                            $"Duplicate preview name '{previewName}'; specify a unique Name on [RaviaPreview]."));
                        continue;
                    }

                    specs.Add(new PreviewSpecModel(
                        previewName,
                        args.Group,
                        sourceTypeName,
                        globalTypeName,
                        methodName: null,
                        args.Viewports,
                        args.Themes));
                }
            }
        }
    }

    private static INamedTypeSymbol? ResolveCodeBehindSymbol(Compilation compilation, string sourceTypeName, int arity)
    {
        if (arity > 0)
        {
            return compilation.GetTypeByMetadataName(sourceTypeName + "`" + arity);
        }

        return compilation.GetTypeByMetadataName(sourceTypeName);
    }

    private static string? ValidateRazorClassPreview(RazorDocumentModel doc, INamedTypeSymbol? codeBehind)
    {
        if (!doc.TypeParams.IsEmpty)
        {
            return "Preview component type must not be generic.";
        }

        bool cbHasExplicitCtor = false;
        bool cbHasParamlessCtor = false;
        if (codeBehind is not null)
        {
            if (codeBehind.IsAbstract || codeBehind.IsStatic)
            {
                return "Preview component type must be a concrete non-abstract class.";
            }

            if (codeBehind.IsGenericType || HasGenericEnclosingType(codeBehind))
            {
                return "Preview component type must not be generic.";
            }

            if (!IsAccessibleFromGeneratedCode(codeBehind))
            {
                return "Preview component type and any enclosing types must be 'public' or 'internal'.";
            }

            (cbHasExplicitCtor, cbHasParamlessCtor) = AnalyzeSymbolConstructors(codeBehind);
        }

        (bool codeHasExplicitCtor, bool codeHasParamlessCtor) = AnalyzeCodeBlockConstructors(doc);
        bool ctorOk = cbHasParamlessCtor ||
            codeHasParamlessCtor ||
            !(cbHasExplicitCtor || codeHasExplicitCtor);
        if (!ctorOk)
        {
            return "Preview component class must declare an accessible ('public' or 'internal') parameterless constructor, or use a static [RaviaPreview] factory method.";
        }

        return null;
    }

    private static void CollectRazorCodeBlockMethodPreviews(
        RazorDocumentModel doc,
        string sourceTypeName,
        string globalTypeName,
        INamedTypeSymbol? codeBehindSymbol,
        List<PreviewSpecModel> specs,
        List<PreviewDiagnosticModel> diagnostics,
        HashSet<string> seenNames)
    {
        if (doc.CodeBlocks.IsEmpty)
        {
            return;
        }

        bool ownerGeneric = !doc.TypeParams.IsEmpty ||
            (codeBehindSymbol is not null && (codeBehindSymbol.IsGenericType || HasGenericEnclosingType(codeBehindSymbol)));
        bool ownerAccessible = codeBehindSymbol is null || IsAccessibleFromGeneratedCode(codeBehindSymbol);

        for (int b = 0; b < doc.CodeBlocks.Length; b++)
        {
            RazorCodeBlock block = doc.CodeBlocks[b];
            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class __RaviaCodeHost {\n" + block.Code + "\n}", ParseOptions);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            if (root.Members.Count == 0 || root.Members[0] is not ClassDeclarationSyntax cls)
            {
                continue;
            }

            foreach (MemberDeclarationSyntax member in cls.Members)
            {
                if (member is not MethodDeclarationSyntax method)
                {
                    continue;
                }

                foreach (AttributeListSyntax list in method.AttributeLists)
                {
                    foreach (AttributeSyntax attrSyntax in list.Attributes)
                    {
                        if (!IsRaviaPreviewAttributeName(attrSyntax.Name))
                        {
                            continue;
                        }

                        var span = new SourceSpan(block.StartOffset, method.Identifier.Text.Length, block.StartLine, 1);
                        string display = sourceTypeName + "." + method.Identifier.Text;
                        PreviewAttributeArgs args = ExtractSyntaxAttributeArgs(attrSyntax, doc.FilePath, span);

                        string? error = ValidateCodeBlockPreviewMethod(method, ownerGeneric, ownerAccessible);
                        if (error is not null)
                        {
                            diagnostics.Add(new PreviewDiagnosticModel(doc.FilePath, span, display, error));
                            continue;
                        }

                        if (args.ParseError is not null)
                        {
                            diagnostics.Add(new PreviewDiagnosticModel(doc.FilePath, span, display, args.ParseError));
                            continue;
                        }

                        string previewName = ResolvePreviewName(args.Name, doc.ComponentName, method.Identifier.Text);
                        if (!seenNames.Add(previewName))
                        {
                            diagnostics.Add(new PreviewDiagnosticModel(
                                doc.FilePath,
                                span,
                                display,
                                $"Duplicate preview name '{previewName}'; specify a unique Name on [RaviaPreview]."));
                            continue;
                        }

                        specs.Add(new PreviewSpecModel(
                            previewName,
                            args.Group,
                            sourceTypeName,
                            globalTypeName,
                            method.Identifier.Text,
                            args.Viewports,
                            args.Themes));
                    }
                }
            }
        }
    }

    private static string? ValidateCodeBlockPreviewMethod(
        MethodDeclarationSyntax method,
        bool ownerGeneric,
        bool ownerAccessible)
    {
        bool isStatic = false;
        bool isAccessible = false;
        for (int i = 0; i < method.Modifiers.Count; i++)
        {
            SyntaxKind kind = method.Modifiers[i].Kind();
            if (kind == SyntaxKind.StaticKeyword)
            {
                isStatic = true;
            }
            else if (kind is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword)
            {
                isAccessible = true;
            }
        }

        if (!isStatic)
        {
            return "Preview factory method must be 'static'.";
        }

        if (ownerGeneric || method.TypeParameterList is not null)
        {
            return "Preview factory method and its declaring type must not be generic.";
        }

        if (method.ParameterList.Parameters.Count != 0)
        {
            return "Preview factory method must take zero parameters.";
        }

        if (!ownerAccessible || !isAccessible)
        {
            return "Preview factory method in '@code' must be 'public' or 'internal'.";
        }

        string retText = method.ReturnType.ToString().Trim();
        if (retText is "void" or "string" or "int" or "bool" or "double" or "float" or "object" or "Task" ||
            retText.StartsWith("Task<", StringComparison.Ordinal) ||
            retText.StartsWith("ValueTask", StringComparison.Ordinal))
        {
            return "Preview factory method must return 'Ravia.RaviaComponent' or a subclass.";
        }

        return null;
    }

    private static (bool HasExplicitCtor, bool HasAccessibleParameterlessCtor) AnalyzeCodeBlockConstructors(RazorDocumentModel doc)
    {
        bool foundAnyCtor = false;
        bool foundAccessibleParameterless = false;

        for (int b = 0; b < doc.CodeBlocks.Length; b++)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class " + doc.ComponentName + " {\n" + doc.CodeBlocks[b].Code + "\n}", ParseOptions);
            CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
            if (root.Members.Count == 0 || root.Members[0] is not ClassDeclarationSyntax cls)
            {
                continue;
            }

            foreach (MemberDeclarationSyntax member in cls.Members)
            {
                if (member is not ConstructorDeclarationSyntax ctor)
                {
                    continue;
                }

                bool isStaticCtor = false;
                bool isAccessible = false;
                for (int m = 0; m < ctor.Modifiers.Count; m++)
                {
                    SyntaxKind k = ctor.Modifiers[m].Kind();
                    if (k == SyntaxKind.StaticKeyword)
                    {
                        isStaticCtor = true;
                    }
                    else if (k is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword)
                    {
                        isAccessible = true;
                    }
                }

                if (isStaticCtor)
                {
                    continue;
                }

                foundAnyCtor = true;
                if (isAccessible && AllParametersOptional(ctor.ParameterList))
                {
                    foundAccessibleParameterless = true;
                }
            }
        }

        return (foundAnyCtor, foundAccessibleParameterless);
    }

    private static bool AllParametersOptional(ParameterListSyntax list)
    {
        for (int i = 0; i < list.Parameters.Count; i++)
        {
            if (list.Parameters[i].Default is null)
            {
                return false;
            }
        }

        return true;
    }

    private static EquatableArray<PreviewAttributeArgs> ExtractSemanticAttributes(ImmutableArray<AttributeData> attributes)
    {
        var list = new List<PreviewAttributeArgs>(attributes.Length);
        for (int i = 0; i < attributes.Length; i++)
        {
            AttributeData attr = attributes[i];
            string? name = null;
            string? group = null;
            EquatableArray<string> viewports = EquatableArray<string>.Empty;
            EquatableArray<string> themes = EquatableArray<string>.Empty;

            if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string ctorName)
            {
                name = ctorName;
            }

            for (int n = 0; n < attr.NamedArguments.Length; n++)
            {
                KeyValuePair<string, TypedConstant> kv = attr.NamedArguments[n];
                switch (kv.Key)
                {
                    case "Name":
                        name = kv.Value.Value as string;
                        break;
                    case "Group":
                        group = kv.Value.Value as string;
                        break;
                    case "Viewports":
                        viewports = ReadStringArrayConstant(kv.Value);
                        break;
                    case "Themes":
                        themes = ReadStringArrayConstant(kv.Value);
                        break;
                }
            }

            (string filePath, SourceSpan span) = GetAttributeLocation(attr);
            list.Add(new PreviewAttributeArgs(name, group, viewports, themes, filePath, span));
        }

        return EquatableArray<PreviewAttributeArgs>.FromList(list);
    }

    private static PreviewAttributeArgs ExtractSyntaxAttributeArgs(AttributeSyntax attr, string filePath, SourceSpan span)
    {
        string? name = null;
        string? group = null;
        EquatableArray<string> viewports = EquatableArray<string>.Empty;
        EquatableArray<string> themes = EquatableArray<string>.Empty;

        if (attr.ArgumentList is not null)
        {
            for (int i = 0; i < attr.ArgumentList.Arguments.Count; i++)
            {
                AttributeArgumentSyntax arg = attr.ArgumentList.Arguments[i];
                if (arg.NameEquals is not null)
                {
                    string propName = arg.NameEquals.Name.Identifier.Text;
                    switch (propName)
                    {
                        case "Name":
                            if (!TryReadStringLiteral(arg.Expression, out name))
                            {
                                return new PreviewAttributeArgs(null, null, default, default, filePath, span, "'Name' on [RaviaPreview] must be a compile-time string literal.");
                            }

                            break;
                        case "Group":
                            if (!TryReadStringLiteral(arg.Expression, out group))
                            {
                                return new PreviewAttributeArgs(null, null, default, default, filePath, span, "'Group' on [RaviaPreview] must be a compile-time string literal.");
                            }

                            break;
                        case "Viewports":
                            if (!TryReadStringArrayExpression(arg.Expression, out viewports))
                            {
                                return new PreviewAttributeArgs(null, null, default, default, filePath, span, "'Viewports' on [RaviaPreview] must be a string array or collection expression of string literals.");
                            }

                            break;
                        case "Themes":
                            if (!TryReadStringArrayExpression(arg.Expression, out themes))
                            {
                                return new PreviewAttributeArgs(null, null, default, default, filePath, span, "'Themes' on [RaviaPreview] must be a string array or collection expression of string literals.");
                            }

                            break;
                    }
                }
                else if (arg.NameColon is not null)
                {
                    if (string.Equals(arg.NameColon.Name.Identifier.Text, "name", StringComparison.Ordinal))
                    {
                        if (!TryReadStringLiteral(arg.Expression, out name))
                        {
                            return new PreviewAttributeArgs(null, null, default, default, filePath, span, "'name' argument on [RaviaPreview] must be a compile-time string literal.");
                        }
                    }
                }
                else if (i == 0)
                {
                    if (!TryReadStringLiteral(arg.Expression, out name))
                    {
                        return new PreviewAttributeArgs(null, null, default, default, filePath, span, "Positional 'name' argument on [RaviaPreview] must be a compile-time string literal.");
                    }
                }
            }
        }

        return new PreviewAttributeArgs(name, group, viewports, themes, filePath, span);
    }

    private static bool TryReadStringLiteral(ExpressionSyntax expr, out string? value)
    {
        if (expr is LiteralExpressionSyntax lit)
        {
            if (lit.IsKind(SyntaxKind.NullLiteralExpression))
            {
                value = null;
                return true;
            }

            if (lit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                value = lit.Token.ValueText;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool TryReadStringArrayExpression(ExpressionSyntax expr, out EquatableArray<string> values)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NullLiteralExpression))
        {
            values = EquatableArray<string>.Empty;
            return true;
        }

        if (expr is CollectionExpressionSyntax col)
        {
            var list = new List<string>(col.Elements.Count);
            for (int i = 0; i < col.Elements.Count; i++)
            {
                if (col.Elements[i] is not ExpressionElementSyntax elem ||
                    !TryReadStringLiteral(elem.Expression, out string? item) ||
                    item is null)
                {
                    values = default;
                    return false;
                }

                list.Add(item);
            }

            values = EquatableArray<string>.FromList(list);
            return true;
        }

        InitializerExpressionSyntax? init = expr switch
        {
            ImplicitArrayCreationExpressionSyntax imp => imp.Initializer,
            ArrayCreationExpressionSyntax arr => arr.Initializer,
            _ => null,
        };

        if (init is not null)
        {
            var list = new List<string>(init.Expressions.Count);
            for (int i = 0; i < init.Expressions.Count; i++)
            {
                if (!TryReadStringLiteral(init.Expressions[i], out string? item) || item is null)
                {
                    values = default;
                    return false;
                }

                list.Add(item);
            }

            values = EquatableArray<string>.FromList(list);
            return true;
        }

        values = default;
        return false;
    }

    private static EquatableArray<string> ReadStringArrayConstant(TypedConstant constant)
    {
        if (constant.IsNull || constant.Kind != TypedConstantKind.Array || constant.Values.IsDefaultOrEmpty)
        {
            return EquatableArray<string>.Empty;
        }

        var list = new List<string>(constant.Values.Length);
        for (int i = 0; i < constant.Values.Length; i++)
        {
            if (constant.Values[i].Value is string s)
            {
                list.Add(s);
            }
        }

        return EquatableArray<string>.FromList(list);
    }

    private static (string FilePath, SourceSpan Span) GetAttributeLocation(AttributeData attr)
    {
        SyntaxReference? syntaxRef = attr.ApplicationSyntaxReference;
        if (syntaxRef is null)
        {
            return (string.Empty, default);
        }

        Location loc = syntaxRef.GetSyntax().GetLocation();
        FileLinePositionSpan lineSpan = loc.GetLineSpan();
        return (
            lineSpan.Path ?? string.Empty,
            new SourceSpan(
                loc.SourceSpan.Start,
                loc.SourceSpan.Length,
                lineSpan.StartLinePosition.Line + 1,
                lineSpan.StartLinePosition.Character + 1));
    }

    private static bool IsRaviaPreviewAttributeName(NameSyntax name)
    {
        string text = name.ToString().Trim();
        return text is "RaviaPreview" or "RaviaPreviewAttribute"
            or "Ravia.RaviaPreview" or "Ravia.RaviaPreviewAttribute"
            or "global::Ravia.RaviaPreview" or "global::Ravia.RaviaPreviewAttribute";
    }

    private static string ResolvePreviewName(string? explicitName, string typeName, string? methodName)
    {
        if (!string.IsNullOrWhiteSpace(explicitName))
        {
            return explicitName!.Trim();
        }

        return methodName is null ? typeName : typeName + "." + methodName;
    }

    private static bool InheritsFromRaviaComponent(INamedTypeSymbol symbol)
    {
        INamedTypeSymbol? cur = symbol;
        while (cur is not null)
        {
            if (string.Equals(cur.Name, "RaviaComponent", StringComparison.Ordinal) &&
                string.Equals(cur.ContainingNamespace?.ToDisplayString(), "Ravia", StringComparison.Ordinal))
            {
                return true;
            }

            cur = cur.BaseType;
        }

        return false;
    }

    private static (bool HasExplicitCtor, bool HasAccessibleParameterlessCtor) AnalyzeSymbolConstructors(INamedTypeSymbol symbol)
    {
        ImmutableArray<IMethodSymbol> ctors = symbol.InstanceConstructors;
        if (ctors.IsDefaultOrEmpty)
        {
            return (false, false);
        }

        bool hasExplicit = false;
        bool hasAccessibleParamless = false;
        for (int i = 0; i < ctors.Length; i++)
        {
            IMethodSymbol ctor = ctors[i];
            if (ctor.IsImplicitlyDeclared)
            {
                continue;
            }

            hasExplicit = true;
            if (!IsAccessibleMember(ctor.DeclaredAccessibility))
            {
                continue;
            }

            bool allOptional = true;
            for (int p = 0; p < ctor.Parameters.Length; p++)
            {
                if (!ctor.Parameters[p].IsOptional)
                {
                    allOptional = false;
                    break;
                }
            }

            if (allOptional)
            {
                hasAccessibleParamless = true;
            }
        }

        return (hasExplicit, hasAccessibleParamless);
    }

    private static bool IsAccessibleFromGeneratedCode(INamedTypeSymbol symbol)
    {
        INamedTypeSymbol? cur = symbol;
        while (cur is not null)
        {
            if (!IsAccessibleMember(cur.DeclaredAccessibility))
            {
                return false;
            }

            cur = cur.ContainingType;
        }

        return true;
    }

    private static bool HasGenericEnclosingType(INamedTypeSymbol symbol)
    {
        INamedTypeSymbol? cur = symbol.ContainingType;
        while (cur is not null)
        {
            if (cur.IsGenericType)
            {
                return true;
            }

            cur = cur.ContainingType;
        }

        return false;
    }

    private static bool IsAccessibleMember(Accessibility acc) =>
        acc is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal;
}
