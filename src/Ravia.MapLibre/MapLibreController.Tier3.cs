using Ravia.MapLibre.Native;

namespace Ravia.MapLibre;

public sealed partial class MapLibreController
{
    /// <summary>
    /// Reads the process-wide MapLibre native network status (<see cref="MapNetworkStatus.Online"/> or
    /// <see cref="MapNetworkStatus.Offline"/>). Throws <see cref="InvalidOperationException"/> if
    /// <c>maplibre-native-c</c> is unavailable.
    /// </summary>
    public static unsafe MapNetworkStatus GetGlobalNetworkStatus()
    {
        if (!MapLibreNativeLoader.IsAvailable)
        {
            throw new InvalidOperationException(MapLibreNativeLoader.UnavailableReason);
        }

        MlnNetworkStatus status = MlnNetworkStatus.Online;
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus res = MapLibreNativeMethods.NetworkGetStatus(&status, &diag);
        if (res != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_network_get_status failed ({res}): {diag.GetMessage()}");
        }

        return status == MlnNetworkStatus.Offline ? MapNetworkStatus.Offline : MapNetworkStatus.Online;
    }

    /// <summary>
    /// Sets the process-wide MapLibre native network status (<see cref="MapNetworkStatus.Online"/> or
    /// <see cref="MapNetworkStatus.Offline"/>). Throws <see cref="InvalidOperationException"/> if
    /// <c>maplibre-native-c</c> is unavailable.
    /// </summary>
    public static unsafe void SetGlobalNetworkStatus(MapNetworkStatus status)
    {
        if (status != MapNetworkStatus.Online && status != MapNetworkStatus.Offline)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Network status must be Online or Offline.");
        }

        if (!MapLibreNativeLoader.IsAvailable)
        {
            throw new InvalidOperationException(MapLibreNativeLoader.UnavailableReason);
        }

        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus res = MapLibreNativeMethods.NetworkSetStatus(
            status == MapNetworkStatus.Offline ? MlnNetworkStatus.Offline : MlnNetworkStatus.Online,
            &diag);
        if (res != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_network_set_status failed ({res}): {diag.GetMessage()}");
        }
    }

    /// <summary>
    /// Reads the active network status through this controller's engine (process-wide on native runtimes,
    /// isolated per engine on <see cref="MockMapLibreEngine"/>).
    /// </summary>
    public MapNetworkStatus GetNetworkStatus()
    {
        ThrowIfDisposed();
        return _engine.GetNetworkStatus();
    }

    /// <summary>
    /// Sets the active network status through this controller's engine (process-wide on native runtimes,
    /// isolated per engine on <see cref="MockMapLibreEngine"/>).
    /// </summary>
    public void SetNetworkStatus(MapNetworkStatus status)
    {
        ThrowIfDisposed();
        if (status != MapNetworkStatus.Online && status != MapNetworkStatus.Offline)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Network status must be Online or Offline.");
        }

        _engine.SetNetworkStatus(status);
    }

    /// <summary>Runs a maintenance operation (<c>Clear</c>, <c>Invalidate</c>, <c>Pack</c>, or <c>Reset</c>) on the runtime's SQLite cache database.</summary>
    public Task RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation operation, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (operation < MapCacheDatabaseOperation.Clear || operation > MapCacheDatabaseOperation.Reset)
        {
            throw new ArgumentOutOfRangeException(nameof(operation), operation, "Invalid cache database operation.");
        }

        return _engine.RunCacheDatabaseOperationAsync(operation, ct);
    }

    /// <summary>Updates the maximum byte limit of the runtime's SQLite ambient tile cache (offline regions do not count toward this limit).</summary>
    public Task SetMaximumAmbientCacheSizeAsync(ulong maxBytes, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.SetMaximumAmbientCacheSizeAsync(maxBytes, ct);
    }

    /// <summary>Creates a new offline map region in the runtime's cache database (inactive until download is started).</summary>
    public Task<MapOfflineRegionInfo> CreateOfflineRegionAsync(
        MapOfflineRegionDefinition definition,
        ReadOnlyMemory<byte> metadata = default,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        definition.ValidateOrThrow(nameof(definition));
        return _engine.CreateOfflineRegionAsync(definition, metadata, ct);
    }

    /// <summary>Reads a stored offline region by identifier, or <c>null</c> if no matching region exists.</summary>
    public Task<MapOfflineRegionInfo?> GetOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetOfflineRegionAsync(regionId, ct);
    }

    /// <summary>Lists all offline regions stored in the runtime's cache database.</summary>
    public Task<IReadOnlyList<MapOfflineRegionInfo>> ListOfflineRegionsAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.ListOfflineRegionsAsync(ct);
    }

    /// <summary>Merges offline regions from a side SQLite database file into this runtime's cache database.</summary>
    public Task<IReadOnlyList<MapOfflineRegionInfo>> MergeOfflineRegionsAsync(string sideDatabasePath, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(sideDatabasePath);
        return _engine.MergeOfflineRegionsAsync(sideDatabasePath, ct);
    }

    /// <summary>Replaces the arbitrary metadata bytes associated with an existing offline region.</summary>
    public Task<MapOfflineRegionInfo> UpdateOfflineRegionMetadataAsync(
        long regionId,
        ReadOnlyMemory<byte> metadata,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.UpdateOfflineRegionMetadataAsync(regionId, metadata, ct);
    }

    /// <summary>Reads the current download progress of an offline region.</summary>
    public Task<MapOfflineRegionStatus> GetOfflineRegionStatusAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetOfflineRegionStatusAsync(regionId, ct);
    }

    /// <summary>Reads expiration and staleness information for an offline region's cached resources.</summary>
    public Task<MapOfflineRegionExpiry> GetOfflineRegionExpiryAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetOfflineRegionExpiryAsync(regionId, ct);
    }

    /// <summary>Enables or disables <see cref="OfflineRegionStatusChanged"/> and <see cref="OfflineRegionError"/> events for <paramref name="regionId"/>.</summary>
    public Task SetOfflineRegionObservedAsync(long regionId, bool observed, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.SetOfflineRegionObservedAsync(regionId, observed, ct);
    }

    /// <summary>Starts or pauses downloading resources for an offline region.</summary>
    public Task SetOfflineRegionDownloadStateAsync(
        long regionId,
        MapOfflineRegionDownloadState state,
        CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (state != MapOfflineRegionDownloadState.Inactive && state != MapOfflineRegionDownloadState.Active)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Invalid offline region download state.");
        }

        return _engine.SetOfflineRegionDownloadStateAsync(regionId, state, ct);
    }

    /// <summary>
    /// Starts downloading (or refreshing) an offline region, optionally enabling progress/error observation
    /// before activating the download.
    /// </summary>
    public async Task StartOfflineRegionDownloadAsync(long regionId, bool observeEvents = true, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (observeEvents)
        {
            await _engine.SetOfflineRegionObservedAsync(regionId, observed: true, ct).ConfigureAwait(false);
        }

        await _engine.SetOfflineRegionDownloadStateAsync(regionId, MapOfflineRegionDownloadState.Active, ct).ConfigureAwait(false);
    }

    /// <summary>Pauses downloading resources for an offline region.</summary>
    public Task PauseOfflineRegionDownloadAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.SetOfflineRegionDownloadStateAsync(regionId, MapOfflineRegionDownloadState.Inactive, ct);
    }

    /// <summary>Marks every cached resource of an offline region stale so maps revalidate on next use.</summary>
    public Task InvalidateOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.InvalidateOfflineRegionAsync(regionId, ct);
    }

    /// <summary>Deletes an offline region from the runtime's cache database.</summary>
    public Task DeleteOfflineRegionAsync(long regionId, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.DeleteOfflineRegionAsync(regionId, ct);
    }

    /// <summary>
    /// Adds a 3D <c>raster-dem</c> elevation source to the active style. Buffers automatically if called
    /// before <see cref="IsStyleLoaded"/> becomes <c>true</c>.
    /// </summary>
    public Task AddRasterDemSourceAsync(MapRasterDemSourceSpec spec, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        spec.ValidateOrThrow(nameof(spec));
        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        if (_engine.IsStyleLoaded)
        {
            return _engine.AddRasterDemSourceAsync(spec, ct);
        }

        return EnqueuePendingStyleOp(PendingStyleOpKind.AddRasterDemSource, spec.Id, ct, payload: new PendingRasterDemPayload(spec));
    }

    /// <summary>
    /// Sets or resets (when <paramref name="terrain"/> is <c>null</c>) the style's 3D <c>"terrain"</c> root property.
    /// Buffers automatically if called before <see cref="IsStyleLoaded"/> becomes <c>true</c>.
    /// </summary>
    public Task SetTerrainAsync(MapTerrainSpec? terrain, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (terrain is MapTerrainSpec spec)
        {
            spec.ValidateOrThrow(nameof(terrain));
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        if (_engine.IsStyleLoaded)
        {
            return _engine.SetTerrainAsync(terrain, ct);
        }

        return EnqueuePendingStyleOp(
            PendingStyleOpKind.SetTerrain,
            "terrain",
            ct,
            payload: terrain.HasValue ? new PendingTerrainPayload(terrain.Value) : null);
    }

    /// <summary>Reads the active style's <c>"terrain"</c> root property, or <c>null</c> when unset.</summary>
    public Task<MapTerrainSpec?> GetTerrainAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetTerrainAsync(ct);
    }

    /// <summary>
    /// Sets or resets (when <paramref name="sky"/> is <c>null</c>) the style's <c>"sky"</c> root property.
    /// Buffers automatically if called before <see cref="IsStyleLoaded"/> becomes <c>true</c>.
    /// </summary>
    public Task SetSkyAsync(MapSkySpec? sky, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (sky is MapSkySpec spec)
        {
            _ = MapLibreJsonHelpers.BuildSkyJson(in spec);
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        if (_engine.IsStyleLoaded)
        {
            return _engine.SetSkyAsync(sky, ct);
        }

        return EnqueuePendingStyleOp(
            PendingStyleOpKind.SetSky,
            "sky",
            ct,
            payload: sky.HasValue ? new PendingSkyPayload(sky.Value) : null);
    }

    /// <summary>Reads the active style's <c>"sky"</c> root property, or <c>null</c> when unset.</summary>
    public Task<MapSkySpec?> GetSkyAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetSkyAsync(ct);
    }

    /// <summary>
    /// Sets or resets (when <paramref name="light"/> is <c>null</c>) the style's <c>"light"</c> root property.
    /// Buffers automatically if called before <see cref="IsStyleLoaded"/> becomes <c>true</c>.
    /// </summary>
    public Task SetLightAsync(MapLightSpec? light, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (light is MapLightSpec spec)
        {
            _ = MapLibreJsonHelpers.BuildLightJson(in spec);
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        if (_engine.IsStyleLoaded)
        {
            return _engine.SetLightAsync(light, ct);
        }

        return EnqueuePendingStyleOp(
            PendingStyleOpKind.SetLight,
            "light",
            ct,
            payload: light.HasValue ? new PendingLightPayload(light.Value) : null);
    }

    /// <summary>Reads the active style's <c>"light"</c> root property, or <c>null</c> when unset.</summary>
    public Task<MapLightSpec?> GetLightAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        return _engine.GetLightAsync(ct);
    }

    /// <summary>
    /// Exports a static full-load map snapshot (<c>Style + Camera + Padding + Projection</c>) using
    /// an ephemeral <c>MLN_MAP_MODE_STATIC</c> map on the active runtime (sharing cache DB, offline packs,
    /// and HTTP/URL transforms). Caller must dispose the returned <see cref="MapStillImage"/>.
    /// </summary>
    public Task<MapStillImage> RequestStillImageAsync(MapStillImageRequest? request = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<MapStillImage>(ct);
        }

        MapStillImageRequest raw = request ?? default;
        uint width = raw.Width > 0
            ? raw.Width
            : (_viewportWidth > 0f ? Math.Max(1u, (uint)MathF.Round(_viewportWidth)) : 512u);
        uint height = raw.Height > 0
            ? raw.Height
            : (_viewportHeight > 0f ? Math.Max(1u, (uint)MathF.Round(_viewportHeight)) : 512u);
        float scale = raw.ScaleFactor == 0f
            ? (_viewportDpiScale > 0f ? _viewportDpiScale : 1f)
            : raw.ScaleFactor;
        MapCameraState camera = raw.Camera is MapCameraState reqCam
            ? reqCam.Normalized()
            : (_renderedCamera with { Projection = _desiredProjection }).Normalized();
        MapEdgeInsets padding = raw.Padding ?? _renderedPadding;

        string? styleJson = !string.IsNullOrWhiteSpace(raw.StyleJson) ? raw.StyleJson : null;
        string? styleUrl = !string.IsNullOrWhiteSpace(raw.StyleUrl) ? raw.StyleUrl : null;
        if (styleJson is null && styleUrl is null)
        {
            styleJson = _appliedStyleJson;
            styleUrl = _appliedStyleUrl;
        }

        var resolved = new MapStillImageRequest(
            Width: width,
            Height: height,
            ScaleFactor: scale,
            Camera: camera,
            Padding: padding,
            StyleUrl: styleUrl,
            StyleJson: styleJson);
        resolved.ValidateResolvedOrThrow(nameof(request));
        return _engine.RequestStillImageAsync(resolved, ct);
    }

    private Task DispatchTier3PendingStyleOp(in PendingStyleCommand cmd) =>
        cmd.Kind switch
        {
            PendingStyleOpKind.AddRasterDemSource => _engine.AddRasterDemSourceAsync(((PendingRasterDemPayload)cmd.Payload!).Spec, cmd.Token),
            PendingStyleOpKind.SetTerrain => _engine.SetTerrainAsync(cmd.Payload is PendingTerrainPayload tp ? tp.Spec : null, cmd.Token),
            PendingStyleOpKind.SetSky => _engine.SetSkyAsync(cmd.Payload is PendingSkyPayload sp ? sp.Spec : null, cmd.Token),
            PendingStyleOpKind.SetLight => _engine.SetLightAsync(cmd.Payload is PendingLightPayload lp ? lp.Spec : null, cmd.Token),
            _ => throw new InvalidOperationException($"Unsupported pending style op: {cmd.Kind}."),
        };

    private sealed class PendingRasterDemPayload(MapRasterDemSourceSpec spec)
    {
        public MapRasterDemSourceSpec Spec { get; } = spec;
    }

    private sealed class PendingTerrainPayload(MapTerrainSpec spec)
    {
        public MapTerrainSpec Spec { get; } = spec;
    }

    private sealed class PendingSkyPayload(MapSkySpec spec)
    {
        public MapSkySpec Spec { get; } = spec;
    }

    private sealed class PendingLightPayload(MapLightSpec spec)
    {
        public MapLightSpec Spec { get; } = spec;
    }
}
