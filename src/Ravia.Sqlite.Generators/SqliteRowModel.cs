using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Ravia.Sqlite.Generators;

internal enum SqliteMappedKind : byte
{
    Int64 = 0,
    Int32 = 1,
    Int16 = 2,
    Byte = 3,
    Boolean = 4,
    Double = 5,
    Single = 6,
    String = 7,
    ByteArray = 8,
    DateTimeOffset = 9,
    Guid = 10,
    Enum = 11,
}

internal readonly struct SqliteDiagInfo : IEquatable<SqliteDiagInfo>
{
    public SqliteDiagInfo(
        string id,
        string filePath,
        TextSpan textSpan,
        LinePositionSpan lineSpan,
        ImmutableArray<string> args)
    {
        Id = id;
        FilePath = filePath;
        TextSpan = textSpan;
        LineSpan = lineSpan;
        Args = args;
    }

    public string Id { get; }
    public string FilePath { get; }
    public TextSpan TextSpan { get; }
    public LinePositionSpan LineSpan { get; }
    public ImmutableArray<string> Args { get; }

    public Diagnostic ToDiagnostic()
    {
        DiagnosticDescriptor descriptor = Id switch
        {
            "RSQL001" => SqliteGeneratorDiagnostics.InvalidRowTarget,
            "RSQL002" => SqliteGeneratorDiagnostics.UnconstructibleRowType,
            "RSQL003" => SqliteGeneratorDiagnostics.UnsupportedColumnType,
            "RSQL004" => SqliteGeneratorDiagnostics.DuplicateColumnName,
            "RSQL005" => SqliteGeneratorDiagnostics.NoMappedColumns,
            _ => SqliteGeneratorDiagnostics.DeclaredInRazorCodeBlock,
        };

        Location loc = string.IsNullOrEmpty(FilePath)
            ? Location.None
            : Location.Create(FilePath, TextSpan, LineSpan);

        object[] messageArgs = new object[Args.Length];
        for (int i = 0; i < Args.Length; i++)
        {
            messageArgs[i] = Args[i];
        }

        return Diagnostic.Create(descriptor, loc, messageArgs);
    }

    public bool Equals(SqliteDiagInfo other)
    {
        if (!string.Equals(Id, other.Id, StringComparison.Ordinal) ||
            !string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) ||
            TextSpan != other.TextSpan ||
            LineSpan != other.LineSpan ||
            Args.Length != other.Args.Length)
        {
            return false;
        }

        for (int i = 0; i < Args.Length; i++)
        {
            if (!string.Equals(Args[i], other.Args[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is SqliteDiagInfo other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = Id.GetHashCode();
            hash = (hash * 397) ^ FilePath.GetHashCode();
            hash = (hash * 397) ^ TextSpan.GetHashCode();
            return hash;
        }
    }
}

internal readonly struct SqliteEnclosingTypeModel : IEquatable<SqliteEnclosingTypeModel>
{
    public SqliteEnclosingTypeModel(string declarationHeader)
    {
        DeclarationHeader = declarationHeader;
    }

    public string DeclarationHeader { get; }

    public bool Equals(SqliteEnclosingTypeModel other) =>
        string.Equals(DeclarationHeader, other.DeclarationHeader, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is SqliteEnclosingTypeModel other && Equals(other);

    public override int GetHashCode() => DeclarationHeader.GetHashCode();
}

internal readonly struct SqliteColumnModel : IEquatable<SqliteColumnModel>
{
    public SqliteColumnModel(
        string memberName,
        string primaryColumnName,
        string? fallbackColumnName,
        SqliteMappedKind kind,
        bool isNullable,
        bool isConstructorParameter,
        string? enumFullTypeName,
        string? enumUnderlyingCastType)
    {
        MemberName = memberName;
        PrimaryColumnName = primaryColumnName;
        FallbackColumnName = fallbackColumnName;
        Kind = kind;
        IsNullable = isNullable;
        IsConstructorParameter = isConstructorParameter;
        EnumFullTypeName = enumFullTypeName;
        EnumUnderlyingCastType = enumUnderlyingCastType;
    }

    public string MemberName { get; }
    public string PrimaryColumnName { get; }
    public string? FallbackColumnName { get; }
    public SqliteMappedKind Kind { get; }
    public bool IsNullable { get; }
    public bool IsConstructorParameter { get; }
    public string? EnumFullTypeName { get; }
    public string? EnumUnderlyingCastType { get; }

    public bool Equals(SqliteColumnModel other) =>
        string.Equals(MemberName, other.MemberName, StringComparison.Ordinal) &&
        string.Equals(PrimaryColumnName, other.PrimaryColumnName, StringComparison.Ordinal) &&
        string.Equals(FallbackColumnName, other.FallbackColumnName, StringComparison.Ordinal) &&
        Kind == other.Kind &&
        IsNullable == other.IsNullable &&
        IsConstructorParameter == other.IsConstructorParameter &&
        string.Equals(EnumFullTypeName, other.EnumFullTypeName, StringComparison.Ordinal) &&
        string.Equals(EnumUnderlyingCastType, other.EnumUnderlyingCastType, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is SqliteColumnModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = MemberName.GetHashCode();
            hash = (hash * 397) ^ PrimaryColumnName.GetHashCode();
            hash = (hash * 397) ^ (int)Kind;
            hash = (hash * 397) ^ (IsNullable ? 1 : 0);
            return hash;
        }
    }
}

internal sealed class SqliteRowModel : IEquatable<SqliteRowModel>
{
    public SqliteRowModel(
        string? namespaceName,
        string typeName,
        string declarationHeader,
        string hintName,
        ImmutableArray<SqliteEnclosingTypeModel> enclosingTypes,
        ImmutableArray<SqliteColumnModel> columns,
        ImmutableArray<SqliteDiagInfo> diagnostics,
        bool hasErrors)
    {
        NamespaceName = namespaceName;
        TypeName = typeName;
        DeclarationHeader = declarationHeader;
        HintName = hintName;
        EnclosingTypes = enclosingTypes;
        Columns = columns;
        Diagnostics = diagnostics;
        HasErrors = hasErrors;
    }

    public string? NamespaceName { get; }
    public string TypeName { get; }
    public string DeclarationHeader { get; }
    public string HintName { get; }
    public ImmutableArray<SqliteEnclosingTypeModel> EnclosingTypes { get; }
    public ImmutableArray<SqliteColumnModel> Columns { get; }
    public ImmutableArray<SqliteDiagInfo> Diagnostics { get; }
    public bool HasErrors { get; }

    public bool Equals(SqliteRowModel? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (!string.Equals(NamespaceName, other.NamespaceName, StringComparison.Ordinal) ||
            !string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) ||
            !string.Equals(DeclarationHeader, other.DeclarationHeader, StringComparison.Ordinal) ||
            !string.Equals(HintName, other.HintName, StringComparison.Ordinal) ||
            HasErrors != other.HasErrors ||
            EnclosingTypes.Length != other.EnclosingTypes.Length ||
            Columns.Length != other.Columns.Length ||
            Diagnostics.Length != other.Diagnostics.Length)
        {
            return false;
        }

        for (int i = 0; i < EnclosingTypes.Length; i++)
        {
            if (!EnclosingTypes[i].Equals(other.EnclosingTypes[i]))
            {
                return false;
            }
        }

        for (int i = 0; i < Columns.Length; i++)
        {
            if (!Columns[i].Equals(other.Columns[i]))
            {
                return false;
            }
        }

        for (int i = 0; i < Diagnostics.Length; i++)
        {
            if (!Diagnostics[i].Equals(other.Diagnostics[i]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is SqliteRowModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = HintName.GetHashCode();
            hash = (hash * 397) ^ Columns.Length;
            hash = (hash * 397) ^ Diagnostics.Length;
            return hash;
        }
    }
}
