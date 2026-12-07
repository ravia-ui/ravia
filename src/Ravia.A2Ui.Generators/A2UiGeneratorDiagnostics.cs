using Microsoft.CodeAnalysis;

namespace Ravia.A2Ui.Generators;

internal static class A2UiGeneratorDiagnostics
{
    public static readonly DiagnosticDescriptor InvalidComponentTarget = new(
        id: "A2UI001",
        title: "Invalid [A2UiCatalogComponent] target",
        messageFormat: "Type '{0}' annotated with [A2UiCatalogComponent] must be a non-abstract, non-generic accessible class inheriting Ravia.RaviaComponent in C# source (repeat ': RaviaComponent' on .ravia.cs code-behind) with a public parameterless constructor",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EmptyCatalogOrComponentIdentifier = new(
        id: "A2UI002",
        title: "Empty A2UI catalog or component identifier",
        messageFormat: "'{0}' requires non-empty catalogId and componentType identifiers",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedPropType = new(
        id: "A2UI003",
        title: "Unsupported [A2UiProp] property type",
        messageFormat: "Property '{0}.{1}' of type '{2}' is not supported by NativeAOT A2UI binder generation",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingTwoWayCallback = new(
        id: "A2UI004",
        title: "Missing matching two-way callback parameter",
        messageFormat: "Property '{0}.{1}' sets TwoWay = true and requires a matching public [Parameter] RaviaCallback<{2}> property named '{1}Changed'",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateComponentRegistration = new(
        id: "A2UI005",
        title: "Duplicate A2UI component registration",
        messageFormat: "Duplicate [A2UiCatalogComponent] registration for catalog '{0}' and component '{1}' on type '{2}'",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicatePropWireName = new(
        id: "A2UI006",
        title: "Duplicate A2UI JSON property name",
        messageFormat: "Component '{0}' declares duplicate A2UI wire property name '{1}'",
        category: "Ravia.A2Ui",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);
}
