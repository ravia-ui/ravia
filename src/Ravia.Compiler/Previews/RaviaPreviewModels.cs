using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Previews;

internal readonly struct PreviewSpecModel : IEquatable<PreviewSpecModel>
{
    public readonly string Name;
    public readonly string? Group;
    public readonly string SourceTypeName;
    public readonly string GlobalTypeName;
    public readonly string? MethodName;
    public readonly EquatableArray<string> Viewports;
    public readonly EquatableArray<string> Themes;

    public PreviewSpecModel(
        string name,
        string? group,
        string sourceTypeName,
        string globalTypeName,
        string? methodName,
        EquatableArray<string> viewports,
        EquatableArray<string> themes)
    {
        Name = name;
        Group = group;
        SourceTypeName = sourceTypeName;
        GlobalTypeName = globalTypeName;
        MethodName = methodName;
        Viewports = viewports;
        Themes = themes;
    }

    public bool Equals(PreviewSpecModel other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(Group, other.Group, StringComparison.Ordinal) &&
        string.Equals(SourceTypeName, other.SourceTypeName, StringComparison.Ordinal) &&
        string.Equals(GlobalTypeName, other.GlobalTypeName, StringComparison.Ordinal) &&
        string.Equals(MethodName, other.MethodName, StringComparison.Ordinal) &&
        Viewports.Equals(other.Viewports) &&
        Themes.Equals(other.Themes);

    public override bool Equals(object? obj) => obj is PreviewSpecModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (Group is null ? 0 : StringComparer.Ordinal.GetHashCode(Group));
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(SourceTypeName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(GlobalTypeName);
            h = (h * 397) ^ (MethodName is null ? 0 : StringComparer.Ordinal.GetHashCode(MethodName));
            h = (h * 397) ^ Viewports.GetHashCode();
            h = (h * 397) ^ Themes.GetHashCode();
            return h;
        }
    }
}

internal readonly struct PreviewDiagnosticModel : IEquatable<PreviewDiagnosticModel>
{
    public readonly string FilePath;
    public readonly SourceSpan Span;
    public readonly string TargetDisplay;
    public readonly string Message;

    public PreviewDiagnosticModel(string filePath, SourceSpan span, string targetDisplay, string message)
    {
        FilePath = filePath;
        Span = span;
        TargetDisplay = targetDisplay;
        Message = message;
    }

    public bool Equals(PreviewDiagnosticModel other) =>
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        Span.Equals(other.Span) &&
        string.Equals(TargetDisplay, other.TargetDisplay, StringComparison.Ordinal) &&
        string.Equals(Message, other.Message, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PreviewDiagnosticModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ Span.GetHashCode();
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(TargetDisplay);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Message);
            return h;
        }
    }
}

internal readonly struct PreviewAttributeArgs : IEquatable<PreviewAttributeArgs>
{
    public readonly string? Name;
    public readonly string? Group;
    public readonly EquatableArray<string> Viewports;
    public readonly EquatableArray<string> Themes;
    public readonly string FilePath;
    public readonly SourceSpan Span;
    public readonly string? ParseError;

    public PreviewAttributeArgs(
        string? name,
        string? group,
        EquatableArray<string> viewports,
        EquatableArray<string> themes,
        string filePath,
        SourceSpan span,
        string? parseError = null)
    {
        Name = name;
        Group = group;
        Viewports = viewports;
        Themes = themes;
        FilePath = filePath;
        Span = span;
        ParseError = parseError;
    }

    public bool Equals(PreviewAttributeArgs other) =>
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        string.Equals(Group, other.Group, StringComparison.Ordinal) &&
        Viewports.Equals(other.Viewports) &&
        Themes.Equals(other.Themes) &&
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        Span.Equals(other.Span) &&
        string.Equals(ParseError, other.ParseError, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PreviewAttributeArgs other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = Name is null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
            h = (h * 397) ^ (Group is null ? 0 : StringComparer.Ordinal.GetHashCode(Group));
            h = (h * 397) ^ Viewports.GetHashCode();
            h = (h * 397) ^ Themes.GetHashCode();
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ Span.GetHashCode();
            h = (h * 397) ^ (ParseError is null ? 0 : StringComparer.Ordinal.GetHashCode(ParseError));
            return h;
        }
    }
}

internal readonly struct CSharpPreviewCandidate : IEquatable<CSharpPreviewCandidate>
{
    public readonly bool IsMethod;
    public readonly string SourceTypeName;
    public readonly string GlobalTypeName;
    public readonly string SimpleTypeName;
    public readonly string? MethodName;
    public readonly bool IsAbstract;
    public readonly bool IsGeneric;
    public readonly bool IsStatic;
    public readonly bool IsAccessible;
    public readonly bool HasExplicitInstanceCtor;
    public readonly bool HasAccessibleParameterlessCtor;
    public readonly bool InheritsRaviaComponent;
    public readonly bool ReturnTypeIsRaviaComponent;
    public readonly int ParameterCount;
    public readonly EquatableArray<PreviewAttributeArgs> Attributes;

    public CSharpPreviewCandidate(
        bool isMethod,
        string sourceTypeName,
        string globalTypeName,
        string simpleTypeName,
        string? methodName,
        bool isAbstract,
        bool isGeneric,
        bool isStatic,
        bool isAccessible,
        bool hasExplicitInstanceCtor,
        bool hasAccessibleParameterlessCtor,
        bool inheritsRaviaComponent,
        bool returnTypeIsRaviaComponent,
        int parameterCount,
        EquatableArray<PreviewAttributeArgs> attributes)
    {
        IsMethod = isMethod;
        SourceTypeName = sourceTypeName;
        GlobalTypeName = globalTypeName;
        SimpleTypeName = simpleTypeName;
        MethodName = methodName;
        IsAbstract = isAbstract;
        IsGeneric = isGeneric;
        IsStatic = isStatic;
        IsAccessible = isAccessible;
        HasExplicitInstanceCtor = hasExplicitInstanceCtor;
        HasAccessibleParameterlessCtor = hasAccessibleParameterlessCtor;
        InheritsRaviaComponent = inheritsRaviaComponent;
        ReturnTypeIsRaviaComponent = returnTypeIsRaviaComponent;
        ParameterCount = parameterCount;
        Attributes = attributes;
    }

    public bool Equals(CSharpPreviewCandidate other) =>
        IsMethod == other.IsMethod &&
        string.Equals(SourceTypeName, other.SourceTypeName, StringComparison.Ordinal) &&
        string.Equals(GlobalTypeName, other.GlobalTypeName, StringComparison.Ordinal) &&
        string.Equals(SimpleTypeName, other.SimpleTypeName, StringComparison.Ordinal) &&
        string.Equals(MethodName, other.MethodName, StringComparison.Ordinal) &&
        IsAbstract == other.IsAbstract &&
        IsGeneric == other.IsGeneric &&
        IsStatic == other.IsStatic &&
        IsAccessible == other.IsAccessible &&
        HasExplicitInstanceCtor == other.HasExplicitInstanceCtor &&
        HasAccessibleParameterlessCtor == other.HasAccessibleParameterlessCtor &&
        InheritsRaviaComponent == other.InheritsRaviaComponent &&
        ReturnTypeIsRaviaComponent == other.ReturnTypeIsRaviaComponent &&
        ParameterCount == other.ParameterCount &&
        Attributes.Equals(other.Attributes);

    public override bool Equals(object? obj) => obj is CSharpPreviewCandidate other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = IsMethod ? 1 : 0;
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(SourceTypeName);
            h = (h * 397) ^ (MethodName is null ? 0 : StringComparer.Ordinal.GetHashCode(MethodName));
            h = (h * 397) ^ Attributes.GetHashCode();
            return h;
        }
    }
}

internal readonly struct PreviewDiscoveryResult : IEquatable<PreviewDiscoveryResult>
{
    public readonly EquatableArray<PreviewSpecModel> Previews;
    public readonly EquatableArray<PreviewDiagnosticModel> Diagnostics;

    public PreviewDiscoveryResult(
        EquatableArray<PreviewSpecModel> previews,
        EquatableArray<PreviewDiagnosticModel> diagnostics)
    {
        Previews = previews;
        Diagnostics = diagnostics;
    }

    public bool Equals(PreviewDiscoveryResult other) =>
        Previews.Equals(other.Previews) && Diagnostics.Equals(other.Diagnostics);

    public override bool Equals(object? obj) => obj is PreviewDiscoveryResult other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            return (Previews.GetHashCode() * 397) ^ Diagnostics.GetHashCode();
        }
    }
}
