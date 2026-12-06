using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private const uint ChildCallSiteKeyMask = 0x8000_0000u;

    private readonly struct DiagnosticsSourceEntry
    {
        public readonly uint Key;
        public readonly SourceSpan Span;
        public readonly string TagName;
        public readonly string? RawClass;

        public DiagnosticsSourceEntry(uint key, SourceSpan span, string tagName, string? rawClass)
        {
            Key = key;
            Span = span;
            TagName = tagName;
            RawClass = rawClass;
        }
    }

    private readonly List<DiagnosticsSourceEntry> _sourceEntries = new();
    private string _currentElementTagName = string.Empty;
    private SourceSpan _currentElementSpan;
    private bool _currentElementHasExplicitKey;

    private void EmitElementDiagnostics(
        RazorElementNode el,
        uint baseKey,
        string? explicitKeyExpr,
        string keyArg,
        int indent)
    {
        _currentElementTagName = el.TagName;
        _currentElementSpan = el.Span;
        _currentElementHasExplicitKey = explicitKeyExpr is not null;

        if (baseKey > 0 && baseKey < ChildCallSiteKeyMask)
        {
            _sourceEntries.Add(new DiagnosticsSourceEntry(baseKey, el.Span, el.TagName, ExtractRawClassAttribute(el)));
        }

        if (explicitKeyExpr is null && _keyScopes.Count == 0)
        {
            return;
        }

        _renderBody.AppendLine("#if DEBUG || RAVIA_DIAGNOSTICS");
        AppendIndent(indent);
        _renderBody.Append("if (b.IsDiagnosticsAttached) { b.RecordDiagnosticsBaseKey(selfId, ")
            .Append(keyArg).Append(", ")
            .Append(baseKey.ToString(CultureInfo.InvariantCulture))
            .AppendLine("u); }");
        _renderBody.AppendLine("#endif");
    }

    private void RecordChildComponentDiagnostics(uint callSiteId, RazorElementNode el)
    {
        if (callSiteId > 0 && callSiteId < ChildCallSiteKeyMask)
        {
            _sourceEntries.Add(new DiagnosticsSourceEntry(
                ChildCallSiteKeyMask | callSiteId,
                el.Span,
                el.TagName,
                ExtractRawClassAttribute(el)));
        }
    }

    private static string? ExtractRawClassAttribute(RazorElementNode el)
    {
        for (int i = 0; i < el.Attributes.Length; i++)
        {
            RazorAttributeNode attr = el.Attributes[i];
            if (string.Equals(attr.Name, "Class", StringComparison.Ordinal))
            {
                return attr.Value;
            }
        }

        return null;
    }

    private void EmitDiagnosticsMembersIfNeeded(StringBuilder sb)
    {
        bool hasSourceMap = _sourceEntries.Count > 0;
        bool hasInspectState = _hasSelfDescriptor && !_selfDescriptor.InspectableMembers.IsEmpty;
        if (!hasSourceMap && !hasInspectState)
        {
            return;
        }

        sb.AppendLine();
        AppendLineHidden(sb);
        sb.AppendLine("#if DEBUG || RAVIA_DIAGNOSTICS");

        if (hasSourceMap)
        {
            string escapedFilePath = EscapeCSharpString(_doc.FilePath);
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override bool TryResolveSourceLocation(uint key, out global::Ravia.RaviaSourceLocation location)");
            sb.AppendLine("    {");
            sb.AppendLine("        switch (key)");
            sb.AppendLine("        {");
            for (int i = 0; i < _sourceEntries.Count; i++)
            {
                DiagnosticsSourceEntry entry = _sourceEntries[i];
                int line = entry.Span.Line > 0 ? entry.Span.Line : 1;
                int col = entry.Span.Column > 0 ? entry.Span.Column : 1;
                string rawClassLiteral = entry.RawClass is null
                    ? "null"
                    : "\"" + EscapeCSharpString(entry.RawClass) + "\"";
                sb.Append("            case ")
                    .Append(entry.Key.ToString(CultureInfo.InvariantCulture))
                    .AppendLine("u:");
                sb.Append("                location = new global::Ravia.RaviaSourceLocation(\"")
                    .Append(escapedFilePath).Append("\", ")
                    .Append(line.ToString(CultureInfo.InvariantCulture)).Append(", ")
                    .Append(col.ToString(CultureInfo.InvariantCulture)).Append(", \"")
                    .Append(EscapeCSharpString(entry.TagName)).Append("\", ")
                    .Append(rawClassLiteral).AppendLine(");");
                sb.AppendLine("                return true;");
            }

            sb.AppendLine("            default:");
            sb.AppendLine("                return base.TryResolveSourceLocation(key, out location);");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }

        if (hasInspectState)
        {
            if (hasSourceMap)
            {
                sb.AppendLine();
            }

            sb.AppendLine("#pragma warning disable CS0612, CS0618");
            sb.AppendLine("    /// <inheritdoc />");
            sb.AppendLine("    public override void InspectState(global::Ravia.IDiagnosticsStateSink sink)");
            sb.AppendLine("    {");
            sb.AppendLine("        if (sink is null)");
            sb.AppendLine("        {");
            sb.AppendLine("            return;");
            sb.AppendLine("        }");

            EquatableArray<InspectableMemberDescriptor> members = _selfDescriptor.InspectableMembers;
            for (int i = 0; i < members.Length; i++)
            {
                InspectableMemberDescriptor m = members[i];
                string kindExpr = "global::Ravia.DiagnosticsMemberKind." + m.Kind;
                string escapedName = EscapeCSharpString(m.Name);
                string escapedType = EscapeCSharpString(m.TypeDisplay);
                string memberRef = "this." + EscapeIdentifierIfKeyword(m.Name);

                if (m.IsMaskedSecret)
                {
                    sb.Append("        global::Ravia.DiagnosticsStateWriter.WriteMasked(sink, \"")
                        .Append(escapedName).Append("\", ")
                        .Append(kindExpr).Append(", \"")
                        .Append(escapedType).AppendLine("\");");
                    continue;
                }

                string exVar = "__ex" + i.ToString(CultureInfo.InvariantCulture);
                sb.AppendLine("        try");
                sb.AppendLine("        {");
                if (m.CollectionMode == InspectableCollectionMode.CountProperty)
                {
                    if (m.IsReferenceOrNullable)
                    {
                        string valVar = "__cv" + i.ToString(CultureInfo.InvariantCulture);
                        sb.Append("            var ").Append(valVar).Append(" = ").Append(memberRef).AppendLine(";");
                        sb.Append("            global::Ravia.DiagnosticsStateWriter.WriteCollectionCount(sink, \"")
                            .Append(escapedName).Append("\", ")
                            .Append(kindExpr).Append(", \"")
                            .Append(escapedType).Append("\", ")
                            .Append(valVar).Append(" is null ? -1 : ").Append(valVar).AppendLine(".Count);");
                    }
                    else
                    {
                        sb.Append("            global::Ravia.DiagnosticsStateWriter.WriteCollectionCount(sink, \"")
                            .Append(escapedName).Append("\", ")
                            .Append(kindExpr).Append(", \"")
                            .Append(escapedType).Append("\", ")
                            .Append(memberRef).AppendLine(".Count);");
                    }
                }
                else if (m.CollectionMode == InspectableCollectionMode.LengthProperty)
                {
                    if (m.IsReferenceOrNullable)
                    {
                        string valVar = "__cv" + i.ToString(CultureInfo.InvariantCulture);
                        sb.Append("            var ").Append(valVar).Append(" = ").Append(memberRef).AppendLine(";");
                        sb.Append("            global::Ravia.DiagnosticsStateWriter.WriteCollectionCount(sink, \"")
                            .Append(escapedName).Append("\", ")
                            .Append(kindExpr).Append(", \"")
                            .Append(escapedType).Append("\", ")
                            .Append(valVar).Append(" is null ? -1 : ").Append(valVar).AppendLine(".Length);");
                    }
                    else
                    {
                        sb.Append("            global::Ravia.DiagnosticsStateWriter.WriteCollectionCount(sink, \"")
                            .Append(escapedName).Append("\", ")
                            .Append(kindExpr).Append(", \"")
                            .Append(escapedType).Append("\", ")
                            .Append(memberRef).AppendLine(".Length);");
                    }
                }
                else
                {
                    sb.Append("            global::Ravia.DiagnosticsStateWriter.Write(sink, \"")
                        .Append(escapedName).Append("\", ")
                        .Append(kindExpr).Append(", \"")
                        .Append(escapedType).Append("\", ")
                        .Append(memberRef).AppendLine(");");
                }

                sb.AppendLine("        }");
                sb.Append("        catch (global::System.Exception ").Append(exVar).AppendLine(")");
                sb.AppendLine("        {");
                sb.Append("            sink.AddSummary(\"")
                    .Append(escapedName).Append("\", ")
                    .Append(kindExpr).Append(", \"")
                    .Append(escapedType).Append("\", \"<!\" + ")
                    .Append(exVar).AppendLine(".GetType().Name + \">\");");
                sb.AppendLine("        }");
            }

            sb.AppendLine("    }");
            sb.AppendLine("#pragma warning restore CS0612, CS0618");
        }

        sb.AppendLine("#endif");
    }

    private static string EscapeIdentifierIfKeyword(string ident) =>
        SyntaxFacts.GetKeywordKind(ident) != SyntaxKind.None ? "@" + ident : ident;
}
