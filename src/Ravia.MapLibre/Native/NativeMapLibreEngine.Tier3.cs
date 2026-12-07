using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private static readonly byte[] s_terrainPropUtf8 = "terrain"u8.ToArray();
    private static readonly byte[] s_skyPropUtf8 = "sky"u8.ToArray();
    private static readonly byte[] s_lightPropUtf8 = "light"u8.ToArray();

    /// <inheritdoc />
    public Task AddRasterDemSourceAsync(MapRasterDemSourceSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string sourceJson = MapLibreJsonHelpers.BuildRasterDemSourceJson(in spec);

        Task task = RunAsyncCommand(
            "mln_map_add_style_source_json",
            (compPtr, diagPtr) =>
            {
                byte[] idBytes = Encoding.UTF8.GetBytes(spec.Id);
                byte[] jsonBytes = Encoding.UTF8.GetBytes(sourceJson);
                fixed (byte* idPtr = idBytes)
                fixed (byte* jsonPtr = jsonBytes)
                {
                    return _api.MapAddStyleSourceJson(
                        _map,
                        MlnBufferView.FromPointer(idPtr, idBytes.Length),
                        MlnBufferView.FromPointer(jsonPtr, jsonBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    /// <inheritdoc />
    public Task SetTerrainAsync(MapTerrainSpec? terrain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string? json = terrain is MapTerrainSpec spec ? MapLibreJsonHelpers.BuildTerrainJson(in spec) : null;
        return SetStyleRootPropertyCoreAsync(s_terrainPropUtf8, json, ct);
    }

    /// <inheritdoc />
    public Task<MapTerrainSpec?> GetTerrainAsync(CancellationToken ct = default) =>
        GetStyleRootPropertyCoreAsync(s_terrainPropUtf8, static json => MapLibreJsonHelpers.ParseTerrainJson(json), ct);

    /// <inheritdoc />
    public Task SetSkyAsync(MapSkySpec? sky, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string? json = sky is MapSkySpec spec ? MapLibreJsonHelpers.BuildSkyJson(in spec) : null;
        return SetStyleRootPropertyCoreAsync(s_skyPropUtf8, json, ct);
    }

    /// <inheritdoc />
    public Task<MapSkySpec?> GetSkyAsync(CancellationToken ct = default) =>
        GetStyleRootPropertyCoreAsync(s_skyPropUtf8, static json => MapLibreJsonHelpers.ParseSkyJson(json), ct);

    /// <inheritdoc />
    public Task SetLightAsync(MapLightSpec? light, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        string? json = light is MapLightSpec spec ? MapLibreJsonHelpers.BuildLightJson(in spec) : null;
        return SetStyleRootPropertyCoreAsync(s_lightPropUtf8, json, ct);
    }

    /// <inheritdoc />
    public Task<MapLightSpec?> GetLightAsync(CancellationToken ct = default) =>
        GetStyleRootPropertyCoreAsync(s_lightPropUtf8, static json => MapLibreJsonHelpers.ParseLightJson(json), ct);

    private Task SetStyleRootPropertyCoreAsync(byte[] propNameUtf8, string? valueJson, CancellationToken ct)
    {
        // Per style.h:766,780, null resets require the 4-byte JSON literal "null"u8 (never an empty buffer).
        byte[] valBytes = valueJson is null ? s_nullJsonUtf8 : Encoding.UTF8.GetBytes(valueJson);
        Task task = RunAsyncCommand(
            "mln_map_set_style_root_property",
            (compPtr, diagPtr) =>
            {
                fixed (byte* propPtr = propNameUtf8)
                fixed (byte* valPtr = valBytes)
                {
                    return _api.MapSetStyleRootProperty(
                        _map,
                        MlnBufferView.FromPointer(propPtr, propNameUtf8.Length),
                        MlnBufferView.FromPointer(valPtr, valBytes.Length),
                        compPtr,
                        diagPtr);
                }
            },
            ct);
        RequestDemand();
        return task;
    }

    private Task<T> GetStyleRootPropertyCoreAsync<T>(byte[] propNameUtf8, Func<string?, T> parser, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        return RunAsyncQuery(
            "mln_map_get_style_root_property",
            (compPtr, diagPtr) =>
            {
                fixed (byte* propPtr = propNameUtf8)
                {
                    return _api.MapGetStyleRootProperty(
                        _map,
                        MlnBufferView.FromPointer(propPtr, propNameUtf8.Length),
                        compPtr,
                        diagPtr);
                }
            },
            (in MlnCompletionResult result) =>
            {
                if (result.Value is null || result.ValueCount == 0)
                {
                    return parser(null);
                }

                if (result.ValueSize < (uint)sizeof(MlnBufferView))
                {
                    throw new InvalidOperationException(
                        $"Native root property payload size ({result.ValueSize} B) is smaller than MlnBufferView ({sizeof(MlnBufferView)} B).");
                }

                string decoded = ((MlnBufferView*)result.Value)->DecodeUtf8();
                string? normalized = string.IsNullOrWhiteSpace(decoded) || string.Equals(decoded, "null", StringComparison.Ordinal)
                    ? null
                    : decoded;
                return parser(normalized);
            },
            ct);
    }
}
