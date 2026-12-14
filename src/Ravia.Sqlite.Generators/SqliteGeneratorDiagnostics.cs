using Microsoft.CodeAnalysis;

namespace Ravia.Sqlite.Generators;

internal static class SqliteGeneratorDiagnostics
{
    public static readonly DiagnosticDescriptor InvalidRowTarget = new(
        id: "RSQL001",
        title: "Invalid [RaviaSqlRow] target",
        messageFormat: "Type '{0}' annotated with [RaviaSqlRow] (and any enclosing types) must be non-abstract, non-static, non-generic, and declared partial",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnconstructibleRowType = new(
        id: "RSQL002",
        title: "Unconstructible [RaviaSqlRow] type",
        messageFormat: "Type '{0}' annotated with [RaviaSqlRow] cannot be constructed: {1}",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedColumnType = new(
        id: "RSQL003",
        title: "Unsupported [RaviaSqlRow] column type",
        messageFormat: "Member '{0}.{1}' of type '{2}' is not supported by NativeAOT [RaviaSqlRow] reader generation",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateColumnName = new(
        id: "RSQL004",
        title: "Duplicate [RaviaSqlRow] column name",
        messageFormat: "Type '{0}' maps duplicate SQLite column name '{1}' (ASCII case-insensitive collision)",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoMappedColumns = new(
        id: "RSQL005",
        title: "Empty [RaviaSqlRow] mapping",
        messageFormat: "Type '{0}' annotated with [RaviaSqlRow] declares zero mapped columns",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DeclaredInRazorCodeBlock = new(
        id: "RSQL006",
        title: "[RaviaSqlRow] declared inside .ravia/.razor @code block",
        messageFormat: "[RaviaSqlRow] cannot be generated inside a .ravia/.razor @code block because Roslyn generators do not chain across Ravia.Compiler; move the row type to a .cs or .ravia.cs file",
        category: "Ravia.Sqlite",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
