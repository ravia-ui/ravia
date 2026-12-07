namespace Ravia.MapLibre.Native;

/// <summary>
/// Internal testable C-ABI seam separating <see cref="NativeMapLibreEngine"/> state-machine logic
/// from raw <c>[LibraryImport("maplibre-native-c")]</c> P/Invokes so the entire native lifecycle,
/// async completion routing, readback slab, retirement pool, and recovery paths achieve high
/// offline line coverage in <c>make ci</c>.
/// </summary>
internal unsafe interface IMapLibreNativeApi
{
    uint CVersion();

    MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic);
    MlnStatus MapAttach(
        ulong map,
        MlnRenderTarget* target,
        ulong device,
        MlnRenderSessionAttachOptions* options,
        ulong* outSession,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic);
    void RenderFrameBatchRelease(ulong batch);
    MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic);
    MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic);
    MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic);
    MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic);
    void MapProjectionRelease(ulong projection);
    MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic);
    MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic);
    MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic);
    MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic);

    MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus RenderSessionQueryRenderedFeatures(
        ulong session,
        MlnRenderedQueryGeometry* geometry,
        MlnRenderedFeatureQueryOptions* options,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus RenderSessionQuerySourceFeatures(
        ulong session,
        MlnBufferView sourceId,
        MlnSourceFeatureQueryOptions* options,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic);

    MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic);
    MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic);
    void ResourceTransformRequestRelease(ulong request);

    MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic);
    MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
    MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
}
