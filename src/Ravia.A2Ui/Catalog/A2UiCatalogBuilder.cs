namespace Ravia.A2Ui;

/// <summary>Metadata stored per catalog registered in an <see cref="A2UiCatalogRegistry"/>.</summary>
public readonly record struct A2UiCatalogDescriptor(string CatalogId, string? Title, string? Description);

/// <summary>
/// Fluent, reflection-free builder constructing an immutable <see cref="A2UiCatalogRegistry"/>
/// combining the A2UI v1.0 Basic Catalog, source-generated custom catalogs, explicit
/// <see cref="IA2UiComponentBinder"/>s, and custom <see cref="IA2UiFunction"/>s.
/// </summary>
public sealed class A2UiCatalogBuilder
{
    private readonly Dictionary<string, Dictionary<string, IA2UiComponentBinder>> _bindersByCatalog = new(StringComparer.Ordinal);
    private readonly Dictionary<string, A2UiCatalogDescriptor> _catalogs = new(StringComparer.Ordinal);
    private readonly A2UiFunctionRegistry _functions = new();

    /// <summary>Registers all 18 A2UI v1.0 Basic Catalog components and all 14 Basic Catalog functions.</summary>
    public A2UiCatalogBuilder AddBasicCatalog()
    {
        _catalogs[A2UiConstants.BasicCatalogId] = new A2UiCatalogDescriptor(
            A2UiConstants.BasicCatalogId,
            "A2UI v1.0 Basic Catalog",
            "Standard 18-component A2UI v1.0 Basic Catalog for Ravia UI.");

        A2UiBasicCatalogBinders.RegisterAll(this);
        _functions.RegisterBasicCatalogFunctions();
        return this;
    }

    /// <summary>Registers an explicit reflection-free <see cref="IA2UiComponentBinder"/>.</summary>
    public A2UiCatalogBuilder AddComponent(IA2UiComponentBinder binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        if (!_catalogs.ContainsKey(binder.CatalogId))
        {
            _catalogs[binder.CatalogId] = new A2UiCatalogDescriptor(binder.CatalogId, null, null);
        }

        if (!_bindersByCatalog.TryGetValue(binder.CatalogId, out Dictionary<string, IA2UiComponentBinder>? catalogMap))
        {
            catalogMap = new Dictionary<string, IA2UiComponentBinder>(StringComparer.Ordinal);
            _bindersByCatalog[binder.CatalogId] = catalogMap;
        }

        catalogMap[binder.ComponentType] = binder;
        return this;
    }

    /// <summary>Registers all binders emitted by a source-generated <see cref="IA2UiGeneratedCatalog"/>.</summary>
    public A2UiCatalogBuilder AddCatalog(IA2UiGeneratedCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalogs[catalog.CatalogId] = new A2UiCatalogDescriptor(catalog.CatalogId, catalog.Title, catalog.Description);
        catalog.Register(this);
        return this;
    }

    /// <summary>Registers a custom reflection-free <see cref="IA2UiFunction"/>.</summary>
    public A2UiCatalogBuilder AddFunction(IA2UiFunction function)
    {
        ArgumentNullException.ThrowIfNull(function);
        if (!_catalogs.ContainsKey(function.Metadata.CatalogId))
        {
            _catalogs[function.Metadata.CatalogId] = new A2UiCatalogDescriptor(function.Metadata.CatalogId, null, null);
        }

        _functions.Register(function);
        return this;
    }

    /// <summary>Builds an immutable <see cref="A2UiCatalogRegistry"/>.</summary>
    public A2UiCatalogRegistry Build()
    {
        var snapshot = new Dictionary<string, Dictionary<string, IA2UiComponentBinder>>(_bindersByCatalog.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, Dictionary<string, IA2UiComponentBinder>> kv in _bindersByCatalog)
        {
            snapshot[kv.Key] = new Dictionary<string, IA2UiComponentBinder>(kv.Value, StringComparer.Ordinal);
        }

        return new A2UiCatalogRegistry(
            snapshot,
            new Dictionary<string, A2UiCatalogDescriptor>(_catalogs, StringComparer.Ordinal),
            _functions);
    }
}

/// <summary>
/// Immutable, NativeAOT-safe registry resolving A2UI v1.0 component binders and functions across multiple catalogs
/// (supporting mixed <c>@catalogId</c> components on a single surface).
/// </summary>
public sealed class A2UiCatalogRegistry
{
    private readonly Dictionary<string, Dictionary<string, IA2UiComponentBinder>> _bindersByCatalog;
    private readonly Dictionary<string, A2UiCatalogDescriptor> _catalogs;

    /// <summary>Shared default registry containing the complete A2UI v1.0 Basic Catalog (18 components + 14 functions).</summary>
    public static A2UiCatalogRegistry BasicDefault { get; } = new A2UiCatalogBuilder().AddBasicCatalog().Build();

    internal A2UiCatalogRegistry(
        Dictionary<string, Dictionary<string, IA2UiComponentBinder>> bindersByCatalog,
        Dictionary<string, A2UiCatalogDescriptor> catalogs,
        A2UiFunctionRegistry functions)
    {
        _bindersByCatalog = bindersByCatalog;
        _catalogs = catalogs;
        Functions = functions;
    }

    /// <summary>Registered function registry with caller/activation security enforcement.</summary>
    public A2UiFunctionRegistry Functions { get; }

    /// <summary>Returns all registered catalog descriptors.</summary>
    public IEnumerable<A2UiCatalogDescriptor> Catalogs => _catalogs.Values;

    /// <summary>Attempts to resolve a catalog descriptor by <paramref name="catalogId"/>.</summary>
    public bool TryGetCatalogDescriptor(string catalogId, out A2UiCatalogDescriptor descriptor) =>
        _catalogs.TryGetValue(catalogId, out descriptor);

    /// <summary>Attempts to resolve a component binder by exact <c>(catalogId, componentType)</c>.</summary>
    public bool TryResolveComponent(string catalogId, string componentType, out IA2UiComponentBinder? binder)
    {
        if (_bindersByCatalog.TryGetValue(catalogId, out Dictionary<string, IA2UiComponentBinder>? catalogMap) &&
            catalogMap.TryGetValue(componentType, out IA2UiComponentBinder? found))
        {
            binder = found;
            return true;
        }

        binder = null;
        return false;
    }

    /// <summary>Enumerates all registered binders belonging to <paramref name="catalogId"/> in deterministic order.</summary>
    public IReadOnlyList<IA2UiComponentBinder> GetComponentsForCatalog(string catalogId)
    {
        var list = new List<IA2UiComponentBinder>();
        if (_bindersByCatalog.TryGetValue(catalogId, out Dictionary<string, IA2UiComponentBinder>? catalogMap))
        {
            foreach (IA2UiComponentBinder binder in catalogMap.Values)
            {
                list.Add(binder);
            }
        }

        list.Sort(static (a, b) => string.CompareOrdinal(a.ComponentType, b.ComponentType));
        return list;
    }
}
