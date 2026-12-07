using Ravia.Maps;

namespace Ravia.MapLibre;

public sealed unsafe partial class MockMapLibreEngine
{
    private sealed class MockOfflineRegionEntry
    {
        public long Id;
        public MapOfflineRegionDefinition Definition;
        public byte[] Metadata = Array.Empty<byte>();
        public MapOfflineRegionStatus Status;
        public MapOfflineRegionExpiry Expiry;
        public bool Observed;
    }

    private readonly Dictionary<long, MockOfflineRegionEntry> _offlineRegions = [];
    private readonly Dictionary<string, IReadOnlyList<MapOfflineRegionInfo>> _mergeDatabaseFixtures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MapRasterDemSourceSpec> _rasterDemSources = new(StringComparer.Ordinal);
    private readonly Queue<MapOfflineRegionStatusEvent> _mockOfflineStatusQueue = new(4);
    private readonly Queue<MapOfflineRegionErrorEvent> _mockOfflineErrorQueue = new(4);

    private Action<MapOfflineRegionStatusEvent>? _onOfflineStatusChanged;
    private Action<MapOfflineRegionErrorEvent>? _onOfflineError;
    private MapNetworkStatus _networkStatus = MapNetworkStatus.Online;
    private long _nextOfflineRegionId = 1;
    private string? _terrainJson;
    private string? _skyJson;
    private string? _lightJson;

    private bool _hasTimedDeltaAnim;
    private MapCameraState _timedDeltaStartCamera;
    private MapCameraState _timedDeltaEndCamera;
    private int _timedDeltaStep;
    private int _timedDeltaTotalSteps;

    /// <summary>Total count of <see cref="RunCacheDatabaseOperationAsync"/> invocations.</summary>
    public int CacheDatabaseOperationCount { get; private set; }

    /// <summary>Most recently executed <see cref="MapCacheDatabaseOperation"/>.</summary>
    public MapCacheDatabaseOperation? LastCacheDatabaseOperation { get; private set; }

    /// <summary>Current ambient cache limit configured via <see cref="SetMaximumAmbientCacheSizeAsync"/>.</summary>
    public ulong MaxAmbientCacheBytes { get; private set; } = 16UL * 1024UL * 1024UL;

    /// <summary>Total count of <see cref="RequestStillImageAsync"/> invocations.</summary>
    public int StillImageRequestCount { get; private set; }

    /// <summary>Most recent resolved <see cref="MapStillImageRequest"/> processed by this mock engine.</summary>
    public MapStillImageRequest? LastStillImageRequest { get; private set; }

    /// <summary>Currently registered <c>raster-dem</c> sources keyed by source ID.</summary>
    public IReadOnlyDictionary<string, MapRasterDemSourceSpec> RasterDemSources => _rasterDemSources;

    /// <summary>True when a timed-delta inertia or keyboard animation is still stepping across frames.</summary>
    public bool IsTimedDeltaAnimating => _hasTimedDeltaAnim;

    private bool HasPendingTier3Work =>
        _hasTimedDeltaAnim || _mockOfflineStatusQueue.Count > 0 || _mockOfflineErrorQueue.Count > 0;

    /// <summary>Registers mock regions returned by <see cref="MergeOfflineRegionsAsync"/> for <paramref name="sideDatabasePath"/>.</summary>
    public void RegisterMergeDatabaseRegions(string sideDatabasePath, IReadOnlyList<MapOfflineRegionInfo> regions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sideDatabasePath);
        ArgumentNullException.ThrowIfNull(regions);
        _mergeDatabaseFixtures[sideDatabasePath] = regions;
    }

    /// <summary>Configures deterministic expiry metadata returned by <see cref="GetOfflineRegionExpiryAsync"/>.</summary>
    public void SetMockOfflineRegionExpiry(long regionId, MapOfflineRegionExpiry expiry)
    {
        if (!_offlineRegions.TryGetValue(regionId, out MockOfflineRegionEntry? entry))
        {
            throw new KeyNotFoundException($"Offline region {regionId} was not found.");
        }

        entry.Expiry = expiry;
    }

    /// <summary>Simulates an observed offline region download progress event (0.0% idle CPU: does not demand a GPU frame).</summary>
    public void SimulateOfflineProgress(long regionId, MapOfflineRegionStatus status)
    {
        if (_disposed)
        {
            return;
        }

        if (_offlineRegions.TryGetValue(regionId, out MockOfflineRegionEntry? entry))
        {
            entry.Status = status;
            if (!entry.Observed)
            {
                return;
            }
        }

        _mockOfflineStatusQueue.Enqueue(new MapOfflineRegionStatusEvent(regionId, status));
        _host?.RequestWake();
    }

    /// <summary>Simulates an observed offline region download error event (0.0% idle CPU: does not demand a GPU frame).</summary>
    public void SimulateOfflineError(long regionId, MapResourceErrorReason reason, string message)
    {
        if (_disposed)
        {
            return;
        }

        if (_offlineRegions.TryGetValue(regionId, out MockOfflineRegionEntry? entry) && !entry.Observed)
        {
            return;
        }

        _mockOfflineErrorQueue.Enqueue(new MapOfflineRegionErrorEvent(regionId, reason, message ?? string.Empty));
        _host?.RequestWake();
    }

    /// <inheritdoc />
    public void AttachOfflineEventHandlers(
        Action<MapOfflineRegionStatusEvent>? onStatusChanged,
        Action<MapOfflineRegionErrorEvent>? onError)
    {
        _onOfflineStatusChanged = onStatusChanged;
        _onOfflineError = onError;
    }

    /// <inheritdoc />
    public MapNetworkStatus GetNetworkStatus()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _networkStatus;
    }

    /// <inheritdoc />
    public void SetNetworkStatus(MapNetworkStatus status)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _networkStatus = status;
    }

    /// <inheritdoc />
    public Task RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation operation, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        CacheDatabaseOperationCount++;
        LastCacheDatabaseOperation = operation;
        if (operation == MapCacheDatabaseOperation.Reset)
        {
            _offlineRegions.Clear();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetMaximumAmbientCacheSizeAsync(ulong maxBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MaxAmbientCacheBytes = maxBytes;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> CreateOfflineRegionAsync(
        MapOfflineRegionDefinition definition,
        ReadOnlyMemory<byte> metadata = default,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        definition.ValidateOrThrow(nameof(definition));

        long id = _nextOfflineRegionId++;
        byte[] metaCopy = metadata.IsEmpty ? Array.Empty<byte>() : metadata.ToArray();
        var entry = new MockOfflineRegionEntry
        {
            Id = id,
            Definition = definition,
            Metadata = metaCopy,
            Status = new MapOfflineRegionStatus(
                MapOfflineRegionDownloadState.Inactive,
                CompletedResourceCount: 0,
                CompletedResourceSize: 0,
                CompletedTileCount: 0,
                RequiredTileCount: 0,
                CompletedTileSize: 0,
                RequiredResourceCount: 0,
                RequiredResourceCountIsPrecise: false,
                IsComplete: false),
            Expiry = new MapOfflineRegionExpiry(null, null, 0, 0),
        };
        _offlineRegions[id] = entry;
        return Task.FromResult(ToRegionInfo(entry));
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo?> GetOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(_offlineRegions.TryGetValue(regionId, out MockOfflineRegionEntry? entry)
            ? ToRegionInfo(entry)
            : (MapOfflineRegionInfo?)null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> ListOfflineRegionsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var list = new MapOfflineRegionInfo[_offlineRegions.Count];
        int i = 0;
        foreach (MockOfflineRegionEntry entry in _offlineRegions.Values)
        {
            list[i++] = ToRegionInfo(entry);
        }

        return Task.FromResult<IReadOnlyList<MapOfflineRegionInfo>>(list);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<MapOfflineRegionInfo>> MergeOfflineRegionsAsync(string sideDatabasePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(sideDatabasePath);
        if (!_mergeDatabaseFixtures.TryGetValue(sideDatabasePath, out IReadOnlyList<MapOfflineRegionInfo>? incoming))
        {
            return Task.FromResult<IReadOnlyList<MapOfflineRegionInfo>>(Array.Empty<MapOfflineRegionInfo>());
        }

        var merged = new List<MapOfflineRegionInfo>(incoming.Count);
        for (int i = 0; i < incoming.Count; i++)
        {
            MapOfflineRegionInfo src = incoming[i];
            MockOfflineRegionEntry? existing = null;
            foreach (MockOfflineRegionEntry candidate in _offlineRegions.Values)
            {
                if (candidate.Definition == src.Definition && candidate.Metadata.AsSpan().SequenceEqual(src.Metadata))
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing is not null)
            {
                merged.Add(ToRegionInfo(existing));
                continue;
            }

            long id = _nextOfflineRegionId++;
            var created = new MockOfflineRegionEntry
            {
                Id = id,
                Definition = src.Definition,
                Metadata = src.Metadata.Length == 0 ? Array.Empty<byte>() : (byte[])src.Metadata.Clone(),
                Status = new MapOfflineRegionStatus(MapOfflineRegionDownloadState.Inactive, 0, 0, 0, 0, 0, 0, true, true),
            };
            _offlineRegions[id] = created;
            merged.Add(ToRegionInfo(created));
        }

        return Task.FromResult<IReadOnlyList<MapOfflineRegionInfo>>(merged);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionInfo> UpdateOfflineRegionMetadataAsync(
        long regionId,
        ReadOnlyMemory<byte> metadata,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MockOfflineRegionEntry entry = GetRequiredRegion(regionId);
        entry.Metadata = metadata.IsEmpty ? Array.Empty<byte>() : metadata.ToArray();
        return Task.FromResult(ToRegionInfo(entry));
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionStatus> GetOfflineRegionStatusAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(GetRequiredRegion(regionId).Status);
    }

    /// <inheritdoc />
    public Task<MapOfflineRegionExpiry> GetOfflineRegionExpiryAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(GetRequiredRegion(regionId).Expiry);
    }

    /// <inheritdoc />
    public Task SetOfflineRegionObservedAsync(long regionId, bool observed, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        GetRequiredRegion(regionId).Observed = observed;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetOfflineRegionDownloadStateAsync(
        long regionId,
        MapOfflineRegionDownloadState state,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MockOfflineRegionEntry entry = GetRequiredRegion(regionId);
        entry.Status = entry.Status with { DownloadState = state };
        if (entry.Observed)
        {
            _mockOfflineStatusQueue.Enqueue(new MapOfflineRegionStatusEvent(regionId, entry.Status));
            _host?.RequestWake();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task InvalidateOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        MockOfflineRegionEntry entry = GetRequiredRegion(regionId);
        entry.Expiry = entry.Expiry with { StaleResourceCount = Math.Max(1UL, entry.Status.CompletedResourceCount) };
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_offlineRegions.Remove(regionId))
        {
            throw new InvalidOperationException($"Offline region {regionId} was not found.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddRasterDemSourceAsync(MapRasterDemSourceSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        spec.ValidateOrThrow(nameof(spec));
        _rasterDemSources[spec.Id] = spec;
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.SourceData, spec.Id));
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SetTerrainAsync(MapTerrainSpec? terrain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _terrainJson = terrain is MapTerrainSpec spec ? MapLibreJsonHelpers.BuildTerrainJson(in spec) : null;
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapTerrainSpec?> GetTerrainAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(MapLibreJsonHelpers.ParseTerrainJson(_terrainJson));
    }

    /// <inheritdoc />
    public Task SetSkyAsync(MapSkySpec? sky, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _skyJson = sky is MapSkySpec spec ? MapLibreJsonHelpers.BuildSkyJson(in spec) : null;
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapSkySpec?> GetSkyAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(MapLibreJsonHelpers.ParseSkyJson(_skyJson));
    }

    /// <inheritdoc />
    public Task SetLightAsync(MapLightSpec? light, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lightJson = light is MapLightSpec spec ? MapLibreJsonHelpers.BuildLightJson(in spec) : null;
        ScheduleDemand();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<MapLightSpec?> GetLightAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Task.FromResult(MapLibreJsonHelpers.ParseLightJson(_lightJson));
    }

    /// <inheritdoc />
    public Task<MapStillImage> RequestStillImageAsync(MapStillImageRequest resolvedRequest, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        resolvedRequest.ValidateResolvedOrThrow(nameof(resolvedRequest));

        StillImageRequestCount++;
        LastStillImageRequest = resolvedRequest;
        uint physW = Math.Max(1u, (uint)MathF.Round(resolvedRequest.Width * resolvedRequest.ScaleFactor));
        uint physH = Math.Max(1u, (uint)MathF.Round(resolvedRequest.Height * resolvedRequest.ScaleFactor));
        MapCameraState cam = (resolvedRequest.Camera ?? _renderedCamera).Normalized();

        OwnedRgbaBuffer buffer = RenderProceduralSnapshotBuffer(physW, physH, in cam, _tileRevision, _layers.Count);
        return Task.FromResult(new MapStillImage(buffer, resolvedRequest.ScaleFactor, isPremultiplied: true));
    }

    private void StartTimedDeltaAnimation(in MapCameraState startCamera, in MapCameraState endCamera, int durationMs)
    {
        _hasTimedDeltaAnim = true;
        _timedDeltaStartCamera = startCamera;
        _timedDeltaEndCamera = endCamera;
        _timedDeltaStep = 0;
        _timedDeltaTotalSteps = Math.Clamp((durationMs + 15) / 16, 2, 12);
        EnqueueEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.CameraWillChange, null, IsAnimated: true));
        _pendingCameraDidChange = false;
        _pendingCameraDidChangeAnimated = false;
        ScheduleDemand();
    }

    private bool AdvanceTimedDeltaOnDemand()
    {
        if (!_hasTimedDeltaAnim)
        {
            return false;
        }

        _timedDeltaStep++;
        double t = Math.Clamp((double)_timedDeltaStep / _timedDeltaTotalSteps, 0.0, 1.0);
        // Smooth ease-out curve matching cubic-bezier(0.25, 1, 0.5, 1).
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        double lat = _timedDeltaStartCamera.Center.Latitude + ((_timedDeltaEndCamera.Center.Latitude - _timedDeltaStartCamera.Center.Latitude) * eased);
        double lon = _timedDeltaStartCamera.Center.Longitude + ((_timedDeltaEndCamera.Center.Longitude - _timedDeltaStartCamera.Center.Longitude) * eased);
        double zoom = _timedDeltaStartCamera.Zoom + ((_timedDeltaEndCamera.Zoom - _timedDeltaStartCamera.Zoom) * eased);
        double pitch = _timedDeltaStartCamera.Pitch + ((_timedDeltaEndCamera.Pitch - _timedDeltaStartCamera.Pitch) * eased);
        double bearingDiff = MapCameraState.NormalizeBearing(_timedDeltaEndCamera.Bearing - _timedDeltaStartCamera.Bearing);
        double bearing = MapCameraState.NormalizeBearing(_timedDeltaStartCamera.Bearing + (bearingDiff * eased));

        _targetCamera = ClampToActiveBounds(new MapCameraState(
            new GeoPoint(lat, lon),
            zoom,
            pitch,
            bearing,
            _timedDeltaEndCamera.Projection).Normalized());

        if (_timedDeltaStep >= _timedDeltaTotalSteps)
        {
            _hasTimedDeltaAnim = false;
            _pendingCameraDidChange = true;
            _pendingCameraDidChangeAnimated = true;
            _pendingIdleEvent = true;
            return false;
        }

        // More steps remain: hold CameraDidChange/MapIdle and schedule next frame demand.
        _needsDemand = true;
        _pendingIdleEvent = false;
        return true;
    }

    private void CancelTimedDeltaAnimation()
    {
        _hasTimedDeltaAnim = false;
        _timedDeltaStep = 0;
        _timedDeltaTotalSteps = 0;
    }

    private void DisposeTier3State()
    {
        CancelTimedDeltaAnimation();
        _onOfflineStatusChanged = null;
        _onOfflineError = null;
        _mockOfflineStatusQueue.Clear();
        _mockOfflineErrorQueue.Clear();
    }

    private void DrainMockOfflineEventsOnUiThread()
    {
        Action<MapOfflineRegionStatusEvent>? statusSink = _onOfflineStatusChanged;
        while (_mockOfflineStatusQueue.Count > 0)
        {
            statusSink?.Invoke(_mockOfflineStatusQueue.Dequeue());
        }

        Action<MapOfflineRegionErrorEvent>? errorSink = _onOfflineError;
        while (_mockOfflineErrorQueue.Count > 0)
        {
            errorSink?.Invoke(_mockOfflineErrorQueue.Dequeue());
        }
    }

    private void ResetTier3StyleState()
    {
        _rasterDemSources.Clear();
        _terrainJson = null;
        _skyJson = null;
        _lightJson = null;
    }

    private void RemoveTier3SourceState(string sourceId) => _ = _rasterDemSources.Remove(sourceId);

    private void AppendTier3RasterDemSources(List<MapStyleSourceInfo> result)
    {
        foreach (KeyValuePair<string, MapRasterDemSourceSpec> kvp in _rasterDemSources)
        {
            result.Add(new MapStyleSourceInfo(
                kvp.Key,
                MapStyleSourceKind.RasterDem,
                IsVolatile: false,
                kvp.Value.Attribution ?? string.Empty,
                kvp.Value.Url ?? string.Empty));
        }
    }

    private MockOfflineRegionEntry GetRequiredRegion(long regionId)
    {
        if (!_offlineRegions.TryGetValue(regionId, out MockOfflineRegionEntry? entry))
        {
            throw new InvalidOperationException($"Offline region {regionId} was not found.");
        }

        return entry;
    }

    private static MapOfflineRegionInfo ToRegionInfo(MockOfflineRegionEntry entry) =>
        new(
            entry.Id,
            entry.Definition,
            entry.Metadata.Length == 0 ? Array.Empty<byte>() : (byte[])entry.Metadata.Clone());
}
