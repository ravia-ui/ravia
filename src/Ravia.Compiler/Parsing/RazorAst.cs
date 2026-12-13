namespace Ravia.Compiler.Parsing;

internal enum RazorAttributeValueKind : byte
{
    Literal = 0,
    Expression = 1,
}

internal sealed record RazorAttributeNode(
    string Name,
    RazorAttributeValueKind ValueKind,
    string Value,
    SourceSpan Span,
    SourceSpan ValueSpan = default);

internal abstract record RazorNode(SourceSpan Span);

internal sealed record RazorElementNode(
    string TagName,
    bool IsSelfClosing,
    EquatableArray<RazorAttributeNode> Attributes,
    EquatableArray<RazorNode> Children,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorTextNode(
    string Text,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorLineBreakNode(
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorExpressionNode(
    string Expression,
    bool IsInterpolatedString,
    SourceSpan Span,
    SourceSpan ExpressionSpan = default) : RazorNode(Span);

internal sealed record RazorIfBranch(
    string Condition,
    EquatableArray<RazorNode> Body,
    SourceSpan Span,
    SourceSpan ExpressionSpan = default);

internal sealed record RazorIfNode(
    EquatableArray<RazorIfBranch> Branches,
    EquatableArray<RazorNode> ElseBody,
    bool HasElse,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorForEachNode(
    string Header,
    EquatableArray<RazorNode> Body,
    SourceSpan Span,
    SourceSpan ExpressionSpan = default) : RazorNode(Span);

internal sealed record RazorForNode(
    string Header,
    EquatableArray<RazorNode> Body,
    SourceSpan Span,
    SourceSpan ExpressionSpan = default) : RazorNode(Span);

internal sealed record RazorSwitchSection(
    EquatableArray<string> CaseLabels,
    EquatableArray<RazorNode> Body,
    SourceSpan Span);

internal sealed record RazorSwitchNode(
    string Expression,
    EquatableArray<RazorSwitchSection> Sections,
    SourceSpan Span,
    SourceSpan ExpressionSpan = default) : RazorNode(Span);

internal sealed record RazorCodeBlock(
    string Code,
    int StartLine,
    int StartOffset = 0);

internal sealed record RazorImplementsDirective(
    string InterfaceName,
    SourceSpan Span,
    SourceSpan TypeSpan);

internal sealed record RazorAttributeDirective(
    string AttributeList,
    SourceSpan Span,
    SourceSpan ContentSpan);

internal sealed record RazorInjectDirective(
    string TypeName,
    string PropertyName,
    bool IsNullable,
    SourceSpan Span,
    SourceSpan TypeSpan,
    SourceSpan NameSpan,
    string? SourceFilePath = null);

internal sealed record RazorTypeParamDirective(
    string Name,
    string? ConstraintClause,
    SourceSpan Span,
    SourceSpan NameSpan,
    SourceSpan ConstraintSpan);

internal sealed record RazorInheritsDirective(
    string BaseTypeName,
    SourceSpan Span,
    SourceSpan TypeSpan);

internal sealed record RazorPageDirective(
    string RawTemplate,
    SourceSpan Span,
    SourceSpan TemplateSpan);

internal sealed record RazorDocumentModel(
    string FilePath,
    string HintName,
    string ComponentName,
    string Namespace,
    EquatableArray<string> Usings,
    EquatableArray<RazorNode> RootNodes,
    EquatableArray<RazorCodeBlock> CodeBlocks,
    EquatableArray<RazorDiagnosticInfo> Diagnostics,
    EquatableArray<RazorImplementsDirective> Implements = default,
    EquatableArray<RazorAttributeDirective> Attributes = default,
    EquatableArray<RazorInjectDirective> Injects = default,
    bool IsImportsFile = false,
    EquatableArray<RazorTypeParamDirective> TypeParams = default,
    RazorInheritsDirective? Inherits = null,
    EquatableArray<RazorPageDirective> Pages = default);
