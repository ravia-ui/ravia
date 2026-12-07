using System.Text.Json;

namespace Ravia.A2Ui;

/// <summary>
/// Marker interface for ingestion-time parsed component property holders (reference types, never boxed structs per render).
/// </summary>
public interface IA2UiParsedProps
{
}

/// <summary>
/// Empty <see cref="IA2UiParsedProps"/> singleton used by prop-less or unknown components.
/// </summary>
public sealed class A2UiEmptyProps : IA2UiParsedProps
{
    /// <summary>Shared empty props instance.</summary>
    public static A2UiEmptyProps Instance { get; } = new();

    private A2UiEmptyProps()
    {
    }
}

/// <summary>
/// Ingestion-time parsing context passed to <see cref="IA2UiComponentBinder.ParseProps"/>.
/// Provides NativeAOT, zero-reflection <see cref="Utf8JsonReader"/> helpers reused by both
/// Basic Catalog binders and <c>Ravia.A2Ui.Generators</c> source-generated custom binders.
/// </summary>
public readonly struct A2UiParseContext
{
    /// <summary>Creates an <see cref="A2UiParseContext"/>.</summary>
    public A2UiParseContext(A2UiLimits limits)
    {
        Limits = limits;
    }

    /// <summary>Active resource and depth limits.</summary>
    public A2UiLimits Limits { get; }

    /// <summary>Reads an A2UI v1.0 <see cref="A2UiDynamicValue"/> (literal, <c>@path</c>, <c>@call</c>, or array) from <paramref name="reader"/>.</summary>
    public A2UiDynamicValue ReadDynamicValue(ref Utf8JsonReader reader) =>
        A2UiProtocolParser.ReadDynamicValue(ref reader, Limits.MaxJsonDepth);

    /// <summary>Reads an A2UI v1.0 <see cref="A2UiChildList"/> (static ID array or template object) from <paramref name="reader"/>.</summary>
    public A2UiChildList ReadChildList(ref Utf8JsonReader reader) =>
        A2UiProtocolParser.ReadChildList(ref reader);

    /// <summary>Reads an A2UI v1.0 <see cref="A2UiAction"/> (<c>event</c> or <c>functionCall</c>) from <paramref name="reader"/>.</summary>
    public A2UiAction? ReadAction(ref Utf8JsonReader reader) =>
        A2UiProtocolParser.ReadAction(ref reader, Limits.MaxJsonDepth);

    /// <summary>Reads a string array from <paramref name="reader"/>.</summary>
    public string[] ReadStringArray(ref Utf8JsonReader reader) =>
        A2UiProtocolParser.ReadStringArray(ref reader);
}

/// <summary>
/// Stack-only rendering context passed alongside <see cref="FrameBuilder"/> to <see cref="IA2UiComponentBinder.Render"/>
/// with zero heap allocation. Exposes dynamic expression resolution, pooled two-way <see cref="RaviaCallback{T}"/> relays,
/// and action dispatch for custom catalog components.
/// </summary>
public ref struct A2UiRenderContext
{
    private readonly A2UiSurface _surface;
    private readonly A2UiComponentRecord _record;

    internal A2UiRenderContext(
        A2UiSurface surface,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiSurfaceOptions options,
        A2UiRenderSlotCache slotCache,
        A2UiSlotEntry slotEntry,
        ComponentId ownerId,
        uint stableKey,
        string? scopePrefix,
        int renderDepth,
        bool isCacheDirty)
    {
        _surface = surface;
        State = state;
        _record = record;
        Options = options;
        SlotCache = slotCache;
        SlotEntry = slotEntry;
        OwnerId = ownerId;
        StableKey = stableKey;
        ScopePrefix = scopePrefix;
        RenderDepth = renderDepth;
        IsCacheDirty = isCacheDirty;
    }

    /// <summary>Active surface state.</summary>
    public A2UiSurfaceState State { get; }

    /// <summary>Active host surface options.</summary>
    public A2UiSurfaceOptions Options { get; }

    /// <summary>Owning <see cref="A2UiSurface"/> mounted component ID.</summary>
    public ComponentId OwnerId { get; }

    /// <summary>Deterministic stable reconciliation key for this component instance.</summary>
    public uint StableKey { get; }

    /// <summary>Current component record being rendered.</summary>
    public A2UiComponentRecord Record => _record;

    /// <summary>Active template scope prefix (e.g. <c>"/items/0"</c>) or <c>null</c>.</summary>
    public string? ScopePrefix { get; }

    /// <summary>Current render recursion depth.</summary>
    public int RenderDepth { get; }

    /// <summary>
    /// <c>true</c> when the surface data model or this component's definition has changed since the
    /// last render of this slot; binders can skip re-evaluating expressions when <c>false</c> for 0 B steady-state GC.
    /// </summary>
    public bool IsCacheDirty { get; }

    internal A2UiRenderSlotCache SlotCache { get; }

    internal A2UiSlotEntry SlotEntry { get; }

    /// <summary>Evaluates <paramref name="dynamicValue"/> against the current surface data model and function registry.</summary>
    public A2UiValue Evaluate(in A2UiDynamicValue dynamicValue)
    {
        var evalCtx = new A2UiEvalContext(
            State.DataModel,
            State.Catalog.Functions,
            State.Limits,
            Options,
            ScopePrefix,
            A2UiInvocationOrigin.PassiveExpression,
            callDepth: 0);
        A2UiFunctionResult res = A2UiExpressionEvaluator.Evaluate(in dynamicValue, in evalCtx);
        return res.HasError ? A2UiValue.Undefined : res.Value;
    }

    /// <summary>Resolves a dynamic string property (returns <paramref name="fallback"/> when unset).</summary>
    public string ResolveString(in A2UiDynamicValue dynamicValue, string fallback = "")
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        if (v.IsNullOrUndefined)
        {
            return fallback;
        }

        return v.Kind == A2UiValueKind.String ? (v.StringValue ?? fallback) : v.ToDisplayString();
    }

    /// <summary>Resolves a nullable dynamic string property.</summary>
    public string? ResolveNullableString(in A2UiDynamicValue dynamicValue, string? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        if (v.IsNullOrUndefined)
        {
            return null;
        }

        return v.Kind == A2UiValueKind.String ? v.StringValue : v.ToDisplayString();
    }

    /// <summary>Resolves a dynamic boolean property.</summary>
    public bool ResolveBool(in A2UiDynamicValue dynamicValue, bool fallback = false)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.IsNullOrUndefined ? fallback : v.ToBoolean(State.DataModel);
    }

    /// <summary>Resolves a nullable dynamic boolean property.</summary>
    public bool? ResolveNullableBool(in A2UiDynamicValue dynamicValue, bool? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.IsNullOrUndefined ? null : v.ToBoolean(State.DataModel);
    }

    /// <summary>Resolves a dynamic double property.</summary>
    public double ResolveDouble(in A2UiDynamicValue dynamicValue, double fallback = 0d)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) ? n : fallback;
    }

    /// <summary>Resolves a nullable dynamic double property.</summary>
    public double? ResolveNullableDouble(in A2UiDynamicValue dynamicValue, double? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) ? n : null;
    }

    /// <summary>Resolves a dynamic 32-bit integer property.</summary>
    public int ResolveInt(in A2UiDynamicValue dynamicValue, int fallback = 0)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowInt32(n, out int narrowed) ? narrowed : fallback;
    }

    /// <summary>Resolves a nullable dynamic 32-bit integer property.</summary>
    public int? ResolveNullableInt(in A2UiDynamicValue dynamicValue, int? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowInt32(n, out int narrowed) ? narrowed : null;
    }

    /// <summary>Resolves a dynamic 64-bit integer property.</summary>
    public long ResolveLong(in A2UiDynamicValue dynamicValue, long fallback = 0L)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowInt64(n, out long narrowed) ? narrowed : fallback;
    }

    /// <summary>Resolves a nullable dynamic 64-bit integer property.</summary>
    public long? ResolveNullableLong(in A2UiDynamicValue dynamicValue, long? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowInt64(n, out long narrowed) ? narrowed : null;
    }

    /// <summary>Resolves a dynamic 32-bit float property.</summary>
    public float ResolveFloat(in A2UiDynamicValue dynamicValue, float fallback = 0f)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowFloat(n, out float narrowed) ? narrowed : fallback;
    }

    /// <summary>Resolves a nullable dynamic 32-bit float property.</summary>
    public float? ResolveNullableFloat(in A2UiDynamicValue dynamicValue, float? fallback = null)
    {
        if (dynamicValue.IsUnset)
        {
            return fallback;
        }

        A2UiValue v = Evaluate(in dynamicValue);
        return v.TryGetNumber(out double n) && TryNarrowFloat(n, out float narrowed) ? narrowed : null;
    }

    private static bool TryNarrowInt32(double value, out int result)
    {
        double rounded = Math.Round(value);
        if (double.IsFinite(rounded) && rounded >= int.MinValue && rounded <= int.MaxValue)
        {
            result = (int)rounded;
            return true;
        }

        result = 0;
        return false;
    }

    private static bool TryNarrowInt64(double value, out long result)
    {
        // -2^63 is exact in IEEE-754 double; +2^63 (9223372036854775808.0) is the first out-of-range value above long.MaxValue.
        const double ExclusiveMaxLong = 9223372036854775808d;
        double rounded = Math.Round(value);
        if (double.IsFinite(rounded) && rounded >= long.MinValue && rounded < ExclusiveMaxLong)
        {
            result = (long)rounded;
            return true;
        }

        result = 0L;
        return false;
    }

    private static bool TryNarrowFloat(double value, out float result)
    {
        float narrowed = (float)value;
        if (float.IsFinite(narrowed))
        {
            result = narrowed;
            return true;
        }

        result = 0f;
        return false;
    }

    /// <summary>Resolves a dynamic string list property (caching array allocations per <paramref name="listSlotIndex"/> in the render slot).</summary>
    public IReadOnlyList<string> ResolveStringList(in A2UiDynamicValue dynamicValue, int listSlotIndex = 0)
    {
        if (dynamicValue.LiteralStringArray is { } litArr)
        {
            return litArr;
        }

        if (dynamicValue.IsUnset)
        {
            return Array.Empty<string>();
        }

        A2UiValue v = Evaluate(in dynamicValue);
        if (v.Kind != A2UiValueKind.Array)
        {
            return Array.Empty<string>();
        }

        uint ver = State.DataModel.GetContainerVersion(v.ContainerHandle);
        ref A2UiSlotEntry.StringListCacheSlot cacheSlot = ref SlotEntry.GetOrCreateStringListSlot(listSlotIndex);
        if (cacheSlot.Items is not null &&
            cacheSlot.Handle == v.ContainerHandle &&
            cacheSlot.Version == ver)
        {
            return cacheSlot.Items;
        }

        int len = State.DataModel.GetArrayLength(v.ContainerHandle);
        var items = len == 0 ? Array.Empty<string>() : new string[len];
        for (int i = 0; i < len; i++)
        {
            items[i] = State.DataModel.TryGetArrayItem(v.ContainerHandle, i, out A2UiValue elem)
                ? elem.ToDisplayString()
                : string.Empty;
        }

        cacheSlot.Items = items;
        cacheSlot.Handle = v.ContainerHandle;
        cacheSlot.Version = ver;
        return items;
    }

    /// <summary>
    /// Returns a pooled, zero-GC <see cref="RaviaCallback{T}"/> bound to write <paramref name="binding"/>'s
    /// <c>@path</c> back into the surface data model whenever invoked (0 B steady-state GC).
    /// </summary>
    public RaviaCallback<bool> GetTwoWayBoolCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).BoolCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way <see cref="string"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<string> GetTwoWayStringCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).StringCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way nullable <see cref="string"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<string?> GetTwoWayNullableStringCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).NullableStringCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way <see cref="double"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<double> GetTwoWayDoubleCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).DoubleCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way <see cref="int"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<int> GetTwoWayIntCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).IntCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way <see cref="long"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<long> GetTwoWayLongCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).LongCallback
            : default;

    /// <summary>Returns a pooled, zero-GC two-way <see cref="float"/> callback for <paramref name="binding"/>.</summary>
    public RaviaCallback<float> GetTwoWayFloatCallback(int propIndex, in A2UiDynamicValue binding) =>
        binding.IsPath
            ? SlotEntry.GetOrCreateRelay(propIndex, _surface, _record.SlotIndex, ScopePrefix, binding.Path!).FloatCallback
            : default;

    /// <summary>Renders a child component referenced by its surface component <paramref name="childId"/>.</summary>
    public void RenderChildComponent(scoped ref FrameBuilder b, string? childId) =>
        _surface.RenderComponentById(ref b, OwnerId, State, childId, ScopePrefix, RenderDepth + 1, modalTriggerSlot: -1);

    /// <summary>Dispatches an <see cref="A2UiAction"/> originating from this component.</summary>
    public void DispatchAction(A2UiAction? action) =>
        _surface.ExecuteAction(State, _record, action, ScopePrefix);
}

/// <summary>
/// Reflection-free, NativeAOT-safe binder bridging a single A2UI v1.0 component type to JSON parsing,
/// zero-GC Ravia rendering, and static JSON Schema manifest emission.
/// </summary>
public interface IA2UiComponentBinder
{
    /// <summary>Catalog URI or URN owning this component type.</summary>
    string CatalogId { get; }

    /// <summary>Wire component type name (e.g. <c>"FlightStatusCard"</c>).</summary>
    string ComponentType { get; }

    /// <summary>
    /// Parses component-specific JSON properties from the active object positioned at <see cref="JsonTokenType.StartObject"/>
    /// (envelope keys <c>id</c>, <c>component</c>, <c>@catalogId</c>, <c>@accessibility</c>, <c>@checks</c>, <c>@weight</c>
    /// are parsed by the protocol engine; binders skip any unrecognized keys cleanly).
    /// </summary>
    IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context);

    /// <summary>Renders the component into <paramref name="b"/> using <paramref name="context"/> with zero steady-state GC allocation.</summary>
    void Render(scoped ref FrameBuilder b, ref A2UiRenderContext context, IA2UiParsedProps props);

    /// <summary>Emits the JSON Schema definition for this component into <paramref name="writer"/> with zero reflection.</summary>
    void WriteJsonSchema(Utf8JsonWriter writer);
}

/// <summary>
/// Reflection-free catalog registration contract implemented by source-generated <c>[A2UiCatalog]</c> classes.
/// </summary>
public interface IA2UiGeneratedCatalog
{
    /// <summary>Canonical catalog URI or URN.</summary>
    string CatalogId { get; }

    /// <summary>Optional catalog title.</summary>
    string? Title { get; }

    /// <summary>Optional catalog description.</summary>
    string? Description { get; }

    /// <summary>Registers all generated component binders into <paramref name="builder"/>.</summary>
    void Register(A2UiCatalogBuilder builder);
}
