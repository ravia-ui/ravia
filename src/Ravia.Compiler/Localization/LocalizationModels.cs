using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

internal readonly struct LocalizationGlobalOptions : IEquatable<LocalizationGlobalOptions>
{
    public readonly string? RootNamespace;
    public readonly string? DefaultLocale;
    public readonly string? ClassName;
    public readonly string? Namespace;

    public LocalizationGlobalOptions(
        string? rootNamespace,
        string? defaultLocale,
        string? className,
        string? @namespace)
    {
        RootNamespace = NormalizeOpt(rootNamespace);
        DefaultLocale = NormalizeOpt(defaultLocale);
        ClassName = NormalizeOpt(className);
        Namespace = NormalizeOpt(@namespace);
    }

    private static string? NormalizeOpt(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s!.Trim();

    public bool Equals(LocalizationGlobalOptions other) =>
        string.Equals(RootNamespace, other.RootNamespace, StringComparison.Ordinal) &&
        string.Equals(DefaultLocale, other.DefaultLocale, StringComparison.Ordinal) &&
        string.Equals(ClassName, other.ClassName, StringComparison.Ordinal) &&
        string.Equals(Namespace, other.Namespace, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is LocalizationGlobalOptions other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = RootNamespace is null ? 0 : StringComparer.Ordinal.GetHashCode(RootNamespace);
            h = (h * 397) ^ (DefaultLocale is null ? 0 : StringComparer.Ordinal.GetHashCode(DefaultLocale));
            h = (h * 397) ^ (ClassName is null ? 0 : StringComparer.Ordinal.GetHashCode(ClassName));
            h = (h * 397) ^ (Namespace is null ? 0 : StringComparer.Ordinal.GetHashCode(Namespace));
            return h;
        }
    }
}

internal readonly struct LocalizationFileOptions : IEquatable<LocalizationFileOptions>
{
    public readonly string? ClassName;
    public readonly string? Namespace;
    public readonly string? Locale;
    public readonly bool IsTemplate;

    public LocalizationFileOptions(
        string? className,
        string? @namespace,
        string? locale,
        bool isTemplate)
    {
        ClassName = string.IsNullOrWhiteSpace(className) ? null : className!.Trim();
        Namespace = string.IsNullOrWhiteSpace(@namespace) ? null : @namespace!.Trim();
        Locale = string.IsNullOrWhiteSpace(locale) ? null : locale!.Trim();
        IsTemplate = isTemplate;
    }

    public bool Equals(LocalizationFileOptions other) =>
        IsTemplate == other.IsTemplate &&
        string.Equals(ClassName, other.ClassName, StringComparison.Ordinal) &&
        string.Equals(Namespace, other.Namespace, StringComparison.Ordinal) &&
        string.Equals(Locale, other.Locale, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is LocalizationFileOptions other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = ClassName is null ? 0 : StringComparer.Ordinal.GetHashCode(ClassName);
            h = (h * 397) ^ (Namespace is null ? 0 : StringComparer.Ordinal.GetHashCode(Namespace));
            h = (h * 397) ^ (Locale is null ? 0 : StringComparer.Ordinal.GetHashCode(Locale));
            h = (h * 397) ^ (IsTemplate ? 1 : 0);
            return h;
        }
    }
}

internal readonly struct LocalizationSourceFile : IEquatable<LocalizationSourceFile>
{
    public readonly string Path;
    public readonly string Content;
    public readonly LocalizationFileOptions Options;

    public LocalizationSourceFile(string path, string content, LocalizationFileOptions options)
    {
        Path = path;
        Content = content;
        Options = options;
    }

    public bool Equals(LocalizationSourceFile other) =>
        string.Equals(Path, other.Path, StringComparison.Ordinal) &&
        string.Equals(Content, other.Content, StringComparison.Ordinal) &&
        Options.Equals(other.Options);

    public override bool Equals(object? obj) => obj is LocalizationSourceFile other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Path);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Content);
            h = (h * 397) ^ Options.GetHashCode();
            return h;
        }
    }
}

internal readonly struct LocalizationDiagnosticInfo : IEquatable<LocalizationDiagnosticInfo>
{
    public readonly string Id;
    public readonly string FilePath;
    public readonly SourceSpan Span;
    public readonly string Arg0;
    public readonly string? Arg1;

    public LocalizationDiagnosticInfo(
        string id,
        string filePath,
        SourceSpan span,
        string arg0,
        string? arg1 = null)
    {
        Id = id;
        FilePath = filePath;
        Span = span;
        Arg0 = arg0;
        Arg1 = arg1;
    }

    public bool Equals(LocalizationDiagnosticInfo other) =>
        string.Equals(Id, other.Id, StringComparison.Ordinal) &&
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        Span.Equals(other.Span) &&
        string.Equals(Arg0, other.Arg0, StringComparison.Ordinal) &&
        string.Equals(Arg1, other.Arg1, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is LocalizationDiagnosticInfo other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Id);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ Span.GetHashCode();
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Arg0);
            h = (h * 397) ^ (Arg1 is null ? 0 : StringComparer.Ordinal.GetHashCode(Arg1));
            return h;
        }
    }
}

internal enum PlaceholderTypeKind : byte
{
    String = 0,
    Int32 = 1,
    Int64 = 2,
    Double = 3,
    Single = 4,
    Decimal = 5,
    Boolean = 6,
    DateTime = 7,
    DateTimeOffset = 8,
    DateOnly = 9,
    TimeOnly = 10,
    Guid = 11,
}

internal enum IcuPlaceholderFormatKind : byte
{
    None = 0,
    InlineDotNet = 1,
    Number = 2,
    Date = 3,
    Time = 4,
}

internal abstract record IcuNode;

internal sealed record IcuLiteralNode(string Text) : IcuNode;

internal sealed record IcuPoundNode() : IcuNode;

internal sealed record IcuPlaceholderNode(
    string Name,
    IcuPlaceholderFormatKind FormatKind,
    string? FormatSpec) : IcuNode;

internal sealed record IcuPluralBranch(
    string Selector,
    bool IsExactMatch,
    long ExactValue,
    EquatableArray<IcuNode> Body);

internal sealed record IcuPluralNode(
    string VariableName,
    bool IsOrdinal,
    long Offset,
    EquatableArray<IcuPluralBranch> Branches) : IcuNode;

internal sealed record IcuSelectBranch(
    string Selector,
    EquatableArray<IcuNode> Body);

internal sealed record IcuSelectNode(
    string VariableName,
    EquatableArray<IcuSelectBranch> Branches) : IcuNode;

internal sealed record PlaceholderMetadataModel(
    string Name,
    string? DeclaredType,
    string? DeclaredFormat,
    SourceSpan Span);

internal sealed record ResolvedPlaceholderModel(
    string Name,
    string ParameterName,
    PlaceholderTypeKind TypeKind,
    string CSharpTypeName,
    string? DefaultDotNetFormat);

internal sealed record ResolvedLocaleMessageBody(
    int LocaleIndex,
    string RawText,
    EquatableArray<IcuNode> Ast);

internal sealed record ResolvedMessageEntry(
    int MessageId,
    string RawKey,
    string MemberName,
    string? Description,
    string TemplateRawText,
    string TemplateFilePath,
    SourceSpan TemplateKeySpan,
    EquatableArray<ResolvedPlaceholderModel> Parameters,
    EquatableArray<ResolvedLocaleMessageBody> LocaleBodies);

internal sealed record ResolvedLocalizationCatalog(
    string Namespace,
    string ClassName,
    string HintName,
    string TemplateLocale,
    string TemplateFilePath,
    EquatableArray<string> SupportedLocales,
    EquatableArray<ResolvedMessageEntry> Messages)
{
    public string FullTypeName => string.IsNullOrEmpty(Namespace) ? ClassName : Namespace + "." + ClassName;
}

internal sealed record LocalizationParseResult(
    EquatableArray<ResolvedLocalizationCatalog> Catalogs,
    EquatableArray<LocalizationDiagnosticInfo> Diagnostics)
{
    public static readonly LocalizationParseResult Empty = new(
        EquatableArray<ResolvedLocalizationCatalog>.Empty,
        EquatableArray<LocalizationDiagnosticInfo>.Empty);

    public EquatableArray<string> GetCatalogFullTypeNames()
    {
        if (Catalogs.IsEmpty)
        {
            return EquatableArray<string>.Empty;
        }

        var list = new List<string>(Catalogs.Length);
        for (int i = 0; i < Catalogs.Length; i++)
        {
            list.Add(Catalogs[i].FullTypeName);
        }

        list.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(list);
    }
}
