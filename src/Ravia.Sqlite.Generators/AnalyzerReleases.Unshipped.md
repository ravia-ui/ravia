; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RSQL001 | Ravia.Sqlite | Error | [RaviaSqlRow] target (and any enclosing types) must be non-abstract, non-static, non-generic, and declared partial
RSQL002 | Ravia.Sqlite | Error | [RaviaSqlRow] target lacks a usable primary or accessible parameterless constructor, or ignores a required member
RSQL003 | Ravia.Sqlite | Error | [RaviaSqlRow] mapped member type is not supported by NativeAOT ISqlRowReader generation
RSQL004 | Ravia.Sqlite | Error | Duplicate SQLite column mapping name (ASCII case-insensitive) on the same [RaviaSqlRow] type
RSQL005 | Ravia.Sqlite | Error | [RaviaSqlRow] target declares zero mapped columns
RSQL006 | Ravia.Sqlite | Error | [RaviaSqlRow] cannot be declared inside a .ravia/.razor @code block; declare row types in .cs or .ravia.cs
