using System.Runtime.InteropServices;
using System.Text;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c3bMapLibreTier2NativeTests
{
    private sealed unsafe class Tier2FakeNativeApi : IMapLibreNativeApi
    {
        public readonly List<string> CallLog = [];
        public readonly List<(string Name, string Value)> SetHeaders = [];
        public readonly List<string> CompletedUrls = [];
        public readonly List<string> FailedMessages = [];
        public readonly List<ulong> ReleasedRequests = [];

        public int EventHandlerEngineToken;
        public nint LastHeaderTransformUserData;
        public nint LastResourceTransformUserData;
        public bool FailStartupHeaderTransformAsync;
        public bool FailNextSetHeaderTransformSync;
        public bool FailNextSetResourceTransformSync;
        public bool UseOversizedStrides;
        public bool NextGetStyleImageEmpty;
        public bool CompleteAddGeoJsonWithAlreadyExists;
        public bool DeferAddGeoJson;
        public int DeferredAddGeoJsonSlot;
        public bool DeferSetGeoJsonData;
        public int DeferredSetGeoJsonDataSlot;

        public MlnCameraFitOptions LastFitOptions;
        public MlnCameraFitUpdate LastFitUpdate;
        public MlnCameraUpdate LastCameraUpdate;
        public MlnStyleImageOptionFields LastStyleImageFields;
        public MlnGeoJsonSourceOptionFields LastGeoJsonOptionFields;
        public int LastRenderedQueryLayerCount;
        public string? LastRenderedQueryFilter;
        public int LastSourceQueryLayerCount;
        public string? LastSourceQueryFilter;

        public uint CVersion() => MapLibreNativeLoader.ExpectedCAbiVersion;

        public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_create");
            *outRuntime = 1;
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            EventHandlerEngineToken = (int)handler->UserData;
            CallLog.Add("set_event_handler");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_create_map");
            *outMap = 2;
            return MlnStatus.Ok;
        }

        public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("map_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus MapAttach(ulong map, MlnRenderTarget* target, ulong device, MlnRenderSessionAttachOptions* options, ulong* outSession, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("map_attach");
            *outSession = 3;
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("demand_frame");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void RenderFrameBatchRelease(ulong batch) { }
        public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.InvalidState;
        public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic) => MlnStatus.InvalidState;
        public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.InvalidState;
        public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic) { *outProjection = 4; return MlnStatus.Ok; }
        public void MapProjectionRelease(ulong projection) { }
        public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic) { *outOccluded = 0; return MlnStatus.Ok; }
        public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic) { *outMetersPerPixel = 1.0; return MlnStatus.Ok; }

        public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastCameraUpdate = *update;
            CallLog.Add($"update_camera:fields={(uint)update->Camera.Fields}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastFitUpdate = *update;
            CallLog.Add($"fit_bounds:fields={(uint)update->Fit.Fields}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastFitOptions = *fitOptions;
            CallLog.Add($"camera_for_bounds:fields={(uint)fitOptions->Fields}");
            MlnCameraOptions cam = MlnCameraOptions.Create();
            cam.Fields = MlnCameraOptionFields.Center | MlnCameraOptionFields.Zoom;
            cam.Center = new MlnLatLng { Latitude = 50.06, Longitude = 19.94 };
            cam.Zoom = 13.5;
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&cam,
                ValueSize = (uint)sizeof(MlnCameraOptions),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastGeoJsonOptionFields = options is not null ? (MlnGeoJsonSourceOptionFields)options->Fields : MlnGeoJsonSourceOptionFields.None;
            CallLog.Add($"add_geojson:{sourceId.DecodeUtf8()}");
            if (DeferAddGeoJson)
            {
                DeferredAddGeoJsonSlot = (int)completion->UserData;
                return MlnStatus.Ok;
            }

            if (CompleteAddGeoJsonWithAlreadyExists)
            {
                CompleteAddGeoJsonWithAlreadyExists = false;
                MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.AlreadyExists };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_geojson_data:{sourceId.DecodeUtf8()}");
            if (DeferSetGeoJsonData)
            {
                DeferredSetGeoJsonDataSlot = (int)completion->UserData;
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_geojson_url:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_geojson_sync:{sourceId.DecodeUtf8()}:{enabled}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"add_source_json:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"remove_source:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        public MlnStatus RenderSessionQueryRenderedFeatures(ulong session, MlnRenderedQueryGeometry* geometry, MlnRenderedFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastRenderedQueryLayerCount = options is not null ? (int)options->LayerIdCount : 0;
            LastRenderedQueryFilter = options is not null && options->Filter.Size > 0 ? options->Filter.DecodeUtf8() : null;
            CallLog.Add($"query_rendered:layers={LastRenderedQueryLayerCount}:filter={LastRenderedQueryFilter ?? "none"}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionQuerySourceFeatures(ulong session, MlnBufferView sourceId, MlnSourceFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastSourceQueryLayerCount = options is not null ? (int)options->SourceLayerIdCount : 0;
            LastSourceQueryFilter = options is not null && options->Filter.Size > 0 ? options->Filter.DecodeUtf8() : null;
            CallLog.Add($"query_source:{sourceId.DecodeUtf8()}:layers={LastSourceQueryLayerCount}");

            byte[] f0 = """{"type":"Feature","properties":{"name":"Alpha"}}"""u8.ToArray();
            byte[] sl0 = "poi"u8.ToArray();
            byte[] f1 = """{"type":"Feature","properties":{"name":"Beta"}}"""u8.ToArray();
            byte[] sl1 = "roads"u8.ToArray();

            int stride = sizeof(MlnSourceFeature) + (UseOversizedStrides ? 16 : 0);
            byte[] buf = new byte[stride * 2];
            fixed (byte* bPtr = buf)
            fixed (byte* f0p = f0)
            fixed (byte* sl0p = sl0)
            fixed (byte* f1p = f1)
            fixed (byte* sl1p = sl1)
            {
                MlnSourceFeature* s0 = (MlnSourceFeature*)bPtr;
                s0->Feature = MlnBufferView.FromPointer(f0p, f0.Length);
                s0->SourceLayerId = MlnBufferView.FromPointer(sl0p, sl0.Length);

                MlnSourceFeature* s1 = (MlnSourceFeature*)(bPtr + stride);
                s1->Feature = MlnBufferView.FromPointer(f1p, f1.Length);
                s1->SourceLayerId = MlnBufferView.FromPointer(sl1p, sl1.Length);

                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = bPtr,
                    ValueSize = (uint)stride,
                    ValueCount = 2,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"cluster_children:{sourceId.DecodeUtf8()}:{clusterId}");
            CompleteFeatureCollection(completion, """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"Child1"}}]}""");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"cluster_leaves:{sourceId.DecodeUtf8()}:{clusterId}:{limit}:{offset}");
            CompleteFeatureCollection(completion, """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"Leaf1"}}]}""");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"cluster_zoom:{sourceId.DecodeUtf8()}:{clusterId}");
            uint zoom = 15u;
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&zoom,
                ValueSize = sizeof(uint),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastStyleImageFields = options is not null ? options->Fields : MlnStyleImageOptionFields.None;
            CallLog.Add($"set_style_image:{imageId.DecodeUtf8()}:{image->Width}x{image->Height}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"remove_style_image:{imageId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"get_style_image:{imageId.DecodeUtf8()}");
            if (NextGetStyleImageEmpty)
            {
                MlnCompletionResult empty = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, Value = null, ValueCount = 0 };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in empty);
                return MlnStatus.Ok;
            }

            MlnStyleImageInfo info = default;
            info.Width = 16;
            info.Height = 16;
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&info,
                ValueSize = (uint)sizeof(MlnStyleImageInfo),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"add_image_source:{sourceId.DecodeUtf8()}:{coordinateCount}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_image_source_url:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_image_source_img:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_image_source_coords:{sourceId.DecodeUtf8()}:{coordinateCount}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"get_image_source_coords:{sourceId.DecodeUtf8()}");
            int stride = sizeof(MlnLatLng) + (UseOversizedStrides ? 8 : 0);
            byte[] buf = new byte[stride * 4];
            fixed (byte* bPtr = buf)
            {
                *(MlnLatLng*)(bPtr + (0 * stride)) = new MlnLatLng { Latitude = 50.1, Longitude = 19.9 };
                *(MlnLatLng*)(bPtr + (1 * stride)) = new MlnLatLng { Latitude = 50.1, Longitude = 20.0 };
                *(MlnLatLng*)(bPtr + (2 * stride)) = new MlnLatLng { Latitude = 50.0, Longitude = 20.0 };
                *(MlnLatLng*)(bPtr + (3 * stride)) = new MlnLatLng { Latitude = 50.0, Longitude = 19.9 };
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = bPtr,
                    ValueSize = (uint)stride,
                    ValueCount = 4,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            string kindLabel = transform->Callback != 0 ? "Callback" : "Rules";
            CallLog.Add($"set_http_header_transform:{kindLabel}");
            if (FailNextSetHeaderTransformSync)
            {
                FailNextSetHeaderTransformSync = false;
                return MlnStatus.InvalidArgument;
            }

            if (transform->Callback != 0)
            {
                LastHeaderTransformUserData = transform->UserData;
            }

            if (completion is not null && completion->Callback != 0)
            {
                if (FailStartupHeaderTransformAsync)
                {
                    FailStartupHeaderTransformAsync = false;
                    MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.NativeError };
                    MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                }
                else
                {
                    CompleteOk(completion);
                }
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("clear_http_header_transform");
            if (completion is not null && completion->Callback != 0)
            {
                CompleteOk(completion);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic)
        {
            SetHeaders.Add((name.DecodeUtf8(), value.DecodeUtf8()));
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            string kindLabel = transform->Callback != 0 ? "Callback" : "Rules";
            CallLog.Add($"set_resource_transform:{kindLabel}");
            if (FailNextSetResourceTransformSync)
            {
                FailNextSetResourceTransformSync = false;
                return MlnStatus.InvalidArgument;
            }

            if (transform->Callback != 0)
            {
                LastResourceTransformUserData = transform->UserData;
            }

            if (completion is not null && completion->Callback != 0)
            {
                CompleteOk(completion);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("clear_resource_transform");
            if (completion is not null && completion->Callback != 0)
            {
                CompleteOk(completion);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic)
        {
            CompletedUrls.Add(url.DecodeUtf8());
            return MlnStatus.Ok;
        }

        public MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic)
        {
            FailedMessages.Add(error->Message.DecodeUtf8());
            return MlnStatus.Ok;
        }

        public void ResourceTransformRequestRelease(ulong request)
        {
            ReleasedRequests.Add(request);
        }

        public MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        private static void CompleteFeatureCollection(MlnCompletion* completion, string fcJson)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(fcJson);
            fixed (byte* p = bytes)
            {
                MlnBufferView view = MlnBufferView.FromPointer(p, bytes.Length);
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&view,
                    ValueSize = (uint)sizeof(MlnBufferView),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }
        }

        private static void CompleteOk(MlnCompletion* completion)
        {
            MlnCompletionResult ok = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in ok);
        }
    }

    // Must-Fail #5: Startup transform order before RuntimeCreateMap, error-forwarding completion,
    // runtime Set*/Clear* ([] clears), sync-failure slot free, callback invocation + exception handling,
    // null/empty URL passthrough, and post-dispose TransformCallbackSlot Api retention until release_user_data.
    [Fact]
    public async Task M5c3b_HttpHeaderAndUrlTransforms_StartupOrder_Slots_Exceptions_And_Dispose()
    {
        var api = new Tier2FakeNativeApi { FailStartupHeaderTransformAsync = true };
        var startupOpts = new MapLibreOptions
        {
            HttpHeaderRules = [new MapHttpHeaderRule("https://maps.spotgide.com/**", [new MapHttpHeader("X-Key", "abc")])],
            UrlQueryRules = [new MapUrlQueryRule("https://maps.spotgide.com/**", [new MapUrlQueryParameter("k", "v")])],
        };

        using var engine = new NativeMapLibreEngine(startupOpts, api, useAppleIoSurface: false);

        // Startup transforms MUST run BEFORE RuntimeCreateMap!
        int idxHeader = api.CallLog.IndexOf("set_http_header_transform:Rules");
        int idxUrl = api.CallLog.IndexOf("set_resource_transform:Rules");
        int idxCreateMap = api.CallLog.IndexOf("runtime_create_map");
        Assert.True(idxHeader >= 0 && idxUrl >= 0 && idxCreateMap >= 0);
        Assert.True(idxHeader < idxCreateMap);
        Assert.True(idxUrl < idxCreateMap);

        // Error-forwarding startup completion emitted an Error event.
        var startupEvents = new List<MapLibreEngineEvent>();
        engine.AttachHost(null, ev => startupEvents.Add(ev));
        engine.DrainEventsOnUiThread();
        Assert.Contains(startupEvents, static e => e.Kind == MapLibreEngineEventKind.Error);

        // Empty rules clear transforms instead of registering empty rule lists.
        await engine.SetHttpHeaderRulesAsync([]);
        Assert.Contains("clear_http_header_transform", api.CallLog);
        await engine.SetUrlQueryRulesAsync([]);
        Assert.Contains("clear_resource_transform", api.CallLog);

        // Sync failure frees allocated transform callback slot cleanly.
        api.FailNextSetHeaderTransformSync = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetHttpHeaderTransformAsync(static (_, _) => null));
        api.FailNextSetResourceTransformSync = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetUrlTransformAsync(static (_, u) => u));

        // Register live HTTP header callback & test success, forbidden header -> NativeError, throwing -> NativeError.
        bool throwHeader = false;
        bool emitForbidden = false;
        await engine.SetHttpHeaderTransformAsync((_, _) =>
        {
            if (throwHeader)
            {
                throw new InvalidOperationException("token expired");
            }

            if (emitForbidden)
            {
                return [new MapHttpHeader("Host", "evil.example")];
            }

            return [new MapHttpHeader("Authorization", "Bearer 123")];
        });

        Assert.Equal(MlnStatus.Ok, InvokeHeaderTransform(api.LastHeaderTransformUserData, MlnResourceKind.Tile, "https://maps.spotgide.com/tile/0/0/0.pbf"));
        Assert.Contains(("Authorization", "Bearer 123"), api.SetHeaders);

        emitForbidden = true;
        Assert.Equal(MlnStatus.NativeError, InvokeHeaderTransform(api.LastHeaderTransformUserData, MlnResourceKind.Tile, "https://maps.spotgide.com/tile/0/0/0.pbf"));

        emitForbidden = false;
        throwHeader = true;
        Assert.Equal(MlnStatus.NativeError, InvokeHeaderTransform(api.LastHeaderTransformUserData, MlnResourceKind.Tile, "https://maps.spotgide.com/tile/0/0/0.pbf"));

        // Register live URL transform callback & test rewrite, null/empty passthrough, throw -> Fail.
        int urlMode = 0;
        await engine.SetUrlTransformAsync((_, url) => urlMode switch
        {
            0 => url + "?signed=1",
            1 => null,
            2 => string.Empty,
            _ => throw new InvalidOperationException("signer failed"),
        });

        nint resourceSlotToken = api.LastResourceTransformUserData;
        InvokeResourceTransform(resourceSlotToken, MlnResourceKind.Style, "https://maps.spotgide.com/style.json", 1001);
        urlMode = 1;
        InvokeResourceTransform(resourceSlotToken, MlnResourceKind.Style, "https://maps.spotgide.com/style.json", 1002);
        urlMode = 2;
        InvokeResourceTransform(resourceSlotToken, MlnResourceKind.Style, "https://maps.spotgide.com/style.json", 1003);
        urlMode = 3;
        InvokeResourceTransform(resourceSlotToken, MlnResourceKind.Style, "https://maps.spotgide.com/style.json", 1004);

        Assert.Equal("https://maps.spotgide.com/style.json?signed=1", api.CompletedUrls[0]);
        Assert.Equal("https://maps.spotgide.com/style.json", api.CompletedUrls[1]);
        Assert.Equal("https://maps.spotgide.com/style.json", api.CompletedUrls[2]);
        Assert.Contains("signer failed", api.FailedMessages);

        // Dispose engine BEFORE release_user_data runs: late OnResourceTransform must still use slot.Api
        // to release the owned request handle safely on the fake API, and late OnHttpHeaderTransform returns Ok.
        nint headerSlotToken = api.LastHeaderTransformUserData;
        engine.Dispose();

        Assert.Equal(MlnStatus.Ok, InvokeHeaderTransform(headerSlotToken, MlnResourceKind.Tile, "https://maps.spotgide.com/late.pbf"));
        InvokeResourceTransform(resourceSlotToken, MlnResourceKind.Tile, "https://maps.spotgide.com/late.pbf", 9999);

        Assert.Contains(9999UL, api.ReleasedRequests);

        // Finally release_user_data frees both slots cleanly.
        MapLibreNativeCallbacks.InvokeReleaseTransformSlotForTesting(headerSlotToken);
        MapLibreNativeCallbacks.InvokeReleaseTransformSlotForTesting(resourceSlotToken);
    }

    // Must-Fail #8: Exact C-ABI struct sizes for all 19 Tier 2 structs, Marshal.OffsetOf for MlnRuntimeEvent &
    // MlnEdgeInsets, strided decode, get_style_image empty-OK, empty StretchX/StretchY omission, >16 layer lists,
    // _deferredSessionQueries strict attach gating, independent _deferredPadding, and FIFO GeoJSON Add+SetData.
    [Fact]
    public async Task M5c3b_NativeAbi_StructSizes_FieldOffsets_StridedDecode_And_StackSafety()
    {
        unsafe
        {
            // All 19 compiler-verified clang -std=c23 64-bit struct sizes (§4)
            Assert.Equal(80, sizeof(MlnGeoJsonSourceOptions));
            Assert.Equal(40, sizeof(MlnSourceFeatureQueryOptions));
            Assert.Equal(32, sizeof(MlnSourceFeature));
            Assert.Equal(32, sizeof(MlnPremultipliedRgba8Image));
            Assert.Equal(8, sizeof(MlnImageStretch));
            Assert.Equal(16, sizeof(MlnImageContent));
            Assert.Equal(72, sizeof(MlnStyleImageOptions));
            Assert.Equal(96, sizeof(MlnStyleImageInfo));
            Assert.Equal(32, sizeof(MlnHttpHeader));
            Assert.Equal(48, sizeof(MlnHttpHeaderRule));
            Assert.Equal(16, sizeof(MlnHttpHeaderTransformResponse));
            Assert.Equal(48, sizeof(MlnHttpHeaderTransform));
            Assert.Equal(32, sizeof(MlnUrlQueryParameter));
            Assert.Equal(48, sizeof(MlnResourceTransformRule));
            Assert.Equal(40, sizeof(MlnResourceTransformError));
            Assert.Equal(56, sizeof(MlnResourceTransform));
            Assert.Equal(120, sizeof(MlnRuntimeEvent));
            Assert.Equal(16, sizeof(MlnRuntimeEventStyleImage));
            Assert.Equal(16, sizeof(MlnRuntimeEventSourceChanged));
            Assert.Equal(32, sizeof(MlnEdgeInsets));

            // Critical field offsets: MlnRuntimeEvent payload @ 48, MlnEdgeInsets Top@0, Left@8, Bottom@16, Right@24
            Assert.Equal(48, (int)Marshal.OffsetOf<MlnRuntimeEvent>(nameof(MlnRuntimeEvent.StyleImage)));
            Assert.Equal(48, (int)Marshal.OffsetOf<MlnRuntimeEvent>(nameof(MlnRuntimeEvent.SourceChanged)));
            Assert.Equal(0, (int)Marshal.OffsetOf<MlnEdgeInsets>(nameof(MlnEdgeInsets.Top)));
            Assert.Equal(8, (int)Marshal.OffsetOf<MlnEdgeInsets>(nameof(MlnEdgeInsets.Left)));
            Assert.Equal(16, (int)Marshal.OffsetOf<MlnEdgeInsets>(nameof(MlnEdgeInsets.Bottom)));
            Assert.Equal(24, (int)Marshal.OffsetOf<MlnEdgeInsets>(nameof(MlnEdgeInsets.Right)));

            // DefaultSubscription includes MapStyleImageMissing and MapSourceChanged
            Assert.True(MlnRuntimeEventFlags.DefaultSubscription.HasFlag(MlnRuntimeEventFlags.MapStyleImageMissing));
            Assert.True(MlnRuntimeEventFlags.DefaultSubscription.HasFlag(MlnRuntimeEventFlags.MapSourceChanged));

            // Verify asymmetric MapEdgeInsets <-> MlnEdgeInsets mapping doesn't swap Left/Right
            var insets = new MapEdgeInsets(Top: 10, Right: 20, Bottom: 30, Left: 40);
            MlnEdgeInsets nativeInsets = insets.ToMlnEdgeInsets();
            Assert.Equal(10, nativeInsets.Top);
            Assert.Equal(40, nativeInsets.Left);
            Assert.Equal(30, nativeInsets.Bottom);
            Assert.Equal(20, nativeInsets.Right);
            Assert.Equal(insets, MapEdgeInsets.FromMlnEdgeInsets(in nativeInsets));
        }

        var api = new Tier2FakeNativeApi { UseOversizedStrides = true };
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);

        // Pre-MapReady: SetPadding stored in _deferredPadding and preserved across JumpTo(padding: null).
        var initialPad = new MapEdgeInsets(Top: 10, Right: 20, Bottom: 30, Left: 40);
        engine.SetPadding(initialPad, durationMs: 0);
        engine.JumpTo(new MapCameraState(new GeoPoint(50.06, 19.94), Zoom: 12.0, Pitch: 0.0, Bearing: 0.0, MapProjectionKind.Mercator), padding: null);

        // Pre-SessionAttach: _deferredSessionQueries must NOT dispatch until SessionAttached completes!
        Task<IReadOnlyList<MapSourceFeature>> deferredSrcQuery = engine.QuerySourceFeaturesAsync("src", ["poi", "roads"], """["has","name"]""");
        Task<IReadOnlyList<MapSourceFeature>> deferredChildren = engine.GetClusterChildrenAsync("src", 7);
        Task<IReadOnlyList<MapSourceFeature>> deferredLeaves = engine.GetClusterLeavesAsync("src", 7, limit: 5, offset: 1);
        Task<uint> deferredZoom = engine.GetClusterExpansionZoomAsync("src", 7);

        Assert.False(deferredSrcQuery.IsCompleted);
        Assert.DoesNotContain(api.CallLog, static c => c.StartsWith("query_source:", StringComparison.Ordinal));

        // Complete MapCreated, attach render session, then complete SessionAttached to flush _deferredSessionQueries.
        var decodedEvents = new List<MapLibreEngineEvent>();
        engine.AttachHost(null, ev => decodedEvents.Add(ev));
        MlnCompletionResult okResult = CreateOkResult();
        engine.HandleMapCreatedCompletion(in okResult);
        engine.SetViewportSize(640, 480, 1f);
        engine.DrainEventsOnUiThread();

        // Pre-MapReady _deferredPadding MUST survive subsequent JumpTo(..., padding: null) and flush on MapReady!
        Assert.True(api.LastCameraUpdate.Camera.Fields.HasFlag(MlnCameraOptionFields.Padding));
        Assert.Equal(10.0, api.LastCameraUpdate.Camera.Padding.Top);
        Assert.Equal(40.0, api.LastCameraUpdate.Camera.Padding.Left);
        Assert.Equal(30.0, api.LastCameraUpdate.Camera.Padding.Bottom);
        Assert.Equal(20.0, api.LastCameraUpdate.Camera.Padding.Right);

        // Still gated strictly on _isSessionAttached != 0!
        Assert.False(deferredSrcQuery.IsCompleted);

        engine.HandleSessionAttachedCompletion(in okResult);
        engine.DrainEventsOnUiThread();

        // All 4 deferred session queries now complete with strided decode!
        IReadOnlyList<MapSourceFeature> srcFeatures = await deferredSrcQuery;
        Assert.Equal(2, srcFeatures.Count);
        Assert.Equal("poi", srcFeatures[0].SourceLayer);
        Assert.Equal("roads", srcFeatures[1].SourceLayer);
        Assert.Single(await deferredChildren);
        Assert.Single(await deferredLeaves);
        Assert.Equal(15u, await deferredZoom);

        // Stack-safety: > 16 layerIds and > 16 sourceLayerIds (24 items) + Filter with layerIds == null.
        string[] manyLayers = Enumerable.Range(0, 24).Select(static i => $"layer-{i}").ToArray();
        _ = await engine.QueryRenderedFeaturesAsync(10f, 20f, manyLayers, """["has","name"]""");
        Assert.Equal(24, api.LastRenderedQueryLayerCount);
        Assert.Equal("""["has","name"]""", api.LastRenderedQueryFilter);

        _ = await engine.QueryRenderedFeaturesInBoxAsync(0f, 0f, 50f, 50f, layerIds: null, filterJson: """["==",["get","a"],1]""");
        Assert.Equal(0, api.LastRenderedQueryLayerCount);
        Assert.Equal("""["==",["get","a"],1]""", api.LastRenderedQueryFilter);

        _ = await engine.QuerySourceFeaturesAsync("src", manyLayers, """["has","id"]""");
        Assert.Equal(24, api.LastSourceQueryLayerCount);

        // FitBounds margin vs padding split + CameraForBoundsAsync margin vs padding.
        var bounds = new GeoBounds(50.0, 19.9, 50.1, 20.0);
        engine.FitBounds(bounds, paddingPt: 24f, maxZoom: null, bearing: 0.0, pitch: 0.0, durationMs: 0);
        Assert.True(api.LastFitUpdate.Fit.Fields.HasFlag(MlnCameraFitOptionFields.Margin));
        Assert.False(api.LastFitUpdate.Fit.Fields.HasFlag(MlnCameraFitOptionFields.Padding));

        engine.FitBounds(bounds, padding: initialPad, maxZoom: null, bearing: 0.0, pitch: 0.0, durationMs: 0, margin: new MapEdgeInsets(4, 4, 4, 4));
        Assert.True(api.LastFitUpdate.Fit.Fields.HasFlag(MlnCameraFitOptionFields.Padding));
        Assert.True(api.LastFitUpdate.Fit.Fields.HasFlag(MlnCameraFitOptionFields.Margin));

        _ = await engine.CameraForBoundsAsync(bounds, paddingPt: 16f);
        Assert.True(api.LastFitOptions.Fields.HasFlag(MlnCameraFitOptionFields.Margin));
        Assert.False(api.LastFitOptions.Fields.HasFlag(MlnCameraFitOptionFields.Padding));

        _ = await engine.CameraForBoundsAsync(bounds, padding: initialPad, margin: new MapEdgeInsets(8, 8, 8, 8));
        Assert.True(api.LastFitOptions.Fields.HasFlag(MlnCameraFitOptionFields.Padding));
        Assert.True(api.LastFitOptions.Fields.HasFlag(MlnCameraFitOptionFields.Margin));

        // StyleImageOptions: empty StretchX/StretchY must NOT set StretchX/StretchY bitmask flags.
        await engine.AddImageAsync(
            "icon",
            new MapImageData(2, 2, new byte[16]),
            new MapStyleImageOptions { PixelRatio = 2f, StretchX = [], StretchY = [] });
        Assert.False(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.StretchX));
        Assert.False(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.StretchY));

        // get_style_image: ValueCount == 0 + Ok -> false; ValueCount == 1 -> true.
        api.NextGetStyleImageEmpty = false;
        Assert.True(await engine.HasImageAsync("icon"));
        api.NextGetStyleImageEmpty = true;
        Assert.False(await engine.HasImageAsync("icon"));
        await engine.RemoveImageAsync("icon");

        // Image source CRUD + strided GetImageSourceCoordinatesAsync decode.
        var quad = new MapImageQuad(new GeoPoint(50.1, 19.9), new GeoPoint(50.1, 20.0), new GeoPoint(50.0, 20.0), new GeoPoint(50.0, 19.9));
        await engine.AddImageSourceAsync("img1", quad, new MapImageData(1, 1, new byte[4]));
        await engine.AddImageSourceFromUrlAsync("img2", quad, "https://example.test/a.png");
        await engine.UpdateImageSourceImageAsync("img1", new MapImageData(1, 1, new byte[4], IsPremultiplied: true));
        await engine.SetImageSourceUrlAsync("img1", "https://example.test/b.png");
        await engine.SetImageSourceCoordinatesAsync("img1", quad);
        MapImageQuad? decodedQuad = await engine.GetImageSourceCoordinatesAsync("img1");
        Assert.Equal(quad, decodedQuad);

        // GeoJSON back-to-back FIFO Add + SetData + AlreadyExists fallback + SyncTiling.
        api.DeferAddGeoJson = true;
        api.DeferSetGeoJsonData = true;
        Task fifoTask = engine.AddGeoJsonSourceAsync(
            "fifo-src",
            """{"type":"FeatureCollection","features":[]}""",
            new MapGeoJsonSourceOptions { Cluster = true, ClusterRadius = 40, ClusterMaxZoom = 14, ClusterMinPoints = 2 });
        // Both add_geojson and set_geojson_data must ALREADY be dispatched back-to-back synchronously!
        Assert.Contains("add_geojson:fifo-src", api.CallLog);
        Assert.Contains("set_geojson_data:fifo-src", api.CallLog);
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.Cluster));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.ClusterRadius));

        unsafe
        {
            MlnCompletionResult ok = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
            MapLibreNativeCallbacks.InvokeCompletionForTesting(api.DeferredAddGeoJsonSlot, in ok);
            MapLibreNativeCallbacks.InvokeCompletionForTesting(api.DeferredSetGeoJsonDataSlot, in ok);
        }

        await fifoTask;
        api.DeferAddGeoJson = false;
        api.DeferSetGeoJsonData = false;

        // AlreadyExists fallback on SetGeoJsonSourceAsync for style-defined source
        api.CompleteAddGeoJsonWithAlreadyExists = true;
        await engine.SetGeoJsonSourceAsync("style-defined-src", """{"type":"FeatureCollection","features":[]}""");
        await engine.SetGeoJsonSourceUrlAsync("url-src", "https://example.test/data.geojson", new MapGeoJsonSourceOptions { Cluster = false });
        await engine.SetGeoJsonSourceSynchronousTilingAsync("fifo-src", true);

        // Native runtime events MapStyleImageMissing & MapSourceChanged decode IDs without demanding a frame!
        int demandCountBefore = api.CallLog.Count(static c => c == "demand_frame");
        decodedEvents.Clear();
        EmitTier2PayloadEvents(api.EventHandlerEngineToken, "dynamic-pin", "openmaptiles");

        engine.DrainEventsOnUiThread();
        Assert.Contains(decodedEvents, static e => e.Kind == MapLibreEngineEventKind.StyleImageMissing && e.Message == "dynamic-pin");
        Assert.Contains(decodedEvents, static e => e.Kind == MapLibreEngineEventKind.SourceData && e.Message == "openmaptiles");
        Assert.Equal(demandCountBefore, api.CallLog.Count(static c => c == "demand_frame"));

        // Deferred session queries fail cleanly on Dispose if never attached.
        var api2 = new Tier2FakeNativeApi();
        var engine2 = new NativeMapLibreEngine(MapLibreOptions.Default, api2, useAppleIoSurface: false);
        Task<uint> pendingZoomOnDispose = engine2.GetClusterExpansionZoomAsync("src", 1);
        engine2.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pendingZoomOnDispose);
    }

    [Fact]
    public async Task M5c3b_NativeEngine_Tier2_FullOptions_Images_Transforms_And_ErrorPaths()
    {
        // 1. Startup dynamic callbacks (HttpHeaderTransform + UrlTransform) applied before RuntimeCreateMap,
        //    plus runtime non-empty rule updates and explicit Clear* calls.
        var cbApi = new Tier2FakeNativeApi();
        var cbOpts = new MapLibreOptions
        {
            HttpHeaderTransform = static (_, _) => [new MapHttpHeader("X-Boot", "1")],
            UrlTransform = static (_, u) => u + "?boot=1",
        };
        using (var cbEngine = new NativeMapLibreEngine(cbOpts, cbApi, useAppleIoSurface: false))
        {
            int idxH = cbApi.CallLog.IndexOf("set_http_header_transform:Callback");
            int idxU = cbApi.CallLog.IndexOf("set_resource_transform:Callback");
            int idxM = cbApi.CallLog.IndexOf("runtime_create_map");
            Assert.True(idxH >= 0 && idxU >= 0 && idxH < idxM && idxU < idxM);

            // Runtime non-empty rules swap cleanly from callbacks -> rules -> clear
            await cbEngine.SetHttpHeaderRulesAsync(
            [
                new MapHttpHeaderRule(
                    "https://tiles.example.com/**",
                    [new MapHttpHeader("X-Runtime", "yes")],
                    MapUrlMatchMode.Glob,
                    MapResourceKindFlags.Tile),
            ]);
            await cbEngine.SetUrlQueryRulesAsync(
            [
                new MapUrlQueryRule(
                    "https://tiles.example.com/**",
                    [new MapUrlQueryParameter("api_key", "secret")],
                    MapUrlMatchMode.Exact,
                    MapResourceKindFlags.Style),
            ]);
            await cbEngine.ClearHttpHeaderTransformAsync();
            await cbEngine.ClearUrlTransformAsync();
        }

        // Release callback slots simulated on teardown.
        MapLibreNativeCallbacks.InvokeReleaseTransformSlotForTesting(cbApi.LastHeaderTransformUserData);
        MapLibreNativeCallbacks.InvokeReleaseTransformSlotForTesting(cbApi.LastResourceTransformUserData);

        // 2. Startup sync failures on transforms route to error without leaking slots.
        var failBootApi = new Tier2FakeNativeApi
        {
            FailNextSetHeaderTransformSync = true,
            FailNextSetResourceTransformSync = true,
        };
        using (var failBootEngine = new NativeMapLibreEngine(cbOpts, failBootApi, useAppleIoSurface: false))
        {
            var errs = new List<MapLibreEngineEvent>();
            failBootEngine.AttachHost(null, ev => errs.Add(ev));
            failBootEngine.DrainEventsOnUiThread();
            Assert.True(errs.Count >= 1);
        }

        // 3. Full NativeMapLibreEngine.Tier2 + NativeMapLibreEngine.Images coverage.
        var api = new Tier2FakeNativeApi();
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);

        // Pre-MapReady deferred CameraForBoundsAsync(MapEdgeInsets)
        var pad = new MapEdgeInsets(Top: 10, Right: 20, Bottom: 30, Left: 40);
        var bounds = new GeoBounds(50.0, 19.9, 50.1, 20.0);
        Task<MapCameraState> deferredFitCam = engine.CameraForBoundsAsync(bounds, pad, maxZoom: 16, bearing: 10, pitch: 20, margin: new MapEdgeInsets(4, 4, 4, 4));
        Assert.False(deferredFitCam.IsCompleted);

        MlnCompletionResult ok = CreateOkResult();
        engine.HandleMapCreatedCompletion(in ok);
        engine.SetViewportSize(640, 480, 1f);
        engine.DrainEventsOnUiThread();
        engine.HandleSessionAttachedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        MapCameraState camRes = await deferredFitCam;
        Assert.Equal(13.5, camRes.Zoom, 2);

        // Animated SetPadding (durationMs > 0)
        engine.SetPadding(pad, durationMs: 300);
        Assert.True(api.LastCameraUpdate.Camera.Fields.HasFlag(MlnCameraOptionFields.Padding));
        Assert.Equal(300, api.LastCameraUpdate.Animation.DurationMs);

        // Full MapGeoJsonSourceOptions fields + AddGeoJsonSourceAsync(geoJson: null) + SetGeoJsonSourceAsync(options) + mismatch guard
        var fullOpts = new MapGeoJsonSourceOptions
        {
            MinZoom = 1.0,
            MaxZoom = 18.0,
            Tolerance = 0.5,
            Buffer = 64,
            LineMetrics = true,
            Cluster = true,
            ClusterRadius = 48,
            ClusterMaxZoom = 14.0,
            ClusterMinPoints = 3,
            ClusterPropertiesJson = """{"sum":["+",["get","w"]]}""",
        };

        await engine.AddGeoJsonSourceAsync("full-empty", geoJson: null, options: fullOpts, attribution: "© Test");
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.MinZoom));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.MaxZoom));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.Tolerance));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.Buffer));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.LineMetrics));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.Cluster));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.ClusterRadius));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.ClusterMaxZoom));
        Assert.True(api.LastGeoJsonOptionFields.HasFlag(MlnGeoJsonSourceOptionFields.ClusterMinPoints));

        // Duplicate AddGeoJsonSourceAsync throws
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AddGeoJsonSourceAsync("full-empty", options: fullOpts));

        // SetGeoJsonSourceAsync(options) matching succeeds, mismatching throws; new source with options succeeds
        await engine.SetGeoJsonSourceAsync("full-empty", """{"type":"FeatureCollection","features":[]}""", fullOpts);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetGeoJsonSourceAsync("full-empty", """{"type":"FeatureCollection","features":[]}""", fullOpts with { ClusterRadius = 99 }));
        await engine.SetGeoJsonSourceAsync("new-with-opts", """{"type":"FeatureCollection","features":[]}""", fullOpts, attribution: "© New");
        await engine.SetGeoJsonSourceAsync("new-with-opts", """{"type":"FeatureCollection","features":[]}""");

        // SetGeoJsonSourceUrlAsync matching + mismatching + AlreadyExists fallback
        await engine.SetGeoJsonSourceUrlAsync("full-empty", "https://example.test/full.geojson", fullOpts);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.SetGeoJsonSourceUrlAsync("full-empty", "https://example.test/full.geojson", fullOpts with { ClusterRadius = 10 }));
        api.CompleteAddGeoJsonWithAlreadyExists = true;
        await engine.SetGeoJsonSourceUrlAsync("existing-url-src", "https://example.test/existing.geojson");

        // NativeMapLibreEngine.Images: full MapStyleImageOptions with StretchX/StretchY (> 16 & <= 16), Content, TextFit, SDF,
        // and OwnedRgbaBuffer internal overloads!
        var stretchSmall = new[] { new MapImageStretch(0f, 4f), new MapImageStretch(8f, 12f) };
        var stretchLarge = Enumerable.Range(0, 20).Select(static i => new MapImageStretch(i * 2f, (i * 2f) + 1f)).ToArray();
        var fullImgOpts = new MapStyleImageOptions
        {
            PixelRatio = 2f,
            Sdf = true,
            StretchX = stretchSmall,
            StretchY = stretchLarge,
            Content = new MapImageContent(2f, 2f, 14f, 14f),
            TextFitWidth = MapStyleImageTextFit.StretchOrShrink,
            TextFitHeight = MapStyleImageTextFit.StretchOnly,
        };
        var imgData = new MapImageData(4, 4, new byte[64]);
        await engine.AddImageAsync("full-sprite", imgData, fullImgOpts);
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.PixelRatio));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.Sdf));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.StretchX));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.StretchY));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.Content));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.TextFitWidth));
        Assert.True(api.LastStyleImageFields.HasFlag(MlnStyleImageOptionFields.TextFitHeight));

        // Internal OwnedRgbaBuffer overloads (used by pre-style flush!)
        var quad = new MapImageQuad(new GeoPoint(50.1, 19.9), new GeoPoint(50.1, 20.0), new GeoPoint(50.0, 20.0), new GeoPoint(50.0, 19.9));
        using (var owned1 = OwnedRgbaBuffer.CreatePremultipliedCopy(in imgData, nameof(imgData)))
        {
            await engine.AddImageFromOwnedBufferAsync("owned-sprite", owned1, fullImgOpts, CancellationToken.None);
        }

        using (var owned2 = OwnedRgbaBuffer.CreatePremultipliedCopy(in imgData, nameof(imgData)))
        {
            await engine.AddImageSourceFromOwnedBufferAsync("owned-img-src", quad, owned2, CancellationToken.None);
        }

        using (var owned3 = OwnedRgbaBuffer.CreatePremultipliedCopy(in imgData, nameof(imgData)))
        {
            await engine.UpdateImageSourceFromOwnedBufferAsync("owned-img-src", owned3, CancellationToken.None);
        }

        // Regression #1 (review finding): Pre-MapReady SetPadding(P2) after FitBounds(padding: P1) overrides P1 on flush.
        var padApi = new Tier2FakeNativeApi();
        using (var padEngine = new NativeMapLibreEngine(MapLibreOptions.Default, padApi, useAppleIoSurface: false))
        {
            var pad1 = new MapEdgeInsets(Top: 1, Right: 2, Bottom: 3, Left: 4);
            var pad2 = new MapEdgeInsets(Top: 11, Right: 22, Bottom: 33, Left: 44);
            padEngine.FitBounds(bounds, padding: pad1, maxZoom: null, bearing: 0.0, pitch: 0.0, durationMs: 0);
            padEngine.SetPadding(pad2, durationMs: 0);
            MlnCompletionResult okPad = CreateOkResult();
            padEngine.HandleMapCreatedCompletion(in okPad);
            padEngine.DrainEventsOnUiThread();

            Assert.True(padApi.LastFitUpdate.Fit.Fields.HasFlag(MlnCameraFitOptionFields.Padding));
            Assert.Equal(11.0, padApi.LastFitUpdate.Fit.Padding.Top);
            Assert.Equal(44.0, padApi.LastFitUpdate.Fit.Padding.Left);
            Assert.Equal(33.0, padApi.LastFitUpdate.Fit.Padding.Bottom);
            Assert.Equal(22.0, padApi.LastFitUpdate.Fit.Padding.Right);
        }

        // Regression #2 (review finding): Managed exception during dispatch does not leak completion slots.
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            engine.QueryRenderedFeaturesAsync(10f, 20f, new string[] { null! }, filterJson: null));

        // Regression #3 (review finding): Stale DeactivateTransformSlot token never wipes a reused slot's live callback.
        var slotApi = new Tier2FakeNativeApi();
        int staleToken = MapLibreNativeCallbacks.AllocateTransformSlot(slotApi, (MapHttpHeaderTransformCallback)(static (_, _) => null));
        MapLibreNativeCallbacks.ReleaseTransformSlot((nint)staleToken);
        bool freshInvoked = false;
        int freshToken = MapLibreNativeCallbacks.AllocateTransformSlot(slotApi, (MapHttpHeaderTransformCallback)((_, _) =>
        {
            freshInvoked = true;
            return null;
        }));
        MapLibreNativeCallbacks.DeactivateTransformSlot(staleToken);
        Assert.Equal(MlnStatus.Ok, InvokeHeaderTransform((nint)freshToken, MlnResourceKind.Tile, "https://example.test/x"));
        Assert.True(freshInvoked);
        MapLibreNativeCallbacks.ReleaseTransformSlot((nint)freshToken);
    }

    private static unsafe MlnStatus InvokeHeaderTransform(nint userData, MlnResourceKind kind, string url)
    {
        byte[] urlBytes = Encoding.UTF8.GetBytes(url);
        MlnHttpHeaderTransformResponse dummyResp = default;
        fixed (byte* uPtr = urlBytes)
        {
            MlnBufferView uView = MlnBufferView.FromPointer(uPtr, urlBytes.Length);
            return MapLibreNativeCallbacks.InvokeHttpHeaderTransformForTesting(userData, kind, uView, &dummyResp);
        }
    }

    private static unsafe void InvokeResourceTransform(nint userData, MlnResourceKind kind, string url, ulong requestHandle)
    {
        byte[] urlBytes = Encoding.UTF8.GetBytes(url);
        fixed (byte* uPtr = urlBytes)
        {
            MlnBufferView uView = MlnBufferView.FromPointer(uPtr, urlBytes.Length);
            MapLibreNativeCallbacks.InvokeResourceTransformForTesting(userData, kind, uView, requestHandle);
        }
    }

    private static unsafe MlnCompletionResult CreateOkResult() =>
        new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };

    private static unsafe void EmitTier2PayloadEvents(int engineToken, string imageId, string sourceId)
    {
        byte[] imgBytes = Encoding.UTF8.GetBytes(imageId);
        byte[] srcBytes = Encoding.UTF8.GetBytes(sourceId);
        fixed (byte* iPtr = imgBytes)
        fixed (byte* sPtr = srcBytes)
        {
            MlnRuntimeEvent* evs = stackalloc MlnRuntimeEvent[2];
            evs[0] = new MlnRuntimeEvent
            {
                Type = MlnRuntimeEventType.MapStyleImageMissing,
                PayloadType = MlnRuntimeEventPayloadType.StyleImage,
                StyleImage = new MlnRuntimeEventStyleImage { ImageId = MlnBufferView.FromPointer(iPtr, imgBytes.Length) },
            };
            evs[1] = new MlnRuntimeEvent
            {
                Type = MlnRuntimeEventType.MapSourceChanged,
                PayloadType = MlnRuntimeEventPayloadType.SourceChanged,
                SourceChanged = new MlnRuntimeEventSourceChanged { SourceId = MlnBufferView.FromPointer(sPtr, srcBytes.Length) },
            };
            MlnEventBatchView batch = new()
            {
                Size = (uint)sizeof(MlnEventBatchView),
                EventSize = (uint)sizeof(MlnRuntimeEvent),
                Events = (byte*)evs,
                EventCount = 2,
            };
            MapLibreNativeCallbacks.InvokeRuntimeEventBatchForTesting(engineToken, &batch);
        }
    }
}
