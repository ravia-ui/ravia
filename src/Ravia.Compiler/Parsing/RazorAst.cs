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
    SourceSpan Span);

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
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorIfBranch(
    string Condition,
    EquatableArray<RazorNode> Body,
    SourceSpan Span);

internal sealed record RazorIfNode(
    EquatableArray<RazorIfBranch> Branches,
    EquatableArray<RazorNode> ElseBody,
    bool HasElse,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorForEachNode(
    string Header,
    EquatableArray<RazorNode> Body,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorForNode(
    string Header,
    EquatableArray<RazorNode> Body,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorSwitchSection(
    EquatableArray<string> CaseLabels,
    EquatableArray<RazorNode> Body,
    SourceSpan Span);

internal sealed record RazorSwitchNode(
    string Expression,
    EquatableArray<RazorSwitchSection> Sections,
    SourceSpan Span) : RazorNode(Span);

internal sealed record RazorCodeBlock(
    string Code,
    int StartLine);

internal sealed record RazorDocumentModel(
    string FilePath,
    string HintName,
    string ComponentName,
    string Namespace,
    EquatableArray<string> Usings,
    EquatableArray<RazorNode> RootNodes,
    EquatableArray<RazorCodeBlock> CodeBlocks,
    EquatableArray<RazorDiagnosticInfo> Diagnostics);
