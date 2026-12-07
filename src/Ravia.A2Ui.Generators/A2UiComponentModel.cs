using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Ravia.A2Ui.Generators;

internal enum A2UiPropValueKind
{
    String,
    NullableString,
    Bool,
    NullableBool,
    Int32,
    NullableInt32,
    Int64,
    NullableInt64,
    Single,
    NullableSingle,
    Double,
    NullableDouble,
    Enum,
    NullableEnum,
    StringList,
    DynamicValue,
    Action,
}

internal sealed class A2UiDiagnosticRecord : IEquatable<A2UiDiagnosticRecord>
{
    public A2UiDiagnosticRecord(DiagnosticDescriptor descriptor, Location? location, ImmutableArray<string> args)
    {
        Descriptor = descriptor;
        Args = args;
        if (location is not null && location.IsInSource)
        {
            FileLinePositionSpan lineSpan = location.GetLineSpan();
            FilePath = lineSpan.Path;
            SourceSpan = location.SourceSpan;
            LineSpan = lineSpan.Span;
            HasLocation = true;
        }
    }

    public DiagnosticDescriptor Descriptor { get; }
    public string? FilePath { get; }
    public TextSpan SourceSpan { get; }
    public LinePositionSpan LineSpan { get; }
    public bool HasLocation { get; }
    public ImmutableArray<string> Args { get; }

    public Diagnostic ToDiagnostic()
    {
        object[] objArgs = new object[Args.Length];
        for (int i = 0; i < Args.Length; i++)
        {
            objArgs[i] = Args[i];
        }

        Location loc = HasLocation && FilePath is not null
            ? Location.Create(FilePath, SourceSpan, LineSpan)
            : Location.None;
        return Diagnostic.Create(Descriptor, loc, objArgs);
    }

    public bool Equals(A2UiDiagnosticRecord? other)
    {
        if (other is null) return false;
        if (!string.Equals(Descriptor.Id, other.Descriptor.Id, StringComparison.Ordinal)) return false;
        if (HasLocation != other.HasLocation ||
            !string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) ||
            SourceSpan != other.SourceSpan)
        {
            return false;
        }

        if (Args.Length != other.Args.Length) return false;
        for (int i = 0; i < Args.Length; i++)
        {
            if (!string.Equals(Args[i], other.Args[i], StringComparison.Ordinal)) return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is A2UiDiagnosticRecord o && Equals(o);

    public override int GetHashCode() => Descriptor.Id.GetHashCode();
}

internal sealed class A2UiPropModel : IEquatable<A2UiPropModel>
{
    public A2UiPropModel(
        string csharpName,
        string wireName,
        string typeFullName,
        string nonNullableTypeFullName,
        A2UiPropValueKind valueKind,
        bool required,
        bool twoWay,
        string? description,
        ImmutableArray<string> enumNames)
    {
        CSharpName = csharpName;
        WireName = wireName;
        TypeFullName = typeFullName;
        NonNullableTypeFullName = nonNullableTypeFullName;
        ValueKind = valueKind;
        Required = required;
        TwoWay = twoWay;
        Description = description;
        EnumNames = enumNames;
    }

    public string CSharpName { get; }
    public string WireName { get; }
    public string TypeFullName { get; }
    public string NonNullableTypeFullName { get; }
    public A2UiPropValueKind ValueKind { get; }
    public bool Required { get; }
    public bool TwoWay { get; }
    public string? Description { get; }
    public ImmutableArray<string> EnumNames { get; }

    public bool Equals(A2UiPropModel? other)
    {
        if (other is null) return false;
        if (!string.Equals(CSharpName, other.CSharpName, StringComparison.Ordinal) ||
            !string.Equals(WireName, other.WireName, StringComparison.Ordinal) ||
            !string.Equals(TypeFullName, other.TypeFullName, StringComparison.Ordinal) ||
            ValueKind != other.ValueKind ||
            Required != other.Required ||
            TwoWay != other.TwoWay ||
            !string.Equals(Description, other.Description, StringComparison.Ordinal) ||
            EnumNames.Length != other.EnumNames.Length)
        {
            return false;
        }

        for (int i = 0; i < EnumNames.Length; i++)
        {
            if (!string.Equals(EnumNames[i], other.EnumNames[i], StringComparison.Ordinal)) return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is A2UiPropModel o && Equals(o);
    public override int GetHashCode() => CSharpName.GetHashCode() ^ WireName.GetHashCode();
}

internal sealed class A2UiComponentModel : IEquatable<A2UiComponentModel>
{
    public A2UiComponentModel(
        string namespaceName,
        string typeName,
        string fullTypeName,
        string catalogId,
        string componentType,
        string? description,
        bool isPublic,
        ImmutableArray<A2UiPropModel> props,
        ImmutableArray<A2UiDiagnosticRecord> diagnostics)
    {
        NamespaceName = namespaceName;
        TypeName = typeName;
        FullTypeName = fullTypeName;
        CatalogId = catalogId;
        ComponentType = componentType;
        Description = description;
        IsPublic = isPublic;
        Props = props;
        Diagnostics = diagnostics;
    }

    public string NamespaceName { get; }
    public string TypeName { get; }
    public string FullTypeName { get; }
    public string CatalogId { get; }
    public string ComponentType { get; }
    public string? Description { get; }
    public bool IsPublic { get; }
    public ImmutableArray<A2UiPropModel> Props { get; }
    public ImmutableArray<A2UiDiagnosticRecord> Diagnostics { get; }

    public string BinderTypeName => TypeName + "A2UiBinder";

    public string BinderFullTypeName =>
        string.IsNullOrEmpty(NamespaceName)
            ? "global::" + BinderTypeName
            : "global::" + NamespaceName + "." + BinderTypeName;

    public bool HasErrors => !Diagnostics.IsEmpty;

    public bool Equals(A2UiComponentModel? other)
    {
        if (other is null) return false;
        if (!string.Equals(NamespaceName, other.NamespaceName, StringComparison.Ordinal) ||
            !string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) ||
            !string.Equals(CatalogId, other.CatalogId, StringComparison.Ordinal) ||
            !string.Equals(ComponentType, other.ComponentType, StringComparison.Ordinal) ||
            !string.Equals(Description, other.Description, StringComparison.Ordinal) ||
            IsPublic != other.IsPublic ||
            Props.Length != other.Props.Length ||
            Diagnostics.Length != other.Diagnostics.Length)
        {
            return false;
        }

        for (int i = 0; i < Props.Length; i++)
        {
            if (!Props[i].Equals(other.Props[i])) return false;
        }

        for (int i = 0; i < Diagnostics.Length; i++)
        {
            if (!Diagnostics[i].Equals(other.Diagnostics[i])) return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is A2UiComponentModel o && Equals(o);
    public override int GetHashCode() => FullTypeName.GetHashCode() ^ ComponentType.GetHashCode();
}

internal sealed class A2UiCatalogDeclModel : IEquatable<A2UiCatalogDeclModel>
{
    public A2UiCatalogDeclModel(
        string namespaceName,
        string typeName,
        string catalogId,
        string? title,
        string? description,
        bool isPublic,
        ImmutableArray<A2UiDiagnosticRecord> diagnostics)
    {
        NamespaceName = namespaceName;
        TypeName = typeName;
        CatalogId = catalogId;
        Title = title;
        Description = description;
        IsPublic = isPublic;
        Diagnostics = diagnostics;
    }

    public string NamespaceName { get; }
    public string TypeName { get; }
    public string CatalogId { get; }
    public string? Title { get; }
    public string? Description { get; }
    public bool IsPublic { get; }
    public ImmutableArray<A2UiDiagnosticRecord> Diagnostics { get; }
    public bool HasErrors => !Diagnostics.IsEmpty;

    public bool Equals(A2UiCatalogDeclModel? other)
    {
        if (other is null) return false;
        if (!string.Equals(NamespaceName, other.NamespaceName, StringComparison.Ordinal) ||
            !string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) ||
            !string.Equals(CatalogId, other.CatalogId, StringComparison.Ordinal) ||
            !string.Equals(Title, other.Title, StringComparison.Ordinal) ||
            !string.Equals(Description, other.Description, StringComparison.Ordinal) ||
            IsPublic != other.IsPublic ||
            Diagnostics.Length != other.Diagnostics.Length)
        {
            return false;
        }

        for (int i = 0; i < Diagnostics.Length; i++)
        {
            if (!Diagnostics[i].Equals(other.Diagnostics[i])) return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is A2UiCatalogDeclModel o && Equals(o);
    public override int GetHashCode() => TypeName.GetHashCode() ^ CatalogId.GetHashCode();
}
