using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Ravia.MapLibre.Native;

/// <summary>Zero-GC <c>[LibraryImport("maplibre-native-c")]</c> P/Invoke bindings for <c>v0.202612.2</c>.</summary>
[ExcludeFromCodeCoverage]
internal static unsafe partial class MapLibreNativeMethods
{
    private const string Lib = MapLibreNativeLoader.LibraryName;

    static MapLibreNativeMethods() => MapLibreNativeLoader.EnsureResolverRegistered();

    [LibraryImport(Lib, EntryPoint = "mln_c_version")]
    internal static partial uint CVersion();

    [LibraryImport(Lib, EntryPoint = "mln_android_init")]
    internal static partial MlnStatus AndroidInit(nint jniEnv, nint context, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_create")]
    internal static partial MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_dispose")]
    internal static partial MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_event_handler")]
    internal static partial MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_maximum_ambient_cache_size")]
    internal static partial MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_create_map")]
    internal static partial MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_dispose")]
    internal static partial MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_attach")]
    internal static partial MlnStatus MapAttach(
        ulong map,
        MlnRenderTarget* target,
        ulong device,
        MlnRenderSessionAttachOptions* options,
        ulong* outSession,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_dispose")]
    internal static partial MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_resize")]
    internal static partial MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_demand_frame")]
    internal static partial MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_drain_frame_results")]
    internal static partial MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_frame_batch_release")]
    internal static partial void RenderFrameBatchRelease(ulong batch);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_acquire_frame")]
    internal static partial MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_acquired_frame_get_result")]
    internal static partial MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_acquired_frame_get_io_surface")]
    internal static partial MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_acquired_frame_release")]
    internal static partial MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_read_texture")]
    internal static partial MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_get_snapshot")]
    internal static partial MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_get_failure")]
    internal static partial MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_reduce_memory_use")]
    internal static partial MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_create")]
    internal static partial MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_release")]
    internal static partial void MapProjectionRelease(ulong projection);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_pixel_for_lat_lng")]
    internal static partial MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_is_location_occluded")]
    internal static partial MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_lat_lng_for_pixel")]
    internal static partial MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_projection_meters_per_pixel_at_latitude")]
    internal static partial MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_style_url")]
    internal static partial MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_style_json")]
    internal static partial MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_style_root_property")]
    internal static partial MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_update_camera")]
    internal static partial MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_apply_camera_delta")]
    internal static partial MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_cancel_camera_transitions")]
    internal static partial MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_fit_camera_to_lat_lng_bounds")]
    internal static partial MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_bounds")]
    internal static partial MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_lat_lng_bounds_for_camera")]
    internal static partial MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_camera_for_lat_lng_bounds")]
    internal static partial MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_tile_options")]
    internal static partial MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_add_geo_json_source")]
    internal static partial MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_geo_json_source_data")]
    internal static partial MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_add_style_source_json")]
    internal static partial MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_remove_style_source")]
    internal static partial MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_list_style_sources")]
    internal static partial MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_add_style_layer_json")]
    internal static partial MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_remove_style_layer")]
    internal static partial MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_move_style_layer")]
    internal static partial MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_list_style_layers")]
    internal static partial MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_style_layer_property")]
    internal static partial MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_get_style_layer_property")]
    internal static partial MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_feature_state")]
    internal static partial MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_get_feature_state")]
    internal static partial MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_remove_feature_state")]
    internal static partial MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_query_rendered_features")]
    internal static partial MlnStatus RenderSessionQueryRenderedFeatures(
        ulong session,
        MlnRenderedQueryGeometry* geometry,
        MlnRenderedFeatureQueryOptions* options,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_geo_json_source_url")]
    internal static partial MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_geo_json_source_synchronous_tiling")]
    internal static partial MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_query_source_features")]
    internal static partial MlnStatus RenderSessionQuerySourceFeatures(
        ulong session,
        MlnBufferView sourceId,
        MlnSourceFeatureQueryOptions* options,
        MlnCompletion* completion,
        MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_get_cluster_children")]
    internal static partial MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_get_cluster_leaves")]
    internal static partial MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_render_session_get_cluster_expansion_zoom")]
    internal static partial MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_style_image")]
    internal static partial MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_remove_style_image")]
    internal static partial MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_get_style_image")]
    internal static partial MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_add_image_source_image")]
    internal static partial MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_image_source_url")]
    internal static partial MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_image_source_image")]
    internal static partial MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_set_image_source_coordinates")]
    internal static partial MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_get_image_source_coordinates")]
    internal static partial MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_http_header_transform")]
    internal static partial MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_clear_http_header_transform")]
    internal static partial MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_http_header_transform_response_set_header")]
    internal static partial MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_resource_transform")]
    internal static partial MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_clear_resource_transform")]
    internal static partial MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_resource_transform_request_complete")]
    internal static partial MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_resource_transform_request_fail")]
    internal static partial MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_resource_transform_request_release")]
    internal static partial void ResourceTransformRequestRelease(ulong request);

    [LibraryImport(Lib, EntryPoint = "mln_network_get_status")]
    internal static partial MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_network_set_status")]
    internal static partial MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_run_cache_database_operation")]
    internal static partial MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_create_offline_region")]
    internal static partial MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_get_offline_region")]
    internal static partial MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_list_offline_regions")]
    internal static partial MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_merge_offline_regions")]
    internal static partial MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_update_offline_region_metadata")]
    internal static partial MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_get_offline_region_status")]
    internal static partial MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_get_offline_region_expiry")]
    internal static partial MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_offline_region_observed")]
    internal static partial MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_set_offline_region_download_state")]
    internal static partial MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_invalidate_offline_region")]
    internal static partial MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_runtime_delete_offline_region")]
    internal static partial MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_get_style_root_property")]
    internal static partial MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);

    [LibraryImport(Lib, EntryPoint = "mln_map_request_still_image")]
    internal static partial MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic);
}

/// <summary>Thin forwarding adapter implementing <see cref="IMapLibreNativeApi"/> over <see cref="MapLibreNativeMethods"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class MapLibreNativeApi : IMapLibreNativeApi
{
    public static readonly MapLibreNativeApi Instance = new();

    public uint CVersion() => MapLibreNativeMethods.CVersion();
    public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeCreate(options, outRuntime, outDiagnostic);
    public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeDispose(runtime, outDiagnostic);
    public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetEventHandler(runtime, handler, completion, outDiagnostic);
    public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetMaximumAmbientCacheSize(runtime, sizeBytes, completion, outDiagnostic);
    public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeCreateMap(runtime, options, outMap, completion, outDiagnostic);
    public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapDispose(map, outDiagnostic);
    public MlnStatus MapAttach(ulong map, MlnRenderTarget* target, ulong device, MlnRenderSessionAttachOptions* options, ulong* outSession, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapAttach(map, target, device, options, outSession, completion, outDiagnostic);
    public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionDispose(session, outDiagnostic);
    public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionResize(session, extent, completion, outDiagnostic);
    public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionDemandFrame(session, demand, outDiagnostic);
    public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionDrainFrameResults(session, outBatch, outView, outDiagnostic);
    public void RenderFrameBatchRelease(ulong batch) => MapLibreNativeMethods.RenderFrameBatchRelease(batch);
    public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionAcquireFrame(session, outFrame, outDiagnostic);
    public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.AcquiredFrameGetResult(frame, outResult, outDiagnostic);
    public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.AcquiredFrameGetIoSurface(frame, outFrame, outDiagnostic);
    public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.AcquiredFrameRelease(frame, consumerCompletion, outDiagnostic);
    public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionReadTexture(session, completion, outDiagnostic);
    public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionGetSnapshot(session, outSnapshot, outDiagnostic);
    public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionGetFailure(session, outMessage, capacity, outLength, outDiagnostic);
    public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionReduceMemoryUse(session, completion, outDiagnostic);
    public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapProjectionCreate(map, view, outProjection, outDiagnostic);
    public void MapProjectionRelease(ulong projection) => MapLibreNativeMethods.MapProjectionRelease(projection);
    public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapProjectionPixelForLatLng(projection, coordinate, outPoint, outDiagnostic);
    public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapProjectionIsLocationOccluded(projection, coordinate, outOccluded, outDiagnostic);
    public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapProjectionLatLngForPixel(projection, point, outCoordinate, outDiagnostic);
    public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapProjectionMetersPerPixelAtLatitude(projection, latitude, outMetersPerPixel, outDiagnostic);
    public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetStyleUrl(map, url, completion, outDiagnostic);
    public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetStyleJson(map, json, completion, outDiagnostic);
    public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetStyleRootProperty(map, propertyName, valueJson, completion, outDiagnostic);
    public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapUpdateCamera(map, update, completion, outDiagnostic);
    public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapApplyCameraDelta(map, delta, completion, outDiagnostic);
    public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapCancelCameraTransitions(map, completion, outDiagnostic);
    public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapFitCameraToLatLngBounds(map, bounds, update, completion, outDiagnostic);
    public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetBounds(map, options, completion, outDiagnostic);
    public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapLatLngBoundsForCamera(map, camera, completion, outDiagnostic);
    public MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapCameraForLatLngBounds(map, bounds, fitOptions, completion, outDiagnostic);
    public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetTileOptions(map, options, completion, outDiagnostic);
    public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapAddGeoJsonSource(map, sourceId, options, attribution, completion, outDiagnostic);
    public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetGeoJsonSourceData(map, sourceId, dataJson, completion, outDiagnostic);
    public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapAddStyleSourceJson(map, sourceId, sourceJson, completion, outDiagnostic);
    public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapRemoveStyleSource(map, sourceId, completion, outDiagnostic);
    public MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapListStyleSources(map, completion, outDiagnostic);
    public MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapAddStyleLayerJson(map, layerJson, beforeLayerId, completion, outDiagnostic);
    public MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapRemoveStyleLayer(map, layerId, completion, outDiagnostic);
    public MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapMoveStyleLayer(map, layerId, beforeLayerId, completion, outDiagnostic);
    public MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapListStyleLayers(map, completion, outDiagnostic);
    public MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetStyleLayerProperty(map, layerId, propertyName, valueJson, completion, outDiagnostic);
    public MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapGetStyleLayerProperty(map, layerId, propertyName, completion, outDiagnostic);
    public MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetFeatureState(map, selector, stateJson, completion, outDiagnostic);
    public MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapGetFeatureState(map, selector, completion, outDiagnostic);
    public MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapRemoveFeatureState(map, selector, completion, outDiagnostic);
    public MlnStatus RenderSessionQueryRenderedFeatures(ulong session, MlnRenderedQueryGeometry* geometry, MlnRenderedFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionQueryRenderedFeatures(session, geometry, options, completion, outDiagnostic);
    public MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetGeoJsonSourceUrl(map, sourceId, url, completion, outDiagnostic);
    public MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetGeoJsonSourceSynchronousTiling(map, sourceId, enabled, completion, outDiagnostic);
    public MlnStatus RenderSessionQuerySourceFeatures(ulong session, MlnBufferView sourceId, MlnSourceFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionQuerySourceFeatures(session, sourceId, options, completion, outDiagnostic);
    public MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionGetClusterChildren(session, sourceId, clusterId, completion, outDiagnostic);
    public MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionGetClusterLeaves(session, sourceId, clusterId, limit, offset, completion, outDiagnostic);
    public MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RenderSessionGetClusterExpansionZoom(session, sourceId, clusterId, completion, outDiagnostic);
    public MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetStyleImage(map, imageId, image, options, completion, outDiagnostic);
    public MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapRemoveStyleImage(map, imageId, completion, outDiagnostic);
    public MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapGetStyleImage(map, imageId, completion, outDiagnostic);
    public MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapAddImageSourceImage(map, sourceId, coordinates, coordinateCount, image, completion, outDiagnostic);
    public MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetImageSourceUrl(map, sourceId, url, completion, outDiagnostic);
    public MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetImageSourceImage(map, sourceId, image, completion, outDiagnostic);
    public MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapSetImageSourceCoordinates(map, sourceId, coordinates, coordinateCount, completion, outDiagnostic);
    public MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapGetImageSourceCoordinates(map, sourceId, completion, outDiagnostic);
    public MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetHttpHeaderTransform(runtime, transform, completion, outDiagnostic);
    public MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeClearHttpHeaderTransform(runtime, completion, outDiagnostic);
    public MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.HttpHeaderTransformResponseSetHeader(response, name, value, outDiagnostic);
    public MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetResourceTransform(runtime, transform, completion, outDiagnostic);
    public MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeClearResourceTransform(runtime, completion, outDiagnostic);
    public MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.ResourceTransformRequestComplete(request, url, outDiagnostic);
    public MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.ResourceTransformRequestFail(request, error, outDiagnostic);
    public void ResourceTransformRequestRelease(ulong request) => MapLibreNativeMethods.ResourceTransformRequestRelease(request);
    public MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.NetworkGetStatus(outStatus, outDiagnostic);
    public MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.NetworkSetStatus(status, outDiagnostic);
    public MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeRunCacheDatabaseOperation(runtime, operation, completion, outDiagnostic);
    public MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeCreateOfflineRegion(runtime, definition, metadata, metadataSize, completion, outDiagnostic);
    public MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeGetOfflineRegion(runtime, regionId, completion, outDiagnostic);
    public MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeListOfflineRegions(runtime, completion, outDiagnostic);
    public MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeMergeOfflineRegions(runtime, sideDatabasePath, completion, outDiagnostic);
    public MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeUpdateOfflineRegionMetadata(runtime, regionId, metadata, metadataSize, completion, outDiagnostic);
    public MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeGetOfflineRegionStatus(runtime, regionId, completion, outDiagnostic);
    public MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeGetOfflineRegionExpiry(runtime, regionId, completion, outDiagnostic);
    public MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetOfflineRegionObserved(runtime, regionId, events, completion, outDiagnostic);
    public MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeSetOfflineRegionDownloadState(runtime, regionId, state, completion, outDiagnostic);
    public MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeInvalidateOfflineRegion(runtime, regionId, completion, outDiagnostic);
    public MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.RuntimeDeleteOfflineRegion(runtime, regionId, completion, outDiagnostic);
    public MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapGetStyleRootProperty(map, propertyName, completion, outDiagnostic);
    public MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MapLibreNativeMethods.MapRequestStillImage(map, completion, outDiagnostic);
}
