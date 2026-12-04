; Unshipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RVIA1001 | Ravia.Nullability | Warning | Do not pass an 'out' discard ('_') to a [MaybeNullWhen] / [MaybeNull] non-nullable reference out parameter
