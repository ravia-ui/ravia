using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Routing;

namespace Ravia.LanguageServer.Projection;

internal sealed partial class VirtualCSharpProjector
{
    private void EmitPageRoutingBindings()
    {
        if (_doc.Pages.IsEmpty)
        {
            return;
        }

        // Collect verified exact-cased self member names from @code and ComponentMetadataTable
        // so case-mismatched placeholders (e.g. `{noteId}` for `NoteId`) NEVER project invalid `this.noteId` (CS1061).
        var exactMembers = CollectExactSelfPropertyNames();

        _sb.AppendLine();
        _sb.AppendLine("    private void __RaviaIdePageBindings()");
        _sb.AppendLine("    {");

        for (int p = 0; p < _doc.Pages.Length; p++)
        {
            RazorPageDirective page = _doc.Pages[p];
            if (!RouteTemplateParser.TryParse(page.RawTemplate, out ParsedRouteTemplate? parsed, out _) || parsed is null)
            {
                continue;
            }

            bool hasRawSpan = page.TemplateSpan.Length == page.RawTemplate.Length && page.TemplateSpan.StartOffset >= 0;
            for (int s = 0; s < parsed.Segments.Length; s++)
            {
                RouteTemplateSegment seg = parsed.Segments[s];
                if (!seg.IsParam)
                {
                    continue;
                }

                // Only project SpanMapping for verified exact-cased self members.
                if (hasRawSpan && exactMembers.Contains(seg.Text))
                {
                    var nameSpan = new SourceSpan(
                        page.TemplateSpan.StartOffset + seg.NameOffset,
                        seg.NameLength,
                        page.TemplateSpan.Line,
                        page.TemplateSpan.Column + seg.NameOffset);
                    _sb.Append("        _ = this.");
                    AppendMapped(seg.Text, nameSpan);
                    _sb.AppendLine(";");
                }

                // Only project SpanMapping for explicitly verified custom constraint types.
                if (hasRawSpan &&
                    !string.IsNullOrEmpty(seg.Constraint) &&
                    !RouteTemplateParser.TryGetBuiltInConstraint(seg.Constraint!, out _) &&
                    _resolvedCustomConstraints is not null &&
                    _resolvedCustomConstraints.Contains(seg.Constraint!))
                {
                    var constraintSpan = new SourceSpan(
                        page.TemplateSpan.StartOffset + seg.ConstraintOffset,
                        seg.ConstraintLength,
                        page.TemplateSpan.Line,
                        page.TemplateSpan.Column + seg.ConstraintOffset);
                    _sb.Append("        _ = typeof(");
                    AppendMapped(seg.Constraint!, constraintSpan);
                    _sb.AppendLine(");");
                }
            }
        }

        _sb.AppendLine("    }");
    }

    private HashSet<string> CollectExactSelfPropertyNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (_components.TryResolveSelf(_doc.Namespace, _doc.ComponentName, _doc.TypeParams.Length, out ComponentDescriptor selfDesc))
        {
            for (int i = 0; i < selfDesc.SelfMemberTypes.Length; i++)
            {
                names.Add(selfDesc.SelfMemberTypes[i].MemberName);
            }

            for (int i = 0; i < selfDesc.LiteralParameters.Length; i++)
            {
                names.Add(selfDesc.LiteralParameters[i].PropertyName);
            }

            for (int i = 0; i < selfDesc.InspectableMembers.Length; i++)
            {
                names.Add(selfDesc.InspectableMembers[i].Name);
            }
        }

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        for (int b = 0; b < _doc.CodeBlocks.Length; b++)
        {
            string code = _doc.CodeBlocks[b].Code;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class __RaviaPageProbe {\n" + code + "\n}", parseOpts);
            SyntaxNode root = tree.GetRoot();
            foreach (PropertyDeclarationSyntax prop in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if (prop.Parent is ClassDeclarationSyntax cls &&
                    string.Equals(cls.Identifier.ValueText, "__RaviaPageProbe", StringComparison.Ordinal) &&
                    !prop.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    names.Add(prop.Identifier.ValueText);
                }
            }
        }

        return names;
    }
}
