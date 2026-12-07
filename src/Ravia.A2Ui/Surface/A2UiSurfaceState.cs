namespace Ravia.A2Ui;

/// <summary>
/// Flat indexed state container for a single active A2UI v1.0 surface:
/// component records, lookup table, reactive <see cref="A2UiDataModel"/>, and monotonic version epochs.
/// </summary>
public sealed class A2UiSurfaceState
{
    private A2UiComponentRecord[] _components = new A2UiComponentRecord[16];
    private int _componentCount;
    private readonly Dictionary<string, int> _idToSlot = new(StringComparer.Ordinal);
    private uint _version = 1u;

    internal A2UiSurfaceState(
        string surfaceId,
        string catalogId,
        bool sendDataModel,
        A2UiCatalogRegistry catalog,
        A2UiLimits limits)
    {
        SurfaceId = surfaceId;
        CatalogId = catalogId;
        SendDataModel = sendDataModel;
        Catalog = catalog;
        Limits = limits;
        DataModel = new A2UiDataModel(limits.MaxDataNodesPerSurface);
    }

    /// <summary>Unique surface identifier.</summary>
    public string SurfaceId { get; }

    /// <summary>Default catalog URI bound to this surface.</summary>
    public string CatalogId { get; }

    /// <summary>When <c>true</c>, attaches <c>metadata.dataModel</c> to outgoing <c>action</c> envelopes.</summary>
    public bool SendDataModel { get; }

    /// <summary>Active catalog registry.</summary>
    public A2UiCatalogRegistry Catalog { get; }

    /// <summary>Configured security and resource limits.</summary>
    public A2UiLimits Limits { get; }

    /// <summary>Reactive RFC 6901 JSON Pointer data model for this surface.</summary>
    public A2UiDataModel DataModel { get; }

    /// <summary>Number of indexed components currently stored in this surface.</summary>
    public int ComponentCount => _componentCount;

    /// <summary>Monotonic revision counter bumped on every component or data-model mutation.</summary>
    public uint Version => _version;

    /// <summary>Returns the component record at flat slot index <paramref name="slotIndex"/>.</summary>
    public A2UiComponentRecord GetComponentBySlot(int slotIndex) => _components[slotIndex];

    /// <summary>Attempts to resolve a component record by its wire <paramref name="id"/> (0 B GC).</summary>
    public bool TryGetComponent(string? id, out A2UiComponentRecord? record)
    {
        if (!string.IsNullOrEmpty(id) && _idToSlot.TryGetValue(id, out int slot))
        {
            record = _components[slot];
            return true;
        }

        record = null;
        return false;
    }

    /// <summary>Attempts to resolve the flat slot index for <paramref name="id"/> (0 B GC).</summary>
    public bool TryGetComponentSlot(string? id, out int slot)
    {
        if (!string.IsNullOrEmpty(id) && _idToSlot.TryGetValue(id, out slot))
        {
            return true;
        }

        slot = -1;
        return false;
    }

    internal bool ContainsComponentId(string id) => _idToSlot.ContainsKey(id);

    internal bool TryUpsertComponent(
        string id,
        string catalogId,
        string componentType,
        A2UiBasicComponentKind basicKind,
        IA2UiComponentBinder? binder,
        IA2UiParsedProps props,
        float? weight,
        A2UiAccessibility accessibility,
        A2UiCheckRule[]? checks,
        out A2UiProtocolError error)
    {
        error = default;
        if (_idToSlot.TryGetValue(id, out int existingSlot))
        {
            uint nextCompVer = _components[existingSlot].Version + 1u;
            _components[existingSlot] = new A2UiComponentRecord(
                existingSlot,
                id,
                catalogId,
                componentType,
                basicKind,
                binder,
                props,
                weight,
                accessibility,
                checks,
                nextCompVer);
            return true;
        }

        if (_componentCount >= Limits.MaxComponentsPerSurface)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Surface '{SurfaceId}' exceeded MaxComponentsPerSurface ({Limits.MaxComponentsPerSurface}).",
                SurfaceId: SurfaceId);
            return false;
        }

        int slot = _componentCount++;
        if (slot >= _components.Length)
        {
            Array.Resize(ref _components, _components.Length * 2);
        }

        _components[slot] = new A2UiComponentRecord(
            slot,
            id,
            catalogId,
            componentType,
            basicKind,
            binder,
            props,
            weight,
            accessibility,
            checks,
            version: 1u);
        _idToSlot[id] = slot;
        return true;
    }

    internal void BumpVersion() => _version++;
}
