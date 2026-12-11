using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void ValidateSelfDiDiagnostics()
    {
        if (!_hasSelfDescriptor)
        {
            return;
        }

        EquatableArray<InjectPropertyDescriptor> props = _selfDescriptor.Di.InjectProperties;
        for (int i = 0; i < props.Length; i++)
        {
            InjectPropertyDescriptor p = props[i];
            if (p.IsInaccessibleSetter)
            {
                _diagnostics.Add(new RazorDiagnosticInfo(
                    "RAV033",
                    new SourceSpan(0, 1, 1, 1),
                    p.PropertyName,
                    SelfTypeName));
            }
        }
    }

    private void EmitInjectPropertiesIfNeeded(StringBuilder sb)
    {
        if (_doc.Injects.IsEmpty)
        {
            return;
        }

        for (int i = 0; i < _doc.Injects.Length; i++)
        {
            RazorInjectDirective dir = _doc.Injects[i];
            if (!string.IsNullOrEmpty(dir.SourceFilePath) && dir.Span.Line >= 1)
            {
                sb.Append("#line ").Append(dir.Span.Line.ToString(CultureInfo.InvariantCulture))
                    .Append(" \"").Append(EscapeLineDirectivePath(dir.SourceFilePath!)).AppendLine("\"");
            }
            else if (!string.IsNullOrEmpty(dir.SourceFilePath))
            {
                AppendLineHidden(sb);
            }
            else
            {
                AppendLineDirective(sb, dir.Span);
            }

            sb.AppendLine(dir.IsNullable
                ? "    [global::Ravia.InjectAttribute(Optional = true)]"
                : "    [global::Ravia.InjectAttribute]");
            sb.Append("    protected ").Append(dir.TypeName).Append(' ').Append(dir.PropertyName)
                .AppendLine(" { get; set; } = default!;");
        }

        AppendLineHidden(sb);
        sb.AppendLine();
    }

    private void EmitInjectServicesIfNeeded(StringBuilder sb)
    {
        if (!_hasSelfDescriptor)
        {
            return;
        }

        ComponentDiDescriptor di = _selfDescriptor.Di;
        if (!di.HasBaseInjectServicesOverride && di.InjectProperties.IsEmpty)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("    /// <inheritdoc />");
        sb.AppendLine("    protected override void InjectServices(global::System.IServiceProvider services)");
        sb.AppendLine("    {");
        if (di.HasBaseInjectServicesOverride)
        {
            sb.AppendLine("        base.InjectServices(services);");
        }

        for (int i = 0; i < di.InjectProperties.Length; i++)
        {
            InjectPropertyDescriptor prop = di.InjectProperties[i];
            if (prop.IsInaccessibleSetter)
            {
                continue;
            }

            string serviceType = StripTrailingNullableForDi(prop.TypeName);
            if (prop.IsOptional && prop.IsNullableValueType)
            {
                sb.Append("        this.").Append(prop.PropertyName)
                    .Append(" = global::Ravia.RaviaServiceLookup.GetOptionalValue<")
                    .Append(serviceType).AppendLine(">(services);");
            }
            else if (prop.IsOptional)
            {
                sb.Append("        this.").Append(prop.PropertyName)
                    .Append(" = global::Ravia.RaviaServiceLookup.GetOptional<")
                    .Append(serviceType).AppendLine(">(services);");
            }
            else
            {
                sb.Append("        this.").Append(prop.PropertyName)
                    .Append(" = global::Ravia.RaviaServiceLookup.GetRequired<")
                    .Append(serviceType).Append(">(services, typeof(")
                    .Append(SelfTypeName).AppendLine("));");
            }

            if (prop.IsLocalization)
            {
                sb.Append("        if (this.").Append(prop.PropertyName)
                    .Append(" is global::Ravia.ILocalization __loc_")
                    .Append(prop.PropertyName).AppendLine(")");
                sb.AppendLine("        {");
                sb.Append("            Observe(__loc_").Append(prop.PropertyName).AppendLine(");");
                sb.AppendLine("        }");
            }
        }

        sb.AppendLine("    }");
    }

    private bool EmitChildConstruction(
        RazorElementNode el,
        bool hasMetadata,
        in ComponentDescriptor desc,
        string idSuffix,
        string childVar,
        string childIdVar,
        string keyVar,
        int indent,
        string? resolvedTagType = null,
        Dictionary<string, string>? typeArgMap = null)
    {
        string targetTag = resolvedTagType ?? el.TagName;
        ConstructorDiDescriptor ctor = hasMetadata ? desc.Di.Constructor : default;
        bool isScoped = hasMetadata && desc.Di.IsScoped;

        if (ctor.Status == DiConstructorStatus.AmbiguousMultipleCtors ||
            ctor.Status == DiConstructorStatus.AmbiguousMultipleActivators)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV031",
                el.Span,
                el.TagName,
                ctor.ErrorDetail ?? "multiple accessible constructors"));
            return false;
        }

        if (ctor.Status == DiConstructorStatus.UnsupportedParameterModifier)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV032",
                el.Span,
                el.TagName,
                ctor.ErrorDetail ?? "parameter"));
            return false;
        }

        if (!isScoped)
        {
            EmitChildNewExpression(targetTag, ctor, idSuffix, childVar, indent, typeArgMap);
            AppendIndent(indent);
            _renderBody.Append(childIdVar).Append(" = b.MountChild(selfId, ").Append(idSuffix)
                .Append("u, ").Append(keyVar).Append(", ").Append(childVar).AppendLine(");");
            return true;
        }

        string scopeVar = "__scope" + idSuffix;
        string mountedVar = "__mounted" + idSuffix;
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.RaviaServiceScopeHandle ").Append(scopeVar)
            .AppendLine(" = b.BeginComponentScope(selfId);");
        AppendIndent(indent);
        _renderBody.Append("bool ").Append(mountedVar).AppendLine(" = false;");
        AppendIndent(indent);
        _renderBody.AppendLine("try");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        _renderBody.Append("b.PushActiveScope(in ").Append(scopeVar).AppendLine(");");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("try");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("{");
        EmitChildNewExpression(targetTag, ctor, idSuffix, childVar, indent + 8, typeArgMap);
        AppendIndent(indent + 4);
        _renderBody.AppendLine("}");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("finally");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 8);
        _renderBody.AppendLine("b.PopActiveScope();");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("}");
        AppendIndent(indent + 4);
        _renderBody.Append(childIdVar).Append(" = b.MountScopedChild(selfId, ").Append(idSuffix)
            .Append("u, ").Append(keyVar).Append(", ").Append(childVar).Append(", ").Append(scopeVar).AppendLine(");");
        AppendIndent(indent + 4);
        _renderBody.Append(mountedVar).AppendLine(" = true;");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
        AppendIndent(indent);
        _renderBody.AppendLine("finally");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        _renderBody.Append("if (!").Append(mountedVar).AppendLine(")");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 8);
        _renderBody.Append(scopeVar).AppendLine(".Dispose();");
        AppendIndent(indent + 4);
        _renderBody.AppendLine("}");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
        return true;
    }

    private void EmitChildNewExpression(
        string tagName,
        in ConstructorDiDescriptor ctor,
        string idSuffix,
        string childVar,
        int indent,
        Dictionary<string, string>? typeArgMap = null)
    {
        if (ctor.Status != DiConstructorStatus.Valid || ctor.Parameters.IsEmpty)
        {
            AppendIndent(indent);
            _renderBody.Append(childVar).Append(" = new ").Append(tagName).AppendLine("();");
            return;
        }

        AppendIndent(indent);
        _renderBody.Append(childVar).Append(" = new ").Append(tagName).Append('(');
        for (int i = 0; i < ctor.Parameters.Length; i++)
        {
            if (i > 0)
            {
                _renderBody.Append(", ");
            }

            DiConstructorParamDescriptor p = ctor.Parameters[i];
            string pTypeName = typeArgMap is { Count: > 0 }
                ? ComponentMetadataTable.SubstituteTypeParameters(p.TypeName, typeArgMap)
                : p.TypeName;
            if (!p.IsNullableValueType &&
                pTypeName.EndsWith("?", StringComparison.Ordinal) &&
                typeArgMap is { Count: > 0 } &&
                p.TypeName.EndsWith("?", StringComparison.Ordinal) &&
                typeArgMap.ContainsKey(p.TypeName.Substring(0, p.TypeName.Length - 1).Trim()) &&
                IsKnownValueTypeName(pTypeName.Substring(0, pTypeName.Length - 1).Trim()))
            {
                pTypeName = pTypeName.Substring(0, pTypeName.Length - 1).Trim();
            }

            string serviceType = StripTrailingNullableForDi(pTypeName);
            if (p.HasDefaultValue)
            {
                string tmpVar = "__di_" + idSuffix + "_" + i.ToString(CultureInfo.InvariantCulture);
                string defaultExpr = string.IsNullOrEmpty(p.DefaultValueExpr)
                    ? $"default({pTypeName})"
                    : (typeArgMap is { Count: > 0 }
                        ? ComponentMetadataTable.SubstituteTypeParameters(p.DefaultValueExpr!, typeArgMap)
                        : p.DefaultValueExpr!);
                if (string.Equals(defaultExpr, $"default({pTypeName}?)", StringComparison.Ordinal))
                {
                    defaultExpr = $"default({pTypeName})";
                }
                _renderBody.Append("(b.TryGetService<").Append(serviceType).Append(">(out var ")
                    .Append(tmpVar).Append(") ? (").Append(pTypeName).Append(")").Append(tmpVar)
                    .Append(" : (").Append(pTypeName).Append(")(").Append(defaultExpr).Append("))");
            }
            else if (p.IsNullable && p.IsNullableValueType)
            {
                _renderBody.Append("b.GetOptionalValueService<").Append(serviceType).Append(">()");
            }
            else if (p.IsNullable)
            {
                _renderBody.Append("b.GetOptionalService<").Append(serviceType).Append(">()");
            }
            else
            {
                _renderBody.Append("b.GetRequiredService<").Append(serviceType)
                    .Append(">(typeof(").Append(tagName).Append("))");
            }
        }

        _renderBody.AppendLine(");");
    }

    private static string StripTrailingNullableForDi(string typeName)
    {
        string trimmed = typeName.Trim();
        if (trimmed.EndsWith("?", StringComparison.Ordinal))
        {
            return trimmed.Substring(0, trimmed.Length - 1).TrimEnd();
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
            return candidate.Substring("Nullable<".Length, candidate.Length - "Nullable<".Length - 1).Trim();
        }

        return trimmed;
    }

    private static bool IsKnownValueTypeName(string typeName) =>
        typeName is "bool" or "byte" or "sbyte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" or
            "nint" or "nuint" or "char" or "float" or "double" or "decimal" or
            "global::System.Boolean" or "global::System.Byte" or "global::System.SByte" or
            "global::System.Int16" or "global::System.UInt16" or "global::System.Int32" or "global::System.UInt32" or
            "global::System.Int64" or "global::System.UInt64" or "global::System.Char" or
            "global::System.Single" or "global::System.Double" or "global::System.Decimal" or
            "global::System.Guid" or "global::System.DateTime" or "global::System.DateOnly" or "global::System.TimeSpan";
}
