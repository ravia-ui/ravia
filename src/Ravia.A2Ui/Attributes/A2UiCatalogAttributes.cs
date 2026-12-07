namespace Ravia.A2Ui;

/// <summary>
/// Marks a <c>static partial class</c> in C# source as a generated A2UI v1.0 catalog aggregator.
/// <c>Ravia.A2Ui.Generators</c> emits <c>public static IA2UiGeneratedCatalog Instance { get; }</c>
/// registering every <see cref="A2UiCatalogComponentAttribute"/> targeting <see cref="CatalogId"/>
/// in the same compilation with zero runtime reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class A2UiCatalogAttribute : Attribute
{
    /// <summary>Creates an <see cref="A2UiCatalogAttribute"/> targeting <paramref name="catalogId"/>.</summary>
    /// <param name="catalogId">Canonical catalog URI or URN (e.g. <c>"urn:ravia:demo"</c>).</param>
    public A2UiCatalogAttribute(string catalogId)
    {
        CatalogId = catalogId;
    }

    /// <summary>Canonical catalog URI or URN.</summary>
    public string CatalogId { get; }

    /// <summary>Optional human-readable title emitted into the JSON Schema catalog manifest.</summary>
    public string? Title { get; set; }

    /// <summary>Optional catalog description emitted into the JSON Schema catalog manifest.</summary>
    public string? Description { get; set; }
}

/// <summary>
/// Marks a non-abstract <see cref="RaviaComponent"/> declared in C# source (<c>.cs</c> or <c>.ravia.cs</c>
/// repeating <c>: RaviaComponent</c>) for compile-time NativeAOT A2UI binder and JSON Schema generation
/// by <c>Ravia.A2Ui.Generators</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class A2UiCatalogComponentAttribute : Attribute
{
    /// <summary>Creates an <see cref="A2UiCatalogComponentAttribute"/>.</summary>
    /// <param name="catalogId">Catalog URI/URN this component belongs to.</param>
    /// <param name="componentType">A2UI wire component type name (e.g. <c>"FlightStatusCard"</c>).</param>
    public A2UiCatalogComponentAttribute(string catalogId, string componentType)
    {
        CatalogId = catalogId;
        ComponentType = componentType;
    }

    /// <summary>Catalog URI/URN this component belongs to.</summary>
    public string CatalogId { get; }

    /// <summary>A2UI wire component type name.</summary>
    public string ComponentType { get; }

    /// <summary>Optional component description emitted into the JSON Schema catalog manifest.</summary>
    public string? Description { get; set; }
}

/// <summary>
/// Configures A2UI v1.0 JSON property binding and JSON Schema metadata on a public <c>[Parameter]</c>
/// property of a component annotated with <see cref="A2UiCatalogComponentAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class A2UiPropAttribute : Attribute
{
    /// <summary>Creates an <see cref="A2UiPropAttribute"/> with optional explicit JSON wire name.</summary>
    /// <param name="name">Optional wire JSON property name (defaults to camelCase of the C# property name).</param>
    public A2UiPropAttribute(string? name = null)
    {
        Name = name;
    }

    /// <summary>Explicit wire JSON property name, or <c>null</c> to use camelCase.</summary>
    public string? Name { get; }

    /// <summary>When <c>true</c>, marks this property as required in the generated JSON Schema.</summary>
    public bool Required { get; set; }

    /// <summary>
    /// When <c>true</c>, binds changes from the matching <c>&lt;Property&gt;Changed</c>
    /// <see cref="RaviaCallback{T}"/> parameter back into the surface data model at the bound <c>@path</c>.
    /// </summary>
    public bool TwoWay { get; set; }

    /// <summary>Optional property description emitted into the generated JSON Schema.</summary>
    public string? Description { get; set; }
}
