using System.Runtime.InteropServices;
using System.Text;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c3aMapLibreTier1NativeTests
{
    private sealed unsafe class Tier1FakeNativeApi : IMapLibreNativeApi
    {
        public MlnCompletion MapCreatedCompletion;
        public MlnCompletion SessionAttachedCompletion;
        public readonly List<string> CallLog = new();
        public MlnBoundOptions LastBounds;
        public int SetBoundsCount;
        public bool FailSetBoundsCompletion;
        public bool FailSetBoundsDispatch;
        public string? LastLayerPropLayerId;
        public string? LastLayerPropName;
        public string? LastLayerPropValue;
        public string? NextGetLayerPropValue;
        public bool NextGetLayerPropNull;
        public string? LastMoveLayerBeforeId;
        public MlnFeatureIdType LastFeatureIdType;
        public string? LastFeatureIdString;
        public long LastFeatureIdInt;
        public ulong LastFeatureIdUInt;
        public double LastFeatureIdDouble;
        public string? LastFeatureStateKey;
        public string? LastFeatureStateJson;
        public string NextGetFeatureStateJson = """{"hover":true}""";
        public bool UseOversizedStrides;
        public bool UseUndersizedStrides;
        public bool DeferAsyncCompletions;
        public bool CompleteWithNativeCancelled;
        public readonly List<int> DeferredCompletionSlots = new();

        public uint CVersion() => MapLibreNativeLoader.ExpectedCAbiVersion;
        public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic) { *outRuntime = 1; return MlnStatus.Ok; }
        public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { *outMap = 2; MapCreatedCompletion = *completion; return MlnStatus.Ok; }
        public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAttach(ulong map, MlnRenderTarget* target, ulong device, MlnRenderSessionAttachOptions* options, ulong* outSession, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { *outSession = 3; SessionAttachedCompletion = *completion; return MlnStatus.Ok; }
        public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CallLog.Add($"resize:{extent.Width}x{extent.Height}"); return MlnStatus.Ok; }
        public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void RenderFrameBatchRelease(ulong batch) { }
        public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.NotFound;
        public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic) { *outLength = 0; return MlnStatus.Ok; }
        public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic) { *outProjection = 9; return MlnStatus.Ok; }
        public void MapProjectionRelease(ulong projection) { }
        public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic) { outPoint->X = 100; outPoint->Y = 100; return MlnStatus.Ok; }
        public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic) { *outOccluded = 0; return MlnStatus.Ok; }
        public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic) { outCoordinate->Latitude = 50.0; outCoordinate->Longitude = 20.0; return MlnStatus.Ok; }
        public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic) { *outMetersPerPixel = 10.0; return MlnStatus.Ok; }
        public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CallLog.Add("update_camera"); return MlnStatus.Ok; }
        public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionQueryRenderedFeatures(ulong session, MlnRenderedQueryGeometry* geometry, MlnRenderedFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            SetBoundsCount++;
            LastBounds = *options;
            CallLog.Add($"set_bounds:{options->Fields}");
            if (FailSetBoundsDispatch)
            {
                FailSetBoundsDispatch = false;
                return MlnStatus.InvalidArgument;
            }

            if (FailSetBoundsCompletion)
            {
                FailSetBoundsCompletion = false;
                byte[] msg = "bounds invalid"u8.ToArray();
                fixed (byte* p = msg)
                {
                    var err = new MlnCompletionResult
                    {
                        Size = (uint)sizeof(MlnCompletionResult),
                        Status = MlnStatus.InvalidArgument,
                        Diagnostic = MlnBufferView.FromPointer(p, msg.Length),
                    };
                    MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                }

                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("get_bounds");
            if (DeferAsyncCompletions)
            {
                DeferredCompletionSlots.Add((int)completion->UserData);
                return MlnStatus.Ok;
            }

            if (CompleteWithNativeCancelled)
            {
                var cancelled = new MlnCompletionResult { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Cancelled };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in cancelled);
                return MlnStatus.Ok;
            }

            var bounds = new MlnLatLngBounds
            {
                Southwest = new MlnLatLng { Latitude = 49.9, Longitude = 19.8 },
                Northeast = new MlnLatLng { Latitude = 50.2, Longitude = 20.1 },
            };
            var res = new MlnCompletionResult
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&bounds,
                ValueSize = (uint)sizeof(MlnLatLngBounds),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("camera_for_bounds");
            MlnCameraOptions cam = MlnCameraOptions.Create();
            // Intentionally set only Center + Zoom to verify fallback to _renderedCamera for Bearing/Pitch!
            cam.Fields = MlnCameraOptionFields.Center | MlnCameraOptionFields.Zoom;
            cam.Center = new MlnLatLng { Latitude = 50.05, Longitude = 19.95 };
            cam.Zoom = 13.25;
            var res = new MlnCompletionResult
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

        public MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("list_layers");
            byte[] id0 = "bg"u8.ToArray();
            byte[] type0 = "background"u8.ToArray();
            byte[] id1 = "roads"u8.ToArray();
            byte[] type1 = "line"u8.ToArray();
            byte[] src1 = "openmaptiles"u8.ToArray();
            byte[] sl1 = "transportation"u8.ToArray();

            int stride = sizeof(MlnStyleLayerInfo) + (UseOversizedStrides ? 16 : 0);
            uint reportedValueSize = UseUndersizedStrides ? (uint)(sizeof(MlnStyleLayerInfo) - 4) : (uint)stride;
            byte[] buf = new byte[stride * 2];
            fixed (byte* bPtr = buf)
            fixed (byte* id0Ptr = id0)
            fixed (byte* type0Ptr = type0)
            fixed (byte* id1Ptr = id1)
            fixed (byte* type1Ptr = type1)
            fixed (byte* src1Ptr = src1)
            fixed (byte* sl1Ptr = sl1)
            {
                MlnStyleLayerInfo* l0 = (MlnStyleLayerInfo*)bPtr;
                l0->Id = MlnBufferView.FromPointer(id0Ptr, id0.Length);
                l0->Type = MlnBufferView.FromPointer(type0Ptr, type0.Length);
                l0->MinZoom = 0.0;
                l0->MaxZoom = 24.0;
                l0->Visibility = MlnStyleLayerVisibility.Visible;

                MlnStyleLayerInfo* l1 = (MlnStyleLayerInfo*)(bPtr + stride);
                l1->Id = MlnBufferView.FromPointer(id1Ptr, id1.Length);
                l1->Type = MlnBufferView.FromPointer(type1Ptr, type1.Length);
                l1->SourceId = MlnBufferView.FromPointer(src1Ptr, src1.Length);
                l1->SourceLayer = MlnBufferView.FromPointer(sl1Ptr, sl1.Length);
                l1->MinZoom = 4.0;
                l1->MaxZoom = 22.0;
                l1->Visibility = MlnStyleLayerVisibility.None;

                var res = new MlnCompletionResult
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = bPtr,
                    ValueSize = reportedValueSize,
                    ValueCount = 2,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("list_sources");
            byte[] id0 = "openmaptiles"u8.ToArray();
            byte[] url0 = "https://maps.spotgide.com/data/v3.json"u8.ToArray();
            byte[] attr0 = "© OpenMapTiles"u8.ToArray();
            byte[] id1 = "route"u8.ToArray();

            int stride = sizeof(MlnStyleSourceInfo) + (UseOversizedStrides ? 24 : 0);
            uint reportedValueSize = UseUndersizedStrides ? (uint)(sizeof(MlnStyleSourceInfo) - 4) : (uint)stride;
            byte[] buf = new byte[stride * 2];
            fixed (byte* bPtr = buf)
            fixed (byte* id0Ptr = id0)
            fixed (byte* url0Ptr = url0)
            fixed (byte* attr0Ptr = attr0)
            fixed (byte* id1Ptr = id1)
            {
                MlnStyleSourceInfo* s0 = (MlnStyleSourceInfo*)bPtr;
                s0->Id = MlnBufferView.FromPointer(id0Ptr, id0.Length);
                s0->Type = MlnStyleSourceType.Vector;
                s0->IsVolatile = 0;
                s0->Attribution = MlnBufferView.FromPointer(attr0Ptr, attr0.Length);
                s0->Url = MlnBufferView.FromPointer(url0Ptr, url0.Length);

                MlnStyleSourceInfo* s1 = (MlnStyleSourceInfo*)(bPtr + stride);
                s1->Id = MlnBufferView.FromPointer(id1Ptr, id1.Length);
                s1->Type = MlnStyleSourceType.GeoJson;
                s1->IsVolatile = 1;

                var res = new MlnCompletionResult
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = bPtr,
                    ValueSize = reportedValueSize,
                    ValueCount = 2,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastMoveLayerBeforeId = beforeLayerId.Size > 0 ? beforeLayerId.DecodeUtf8() : null;
            CallLog.Add($"move_layer:{layerId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastLayerPropLayerId = layerId.DecodeUtf8();
            LastLayerPropName = propertyName.DecodeUtf8();
            LastLayerPropValue = valueJson.DecodeUtf8();
            CallLog.Add($"set_layer_prop:{LastLayerPropLayerId}.{LastLayerPropName}={LastLayerPropValue}");
            if (DeferAsyncCompletions)
            {
                DeferredCompletionSlots.Add((int)completion->UserData);
                return MlnStatus.Ok;
            }

            if (CompleteWithNativeCancelled)
            {
                var cancelled = new MlnCompletionResult { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Cancelled };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in cancelled);
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"get_layer_prop:{layerId.DecodeUtf8()}.{propertyName.DecodeUtf8()}");
            if (NextGetLayerPropNull)
            {
                var empty = new MlnCompletionResult { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, Value = null, ValueCount = 0 };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in empty);
                return MlnStatus.Ok;
            }

            byte[] val = Encoding.UTF8.GetBytes(NextGetLayerPropValue ?? "\"#FF0000\"");
            fixed (byte* p = val)
            {
                MlnBufferView view = MlnBufferView.FromPointer(p, val.Length);
                var res = new MlnCompletionResult
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&view,
                    ValueSize = (uint)sizeof(MlnBufferView),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CaptureSelector(selector);
            LastFeatureStateJson = stateJson.DecodeUtf8();
            CallLog.Add($"set_feature_state:{LastFeatureIdType}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CaptureSelector(selector);
            byte[] val = Encoding.UTF8.GetBytes(NextGetFeatureStateJson);
            fixed (byte* p = val)
            {
                MlnBufferView view = MlnBufferView.FromPointer(p, val.Length);
                var res = new MlnCompletionResult
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&view,
                    ValueSize = (uint)sizeof(MlnBufferView),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CaptureSelector(selector);
            LastFeatureStateKey = selector->StateKey.Size > 0 ? selector->StateKey.DecodeUtf8() : null;
            CallLog.Add($"remove_feature_state:{LastFeatureStateKey ?? "*"}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionQuerySourceFeatures(ulong session, MlnBufferView sourceId, MlnSourceFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void ResourceTransformRequestRelease(ulong request) { }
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

        private void CaptureSelector(MlnFeatureStateSelector* selector)
        {
            LastFeatureIdType = selector->FeatureId.Type;
            LastFeatureIdString = selector->FeatureId.Type == MlnFeatureIdType.String ? selector->FeatureId.Data.StringValue.DecodeUtf8() : null;
            LastFeatureIdInt = selector->FeatureId.Data.IntValue;
            LastFeatureIdUInt = selector->FeatureId.Data.UIntValue;
            LastFeatureIdDouble = selector->FeatureId.Data.DoubleValue;
        }

        private static void CompleteOk(MlnCompletion* completion)
        {
            MlnCompletionResult ok = CreateOkResult();
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in ok);
        }
    }

    private static unsafe void AssertVerifiedStructSizes()
    {
        // Compiler-verified clang -std=c23 64-bit struct sizes (§4)
        Assert.Equal(72, sizeof(MlnBoundOptions));
        Assert.Equal(16, sizeof(MlnFeatureIdData));
        Assert.Equal(24, sizeof(MlnFeatureId));
        Assert.Equal(80, sizeof(MlnFeatureStateSelector));
        Assert.Equal(88, sizeof(MlnStyleLayerInfo));
        Assert.Equal(40, sizeof(MlnStyleSourceTileInfo));
        Assert.Equal(232, sizeof(MlnStyleSourceInfo));
        Assert.Equal(12, sizeof(MlnRuntimeEventCameraChange));
        Assert.Equal(120, sizeof(MlnRuntimeEvent));
        Assert.Equal(48, (int)Marshal.OffsetOf<MlnRuntimeEvent>(nameof(MlnRuntimeEvent.CameraChange)));
    }

    private static unsafe MlnCompletionResult CreateOkResult() =>
        new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };

    // Must-Fail #8: Exact C-ABI struct sizes, strided array decode, nullable MlnBufferView*, offset-48 CameraChange & single-fire OnLoad.
    [Fact]
    public async Task M5c3a_NativeAbi_StructSizes_StridedDecode_NullableBuffer_And_OnLoad()
    {
        AssertVerifiedStructSizes();

        var api = new Tier1FakeNativeApi { UseOversizedStrides = true };
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);
        using var ctrl = new MapLibreController(engineFactory: _ => engine);

        int loadedCount = 0;
        int errorCount = 0;
        ctrl.Loaded += () => loadedCount++;
        ctrl.Error += _ => errorCount++;

        // Complete map create & session attach
        MlnCompletionResult ok = CreateOkResult();
        engine.HandleMapCreatedCompletion(in ok);
        engine.HandleSessionAttachedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        // Style #1 fails, Style #2 finishes -> OnLoad fires strictly once; subsequent MapLoadingFinished does NOT re-fire OnLoad!
        MlnRuntimeEvent failEv = new() { Type = MlnRuntimeEventType.MapLoadingFailed };
        engine.HandleRuntimeEvent(in failEv);
        engine.DrainEventsOnUiThread();
        Assert.Equal(1, errorCount);
        Assert.Equal(0, loadedCount);
        Assert.False(ctrl.IsLoaded);

        MlnRuntimeEvent loadEv = new() { Type = MlnRuntimeEventType.MapLoadingFinished };
        engine.HandleRuntimeEvent(in loadEv);
        engine.DrainEventsOnUiThread();
        Assert.Equal(1, loadedCount);
        Assert.True(ctrl.IsLoaded);

        engine.HandleRuntimeEvent(in loadEv);
        engine.DrainEventsOnUiThread();
        Assert.Equal(1, loadedCount);

        // CameraWillChange / CameraDidChange at offset 48 gated by PayloadType == CameraChange
        var observedEvents = new List<MapLibreEngineEvent>();
        engine.AttachHost(null, e => observedEvents.Add(e));
        MlnRuntimeEvent willEv = new()
        {
            Type = MlnRuntimeEventType.MapCameraWillChange,
            PayloadType = MlnRuntimeEventPayloadType.CameraChange,
            CameraChange = new MlnRuntimeEventCameraChange { Mode = MlnCameraChangeMode.Animated },
        };
        MlnRuntimeEvent didEv = new()
        {
            Type = MlnRuntimeEventType.MapCameraDidChange,
            PayloadType = MlnRuntimeEventPayloadType.None, // should default animated=false
        };
        engine.HandleRuntimeEvent(in willEv);
        engine.HandleRuntimeEvent(in didEv);
        engine.DrainEventsOnUiThread();
        Assert.Contains(observedEvents, e => e.Kind == MapLibreEngineEventKind.CameraWillChange && e.IsAnimated);
        Assert.Contains(observedEvents, e => e.Kind == MapLibreEngineEventKind.CameraDidChange && !e.IsAnimated);

        // Strided ListLayersAsync & ListSourcesAsync (oversized stride > sizeof(T))
        IReadOnlyList<MapStyleLayerInfo> layers = await engine.ListLayersAsync();
        Assert.Equal(2, layers.Count);
        Assert.Equal("bg", layers[0].Id);
        Assert.True(layers[0].Visible);
        Assert.Equal("roads", layers[1].Id);
        Assert.Equal("openmaptiles", layers[1].SourceId);
        Assert.Equal("transportation", layers[1].SourceLayer);
        Assert.False(layers[1].Visible);

        IReadOnlyList<MapStyleSourceInfo> sources = await engine.ListSourcesAsync();
        Assert.Equal(2, sources.Count);
        Assert.Equal(MapStyleSourceKind.Vector, sources[0].Kind);
        Assert.Equal("© OpenMapTiles", sources[0].Attribution);
        Assert.Equal(MapStyleSourceKind.GeoJson, sources[1].Kind);
        Assert.True(sources[1].IsVolatile);

        // Nullable MlnBufferView* decoding for GetLayerPropertyAsync & GetFeatureStateAsync
        api.NextGetLayerPropNull = true;
        Assert.Null(await engine.GetLayerPropertyAsync("roads", "line-dasharray"));
        api.NextGetLayerPropNull = false;
        api.NextGetLayerPropValue = "\"rgba(255,0,0,1)\"";
        Assert.Equal("\"rgba(255,0,0,1)\"", await engine.GetLayerPropertyAsync("roads", "line-color"));

        // Null reset sends "null" JSON
        await engine.SetLayerPropertyAsync("roads", "filter", null);
        Assert.Equal("null", api.LastLayerPropValue);
        await engine.MoveLayerAsync("roads", "bg");
        Assert.Equal("bg", api.LastMoveLayerBeforeId);
    }

    [Fact]
    public async Task M5c3a_NativeEngine_PreMapReady_BoundsMerge_QueryDeferral_And_FeatureStateAllIdKinds()
    {
        var api = new Tier1FakeNativeApi();
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);

        var errors = new List<string>();
        engine.AttachHost(null, ev =>
        {
            if (ev.Kind == MapLibreEngineEventKind.Error && ev.Message is not null)
            {
                errors.Add(ev.Message);
            }
        });

        // Pre-MapReady partial bounds merge + exclusivity (MaxBounds then ClearMaxBounds -> Unbounded only!)
        engine.SetBounds(new MapCameraBoundsOptions { MaxBounds = new GeoBounds(49.0, 14.0, 55.0, 24.5), MinZoom = 4.0 });
        engine.SetBounds(new MapCameraBoundsOptions { ClearMaxBounds = true, MaxZoom = 18.0 });
        engine.SetViewportSize(800f, 600f, 2f); // sets _hasPendingResize = true before session attach

        // Pre-MapReady geometry queries defer until BOTH MapReady AND pending resize flushed on SessionAttached!
        Task<GeoBounds> boundsTask = engine.GetBoundsAsync();
        Task<MapCameraState> fitTask = engine.CameraForBoundsAsync(new GeoBounds(50.0, 19.9, 50.1, 20.0), paddingPt: 20f, maxZoom: 16.0, bearing: 15.0, pitch: 30.0);
        Assert.False(boundsTask.IsCompleted);
        Assert.False(fitTask.IsCompleted);

        MlnCompletionResult ok = CreateOkResult();
        engine.HandleMapCreatedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        // Bounds flushed on MapReady with Unbounded | MinZoom | MaxZoom (NOT Bounds!)
        Assert.Equal(1, api.SetBoundsCount);
        Assert.True((api.LastBounds.Fields & MlnBoundOptionFields.Unbounded) != 0);
        Assert.True((api.LastBounds.Fields & MlnBoundOptionFields.Bounds) == 0);
        Assert.Equal(4.0, api.LastBounds.MinZoom);
        Assert.Equal(18.0, api.LastBounds.MaxZoom);
        // Queries wait for SessionAttached because _hasPendingResize was set!
        Assert.False(boundsTask.IsCompleted);

        engine.HandleSessionAttachedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        GeoBounds visible = await boundsTask;
        Assert.Equal(49.9, visible.MinLatitude, precision: 3);
        MapCameraState fit = await fitTask;
        Assert.Equal(50.05, fit.Center.Latitude, precision: 3);
        Assert.Equal(13.25, fit.Zoom, precision: 3);

        // SetBounds error completion & dispatch error both route to Error event
        api.FailSetBoundsCompletion = true;
        engine.SetBounds(new MapCameraBoundsOptions { MinPitch = 10.0 });
        engine.DrainEventsOnUiThread();
        api.FailSetBoundsDispatch = true;
        engine.SetBounds(new MapCameraBoundsOptions { MaxPitch = 50.0 });
        engine.DrainEventsOnUiThread();
        Assert.Equal(2, errors.Count);

        // All 4 MapFeatureId kinds across Set/Get/Remove
        await engine.SetFeatureStateAsync(new MapFeatureTarget("src", MapFeatureId.FromString("feat-a"), "buildings"), """{"a":1}""");
        Assert.Equal(MlnFeatureIdType.String, api.LastFeatureIdType);
        Assert.Equal("feat-a", api.LastFeatureIdString);

        await engine.SetFeatureStateAsync(new MapFeatureTarget("src", MapFeatureId.FromInt64(-42)), """{"b":2}""");
        Assert.Equal(MlnFeatureIdType.Int, api.LastFeatureIdType);
        Assert.Equal(-42L, api.LastFeatureIdInt);

        await engine.SetFeatureStateAsync(new MapFeatureTarget("src", MapFeatureId.FromUInt64(99UL)), """{"c":3}""");
        Assert.Equal(MlnFeatureIdType.UInt, api.LastFeatureIdType);
        Assert.Equal(99UL, api.LastFeatureIdUInt);

        string got = await engine.GetFeatureStateAsync(new MapFeatureTarget("src", MapFeatureId.FromDouble(3.5)));
        Assert.Equal(MlnFeatureIdType.Double, api.LastFeatureIdType);
        Assert.Equal(3.5, api.LastFeatureIdDouble);
        Assert.Contains("hover", got, StringComparison.Ordinal);

        await engine.RemoveFeatureStateAsync(new MapFeatureTarget("src", MapFeatureId.FromString("feat-a")), "a");
        Assert.Equal("a", api.LastFeatureStateKey);
    }

    [Fact]
    public async Task M5c3a_NativeEngine_Dispose_And_Cancel_PreReadyQueries_And_RejectUndersizedStrides()
    {
        var api = new Tier1FakeNativeApi();
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);

        using var cts = new CancellationTokenSource();
        Task<GeoBounds> cancelledQuery = engine.GetBoundsAsync(cts.Token);
        cts.Cancel();
        OperationCanceledException oce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledQuery);
        Assert.Equal(cts.Token, oce.CancellationToken);

        Task<GeoBounds> pending = engine.GetBoundsAsync();
        Assert.False(pending.IsCompleted);
        engine.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);

        // Undersized ValueSize in ListLayers / ListSources must throw InvalidOperationException rather than OOB-read.
        var api2 = new Tier1FakeNativeApi { UseUndersizedStrides = true };
        using var engine2 = new NativeMapLibreEngine(MapLibreOptions.Default, api2, useAppleIoSurface: false);
        MlnCompletionResult ok = CreateOkResult();
        engine2.HandleMapCreatedCompletion(in ok);
        engine2.HandleSessionAttachedCompletion(in ok);
        engine2.DrainEventsOnUiThread();

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine2.ListLayersAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine2.ListSourcesAsync());
    }

    [Fact]
    public async Task M5c3a_NativeEngine_PostDispatchCancellation_And_NativeCancelledStatus_MapToCanceled()
    {
        var api = new Tier1FakeNativeApi { DeferAsyncCompletions = true };
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);
        MlnCompletionResult ok = CreateOkResult();
        engine.HandleMapCreatedCompletion(in ok);
        engine.HandleSessionAttachedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        // 1. Post-dispatch cancellation cancels pending RunAsyncQuery and RunAsyncCommand immediately with caller's token.
        using var queryCts = new CancellationTokenSource();
        Task<GeoBounds> pendingQuery = engine.GetBoundsAsync(queryCts.Token);
        Assert.False(pendingQuery.IsCompleted);

        using var cmdCts = new CancellationTokenSource();
        Task pendingCmd = engine.SetLayerPropertyAsync("roads", "line-width", "4", cmdCts.Token);
        Assert.False(pendingCmd.IsCompleted);

        Assert.Equal(2, api.DeferredCompletionSlots.Count);
        queryCts.Cancel();
        cmdCts.Cancel();

        OperationCanceledException queryOce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingQuery);
        Assert.Equal(queryCts.Token, queryOce.CancellationToken);
        OperationCanceledException cmdOce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingCmd);
        Assert.Equal(cmdCts.Token, cmdOce.CancellationToken);

        // Late native completions arriving after slot cancellation must be safe no-ops.
        for (int i = 0; i < api.DeferredCompletionSlots.Count; i++)
        {
            MapLibreNativeCallbacks.InvokeCompletionForTesting(api.DeferredCompletionSlots[i], in ok);
        }

        // 2. Native MlnStatus.Cancelled while engine is alive maps to OperationCanceledException (not InvalidOperationException).
        api.DeferAsyncCompletions = false;
        api.CompleteWithNativeCancelled = true;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.GetBoundsAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.SetLayerPropertyAsync("roads", "line-width", "6"));

        // 3. Disposing engine while async operations are pending still faults with ObjectDisposedException.
        api.CompleteWithNativeCancelled = false;
        api.DeferAsyncCompletions = true;
        Task<GeoBounds> inFlightOnDispose = engine.GetBoundsAsync();
        Assert.False(inFlightOnDispose.IsCompleted);
        engine.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => inFlightOnDispose);
    }

    [Fact]
    public async Task M5c3a_Controller_PostStyleLoadForwarding_PreservesCallerCancellationToken()
    {
        var api = new Tier1FakeNativeApi { DeferAsyncCompletions = true };
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);
        using var ctrl = new MapLibreController(engineFactory: _ => engine);

        MlnCompletionResult ok = CreateOkResult();
        engine.HandleMapCreatedCompletion(in ok);
        engine.HandleSessionAttachedCompletion(in ok);
        engine.DrainEventsOnUiThread();

        // Queue a style mutation before StyleLoaded; cancel AFTER StyleLoaded flushes into ForwardCompletionAsync.
        using var cts = new CancellationTokenSource();
        Task pending = ctrl.SetPaintPropertyAsync("roads", "line-width", "5", cts.Token);
        Assert.False(pending.IsCompleted);

        var styleLoaded = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapStyleLoaded };
        engine.HandleRuntimeEvent(in styleLoaded);
        engine.DrainEventsOnUiThread();

        Assert.Single(api.DeferredCompletionSlots);
        Assert.False(pending.IsCompleted);

        cts.Cancel();
        OperationCanceledException oce = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(cts.Token, oce.CancellationToken);
    }
}
