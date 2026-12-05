using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private readonly StringBuilder _bindMethods = new();
    private readonly StringBuilder _keyedMethods = new();
    private readonly List<string> _scopedLocalVars = new();
    private int _bindCounter;
    private int _keyedCounter;

    private bool HasLineMappingFile => !string.IsNullOrEmpty(_doc.FilePath);

    private void AppendLineDirective(StringBuilder sb, SourceSpan span)
    {
        if (HasLineMappingFile && span.Line >= 1)
        {
            sb.Append("#line ").Append(span.Line.ToString(CultureInfo.InvariantCulture))
                .Append(" \"").Append(EscapeLineDirectivePath(_doc.FilePath)).AppendLine("\"");
        }
    }

    private void AppendLineHidden(StringBuilder sb)
    {
        if (HasLineMappingFile)
        {
            sb.AppendLine("#line hidden");
        }
    }

    private void AppendLineDefault(StringBuilder sb)
    {
        if (HasLineMappingFile)
        {
            sb.AppendLine("#line default");
        }
    }

    private bool TryParseDynamicStyleAttribute(
        RazorAttributeNode attr,
        string tagName,
        ref string? dynamicStyleExpr,
        ref SourceSpan dynamicStyleSpan)
    {
        if (!string.Equals(attr.Name, "Style", StringComparison.Ordinal))
        {
            return false;
        }

        if (attr.ValueKind != RazorAttributeValueKind.Expression || string.IsNullOrWhiteSpace(attr.Value))
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                $"'Style' attribute on '<{tagName}>' must be a C# expression of type 'StyleOverride' or 'Style' (e.g., Style=\"@DynamicStyle\")."));
            return true;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            return true;
        }

        dynamicStyleExpr = attr.Value;
        dynamicStyleSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
        return true;
    }

    private void EmitApplyCascadingParametersIfNeeded(StringBuilder sb)
    {
        if (!_hasSelfDescriptor || _selfDescriptor.CascadingParameters.IsEmpty)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    protected override bool ApplyCascadingParameters(scoped ref global::Ravia.FrameBuilder b)");
        sb.AppendLine("    {");
        sb.Append("        bool __changed = ")
            .Append(_selfDescriptor.HasInheritedCascadingParameters ? "base.ApplyCascadingParameters(ref b)" : "false")
            .AppendLine(";");

        for (int i = 0; i < _selfDescriptor.CascadingParameters.Length; i++)
        {
            CascadingParameterDescriptor cp = _selfDescriptor.CascadingParameters[i];
            string idx = i.ToString(CultureInfo.InvariantCulture);
            string nameArg = cp.CascadingName is null ? "null" : "\"" + EscapeCSharpString(cp.CascadingName) + "\"";
            sb.Append("        if (b.TryReadCascadingValue<").Append(cp.TypeName).Append(">(").Append(nameArg)
                .Append(", out var __cv").Append(idx).AppendLine("))");
            sb.AppendLine("        {");
            sb.Append("            if (global::Ravia.RaviaParameterComparer.For(").Append(cp.PropertyName)
                .Append(").HasChanged(__cv").Append(idx).Append(", out var __cvNext").Append(idx).AppendLine("))");
            sb.AppendLine("            {");
            sb.Append("                ").Append(cp.PropertyName).Append(" = __cvNext").Append(idx).AppendLine(";");
            sb.AppendLine("                __changed = true;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.Append("        else if (global::Ravia.RaviaParameterComparer.For(").Append(cp.PropertyName)
                .Append(").HasChanged(default!, out var __cvDef").Append(idx).AppendLine("))");
            sb.AppendLine("        {");
            sb.Append("            ").Append(cp.PropertyName).Append(" = __cvDef").Append(idx).AppendLine(";");
            sb.AppendLine("            __changed = true;");
            sb.AppendLine("        }");
        }

        sb.AppendLine("        return __changed;");
        sb.AppendLine("    }");
    }

    private void EmitCascadingValue(RazorElementNode el, int indent)
    {
        string? valueExpr = null;
        SourceSpan valueSpan = el.Span;
        string? explicitType = null;
        string nameExpr = "null";
        string isFixedExpr = "false";
        string? explicitKeyExpr = null;

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Value", StringComparison.Ordinal))
            {
                valueSpan = attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span;
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }

                    valueExpr = attr.Value;
                }
                else
                {
                    valueExpr = "\"" + EscapeCSharpString(attr.Value) + "\"";
                }
            }
            else if (string.Equals(attr.Name, "TValue", StringComparison.Ordinal))
            {
                string trimmedType = attr.Value.Trim();
                if (trimmedType.Length == 0)
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "'TValue' on '<CascadingValue>' cannot be empty."));
                }
                else
                {
                    explicitType = trimmedType;
                }
            }
            else if (string.Equals(attr.Name, "Name", StringComparison.Ordinal))
            {
                if (attr.ValueKind == RazorAttributeValueKind.Expression)
                {
                    if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
                    {
                        _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                    }

                    nameExpr = attr.Value;
                }
                else
                {
                    nameExpr = "\"" + EscapeCSharpString(attr.Value) + "\"";
                }
            }
            else if (string.Equals(attr.Name, "IsFixed", StringComparison.Ordinal))
            {
                isFixedExpr = ParseBoolAttr(attr, "IsFixed", "CascadingValue");
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on '<CascadingValue>'."));
            }
        }

        if (valueExpr is null)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV004", el.Span, "'<CascadingValue>' requires a 'Value' attribute."));
            return;
        }

        uint callSiteId = ++_callSiteCounter;
        string keyExpr = explicitKeyExpr is not null || _keyScopes.Count > 0
            ? BuildStableKeyExpression(callSiteId, explicitKeyExpr)
            : "0u";
        string suffix = callSiteId.ToString(CultureInfo.InvariantCulture);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        AppendLineDirective(_renderBody, valueSpan);
        AppendIndent(inner);
        _renderBody.Append(explicitType ?? "var").Append(" __cvVal").Append(suffix)
            .Append(" = (").Append(valueExpr).AppendLine(");");
        AppendLineHidden(_renderBody);

        AppendIndent(inner);
        _renderBody.Append("using var __cvScope").Append(suffix)
            .Append(" = b.PushCascadingValue(selfId, ").Append(suffix).Append("u, ").Append(keyExpr)
            .Append(", in __cvVal").Append(suffix)
            .Append(", name: ").Append(nameExpr)
            .Append(", isFixed: ").Append(isFixedExpr).AppendLine(");");

        EmitNodeList(el.Children, inner);

        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitLayoutBox(RazorElementNode el, int indent)
    {
        ParsedClassAttribute? parsedClass = null;
        string? dynamicStyleExpr = null;
        SourceSpan dynamicStyleSpan = default;
        string? explicitKeyExpr = null;
        string? ariaLabelExpr = null;
        string? testIdExpr = null;
        string contextIdent = "bounds";
        var boundEvents = new List<BoundEvent>();

        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                parsedClass = TailwindParser.ParseClassAttribute(attr.Value, attr.ValueSpan.Length > 0 ? attr.ValueSpan : attr.Span, _diagnostics, _customTheme);
            }
            else if (TryParseDynamicStyleAttribute(attr, "LayoutBox", ref dynamicStyleExpr, ref dynamicStyleSpan))
            {
            }
            else if (string.Equals(attr.Name, "@key", StringComparison.Ordinal))
            {
                explicitKeyExpr = attr.Value;
            }
            else if (string.Equals(attr.Name, "Context", StringComparison.Ordinal))
            {
                string trimmed = attr.Value.Trim();
                if (!IsValidCSharpIdentifier(trimmed))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid 'Context' identifier '{attr.Value}' on '<LayoutBox>'."));
                }
                else
                {
                    contextIdent = trimmed;
                }
            }
            else if (TryParseNodeMetadataAttribute(attr, ref ariaLabelExpr, ref testIdExpr))
            {
            }
            else if (TryBindEventAttribute(attr, boundEvents))
            {
            }
            else
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV004",
                    attr.Span,
                    $"Unsupported attribute '{attr.Name}' on Ravia primitive '<LayoutBox>'."));
            }
        }

        parsedClass ??= new ParsedClassAttribute(new CompiledStyleSpec());
        int styleId = _styleCounter++;
        string stylePrefix = "Style_N" + styleId.ToString(CultureInfo.InvariantCulture);
        uint baseKey = ++_keyCounter;
        string stableKeyExpr = BuildStableKeyExpression(baseKey, explicitKeyExpr);
        ushort eventSlotId = RegisterBoundEvents(boundEvents, el.Span);
        bool hasTooltipChild = HasDirectTooltipChild(el.Children);
        string interactionFlagsExpr = ComputeInteractionFlagsExpr(false, boundEvents, parsedClass, forceHoverable: hasTooltipChild);

        SeedInheritedStaticTextDefaults(parsedClass, seedAllUnsetBase: dynamicStyleExpr is not null || parsedClass.IsMultiSegment || parsedClass.HasAnyResponsive);

        AppendIndent(indent);
        _renderBody.AppendLine("{");
        int inner = indent + 4;

        string keyVar = "__k" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(inner);
        _renderBody.Append("uint ").Append(keyVar).Append(" = ").Append(stableKeyExpr).AppendLine(";");
        EmitElementDiagnostics(el, baseKey, explicitKeyExpr, keyVar, inner);

        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);
        string styleArg = EmitStyleResolution(
            styleId,
            stylePrefix,
            parsedClass,
            isButton: false,
            isContainer: true,
            isText: false,
            forceLocalStyleVar: dynamicStyleExpr is not null,
            keyVar,
            inner,
            dynamicStyleExpr,
            dynamicStyleSpan);
        EmitEventBindingsIfNeeded(eventSlotId, keyVar, boundEvents, inner);

        string lbNodeVar = "__lbNode" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendLineDirective(_renderBody, el.Span);
        AppendIndent(inner);
        _renderBody.Append("uint ").Append(lbNodeVar).Append(" = b.OpenBox(").Append(styleArg)
            .Append(", selfId.Value, ").Append(keyVar)
            .Append(", ").Append(interactionFlagsExpr)
            .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        AppendLineHidden(_renderBody);

        EmitSetAccessibilityLabelIfNeeded(ariaLabelExpr, lbNodeVar, keyVar, inner, testIdExpr);
        EmitNodeVisualsAttachmentIfNeeded(styleId, parsedClass, dynamicStyleExpr, keyVar, lbNodeVar, inner);

        AppendIndent(inner);
        _renderBody.Append("global::Ravia.LayoutBox ").Append(contextIdent)
            .Append(" = b.BeginLayoutBox(selfId, ").Append(keyVar).Append(", ").Append(lbNodeVar).AppendLine(");");

        KeyScopeFrame? shadowed = explicitKeyExpr is not null ? PushExplicitKeyScope(keyVar) : null;
        bool pushedText = PushTextStyleScope(stylePrefix, styleVar, parsedClass, hasDynamicStyle: dynamicStyleExpr is not null);
        _enclosingElementKeys.Add(keyVar);
        _scopedLocalVars.Add(contextIdent);
        EmitNodeList(el.Children, inner);
        _scopedLocalVars.RemoveAt(_scopedLocalVars.Count - 1);
        _enclosingElementKeys.RemoveAt(_enclosingElementKeys.Count - 1);
        if (pushedText) _textStyleScopes.RemoveAt(_textStyleScopes.Count - 1);
        if (explicitKeyExpr is not null) PopExplicitKeyScope(shadowed);

        AppendIndent(inner);
        _renderBody.AppendLine("b.CloseBox();");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private bool TryParseKeyedEventLambda(
        string raw,
        string attrName,
        SourceSpan attrSpan,
        out string targetPath,
        out string argExpr,
        out string thunkName)
    {
        targetPath = string.Empty;
        argExpr = string.Empty;
        thunkName = string.Empty;

        string trimmed = raw.Trim();
        int arrowIdx = trimmed.IndexOf("=>", StringComparison.Ordinal);
        if (arrowIdx < 0)
        {
            return false;
        }

        string paramPart = trimmed.Substring(0, arrowIdx).Trim();
        string bodyPart = trimmed.Substring(arrowIdx + 2).Trim();

        string? eventParamIdent = null;
        if (paramPart.StartsWith("(", StringComparison.Ordinal) && paramPart.EndsWith(")", StringComparison.Ordinal))
        {
            string innerParam = paramPart.Substring(1, paramPart.Length - 2).Trim();
            if (innerParam.Length > 0)
            {
                if (!IsValidCSharpIdentifier(innerParam))
                {
                    _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
                    return true;
                }

                eventParamIdent = innerParam;
            }
        }
        else if (IsValidCSharpIdentifier(paramPart))
        {
            eventParamIdent = paramPart;
        }
        else
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        // Reject block bodies `{ ... }` or non-call expressions.
        if (bodyPart.Length == 0 || bodyPart[0] == '{' || !bodyPart.EndsWith(")", StringComparison.Ordinal))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        int openParen = bodyPart.IndexOf('(');
        if (openParen <= 0 || FindMatchingCloseParen(bodyPart, openParen) != bodyPart.Length - 1)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        string rawTarget = bodyPart.Substring(0, openParen).Trim();
        if (!TryParseKeyedTargetPath(rawTarget, out string lookupPath, out string emitPath))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        string argsInner = bodyPart.Substring(openParen + 1, bodyPart.Length - openParen - 2);
        List<string> args = SplitTopLevelArgs(argsInner, out bool argsBalanced);
        if (!argsBalanced || args.Count == 0 || args.Count > 2)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        bool takesEvent = false;
        if (args.Count == 2)
        {
            if (eventParamIdent is null || !string.Equals(args[1].Trim(), eventParamIdent, StringComparison.Ordinal))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
                return true;
            }

            takesEvent = true;
        }

        string firstArg = args[0].Trim();
        if (firstArg.Length == 0 || (eventParamIdent is not null && string.Equals(firstArg, eventParamIdent, StringComparison.Ordinal)))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(firstArg, out string jsToken, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attrSpan, jsToken));
            return true;
        }

        if (!_hasSelfDescriptor ||
            !_selfDescriptor.TryGetKeyedMethod(lookupPath, takesEvent, out KeyedMethodDescriptor methodDesc) ||
            methodDesc.Status != KeyedMethodStatus.Valid)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV028", attrSpan, raw, attrName));
            return true;
        }

        int keyedId = _keyedCounter++;
        string generatedThunk = "__RaviaKeyed_" + keyedId.ToString(CultureInfo.InvariantCulture);

        AppendLineHidden(_keyedMethods);
        _keyedMethods.Append("    private static void ").Append(generatedThunk)
            .Append("(object __owner, ").Append(methodDesc.ArgTypeName)
            .AppendLine(" __arg, in global::Ravia.UiEvent e)");
        _keyedMethods.AppendLine("    {");
        AppendLineDirective(_keyedMethods, attrSpan);
        _keyedMethods.Append("        ((").Append(_doc.ComponentName).Append(")__owner).").Append(emitPath)
            .Append("(__arg");
        if (takesEvent)
        {
            _keyedMethods.Append(methodDesc.IsInEvent ? ", in e" : ", e");
        }

        _keyedMethods.AppendLine(");");
        AppendLineHidden(_keyedMethods);
        _keyedMethods.AppendLine("    }");

        targetPath = lookupPath;
        argExpr = firstArg;
        thunkName = generatedThunk;
        return true;
    }

    private string EmitCustomComponentBindThunk(string bindExpr, string valueTypeName, SourceSpan span)
    {
        int bindId = _bindCounter++;
        string thunkName = "__RaviaBind_" + bindId.ToString(CultureInfo.InvariantCulture);
        string bodyName = "__RaviaBindBody_" + bindId.ToString(CultureInfo.InvariantCulture);
        string trimmedExpr = bindExpr.Trim();

        AppendLineHidden(_bindMethods);
        _bindMethods.Append("    private static void ").Append(thunkName)
            .Append("(object __owner, ").Append(valueTypeName).Append(" __value) => ((")
            .Append(_doc.ComponentName).Append(")__owner).").Append(bodyName).AppendLine("(__value);");
        _bindMethods.Append("    private void ").Append(bodyName)
            .Append('(').Append(valueTypeName).AppendLine(" __value)");
        _bindMethods.AppendLine("    {");
        AppendLineDirective(_bindMethods, span);
        _bindMethods.Append("        ").Append(trimmedExpr).AppendLine(" = __value;");
        _bindMethods.AppendLine("        StateHasChanged();");
        AppendLineHidden(_bindMethods);
        _bindMethods.AppendLine("    }");
        return thunkName;
    }

    private bool ValidateBindExpression(string expr, string attrName, string tagName, SourceSpan span)
    {
        string trimmed = expr.Trim();
        if (trimmed.Length == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, attrName, tagName));
            return false;
        }

        ExpressionSyntax parsed = SyntaxFactory.ParseExpression(trimmed);
        if (parsed.ContainsDiagnostics || !IsAssignableBindTarget(parsed))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, attrName, tagName));
            return false;
        }

        if (ContainsScopedIdentifier(parsed, _scopedLocalVars, out string matchedLocal))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, $"{attrName} (cannot bind to loop or context local '{matchedLocal}')", tagName));
            return false;
        }

        if (ContainsScopedIdentifier(parsed, _activeContextVars, out string matchedCtx))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV027", span, $"{attrName} (cannot bind to fragment context local '{matchedCtx}')", tagName));
            return false;
        }

        return true;
    }

    private static bool IsAssignableBindTarget(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax paren)
        {
            expr = paren.Expression;
        }

        return expr switch
        {
            IdentifierNameSyntax => true,
            MemberAccessExpressionSyntax ma => ma.Kind() == SyntaxKind.SimpleMemberAccessExpression,
            ElementAccessExpressionSyntax => true,
            _ => false,
        };
    }

    private static bool ContainsScopedIdentifier(ExpressionSyntax expr, List<string> scopedVars, out string matched)
    {
        matched = string.Empty;
        if (scopedVars.Count == 0)
        {
            return false;
        }

        foreach (IdentifierNameSyntax identNode in expr.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            // Skip right-hand side of member access (e.g., `_vm.item` or `ns::Type`), name-colon (`arg: val`), and alias.
            Microsoft.CodeAnalysis.SyntaxNode? parent = identNode.Parent;
            if ((parent is MemberAccessExpressionSyntax ma && ma.Name == identNode) ||
                (parent is MemberBindingExpressionSyntax mb && mb.Name == identNode) ||
                (parent is QualifiedNameSyntax qn && qn.Right == identNode) ||
                (parent is AliasQualifiedNameSyntax aq && aq.Name == identNode) ||
                (parent is NameColonSyntax nc && nc.Name == identNode))
            {
                continue;
            }

            string ident = identNode.Identifier.ValueText;
            for (int i = 0; i < scopedVars.Count; i++)
            {
                if (string.Equals(scopedVars[i], ident, StringComparison.Ordinal))
                {
                    matched = ident;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryParseKeyedTargetPath(string rawTarget, out string lookupPath, out string emitPath)
    {
        lookupPath = string.Empty;
        emitPath = string.Empty;

        string target = rawTarget.Trim();
        if (target.StartsWith("this.", StringComparison.Ordinal))
        {
            target = target.Substring(5);
        }

        if (IsValidCSharpIdentifier(target))
        {
            lookupPath = target;
            emitPath = target;
            return true;
        }

        int dotIdx = target.IndexOf('.');
        if (dotIdx <= 0 || dotIdx != target.LastIndexOf('.'))
        {
            return false;
        }

        string left = target.Substring(0, dotIdx);
        string right = target.Substring(dotIdx + 1);
        string op = ".";
        if (left.EndsWith("?", StringComparison.Ordinal))
        {
            left = left.Substring(0, left.Length - 1);
            op = "?.";
        }
        else if (left.EndsWith("!", StringComparison.Ordinal))
        {
            left = left.Substring(0, left.Length - 1);
            op = "!.";
        }

        if (!IsValidCSharpIdentifier(left) || !IsValidCSharpIdentifier(right))
        {
            return false;
        }

        lookupPath = left + "." + right;
        emitPath = left + op + right;
        return true;
    }

    private static int FindMatchingCloseParen(string text, int openParenIndex)
    {
        int depth = 0;
        bool inString = false;
        bool inVerbatim = false;
        bool inChar = false;
        bool escaped = false;

        for (int i = openParenIndex; i < text.Length; i++)
        {
            char c = text[i];
            if (escaped) { escaped = false; continue; }
            if (inVerbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { i++; }
                    else { inVerbatim = false; }
                }

                continue;
            }

            if (inString) { if (c == '\\') escaped = true; else if (c == '"') inString = false; continue; }
            if (inChar) { if (c == '\\') escaped = true; else if (c == '\'') inChar = false; continue; }

            if (c == '"')
            {
                if (IsVerbatimStringPrefix(text, i)) inVerbatim = true;
                else inString = true;
                continue;
            }

            if (c == '\'') { inChar = true; continue; }
            if (c == '(') { depth++; continue; }
            if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static bool IsVerbatimStringPrefix(string text, int quoteIndex) =>
        (quoteIndex > 0 && text[quoteIndex - 1] == '@') ||
        (quoteIndex > 1 && text[quoteIndex - 1] == '$' && text[quoteIndex - 2] == '@');

    private static void AppendLoopVariableNames(bool isForEach, string header, List<string> target)
    {
        StatementSyntax stmt = SyntaxFactory.ParseStatement(
            isForEach ? $"foreach ({header}) {{}}" : $"for ({header}) {{}}");

        if (stmt is ForEachStatementSyntax fe)
        {
            string ident = fe.Identifier.ValueText;
            if (IsValidCSharpIdentifier(ident))
            {
                target.Add(ident);
            }
        }
        else if (stmt is ForEachVariableStatementSyntax fev)
        {
            foreach (SingleVariableDesignationSyntax d in fev.Variable.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>())
            {
                string ident = d.Identifier.ValueText;
                if (IsValidCSharpIdentifier(ident))
                {
                    target.Add(ident);
                }
            }
        }
        else if (stmt is ForStatementSyntax fs && fs.Declaration is not null)
        {
            foreach (VariableDeclaratorSyntax v in fs.Declaration.Variables)
            {
                string ident = v.Identifier.ValueText;
                if (IsValidCSharpIdentifier(ident))
                {
                    target.Add(ident);
                }
            }
        }
    }

    private static List<string> SplitTopLevelArgs(string argsText, out bool balanced)
    {
        var result = new List<string>(2);
        balanced = true;
        if (string.IsNullOrWhiteSpace(argsText))
        {
            return result;
        }

        int start = 0;
        int depth = 0;
        bool inString = false;
        bool inVerbatim = false;
        bool inChar = false;
        bool escaped = false;

        for (int i = 0; i < argsText.Length; i++)
        {
            char c = argsText[i];
            if (escaped) { escaped = false; continue; }
            if (inVerbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < argsText.Length && argsText[i + 1] == '"') { i++; }
                    else { inVerbatim = false; }
                }

                continue;
            }

            if (inString) { if (c == '\\') escaped = true; else if (c == '"') inString = false; continue; }
            if (inChar) { if (c == '\\') escaped = true; else if (c == '\'') inChar = false; continue; }

            if (c == '"')
            {
                if (IsVerbatimStringPrefix(argsText, i)) inVerbatim = true;
                else inString = true;
                continue;
            }

            if (c == '\'') { inChar = true; continue; }
            if (c is '(' or '[' or '{') { depth++; continue; }
            if (c is ')' or ']' or '}') { depth--; if (depth < 0) { balanced = false; return result; } continue; }

            if (c == ',' && depth == 0)
            {
                result.Add(argsText.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }

        if (depth != 0 || inString || inVerbatim || inChar)
        {
            balanced = false;
            return result;
        }

        result.Add(argsText.Substring(start).Trim());
        return result;
    }

    private void EmitEventBindingsIfNeeded(
        ushort eventSlotId,
        string keyArg,
        List<BoundEvent> boundEvents,
        int indent)
    {
        if (eventSlotId == 0 || boundEvents.Count == 0)
        {
            return;
        }

        for (int i = 0; i < boundEvents.Count; i++)
        {
            BoundEvent ev = boundEvents[i];
            if (ev.IsKeyedLambda)
            {
                AppendIndent(indent);
                _renderBody.Append("b.BindKeyedEvent(selfId, ")
                    .Append(keyArg)
                    .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", global::Ravia.UiEventKind.").Append(ev.EventKind)
                    .Append(", ").Append(ev.KeyedArgExpr)
                    .Append(", ").Append(ev.KeyedThunkName).AppendLine(");");
            }
            else if (_activeContextVars.Count > 0 && IsContextCommandHandler(ev.HandlerName))
            {
                AppendIndent(indent);
                _renderBody.Append("b.BindContextCommand(selfId, ")
                    .Append(keyArg)
                    .Append(", ").Append(eventSlotId.ToString(CultureInfo.InvariantCulture))
                    .Append(", global::Ravia.UiEventKind.").Append(ev.EventKind)
                    .Append(", ").Append(ev.HandlerName).AppendLine(");");
            }
        }
    }
}
