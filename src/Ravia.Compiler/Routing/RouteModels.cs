using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Routing;

internal enum RouteParamValueKind : byte
{
    Unsupported = 0,
    String = 1,
    Bool = 2,
    Enum = 3,
    SpanParsable = 4,
}

internal enum RouteParamFormatKind : byte
{
    UriEscapedString = 0,
    LowercaseBool = 1,
    GuidD = 2,
    Iso8601O = 3,
    InvariantInteger = 4,
    InvariantEscaped = 5,
    EnumEscaped = 6,
    FormattableEscaped = 7,
    ToStringEscaped = 8,
}

internal enum RouteDiagnosticAnchorKind : byte
{
    ExplicitSpan = 0,
    PageDirective = 1,
    AttributeDirective = 2,
    CodeProperty = 3,
    Component = 4,
}

/// <summary>
/// Strictly span- and offset-free projection of a <c>@page</c> component used as the incremental
/// input to <c>RaviaRouteEmit</c>. Editing markup above <c>@code</c> produces an equal value,
/// allowing Roslyn to skip route re-emission (<c>Cached</c>/<c>Unchanged</c>).
/// </summary>
internal readonly struct PageComponentInput : IEquatable<PageComponentInput>
{
    public readonly string FilePath;
    public readonly string Namespace;
    public readonly string ComponentName;
    public readonly EquatableArray<string> Usings;
    public readonly EquatableArray<string> PageTemplates;
    public readonly EquatableArray<string> AttributeLists;
    public readonly EquatableArray<string> TrimmedCodeBlocks;
    public readonly EquatableArray<string> TypeParamNames;
    public readonly string? InheritsTypeName;

    public PageComponentInput(
        string filePath,
        string @namespace,
        string componentName,
        EquatableArray<string> usings,
        EquatableArray<string> pageTemplates,
        EquatableArray<string> attributeLists,
        EquatableArray<string> trimmedCodeBlocks,
        EquatableArray<string> typeParamNames,
        string? inheritsTypeName)
    {
        FilePath = filePath;
        Namespace = @namespace;
        ComponentName = componentName;
        Usings = usings;
        PageTemplates = pageTemplates;
        AttributeLists = attributeLists;
        TrimmedCodeBlocks = trimmedCodeBlocks;
        TypeParamNames = typeParamNames;
        InheritsTypeName = inheritsTypeName;
    }

    public static PageComponentInput FromDocument(RazorDocumentModel doc)
    {
        var pages = new List<string>(doc.Pages.Length);
        for (int i = 0; i < doc.Pages.Length; i++)
        {
            pages.Add(doc.Pages[i].RawTemplate);
        }

        var attrs = new List<string>(doc.Attributes.Length);
        for (int i = 0; i < doc.Attributes.Length; i++)
        {
            attrs.Add(doc.Attributes[i].AttributeList.Trim());
        }

        var code = new List<string>(doc.CodeBlocks.Length);
        for (int i = 0; i < doc.CodeBlocks.Length; i++)
        {
            string trimmed = doc.CodeBlocks[i].Code.Trim();
            if (trimmed.Length > 0)
            {
                code.Add(trimmed);
            }
        }

        var typeParams = new List<string>(doc.TypeParams.Length);
        for (int i = 0; i < doc.TypeParams.Length; i++)
        {
            typeParams.Add(doc.TypeParams[i].Name);
        }

        return new PageComponentInput(
            doc.FilePath,
            doc.Namespace,
            doc.ComponentName,
            doc.Usings,
            EquatableArray<string>.FromList(pages),
            EquatableArray<string>.FromList(attrs),
            EquatableArray<string>.FromList(code),
            EquatableArray<string>.FromList(typeParams),
            doc.Inherits?.BaseTypeName);
    }

    public bool Equals(PageComponentInput other) =>
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        string.Equals(Namespace, other.Namespace, StringComparison.Ordinal) &&
        string.Equals(ComponentName, other.ComponentName, StringComparison.Ordinal) &&
        Usings.Equals(other.Usings) &&
        PageTemplates.Equals(other.PageTemplates) &&
        AttributeLists.Equals(other.AttributeLists) &&
        TrimmedCodeBlocks.Equals(other.TrimmedCodeBlocks) &&
        TypeParamNames.Equals(other.TypeParamNames) &&
        string.Equals(InheritsTypeName, other.InheritsTypeName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PageComponentInput other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Namespace);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(ComponentName);
            h = (h * 397) ^ Usings.GetHashCode();
            h = (h * 397) ^ PageTemplates.GetHashCode();
            h = (h * 397) ^ AttributeLists.GetHashCode();
            h = (h * 397) ^ TrimmedCodeBlocks.GetHashCode();
            h = (h * 397) ^ TypeParamNames.GetHashCode();
            h = (h * 397) ^ (InheritsTypeName is null ? 0 : StringComparer.Ordinal.GetHashCode(InheritsTypeName));
            return h;
        }
    }
}

internal readonly struct BoundRouteParam : IEquatable<BoundRouteParam>
{
    public readonly string PlaceholderName;
    public readonly string PropertyName;
    public readonly string BuilderParamName;
    public readonly string UnderlyingTypeName;
    public readonly bool IsNullableValueType;
    public readonly bool IsFlagsEnum;
    public readonly bool IsPublicType;
    public readonly RouteParamValueKind ValueKind;
    public readonly RouteParamFormatKind FormatKind;

    public BoundRouteParam(
        string placeholderName,
        string propertyName,
        string builderParamName,
        string underlyingTypeName,
        bool isNullableValueType,
        bool isFlagsEnum,
        bool isPublicType,
        RouteParamValueKind valueKind,
        RouteParamFormatKind formatKind)
    {
        PlaceholderName = placeholderName;
        PropertyName = propertyName;
        BuilderParamName = builderParamName;
        UnderlyingTypeName = underlyingTypeName;
        IsNullableValueType = isNullableValueType;
        IsFlagsEnum = isFlagsEnum;
        IsPublicType = isPublicType;
        ValueKind = valueKind;
        FormatKind = formatKind;
    }

    public bool Equals(BoundRouteParam other) =>
        string.Equals(PlaceholderName, other.PlaceholderName, StringComparison.Ordinal) &&
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(BuilderParamName, other.BuilderParamName, StringComparison.Ordinal) &&
        string.Equals(UnderlyingTypeName, other.UnderlyingTypeName, StringComparison.Ordinal) &&
        IsNullableValueType == other.IsNullableValueType &&
        IsFlagsEnum == other.IsFlagsEnum &&
        IsPublicType == other.IsPublicType &&
        ValueKind == other.ValueKind &&
        FormatKind == other.FormatKind;

    public override bool Equals(object? obj) => obj is BoundRouteParam other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(PlaceholderName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(BuilderParamName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(UnderlyingTypeName);
            h = (h * 397) ^ (IsNullableValueType ? 1 : 0);
            h = (h * 397) ^ (IsFlagsEnum ? 1 : 0);
            h = (h * 397) ^ (IsPublicType ? 1 : 0);
            h = (h * 397) ^ (int)ValueKind;
            h = (h * 397) ^ (int)FormatKind;
            return h;
        }
    }
}

internal readonly struct BoundQueryParam : IEquatable<BoundQueryParam>
{
    public readonly string QueryKey;
    public readonly string PropertyName;
    public readonly string BuilderParamName;
    public readonly string UnderlyingTypeName;
    public readonly bool IsValueType;
    public readonly bool IsNullableValueType;
    public readonly bool IsFlagsEnum;
    public readonly bool IsPublicType;
    public readonly RouteParamValueKind ValueKind;
    public readonly RouteParamFormatKind FormatKind;

    public BoundQueryParam(
        string queryKey,
        string propertyName,
        string builderParamName,
        string underlyingTypeName,
        bool isValueType,
        bool isNullableValueType,
        bool isFlagsEnum,
        bool isPublicType,
        RouteParamValueKind valueKind,
        RouteParamFormatKind formatKind)
    {
        QueryKey = queryKey;
        PropertyName = propertyName;
        BuilderParamName = builderParamName;
        UnderlyingTypeName = underlyingTypeName;
        IsValueType = isValueType;
        IsNullableValueType = isNullableValueType;
        IsFlagsEnum = isFlagsEnum;
        IsPublicType = isPublicType;
        ValueKind = valueKind;
        FormatKind = formatKind;
    }

    public bool Equals(BoundQueryParam other) =>
        string.Equals(QueryKey, other.QueryKey, StringComparison.Ordinal) &&
        string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal) &&
        string.Equals(BuilderParamName, other.BuilderParamName, StringComparison.Ordinal) &&
        string.Equals(UnderlyingTypeName, other.UnderlyingTypeName, StringComparison.Ordinal) &&
        IsValueType == other.IsValueType &&
        IsNullableValueType == other.IsNullableValueType &&
        IsFlagsEnum == other.IsFlagsEnum &&
        IsPublicType == other.IsPublicType &&
        ValueKind == other.ValueKind &&
        FormatKind == other.FormatKind;

    public override bool Equals(object? obj) => obj is BoundQueryParam other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(QueryKey);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(PropertyName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(BuilderParamName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(UnderlyingTypeName);
            h = (h * 397) ^ (IsValueType ? 1 : 0);
            h = (h * 397) ^ (IsNullableValueType ? 1 : 0);
            h = (h * 397) ^ (IsFlagsEnum ? 1 : 0);
            h = (h * 397) ^ (IsPublicType ? 1 : 0);
            h = (h * 397) ^ (int)ValueKind;
            h = (h * 397) ^ (int)FormatKind;
            return h;
        }
    }
}

internal readonly struct RouteSegmentEmitModel : IEquatable<RouteSegmentEmitModel>
{
    public readonly string Text;
    public readonly bool IsParam;
    public readonly int BoundParamIndex;

    public RouteSegmentEmitModel(string text, bool isParam, int boundParamIndex)
    {
        Text = text;
        IsParam = isParam;
        BoundParamIndex = boundParamIndex;
    }

    public bool Equals(RouteSegmentEmitModel other) =>
        string.Equals(Text, other.Text, StringComparison.Ordinal) &&
        IsParam == other.IsParam &&
        BoundParamIndex == other.BoundParamIndex;

    public override bool Equals(object? obj) => obj is RouteSegmentEmitModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Text);
            h = (h * 397) ^ (IsParam ? 1 : 0);
            h = (h * 397) ^ BoundParamIndex;
            return h;
        }
    }
}

internal readonly struct ResolvedPageRoute : IEquatable<ResolvedPageRoute>
{
    public readonly string RouteId;
    public readonly string FilePath;
    public readonly string ComponentFullTypeName;
    public readonly string ComponentGlobalTypeName;
    public readonly string ComponentName;
    public readonly string BuilderMethodName;
    public readonly bool IsComponentPublic;
    public readonly bool IsBuilderPublic;
    public readonly string RawTemplate;
    public readonly string CanonicalMetadataTemplate;
    public readonly string NormalizedRegistryPattern;
    public readonly string StructuralKey;
    public readonly string? NormalizedParentPath;
    public readonly string? BranchId;
    public readonly ConstructorDiDescriptor Constructor;
    public readonly EquatableArray<RouteSegmentEmitModel> Segments;
    public readonly EquatableArray<BoundRouteParam> PathParams;
    public readonly EquatableArray<BoundQueryParam> QueryParams;

    public ResolvedPageRoute(
        string routeId,
        string filePath,
        string componentFullTypeName,
        string componentGlobalTypeName,
        string componentName,
        string builderMethodName,
        bool isComponentPublic,
        bool isBuilderPublic,
        string rawTemplate,
        string canonicalMetadataTemplate,
        string normalizedRegistryPattern,
        string structuralKey,
        string? normalizedParentPath,
        string? branchId,
        ConstructorDiDescriptor constructor,
        EquatableArray<RouteSegmentEmitModel> segments,
        EquatableArray<BoundRouteParam> pathParams,
        EquatableArray<BoundQueryParam> queryParams)
    {
        RouteId = routeId;
        FilePath = filePath;
        ComponentFullTypeName = componentFullTypeName;
        ComponentGlobalTypeName = componentGlobalTypeName;
        ComponentName = componentName;
        BuilderMethodName = builderMethodName;
        IsComponentPublic = isComponentPublic;
        IsBuilderPublic = isBuilderPublic;
        RawTemplate = rawTemplate;
        CanonicalMetadataTemplate = canonicalMetadataTemplate;
        NormalizedRegistryPattern = normalizedRegistryPattern;
        StructuralKey = structuralKey;
        NormalizedParentPath = normalizedParentPath;
        BranchId = branchId;
        Constructor = constructor;
        Segments = segments;
        PathParams = pathParams;
        QueryParams = queryParams;
    }

    public bool Equals(ResolvedPageRoute other) =>
        string.Equals(RouteId, other.RouteId, StringComparison.Ordinal) &&
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        string.Equals(ComponentFullTypeName, other.ComponentFullTypeName, StringComparison.Ordinal) &&
        string.Equals(ComponentGlobalTypeName, other.ComponentGlobalTypeName, StringComparison.Ordinal) &&
        string.Equals(ComponentName, other.ComponentName, StringComparison.Ordinal) &&
        string.Equals(BuilderMethodName, other.BuilderMethodName, StringComparison.Ordinal) &&
        IsComponentPublic == other.IsComponentPublic &&
        IsBuilderPublic == other.IsBuilderPublic &&
        string.Equals(RawTemplate, other.RawTemplate, StringComparison.Ordinal) &&
        string.Equals(CanonicalMetadataTemplate, other.CanonicalMetadataTemplate, StringComparison.Ordinal) &&
        string.Equals(NormalizedRegistryPattern, other.NormalizedRegistryPattern, StringComparison.Ordinal) &&
        string.Equals(StructuralKey, other.StructuralKey, StringComparison.Ordinal) &&
        string.Equals(NormalizedParentPath, other.NormalizedParentPath, StringComparison.Ordinal) &&
        string.Equals(BranchId, other.BranchId, StringComparison.Ordinal) &&
        Constructor.Equals(other.Constructor) &&
        Segments.Equals(other.Segments) &&
        PathParams.Equals(other.PathParams) &&
        QueryParams.Equals(other.QueryParams);

    public override bool Equals(object? obj) => obj is ResolvedPageRoute other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(RouteId);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(ComponentGlobalTypeName);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(BuilderMethodName);
            h = (h * 397) ^ (IsComponentPublic ? 1 : 0);
            h = (h * 397) ^ (IsBuilderPublic ? 1 : 0);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(CanonicalMetadataTemplate);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedRegistryPattern);
            h = (h * 397) ^ (NormalizedParentPath is null ? 0 : StringComparer.Ordinal.GetHashCode(NormalizedParentPath));
            h = (h * 397) ^ (BranchId is null ? 0 : StringComparer.Ordinal.GetHashCode(BranchId));
            h = (h * 397) ^ Constructor.GetHashCode();
            h = (h * 397) ^ Segments.GetHashCode();
            h = (h * 397) ^ PathParams.GetHashCode();
            h = (h * 397) ^ QueryParams.GetHashCode();
            return h;
        }
    }
}

internal readonly struct RouteDiagnosticModel : IEquatable<RouteDiagnosticModel>
{
    public readonly string DiagnosticId;
    public readonly string FilePath;
    public readonly RouteDiagnosticAnchorKind AnchorKind;
    public readonly int AnchorIndex;
    public readonly string? AnchorText;
    public readonly SourceSpan ExplicitSpan;
    public readonly string Subject;
    public readonly string Message;

    public RouteDiagnosticModel(
        string diagnosticId,
        string filePath,
        RouteDiagnosticAnchorKind anchorKind,
        int anchorIndex,
        string? anchorText,
        SourceSpan explicitSpan,
        string subject,
        string message)
    {
        DiagnosticId = diagnosticId;
        FilePath = filePath;
        AnchorKind = anchorKind;
        AnchorIndex = anchorIndex;
        AnchorText = anchorText;
        ExplicitSpan = explicitSpan;
        Subject = subject;
        Message = message;
    }

    public bool Equals(RouteDiagnosticModel other) =>
        string.Equals(DiagnosticId, other.DiagnosticId, StringComparison.Ordinal) &&
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        AnchorKind == other.AnchorKind &&
        AnchorIndex == other.AnchorIndex &&
        string.Equals(AnchorText, other.AnchorText, StringComparison.Ordinal) &&
        ExplicitSpan.Equals(other.ExplicitSpan) &&
        string.Equals(Subject, other.Subject, StringComparison.Ordinal) &&
        string.Equals(Message, other.Message, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RouteDiagnosticModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(DiagnosticId);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ (int)AnchorKind;
            h = (h * 397) ^ AnchorIndex;
            h = (h * 397) ^ (AnchorText is null ? 0 : StringComparer.Ordinal.GetHashCode(AnchorText));
            h = (h * 397) ^ ExplicitSpan.GetHashCode();
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Subject);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Message);
            return h;
        }
    }
}

internal readonly struct RouteCompilationModel : IEquatable<RouteCompilationModel>
{
    public static readonly RouteCompilationModel Empty = new(
        routesNamespace: string.Empty,
        isModulePublic: false,
        isRoutesClassPublic: false,
        routes: EquatableArray<ResolvedPageRoute>.Empty,
        referencedRouteModules: EquatableArray<string>.Empty,
        diagnostics: EquatableArray<RouteDiagnosticModel>.Empty);

    public readonly string RoutesNamespace;
    public readonly bool IsModulePublic;
    public readonly bool IsRoutesClassPublic;
    public readonly EquatableArray<ResolvedPageRoute> Routes;
    public readonly EquatableArray<string> ReferencedRouteModules;
    public readonly EquatableArray<RouteDiagnosticModel> Diagnostics;

    public RouteCompilationModel(
        string routesNamespace,
        bool isModulePublic,
        bool isRoutesClassPublic,
        EquatableArray<ResolvedPageRoute> routes,
        EquatableArray<string> referencedRouteModules,
        EquatableArray<RouteDiagnosticModel> diagnostics)
    {
        RoutesNamespace = routesNamespace;
        IsModulePublic = isModulePublic;
        IsRoutesClassPublic = isRoutesClassPublic;
        Routes = routes;
        ReferencedRouteModules = referencedRouteModules;
        Diagnostics = diagnostics;
    }

    public bool ShouldEmit => !Routes.IsEmpty || !ReferencedRouteModules.IsEmpty;

    public bool Equals(RouteCompilationModel other) =>
        string.Equals(RoutesNamespace, other.RoutesNamespace, StringComparison.Ordinal) &&
        IsModulePublic == other.IsModulePublic &&
        IsRoutesClassPublic == other.IsRoutesClassPublic &&
        Routes.Equals(other.Routes) &&
        ReferencedRouteModules.Equals(other.ReferencedRouteModules) &&
        Diagnostics.Equals(other.Diagnostics);

    public override bool Equals(object? obj) => obj is RouteCompilationModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(RoutesNamespace);
            h = (h * 397) ^ (IsModulePublic ? 1 : 0);
            h = (h * 397) ^ (IsRoutesClassPublic ? 1 : 0);
            h = (h * 397) ^ Routes.GetHashCode();
            h = (h * 397) ^ ReferencedRouteModules.GetHashCode();
            h = (h * 397) ^ Diagnostics.GetHashCode();
            return h;
        }
    }
}
