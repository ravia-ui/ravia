using System.Runtime.CompilerServices;
using System.Text;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c2NativeEngineUnitTests
{
    private sealed unsafe class FakeNativeApi : IMapLibreNativeApi
    {
        public uint VersionToReturn = 0;
        public List<string> CallLog { get; } = [];
        public MlnRenderSessionAttachOptions LastAttachOptions;
        public MlnCompletion LastMapCreatedCompletion;
        public MlnCompletion LastSessionAttachedCompletion;
        public MlnCompletion LastReadTextureCompletion;
        public MlnRuntimeEventHandler LastEventHandler;

        public ulong NextSessionId = 200;
        public ulong NextFrameId = 300;
        public ulong NextProjId = 400;
        public int AcquiredReleaseCount;
        public List<ulong> ReleasedFrames { get; } = [];
        public List<(string SourceId, string Op)> GeoJsonOps { get; } = [];
        public string? LastRootPropName;
        public string? LastRootPropValue;
        public MlnCameraDeltaFields LastCameraDeltaFields;
        public byte LastTileCacheEnabled;
        public ulong LastMaxAmbientCacheBytes;
        public uint LastPrefetchZoomDelta;

        public bool FailNextDemandWithTargetLost;
        public bool FailNextDemandWithBusy;
        public bool FailNextDrainWithFailedDisposition;
        public MlnRenderFrameResult NextFrameResult;
        public bool NextProjectionOccluded;
        public nint NextIoSurfacePtr = 0x123456;
        public bool FailNextAddGeoJson;
        public bool FailRuntimeCreate;
        public bool FailSetEventHandler;
        public bool FailCreateMap;
        public bool FailMapAttach;
        public bool FailGetIoSurface;
        public bool FailQueryDispatch;
        public bool CompleteQueryWithError;
        public bool CompleteQueryEmpty;
        public bool CompleteAddLayerWithError;
        public bool LeaveAddLayerPending;
        public bool LeaveQueryPending;
        public MlnStatus? NextReadTextureStatus;

        public FakeNativeApi()
        {
            NextFrameResult = MlnRenderFrameResult.Create();
            NextFrameResult.Disposition = MlnRenderResult.Rendered;
            NextFrameResult.View.Camera.Center = new MlnLatLng { Latitude = 50.0647, Longitude = 19.9450 };
            NextFrameResult.View.Camera.Zoom = 12.5;
            NextFrameResult.View.Camera.Pitch = 30.0;
            NextFrameResult.View.Camera.Bearing = -10.0;
            NextFrameResult.View.Extent = new MlnLogicalExtent { Width = 512, Height = 512, ScaleFactor = 2.0 };
            NextFrameResult.View.Projection.To = MlnProjectionType.Mercator;
        }

        public uint CVersion() => VersionToReturn;

        public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_create");
            if (FailRuntimeCreate)
            {
                return MlnStatus.NativeError;
            }

            *outRuntime = 10;
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_set_event_handler");
            if (FailSetEventHandler)
            {
                return MlnStatus.NativeError;
            }

            LastEventHandler = *handler;
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastMaxAmbientCacheBytes = sizeBytes;
            CallLog.Add($"set_max_ambient_cache:{sizeBytes}");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("runtime_create_map");
            LastTileCacheEnabled = options->TileCacheEnabled;
            if (FailCreateMap)
            {
                return MlnStatus.NativeError;
            }

            LastMapCreatedCompletion = *completion;
            *outMap = 100;
            return MlnStatus.Ok;
        }

        public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("map_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus MapAttach(
            ulong map,
            MlnRenderTarget* target,
            ulong device,
            MlnRenderSessionAttachOptions* options,
            ulong* outSession,
            MlnCompletion* completion,
            MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"map_attach:{target->Kind}");
            if (FailMapAttach)
            {
                return MlnStatus.NativeError;
            }

            LastAttachOptions = *options;
            LastSessionAttachedCompletion = *completion;
            *outSession = NextSessionId++;
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("session_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"session_resize:{extent.Width}x{extent.Height}");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("demand_frame");
            if (FailNextDemandWithTargetLost)
            {
                FailNextDemandWithTargetLost = false;
                return MlnStatus.TargetLost;
            }

            if (FailNextDemandWithBusy)
            {
                FailNextDemandWithBusy = false;
                return MlnStatus.Busy;
            }

            return MlnStatus.Ok;
        }

        private MlnRenderFrameResult _batchResultStorage;

        public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("drain_frame_results");
            if (outView is null || outView->Size < (uint)sizeof(MlnRenderFrameBatchView))
            {
                return MlnStatus.InvalidArgument;
            }
            _batchResultStorage = NextFrameResult;
            if (FailNextDrainWithFailedDisposition)
            {
                FailNextDrainWithFailedDisposition = false;
                _batchResultStorage.Disposition = MlnRenderResult.Failed;
            }

            *outBatch = 900;
            outView->Size = (uint)sizeof(MlnRenderFrameBatchView);
            outView->ResultSize = (uint)sizeof(MlnRenderFrameResult);
            outView->ResultCount = 1;
            outView->Results = (byte*)Unsafe.AsPointer(ref _batchResultStorage);
            return MlnStatus.Ok;
        }

        public void RenderFrameBatchRelease(ulong batch) => CallLog.Add("batch_release");

        public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("acquire_frame");
            *outFrame = NextFrameId++;
            return MlnStatus.Ok;
        }

        public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic)
        {
            *outResult = NextFrameResult;
            return MlnStatus.Ok;
        }

        public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic)
        {
            if (FailGetIoSurface)
            {
                return MlnStatus.NativeError;
            }

            outFrame->Width = 64;
            outFrame->Height = 64;
            outFrame->ScaleFactor = 2.0;
            outFrame->Surface = NextIoSurfacePtr;
            return MlnStatus.Ok;
        }

        public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic)
        {
            AcquiredReleaseCount++;
            ReleasedFrames.Add(frame);
            CallLog.Add($"acquired_frame_release:{frame}");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("read_texture");
            LastReadTextureCompletion = *completion;
            if (NextReadTextureStatus is MlnStatus forced)
            {
                NextReadTextureStatus = null;
                return forced;
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic)
        {
            outSnapshot->State = MlnRenderSessionState.Failed;
            outSnapshot->FailureStatus = MlnStatus.TargetLost;
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic)
        {
            byte[] msg = Encoding.UTF8.GetBytes("simulated target lost");
            int n = Math.Min(msg.Length, (int)capacity);
            msg.AsSpan(0, n).CopyTo(new Span<byte>(outMessage, n));
            *outLength = (nuint)n;
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("reduce_memory_use");
            return MlnStatus.Ok;
        }

        public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("projection_create");
            *outProjection = NextProjId++;
            return MlnStatus.Ok;
        }

        public void MapProjectionRelease(ulong projection) => CallLog.Add("projection_release");

        public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic)
        {
            outPoint->X = 256.0 + (coordinate.Longitude - 19.9450) * 100.0;
            outPoint->Y = 256.0 - (coordinate.Latitude - 50.0647) * 100.0;
            return MlnStatus.Ok;
        }

        public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic)
        {
            *outOccluded = NextProjectionOccluded ? (byte)1 : (byte)0;
            return MlnStatus.Ok;
        }

        public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic)
        {
            outCoordinate->Latitude = 50.0647;
            outCoordinate->Longitude = 19.9450;
            return MlnStatus.Ok;
        }

        public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic)
        {
            *outMetersPerPixel = 12.5;
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_style_url:{url.DecodeUtf8()}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("set_style_json");
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastRootPropName = propertyName.DecodeUtf8();
            LastRootPropValue = valueJson.DecodeUtf8();
            CallLog.Add($"set_root_prop:{LastRootPropName}={LastRootPropValue}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"update_camera:{update->Mode}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastCameraDeltaFields = delta->Fields;
            CallLog.Add("apply_camera_delta");
            return MlnStatus.Ok;
        }

        public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("cancel_transitions");
            return MlnStatus.Ok;
        }

        public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("fit_bounds");
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("set_bounds");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("get_bounds");
            var bounds = new MlnLatLngBounds
            {
                Southwest = new MlnLatLng { Latitude = 49.5, Longitude = 19.5 },
                Northeast = new MlnLatLng { Latitude = 50.5, Longitude = 20.5 },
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
            cam.Fields = MlnCameraOptionFields.Center | MlnCameraOptionFields.Zoom;
            cam.Center = new MlnLatLng { Latitude = 50.0, Longitude = 20.0 };
            cam.Zoom = 11.0;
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

        public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastPrefetchZoomDelta = options->PrefetchZoomDelta;
            CallLog.Add($"set_tile_options:prefetch={options->PrefetchZoomDelta}");
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            GeoJsonOps.Add((sourceId.DecodeUtf8(), "add"));
            if (FailNextAddGeoJson)
            {
                FailNextAddGeoJson = false;
                return MlnStatus.NativeError;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            GeoJsonOps.Add((sourceId.DecodeUtf8(), "set_data"));
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"add_source:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"remove_source:{sourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("list_sources");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("add_layer");
            if (LeaveAddLayerPending)
            {
                return MlnStatus.Ok;
            }

            if (CompleteAddLayerWithError)
            {
                MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.InvalidArgument };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"remove_layer:{layerId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"move_layer:{layerId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("list_layers");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_layer_prop:{layerId.DecodeUtf8()}.{propertyName.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"get_layer_prop:{layerId.DecodeUtf8()}.{propertyName.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_feature_state:{selector->SourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"get_feature_state:{selector->SourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"remove_feature_state:{selector->SourceId.DecodeUtf8()}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionQueryRenderedFeatures(
            ulong session,
            MlnRenderedQueryGeometry* geometry,
            MlnRenderedFeatureQueryOptions* options,
            MlnCompletion* completion,
            MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"query:{geometry->Type}");
            if (LeaveQueryPending)
            {
                return MlnStatus.Ok;
            }

            if (FailQueryDispatch)
            {
                return MlnStatus.InvalidState;
            }

            if (CompleteQueryWithError)
            {
                MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.NativeError };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                return MlnStatus.Ok;
            }

            if (CompleteQueryEmpty)
            {
                MlnCompletionResult empty = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, Value = null, ValueCount = 0 };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in empty);
                return MlnStatus.Ok;
            }
            byte[] featJson = Encoding.UTF8.GetBytes("""{"type":"Feature","properties":{"name":"Rynek"}}""");
            byte[] layerId = Encoding.UTF8.GetBytes("poi-label");
            byte[] srcId = Encoding.UTF8.GetBytes("openmaptiles");
            byte[] srcLayer = Encoding.UTF8.GetBytes("poi");
            fixed (byte* fPtr = featJson)
            fixed (byte* lPtr = layerId)
            fixed (byte* sPtr = srcId)
            fixed (byte* slPtr = srcLayer)
            {
                MlnRenderedFeature item = new()
                {
                    Feature = MlnBufferView.FromPointer(fPtr, featJson.Length),
                    LayerId = MlnBufferView.FromPointer(lPtr, layerId.Length),
                    SourceId = MlnBufferView.FromPointer(sPtr, srcId.Length),
                    SourceLayerId = MlnBufferView.FromPointer(slPtr, srcLayer.Length),
                };
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    ValueSize = (uint)sizeof(MlnRenderedFeature),
                    Value = (byte*)&item,
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionQuerySourceFeatures(ulong session, MlnBufferView sourceId, MlnSourceFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void ResourceTransformRequestRelease(ulong request) { }

        public MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic)
        {
            if (outStatus is not null)
            {
                *outStatus = MlnNetworkStatus.Online;
            }

            return MlnStatus.Ok;
        }

        public MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        private static void CompleteOk(MlnCompletion* completion)
        {
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
        }
    }

    private sealed class RecordingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int WakeCount;
        public int RedrawCount;
        public int PollCount;
        public int ClearCount;
        public bool ThrowOnRequestWake;

        public void RequestRedraw() => RedrawCount++;

        public void RequestWake()
        {
            if (ThrowOnRequestWake)
            {
                throw new InvalidOperationException("wake boom");
            }

            WakeCount++;
        }

        public void PollExternalRetirements() => PollCount++;
        public void ClearExternalBacking(GpuViewportHandle handle) => ClearCount++;
    }

    private sealed class CapturingViewportBackend : IGpuViewportBackend
    {
        public bool ImportSucceeds = true;
        public bool ImportBudgetExceeded;
        public bool UploadSucceeds = true;
        public List<(nint Surface, nint ReleaseCb, nint ReleaseCtx)> Imports { get; } = [];
        public List<(uint W, uint H, int ByteLen, byte[] Pixels)> Uploads { get; } = [];

        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(1, 1);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => default;
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => default;
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }
        public void ExecuteViewportPass(GpuViewportHandle handle, ReadOnlySpan<GpuDrawCommand> commands, ReadOnlySpan<byte> inlineUniformBytes, float clearR, float clearG, float clearB, float clearA, float clearDepth, GpuLoadOp loadOp, GpuDepthLoadOp depthLoadOp) { }

        public bool TryImportAppleIoSurface(GpuViewportHandle handle, nint ioSurfaceRef, uint expectedWidth, uint expectedHeight, GpuViewportFlags flags, nint releaseCallback = 0, nint releaseContext = 0) =>
            TryImportAppleIoSurface(handle, ioSurfaceRef, expectedWidth, expectedHeight, flags, releaseCallback, releaseContext, out _);

        public bool TryImportAppleIoSurface(GpuViewportHandle handle, nint ioSurfaceRef, uint expectedWidth, uint expectedHeight, GpuViewportFlags flags, nint releaseCallback, nint releaseContext, out bool budgetExceeded)
        {
            Imports.Add((ioSurfaceRef, releaseCallback, releaseContext));
            budgetExceeded = !ImportSucceeds && ImportBudgetExceeded;
            return ImportSucceeds;
        }

        public bool TryUploadViewportRgba8(GpuViewportHandle handle, ReadOnlySpan<byte> rgba8, uint width, uint height, uint strideBytes, GpuViewportFlags flags)
        {
            Uploads.Add((width, height, rgba8.Length, rgba8.ToArray()));
            return UploadSucceeds;
        }
    }

    [Fact]
    public unsafe void VerifiedClangAbiStructSizes_AndRaviaCoreAbiSizes_MatchByteForByte()
    {
        // MapLibre v0.202612.2 clang -std=c23 verified 64-bit sizes (§5 of plan):
        Assert.Equal(16, sizeof(MlnBufferView));
        Assert.Equal(4100, sizeof(MlnDiagnostic));
        Assert.Equal(32, sizeof(MlnWake));
        Assert.Equal(40, sizeof(MlnCompletion));
        Assert.Equal(64, sizeof(MlnCompletionResult));
        Assert.Equal(64, sizeof(MlnRuntimeOptions));
        Assert.Equal(40, sizeof(MlnRuntimeEventHandler));
        Assert.Equal(24, sizeof(MlnEventBatchView));
        Assert.Equal(120, sizeof(MlnRuntimeEvent));
        Assert.Equal(80, sizeof(MlnMapOptions));
        Assert.Equal(16, sizeof(MlnLogicalExtent));
        Assert.Equal(8, sizeof(MlnLogicalSize));
        Assert.Equal(96, sizeof(MlnCamera));
        Assert.Equal(120, sizeof(MlnCameraOptions));
        Assert.Equal(112, sizeof(MlnAnimationOptions));
        Assert.Equal(176, sizeof(MlnCameraDelta));
        Assert.Equal(240, sizeof(MlnCameraUpdate));
        Assert.Equal(96, sizeof(MlnCameraFitOptions));
        Assert.Equal(216, sizeof(MlnCameraFitUpdate));
        Assert.Equal(48, sizeof(MlnMapViewport));
        Assert.Equal(208, sizeof(MlnMapView));
        Assert.Equal(168, sizeof(MlnFrameProjection));
        Assert.Equal(432, sizeof(MlnRenderFrameResult));
        Assert.Equal(24, sizeof(MlnRenderFrameBatchView));
        Assert.Equal(120, sizeof(MlnRenderSessionAttachOptions));
        Assert.Equal(56, sizeof(MlnRenderSessionSnapshot));
        Assert.Equal(16, sizeof(MlnFrameDemand));
        Assert.Equal(24, sizeof(MlnGpuSync));
        Assert.Equal(40, sizeof(MlnExportedRingTarget));
        Assert.Equal(8, sizeof(MlnOffscreenTarget));
        Assert.Equal(88, sizeof(MlnRenderTarget));
        Assert.Equal(40, sizeof(MlnIoSurfaceFrame));
        Assert.Equal(40, sizeof(MlnTextureReadbackResult));
        Assert.Equal(40, sizeof(MlnRenderedQueryGeometry));
        Assert.Equal(40, sizeof(MlnRenderedFeatureQueryOptions));
        Assert.Equal(80, sizeof(MlnRenderedFeature));
        Assert.Equal(80, sizeof(MlnGeoJsonSourceOptions));

        // Ravia core ABI sizes must remain 100% unchanged:
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(212, sizeof(Style));
        Assert.Equal(32, sizeof(NodeExt));
        Assert.Equal(64, sizeof(CanvasCommand));
        Assert.Equal(176, sizeof(FramePacket));
        Assert.Equal(16, sizeof(GpuViewportOptions));
        Assert.Equal(32, sizeof(GpuViewportStats));
    }

    [Fact]
    public async Task NativeEngineStateMachine_AppleExportedRing_AsyncLifecycle_GeoJsonUpsert_Query_TargetLost_AndDisposeOrder()
    {
        var api = new FakeNativeApi();
        var host = new RecordingInvalidationHost();
        var events = new List<MapLibreEngineEvent>();

        using var engine = new NativeMapLibreEngine(
            new MapLibreOptions { UserAgent = "RaviaTest/1.0" },
            api,
            useAppleIoSurface: true);
        engine.AttachHost(host, events.Add);

        // Pre-MapReady commands defer cleanly until MapCreated completion fires.
        engine.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
        engine.SetProjection(MapProjectionKind.Globe);
        engine.JumpTo(new MapCameraState(new GeoPoint(50.0647, 19.9450), 12.5, 30.0, -10.0));
        engine.SetViewportSize(800f, 600f, 2f);
        Assert.False(engine.IsMapReady);
        Assert.False(engine.IsSessionAttached);

        // Complete MapReady + SessionAttached -> completion only schedules UI-thread flush (zero worker-thread _api races).
        MlnCompletionResult okRes = CreateOkCompletionResult();
        engine.HandleMapCreatedCompletion(in okRes);
        Assert.False(engine.IsMapReady);
        Assert.DoesNotContain(api.CallLog, static c => c.StartsWith("set_style_url:", StringComparison.Ordinal));
        engine.DrainEventsOnUiThread();
        Assert.True(engine.IsMapReady);
        Assert.Contains(api.CallLog, static c => c.StartsWith("set_style_url:", StringComparison.Ordinal));
        Assert.Equal("projection", api.LastRootPropName);
        Assert.Equal("""{"type":"globe"}""", api.LastRootPropValue);

        engine.HandleSessionAttachedCompletion(in okRes);
        Assert.False(engine.IsSessionAttached);
        engine.DrainEventsOnUiThread();
        Assert.True(engine.IsSessionAttached);
        Assert.Contains(api.CallLog, static c => c == "session_resize:800x600");

        engine.DemandFrameOnUiThread();
        Assert.Contains("demand_frame", api.CallLog);

        // Simulate runtime events via strided MlnEventBatchView (StyleLoaded + MapIdle).
        DispatchStyleLoadedAndIdleEvents((int)api.LastEventHandler.UserData);
        engine.DrainEventsOnUiThread();
        Assert.True(engine.IsStyleLoaded);
        Assert.Contains(events, static e => e.Kind == MapLibreEngineEventKind.StyleLoaded);
        Assert.Contains(events, static e => e.Kind == MapLibreEngineEventKind.MapIdle);

        // Simulate frame_wake -> drains batch, releases batch, acquires IOSurface frame, creates projection.
        engine.HandleFrameWake();
        MapLibreFrameAcquireOutcome outcome1 = engine.AcquireAndStashFrameOnUiThread();
        Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, outcome1);
        Assert.Contains("drain_frame_results", api.CallLog);
        Assert.Contains("batch_release", api.CallLog);
        Assert.Contains("projection_create", api.CallLog);

        // Projection & globe occlusion delegate to native mln_map_projection, with PixelCentered
        // offset (+144, +44) centering the 512x512 rendered frame inside the 800x600 viewport.
        Assert.True(engine.TryProject(50.0647, 19.9450, out float px, out float py));
        Assert.Equal(400f, px, precision: 1);
        Assert.Equal(300f, py, precision: 1);
        Assert.Equal(12.5, engine.MetersPerPixelAt(50.0647), precision: 2);
        Assert.Equal(50.0647, engine.Unproject(400f, 300f).Latitude, precision: 4);

        api.NextProjectionOccluded = true;
        Assert.False(engine.TryProject(-50.0647, -160.0550, out _, out _));
        api.NextProjectionOccluded = false;

        // Present stashed Apple IOSurface frame -> transfers ownership to 64-slot retirement table.
        var capBackend = new CapturingViewportBackend();
        using var vpMgr = new GpuViewportManager(capBackend);
        var ctx = new GpuViewportRenderContext(vpMgr, capBackend, new GpuViewportHandle(1, 1), 64, 64, 32f, 32f, 2f, 1, false);
        Assert.True(engine.TryPresentStashedFrame(ref ctx));
        Assert.Single(capBackend.Imports);
        Assert.Equal(1, engine.InFlightExternalFrames);

        // Second present with no new frame is idempotent no-op.
        Assert.True(engine.TryPresentStashedFrame(ref ctx));
        Assert.Single(capBackend.Imports);

        // Second frame with identical view -> ViewUnchanged (CachedViewportRedraw) & inFlight >= 2 triggers poll.
        engine.HandleFrameWake();
        MapLibreFrameAcquireOutcome outcome2 = engine.AcquireAndStashFrameOnUiThread();
        Assert.Equal(MapLibreFrameAcquireOutcome.ViewUnchanged, outcome2);
        Assert.True(engine.TryPresentStashedFrame(ref ctx));
        Assert.Equal(2, engine.InFlightExternalFrames);
        engine.PollRetirements(host);
        Assert.Equal(1, host.PollCount);

        // GeoJSON upsert: first call adds + sets data, second call only sets data; style reload resets tracking.
        await engine.SetGeoJsonSourceAsync("route", """{"type":"FeatureCollection","features":[]}""");
        await engine.SetGeoJsonSourceAsync("route", """{"type":"FeatureCollection","features":[{}]}""");
        Assert.Equal(3, api.GeoJsonOps.Count);
        Assert.Equal(("route", "add"), api.GeoJsonOps[0]);
        Assert.Equal(("route", "set_data"), api.GeoJsonOps[1]);
        Assert.Equal(("route", "set_data"), api.GeoJsonOps[2]);

        // Vector source, layer, remove, camera delta, EaseTo, FlyTo, FitBounds, Cancel, QueryRenderedFeatures.
        await engine.AddVectorSourceAsync(new MapVectorSourceSpec("vec", Url: "https://example.test/v3.json"));
        await engine.AddLayerAsync(new MapLayerSpec("route-line", MapLayerKind.Line, "route", """{"line-color":"#000"}""", BeforeLayerId: "poi"));
        await engine.RemoveLayerAsync("route-line");
        await engine.RemoveSourceAsync("route");

        var purePanDelta = new MapLibreCameraDelta(PanX: 12, PanY: -8, AnchorX: 400, AnchorY: 300, HasAnchor: true);
        engine.ApplyCameraDelta(in purePanDelta);
        Assert.Equal(MlnCameraDeltaFields.Offset, api.LastCameraDeltaFields);

        var camDelta = new MapLibreCameraDelta(PanX: 10, PanY: -5, ZoomDelta: 0.5, BearingDelta: 15, PitchDelta: 5, AnchorX: 400, AnchorY: 300, HasAnchor: true);
        engine.ApplyCameraDelta(in camDelta);
        Assert.True((api.LastCameraDeltaFields & MlnCameraDeltaFields.Anchor) != 0);
        engine.EaseTo(new MapCameraState(new GeoPoint(48.0, 16.0), 10.0), 300);
        engine.FlyTo(new MapCameraState(new GeoPoint(46.5, 8.0), 11.0), 600);
        engine.FitBounds(new GeoBounds(50.0, 19.9, 50.1, 20.0), 24f, maxZoom: 14.0, bearing: 5.0, pitch: 20.0, durationMs: 400);
        engine.CancelAnimations();

        IReadOnlyList<MapRenderedFeature> qHits = await engine.QueryRenderedFeaturesAsync(256f, 256f, ["poi-label"]);
        Assert.Single(qHits);
        Assert.Equal("poi-label", qHits[0].LayerId);
        Assert.Contains("Rynek", qHits[0].PropertiesJson, StringComparison.Ordinal);

        IReadOnlyList<MapRenderedFeature> boxHits = await engine.QueryRenderedFeaturesInBoxAsync(200f, 200f, 300f, 300f);
        Assert.Single(boxHits);

        // TARGET_LOST recovery disposes failed session and re-attaches cleanly.
        api.FailNextDemandWithTargetLost = true;
        engine.HandleRedrawWake();
        engine.DemandFrameOnUiThread();
        engine.DrainEventsOnUiThread();
        Assert.Contains(events, static e => e.Kind == MapLibreEngineEventKind.Error && e.Message!.Contains("target lost", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, api.CallLog.Count(static c => c.StartsWith("map_attach:", StringComparison.Ordinal)));

        // Re-complete session attach and verify NotifySurfacePurged calls reduce_memory_use.
        engine.HandleSessionAttachedCompletion(in okRes);
        engine.DrainEventsOnUiThread();
        engine.NotifySurfacePurged();
        Assert.Contains("reduce_memory_use", api.CallLog);

        // Dispose BEFORE GPU fires the 2 retirement callbacks -> ZERO UAF and both frames release cleanly!
        int logBeforeDispose = api.CallLog.Count;
        engine.Dispose();

        // Verify strict synchronous dispose order: session_dispose -> projection_release -> map_dispose -> runtime_dispose.
        string[] disposeTail = api.CallLog.Skip(logBeforeDispose).ToArray();
        Assert.Equal(["session_dispose", "projection_release", "map_dispose", "runtime_dispose"], disposeTail);

        // Fire retirement callbacks AFTER engine.Dispose() (reversed disposal order UAF test!).
        MapLibreNativeCallbacks.InvokeRetirementForTesting(capBackend.Imports[0].ReleaseCtx);
        MapLibreNativeCallbacks.InvokeRetirementForTesting(capBackend.Imports[1].ReleaseCtx);
        Assert.Equal(2, api.AcquiredReleaseCount);
        Assert.Equal(0, engine.InFlightExternalFrames);
    }

    [Fact]
    public unsafe void NativeEngineStateMachine_OffscreenReadTextureSlab_AndAbiMismatchGuard()
    {
        // ABI mismatch guard throws cleanly.
        var badApi = new FakeNativeApi { VersionToReturn = 99 };
        _ = Assert.Throws<InvalidOperationException>(() => new NativeMapLibreEngine(MapLibreOptions.Default, badApi, useAppleIoSurface: false));

        // Offscreen async read_texture copies pixel slice inside completion callback into reusable NativeMemory slab.
        var api = new FakeNativeApi();
        var host = new RecordingInvalidationHost();
        using var engine = new NativeMapLibreEngine(
            new MapLibreOptions { ForceOffscreenCpuReadback = true },
            api,
            useAppleIoSurface: false);
        engine.AttachHost(host, null);

        MlnCompletionResult okRes = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
        engine.HandleMapCreatedCompletion(in okRes);
        engine.HandleSessionAttachedCompletion(in okRes);
        engine.DrainEventsOnUiThread();

        engine.HandleFrameWake();
        Assert.Equal(MapLibreFrameAcquireOutcome.None, engine.AcquireAndStashFrameOnUiThread());
        Assert.Contains("read_texture", api.CallLog);

        // Invoke read_texture completion with temporary stack pixel buffer (simulating slice invalidation on return).
        byte[] srcPixels = new byte[4 * 4 * 4];
        for (int i = 0; i < srcPixels.Length; i += 4)
        {
            srcPixels[i] = 12;
            srcPixels[i + 1] = 180;
            srcPixels[i + 2] = 240;
            srcPixels[i + 3] = 255;
        }

        fixed (byte* pxPtr = srcPixels)
        {
            MlnTextureReadbackResult rb = new()
            {
                Data = MlnBufferView.FromPointer(pxPtr, srcPixels.Length),
                Info = new MlnTextureImageInfo { Width = 4, Height = 4, Stride = 16, ByteLength = (nuint)srcPixels.Length },
            };
            MlnCompletionResult rbRes = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                ValueSize = (uint)sizeof(MlnTextureReadbackResult),
                Value = (byte*)&rb,
                ValueCount = 1,
            };
            engine.HandleReadTextureCompletion(engine.CurrentReadbackEpoch, in rbRes);
        }

        // Clobber source buffer after completion returns — staging slab must already hold an independent copy!
        srcPixels.AsSpan().Clear();

        MapLibreFrameAcquireOutcome offscreenOutcome = engine.AcquireAndStashFrameOnUiThread();
        Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, offscreenOutcome);

        var capBackend = new CapturingViewportBackend();
        using var vpMgr = new GpuViewportManager(capBackend);
        var ctx = new GpuViewportRenderContext(vpMgr, capBackend, new GpuViewportHandle(1, 1), 4, 4, 4f, 4f, 1f, 1, false);
        Assert.True(engine.TryPresentStashedFrame(ref ctx));
        Assert.Single(capBackend.Uploads);
        Assert.Equal((4u, 4u, 64), (capBackend.Uploads[0].W, capBackend.Uploads[0].H, capBackend.Uploads[0].ByteLen));
    }

    [Fact]
    public async Task MapLibreNativeLoader_CandidatePaths_AndGracefulUnavailableFallback()
    {
        string[] paths = MapLibreNativeLoader.GetCandidatePaths(
            "/app/bin",
            "/opt/maplibre",
            "/Users/dev",
            "macos-arm64",
            "libmaplibre-native-c.dylib");

        Assert.Equal(5, paths.Length);
        Assert.Contains("app", paths[0], StringComparison.Ordinal);
        Assert.Contains("opt", paths[2], StringComparison.Ordinal);
        Assert.Contains(MapLibreNativeLoader.PinnedReleaseTag, paths[4], StringComparison.Ordinal);
        Assert.NotEmpty(MapLibreNativeLoader.GetPlatformLibraryFileName());
        Assert.NotEmpty(MapLibreNativeLoader.GetCurrentRid());

        // Always verify UnavailableMapLibreEngine graceful fallback (whether or not native dylib is cached locally).
        using (var unavailCtrl = new MapLibreController(
            center: new GeoPoint(50.0, 19.9),
            zoom: 11.0,
            engineFactory: static _ => new UnavailableMapLibreEngine("run ./tools/fetch-maplibre-native.sh")))
        {
            string? unavailErr = null;
            unavailCtrl.Error += msg => unavailErr = msg;
            Assert.False(unavailCtrl.IsStyleLoaded);
            Assert.True(unavailCtrl.Engine.HasPendingWork);
            Assert.False(unavailCtrl.Engine.IsIdle);
            unavailCtrl.Engine.SetViewportSize(400f, 300f, 1f);
            unavailCtrl.Engine.PollRetirements(null);
            unavailCtrl.Engine.DrainEventsOnUiThread();
            Assert.NotNull(unavailErr);
            Assert.Contains("fetch-maplibre", unavailErr, StringComparison.Ordinal);
            Assert.False(unavailCtrl.Engine.HasPendingWork);
            Assert.True(unavailCtrl.Engine.IsIdle);
            Assert.Equal(MapLibreFrameAcquireOutcome.None, unavailCtrl.Engine.AcquireAndStashFrameOnUiThread());
            unavailCtrl.Engine.DemandFrameOnUiThread();
            unavailCtrl.Engine.NotifySurfacePurged();
            unavailCtrl.Engine.ClearExternalBacking(null, default);
            unavailCtrl.SetStyleUrl(MapLibreStylePresets.SpotgideStyleUrl);
            unavailCtrl.SetStyleJson("{}");
            unavailCtrl.SetProjection(MapProjectionKind.Globe);
            unavailCtrl.EaseTo(new GeoPoint(48.0, 16.0), zoom: 10.0);
            unavailCtrl.FlyTo(new GeoPoint(46.5, 8.0), zoom: 9.0);
            unavailCtrl.FitBounds(new GeoBounds(46.0, 7.0, 47.0, 9.0));
            var d = new MapLibreCameraDelta(PanX: 5);
            unavailCtrl.ApplyCameraDelta(in d);
            unavailCtrl.CancelAnimations();
            Assert.Equal(MapProjectionKind.Globe, unavailCtrl.Engine.RenderedCamera.Projection);
            Assert.False(unavailCtrl.Engine.CurrentProjector.TryProject(50.0, 19.9, out _, out _));
            Assert.Equal(unavailCtrl.Engine.RenderedCamera.Center, unavailCtrl.Engine.CurrentProjector.Unproject(0f, 0f));
            Assert.True(unavailCtrl.Engine.CurrentProjector.MetersPerPixelAt(50.0) > 0.0);
            Assert.True(unavailCtrl.Engine.SetGeoJsonSourceAsync("s", "{}").IsFaulted);
            Assert.True(unavailCtrl.Engine.AddVectorSourceAsync(new MapVectorSourceSpec("v", Url: "https://x")).IsFaulted);
            Assert.True(unavailCtrl.Engine.AddLayerAsync(new MapLayerSpec("l", MapLayerKind.Fill, "s")).IsFaulted);
            Assert.True(unavailCtrl.Engine.RemoveLayerAsync("l").IsFaulted);
            Assert.True(unavailCtrl.Engine.RemoveSourceAsync("s").IsFaulted);
            Assert.Empty(await unavailCtrl.Engine.QueryRenderedFeaturesAsync(10f, 10f));
            Assert.Empty(await unavailCtrl.Engine.QueryRenderedFeaturesInBoxAsync(0f, 0f, 10f, 10f));
        }

        // When native library is absent, MapLibreController without factory stays alive and reports unavailability via OnError.
        if (!MapLibreNativeLoader.IsAvailable)
        {
            Assert.Contains("fetch-maplibre", MapLibreNativeLoader.UnavailableReason, StringComparison.Ordinal);
            using var ctrl = new MapLibreController();
            string? err = null;
            ctrl.Error += msg => err = msg;
            ctrl.Engine.DrainEventsOnUiThread();
            Assert.NotNull(err);
            Assert.Contains("fetch-maplibre", err, StringComparison.Ordinal);
        }
    }

    private static unsafe MlnCompletionResult CreateOkCompletionResult() =>
        new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };

    private static unsafe void DispatchStyleLoadedAndIdleEvents(int engineToken)
    {
        MlnRuntimeEvent* evs = stackalloc MlnRuntimeEvent[2];
        evs[0] = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapStyleLoaded };
        evs[1] = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapIdle };
        var batch = new MlnEventBatchView
        {
            Size = (uint)sizeof(MlnEventBatchView),
            EventSize = (uint)sizeof(MlnRuntimeEvent),
            Events = (byte*)evs,
            EventCount = 2,
        };
        MapLibreNativeCallbacks.InvokeRuntimeEventBatchForTesting(engineToken, &batch);
    }

    [Fact]
    public async Task UnmanagedCallbacks_ErrorRecovery_Rollback_AndOptionsPaths()
    {
        // 1. Initialization failure paths dispose partial native handles cleanly.
        _ = Assert.Throws<InvalidOperationException>(() => new NativeMapLibreEngine(MapLibreOptions.Default, new FakeNativeApi { FailRuntimeCreate = true }, true));
        _ = Assert.Throws<InvalidOperationException>(() => new NativeMapLibreEngine(MapLibreOptions.Default, new FakeNativeApi { FailSetEventHandler = true }, true));
        _ = Assert.Throws<InvalidOperationException>(() => new NativeMapLibreEngine(MapLibreOptions.Default, new FakeNativeApi { FailCreateMap = true }, true));
        _ = Assert.Throws<InvalidOperationException>(() => new NativeMapLibreEngine(MapLibreOptions.Default, new FakeNativeApi { FailMapAttach = true }, true));

        // 2. CachePath directory creation + AssetPath + unmanaged callback trampolines via function pointers.
        string tempCache = Path.Combine(Path.GetTempPath(), $"ravia_mln_test_{Guid.NewGuid():N}", "cache.db");
        try
        {
            var api = new FakeNativeApi();
            var host = new RecordingInvalidationHost();
            var events = new List<MapLibreEngineEvent>();
            using var engine = new NativeMapLibreEngine(
                new MapLibreOptions { CachePath = tempCache, AssetPath = Path.GetTempPath(), UserAgent = "Ravia/1.0" },
                api,
                useAppleIoSurface: true);
            engine.AttachHost(host, events.Add);

            // Pre-projection fallback works before first frame.
            Assert.True(engine.TryProject(0.0, 0.0, out _, out _));
            Assert.True(engine.Unproject(100f, 100f).IsFinite);
            Assert.True(engine.MetersPerPixelAt(0.0) > 0.0);

            // Defer StyleJson before MapReady.
            engine.SetStyleJson("""{"version":8,"sources":{},"layers":[]}""");

            // Invoke actual [UnmanagedCallersOnly] trampolines via Cdecl function pointers!
            InvokeUnmanagedLifecycleTrampolines(api.LastEventHandler.UserData);

            engine.DrainEventsOnUiThread();
            Assert.Contains(events, static e => e.Kind == MapLibreEngineEventKind.StyleLoadFailed);
            Assert.Contains(events, static e => e.Kind == MapLibreEngineEventKind.Error);

            // Failed frame disposition triggers snapshot + failure recovery.
            MlnCompletionResult okRes = CreateOkCompletionResult();
            api.FailNextDrainWithFailedDisposition = true;
            engine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.None, engine.AcquireAndStashFrameOnUiThread());
            engine.DrainEventsOnUiThread();
            engine.HandleSessionAttachedCompletion(in okRes);
            engine.DrainEventsOnUiThread();

            // NeedsRepaint=1 re-arms demand; GetIoSurface failure releases frame cleanly; Import false cancels retirement slot.
            api.NextFrameResult.NeedsRepaint = 1;
            engine.HandleFrameWake();
            _ = engine.AcquireAndStashFrameOnUiThread();

            var capBackend = new CapturingViewportBackend { ImportSucceeds = false };
            using var vpMgr = new GpuViewportManager(capBackend);
            var ctx = new GpuViewportRenderContext(vpMgr, capBackend, new GpuViewportHandle(1, 1), 64, 64, 32f, 32f, 2f, 1, false);
            Assert.False(engine.TryPresentStashedFrame(ref ctx));
            Assert.Equal(0, engine.InFlightExternalFrames);

            api.FailGetIoSurface = true;
            engine.HandleFrameWake();
            _ = engine.AcquireAndStashFrameOnUiThread();
            Assert.False(engine.TryPresentStashedFrame(ref ctx));
            api.FailGetIoSurface = false;

            // CancelRetirementSlot + CancelCompletionSlot + out-of-range guards + real retireFn trampoline.
            int[] box = new int[1];
            int rSlot = MapLibreNativeCallbacks.AllocateRetirementSlot(777, api, box);
            Assert.Equal(1, box[0]);
            MapLibreNativeCallbacks.CancelRetirementSlot(rSlot);
            Assert.Equal(0, box[0]);
            MapLibreNativeCallbacks.CancelRetirementSlot(-1);

            int rSlot2 = MapLibreNativeCallbacks.AllocateRetirementSlot(778, api, box);
            InvokeUnmanagedRetireTrampoline((nint)rSlot2);
            InvokeUnmanagedRetireTrampoline((nint)rSlot2); // Double-fire is safe no-op!
            InvokeUnmanagedRetireTrampoline((nint)(-1));
            Assert.Equal(0, box[0]);
            Assert.Contains(778UL, api.ReleasedFrames);

            int cSlot = MapLibreNativeCallbacks.AllocateCompletionSlot(0, static _ => { });
            MapLibreNativeCallbacks.CancelCompletionSlot(cSlot);
            MapLibreNativeCallbacks.CancelCompletionSlot(-1);

            // Async error paths (AddGeoJson rollback, AddLayer error, Query empty/error/dispatch fail).
            api.FailNextAddGeoJson = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.SetGeoJsonSourceAsync("rollback-src", "{}"));
            // Retry succeeds (proving sourceId was rolled back from _addedGeoJsonSources!).
            await engine.SetGeoJsonSourceAsync("rollback-src", "{}");

            api.CompleteAddLayerWithError = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AddLayerAsync(new MapLayerSpec("bad", MapLayerKind.Fill, "s")));
            api.CompleteAddLayerWithError = false;

            api.CompleteQueryEmpty = true;
            Assert.Empty(await engine.QueryRenderedFeaturesAsync(10f, 10f));
            api.CompleteQueryEmpty = false;

            api.CompleteQueryWithError = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.QueryRenderedFeaturesAsync(10f, 10f));
            api.CompleteQueryWithError = false;

            api.FailQueryDispatch = true;
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.QueryRenderedFeaturesAsync(10f, 10f));
            api.FailQueryDispatch = false;

            // ClearExternalBacking on host.
            engine.ClearExternalBacking(host, new GpuViewportHandle(1, 1));
            Assert.Equal(1, host.ClearCount);

            // SetStyleJson post-MapReady resets GeoJSON upsert tracking back to add + set_data.
            int opsBeforeReload = api.GeoJsonOps.Count;
            engine.SetStyleJson("""{"version":8,"sources":{},"layers":[]}""");
            await engine.SetGeoJsonSourceAsync("rollback-src", "{}");
            Assert.Equal(("rollback-src", "add"), api.GeoJsonOps[opsBeforeReload]);
            Assert.Equal(("rollback-src", "set_data"), api.GeoJsonOps[opsBeforeReload + 1]);
        }
        finally
        {
            string? dir = Path.GetDirectoryName(tempCache);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OffscreenReadback_SlabGrowth_AndErrorHandling_AndMockGlobeUnproject()
    {
        var api = new FakeNativeApi();
        using var engine = new NativeMapLibreEngine(new MapLibreOptions { ForceOffscreenCpuReadback = true }, api, useAppleIoSurface: false);
        InvokeUnmanagedReadbackSlabGrowth(api.LastEventHandler.UserData);

        // Exercise MapCameraState normalization edge cases, all MapLayerKind strings, malformed properties JSON, and MockMapLibreEngine globe unproject.
        MapCameraState nanCam = new MapCameraState(new GeoPoint(double.NaN, double.PositiveInfinity), double.NaN, double.NaN, -540.0).Normalized();
        Assert.Equal(GeoPoint.Zero, nanCam.Center);
        Assert.Equal(2.0, nanCam.Zoom);
        Assert.Equal(0.0, nanCam.Pitch);
        Assert.Equal(-180.0, nanCam.Bearing);

        foreach (MapLayerKind kind in Enum.GetValues<MapLayerKind>())
        {
            Assert.NotEmpty(MapLibreJsonHelpers.GetLayerTypeString(kind));
        }

        Assert.Equal("{}", MapLibreJsonHelpers.ExtractFeaturePropertiesJson(""));
        Assert.Equal("{}", MapLibreJsonHelpers.ExtractFeaturePropertiesJson("{invalid"));
        Assert.Equal("""{"a":1}""", MapLibreJsonHelpers.ExtractFeaturePropertiesJson("""{"properties":{"a":1}}"""));
        Assert.Equal("1.5", MapLibreJsonHelpers.FormatDouble(1.5));

        using var mock = new MockMapLibreEngine();
        mock.SetViewportSize(400f, 300f, 1f);
        mock.SetStyleJson("""{"version":8}""");
        mock.JumpTo(new MapCameraState(new GeoPoint(50.0, 20.0), 2.0, 0.0, 15.0, MapProjectionKind.Globe));
        mock.DemandFrameOnUiThread();
        _ = mock.AcquireAndStashFrameOnUiThread();
        GeoPoint gCenter = mock.Unproject(200f, 150f);
        Assert.InRange(gCenter.Latitude, 49.5, 50.5);
        GeoPoint gRim = mock.Unproject(0f, 0f);
        Assert.True(gRim.IsFinite);
        mock.NotifySurfacePurged();
        mock.ClearExternalBacking(null, new GpuViewportHandle(1, 1));
        mock.ClearMockFeatures();
        for (int i = 0; i < 20; i++)
        {
            mock.SimulateStyleLoadFailure($"err-{i}");
        }

        mock.DrainEventsOnUiThread();

        // Exercise UnavailableMapLibreEngine methods cleanly via reflection-free controller path when offline.
        if (!MapLibreNativeLoader.IsAvailable)
        {
            using var uCtrl = new MapLibreController();
            uCtrl.SetStyleUrl("https://example.test/style.json");
            uCtrl.SetStyleJson("{}");
            uCtrl.SetProjection(MapProjectionKind.Globe);
            uCtrl.JumpTo(new GeoPoint(10.0, 20.0), zoom: 5.0);
            uCtrl.EaseTo(new GeoPoint(11.0, 21.0));
            uCtrl.FlyTo(new GeoPoint(12.0, 22.0));
            uCtrl.FitBounds(new GeoBounds(10.0, 20.0, 12.0, 22.0));
            var d = new MapLibreCameraDelta(PanX: 5);
            uCtrl.ApplyCameraDelta(in d);
            uCtrl.CancelAnimations();
            MapViewportSnapshot snap = uCtrl.CreateSnapshot(200f, 200f, 1f);
            Assert.False(snap.TryProject(10.0, 20.0, out _, out _));
            Assert.True(snap.Unproject(100f, 100f).IsFinite);
            Assert.True(uCtrl.Engine.CurrentProjector.MetersPerPixelAt(10.0) > 0.0);
            Assert.Empty(await uCtrl.QueryRenderedFeaturesAsync(10f, 10f));
            Assert.Empty(await uCtrl.QueryRenderedFeaturesInBoxAsync(0f, 0f, 10f, 10f));
            Task queued = uCtrl.SetGeoJsonSourceAsync("x", "{}");
            Task queuedRmLayer = uCtrl.RemoveLayerAsync("l");
            Task queuedRmSource = uCtrl.RemoveSourceAsync("s");
            uCtrl.Dispose();
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => queued);
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => queuedRmLayer);
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => queuedRmSource);

            // Direct calls on UnavailableMapLibreEngine mutation APIs fault with DllNotFoundException.
            using var uCtrl2 = new MapLibreController();
            _ = await Assert.ThrowsAsync<DllNotFoundException>(() => uCtrl2.Engine.SetGeoJsonSourceAsync("a", "{}"));
            _ = await Assert.ThrowsAsync<DllNotFoundException>(() => uCtrl2.Engine.AddVectorSourceAsync(new MapVectorSourceSpec("v", Url: "https://x")));
            _ = await Assert.ThrowsAsync<DllNotFoundException>(() => uCtrl2.Engine.AddLayerAsync(new MapLayerSpec("l", MapLayerKind.Line, "a")));
            _ = await Assert.ThrowsAsync<DllNotFoundException>(() => uCtrl2.Engine.RemoveLayerAsync("l"));
            _ = await Assert.ThrowsAsync<DllNotFoundException>(() => uCtrl2.Engine.RemoveSourceAsync("a"));
        }

        // Exercise MapLibreNativeLoader InitAndroid (no-op on non-Android) and ResetProbeCacheForTesting.
        MapLibreNativeLoader.InitAndroid(0, 0);
        MapLibreNativeLoader.ResetProbeCacheForTesting();
        _ = MapLibreNativeLoader.ResolvedLibraryPath;
        _ = MapLibreNativeLoader.UnavailableReason;

        // Exercise MapLibreJsonHelpers edge cases (background layer without source, non-finite points, unnamed GPX).
        string bgLayer = MapLibreJsonHelpers.BuildLayerJson(new MapLayerSpec("bg", MapLayerKind.Background, "", PaintJson: ""));
        Assert.Contains("\"type\":\"background\"", bgLayer, StringComparison.Ordinal);
        string lineWithNaN = MapLibreJsonHelpers.BuildLineStringGeoJson([new GeoPoint(double.NaN, 0.0), new GeoPoint(50.0, 19.9)]);
        Assert.Contains("LineString", lineWithNaN, StringComparison.Ordinal);
        var tinyGpx = new GpxDocument(
            null,
            [new GpxTrack(null, [[new GpxPoint(50.0, 19.9)], [new GpxPoint(50.0, 19.9), new GpxPoint(50.1, 20.0)]])],
            [],
            [new GpxWaypoint(50.0, 19.9, name: null)]);
        Assert.Contains("FeatureCollection", MapLibreJsonHelpers.BuildGpxGeoJson(tinyGpx), StringComparison.Ordinal);
    }

    private static unsafe void InvokeUnmanagedLifecycleTrampolines(nint token)
    {
        MlnCompletionResult okRes = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
        MlnCompletionResult errRes = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.NativeError };

        var mapCreatedFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.MapCreatedCompletionCallbackPtr;
        var sessAttachFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.SessionAttachedCompletionCallbackPtr;
        var redrawWakeFn = (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.RedrawWakeCallbackPtr;
        var frameWakeFn = (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.FrameWakeCallbackPtr;
        var eventFn = (delegate* unmanaged[Cdecl]<nint, MlnEventBatchView*, void>)MapLibreNativeCallbacks.RuntimeEventCallbackPtr;
        var voidCompFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.VoidCompletionCallbackPtr;

        mapCreatedFn(token, &errRes);
        mapCreatedFn(token, &okRes);
        sessAttachFn(token, &errRes);
        sessAttachFn(token, &okRes);
        redrawWakeFn(token);
        frameWakeFn(token);
        voidCompFn(token, &okRes);

        byte[] errBytes = Encoding.UTF8.GetBytes("style err");
        fixed (byte* ep = errBytes)
        {
            MlnRuntimeEvent* evs = stackalloc MlnRuntimeEvent[2];
            evs[0] = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapLoadingFailed, Message = MlnBufferView.FromPointer(ep, errBytes.Length) };
            evs[1] = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapRenderError, Message = MlnBufferView.FromPointer(ep, errBytes.Length) };
            var batch = new MlnEventBatchView { Size = (uint)sizeof(MlnEventBatchView), EventSize = (uint)sizeof(MlnRuntimeEvent), Events = (byte*)evs, EventCount = 2 };
            eventFn(token, &batch);
        }
    }

    private static unsafe void InvokeUnmanagedRetireTrampoline(nint slotContext)
    {
        var retireFn = (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.ExternalFrameRetiredCallbackPtr;
        retireFn(slotContext);
    }

    private static unsafe void InvokeUnmanagedReadbackSlabGrowth(nint token)
    {
        var rbFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.ReadTextureCompletionCallbackPtr;

        MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.NativeError };
        rbFn(token, &err);
        MlnCompletionResult emptyOk = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
        rbFn(token, &emptyOk);

        byte[] small = new byte[2 * 2 * 4];
        byte[] large = new byte[8 * 8 * 4];
        fixed (byte* pSmall = small)
        fixed (byte* pLarge = large)
        {
            MlnTextureReadbackResult rbSmall = new()
            {
                Data = MlnBufferView.FromPointer(pSmall, small.Length),
                Info = new MlnTextureImageInfo { Width = 2, Height = 2, Stride = 0, ByteLength = (nuint)small.Length },
            };
            MlnCompletionResult r1 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rbSmall, ValueCount = 1 };
            rbFn(token, &r1);

            MlnTextureReadbackResult rbLarge = new()
            {
                Data = MlnBufferView.FromPointer(pLarge, large.Length),
                Info = new MlnTextureImageInfo { Width = 8, Height = 8, Stride = 32, ByteLength = (nuint)large.Length },
            };
            MlnCompletionResult r2 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rbLarge, ValueCount = 1 };
            rbFn(token, &r2);
        }
    }

    [Fact]
    public unsafe void ReviewRegressions_UnmanagedExceptionSwallow_OverlappingReadback_GlobePreservation_AndBudgetDistinction()
    {
        // 1. [UnmanagedCallersOnly] trampolines swallow managed exceptions cleanly without aborting.
        var throwApi = new FakeNativeApi();
        using (var throwEngine = new NativeMapLibreEngine(MapLibreOptions.Default, throwApi, useAppleIoSurface: true))
        {
            throwEngine.AttachHost(new RecordingInvalidationHost { ThrowOnRequestWake = true }, null);
            var redrawWakeFn = (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.RedrawWakeCallbackPtr;
            redrawWakeFn(throwApi.LastEventHandler.UserData); // Must NOT throw across unmanaged boundary!
        }

        int throwCompSlot = MapLibreNativeCallbacks.AllocateCompletionSlot(0, static _ => throw new InvalidOperationException("handler boom"));
        MlnCompletionResult okRes = CreateOkCompletionResult();
        var asyncCompFn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)MapLibreNativeCallbacks.AsyncOpCompletionCallbackPtr;
        asyncCompFn((nint)throwCompSlot, &okRes); // Must NOT throw!

        // 2. Overlapping offscreen readback never overwrites Frame 1's view and never drops Frame 2.
        var rbApi = new FakeNativeApi();
        var rbHost = new RecordingInvalidationHost();
        using (var rbEngine = new NativeMapLibreEngine(new MapLibreOptions { ForceOffscreenCpuReadback = true }, rbApi, useAppleIoSurface: false))
        {
            rbEngine.AttachHost(rbHost, null);
            rbEngine.HandleMapCreatedCompletion(in okRes);
            rbEngine.HandleSessionAttachedCompletion(in okRes);
            rbEngine.DrainEventsOnUiThread();

            // Frame 1 arrives at lat 10.0, starts read_texture.
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 10.0;
            rbApi.NextFrameResult.View.Projection.To = MlnProjectionType.VerticalPerspective;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));

            // Frame 2 arrives at lat 20.0 WHILE Frame 1's read_texture is still in flight -> queued as follow-up!
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 20.0;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));
            Assert.True(rbEngine.HasPendingWork);

            // Frame 1 readback completes with green pixels -> must project with Frame 1's lat 10.0 (not 20.0) & Globe!
            byte[] px1 = [0, 255, 0, 255];
            fixed (byte* p1 = px1)
            {
                MlnTextureReadbackResult rb1 = new() { Data = MlnBufferView.FromPointer(p1, 4), Info = new MlnTextureImageInfo { Width = 1, Height = 1, Stride = 4, ByteLength = 4 } };
                MlnCompletionResult c1 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rb1, ValueCount = 1 };
                rbEngine.HandleReadTextureCompletion(rbEngine.CurrentReadbackEpoch, in c1);
            }

            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, rbEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(10.0, rbEngine.RenderedCamera.Center.Latitude, precision: 3);
            Assert.Equal(MapProjectionKind.Globe, rbEngine.RenderedCamera.Projection);
            // Must NOT start Frame 2's read_texture until Frame 1's pixels are uploaded by TryPresentStashedFrame!
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));

            var capBackend = new CapturingViewportBackend();
            using var vpMgr = new GpuViewportManager(capBackend);
            var vpCtx = new GpuViewportRenderContext(vpMgr, capBackend, new GpuViewportHandle(1, 1), 1, 1, 1f, 1f, 1f, 1, false);
            Assert.True(rbEngine.TryPresentStashedFrame(ref vpCtx));
            Assert.Equal(255, capBackend.Uploads[0].Pixels[1]);

            // Now next tick automatically dispatches Frame 2's follow-up read_texture!
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(2, rbApi.CallLog.Count(static c => c == "read_texture"));

            byte[] px2 = [0, 0, 255, 255];
            fixed (byte* p2 = px2)
            {
                MlnTextureReadbackResult rb2 = new() { Data = MlnBufferView.FromPointer(p2, 4), Info = new MlnTextureImageInfo { Width = 1, Height = 1, Stride = 4, ByteLength = 4 } };
                MlnCompletionResult c2 = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok, ValueSize = (uint)sizeof(MlnTextureReadbackResult), Value = (byte*)&rb2, ValueCount = 1 };
                rbEngine.HandleReadTextureCompletion(rbEngine.CurrentReadbackEpoch, in c2);
            }

            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, rbEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(20.0, rbEngine.RenderedCamera.Center.Latitude, precision: 3);
            Assert.True(rbEngine.TryPresentStashedFrame(ref vpCtx));
            Assert.Equal(255, capBackend.Uploads[1].Pixels[2]);
        }

        // 3. MapLibreController preserves requested Globe projection across a pre-style Mercator frame & re-applies on StyleLoaded.
        using var mockGlobe = new MockMapLibreEngine { AutoLoadStyle = false };
        using var globeCtrl = new MapLibreController(
            center: new GeoPoint(50.0, 20.0),
            zoom: 14.0,
            projection: MapProjectionKind.Globe,
            engineFactory: _ => mockGlobe);
        globeCtrl.SyncRenderedView(new MapCameraState(new GeoPoint(50.0, 20.0), 14.0, 0.0, 0.0, MapProjectionKind.Mercator));
        Assert.Equal(MapProjectionKind.Globe, globeCtrl.Projection);
        Assert.Equal(MapProjectionKind.Globe, globeCtrl.Camera.Projection);
        globeCtrl.HandleEngineEvent(new MapLibreEngineEvent(MapLibreEngineEventKind.StyleLoaded));
        mockGlobe.DemandFrameOnUiThread();
        _ = mockGlobe.AcquireAndStashFrameOnUiThread();
        Assert.Equal(MapProjectionKind.Globe, mockGlobe.RenderedCamera.Projection);

        // 4. Resize extent change rebuilds native projection & Busy demand re-arms cleanly.
        var resizeApi = new FakeNativeApi();
        using (var resizeEngine = new NativeMapLibreEngine(MapLibreOptions.Default, resizeApi, useAppleIoSurface: true))
        {
            resizeEngine.HandleMapCreatedCompletion(in okRes);
            resizeEngine.HandleSessionAttachedCompletion(in okRes);
            resizeEngine.DrainEventsOnUiThread();

            resizeApi.NextFrameResult.View.Extent = new MlnLogicalExtent { Width = 512, Height = 512, ScaleFactor = 2.0 };
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            ulong proj1 = resizeEngine.ProjectionHandle;

            // Identical camera + identical extent -> ViewUnchanged.
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewUnchanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(proj1, resizeEngine.ProjectionHandle);

            // Identical camera + NEW extent (window resize!) -> ViewChanged + new ProjectionHandle!
            resizeApi.NextFrameResult.View.Extent = new MlnLogicalExtent { Width = 1200, Height = 800, ScaleFactor = 2.0 };
            resizeEngine.HandleFrameWake();
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, resizeEngine.AcquireAndStashFrameOnUiThread());
            Assert.NotEqual(proj1, resizeEngine.ProjectionHandle);

            // Busy demand re-arms HasPendingWork so rapid resize/pan demands are never dropped.
            resizeApi.FailNextDemandWithBusy = true;
            resizeEngine.SetViewportSize(1280f, 820f, 2f);
            Assert.True(resizeEngine.HasPendingWork);
            // Before MapLibre delivers the 1280x820 frame, _renderedExtent is still 1200x800,
            // so TryProject/Unproject apply the exact centered PixelCentered offset (+40, +10).
            Assert.True(resizeEngine.TryProject(50.0647, 19.9450, out float midX, out float midY));
            Assert.Equal(256f + 40f, midX, precision: 2);
            Assert.Equal(256f + 10f, midY, precision: 2);
            GeoPoint unprojMid = resizeEngine.Unproject(296f, 266f);
            Assert.True(unprojMid.IsFinite);

            resizeEngine.DemandFrameOnUiThread();
            Assert.False(resizeEngine.HasPendingWork);

            // Bounded cache defaults + auto-reduce-memory on MapIdle after camera move (0 extra demands).
            Assert.Equal((byte)0, resizeApi.LastTileCacheEnabled);
            Assert.Equal(16UL * 1024UL * 1024UL, resizeApi.LastMaxAmbientCacheBytes);
            Assert.Equal(1u, resizeApi.LastPrefetchZoomDelta);

            int demandsBeforeIdle = resizeApi.CallLog.Count(static c => c == "demand_frame");
            int reducesBeforeIdle = resizeApi.CallLog.Count(static c => c == "reduce_memory_use");
            var idleEv = new MlnRuntimeEvent { Type = MlnRuntimeEventType.MapIdle };
            resizeEngine.HandleRuntimeEvent(in idleEv);
            resizeEngine.DrainEventsOnUiThread();
            Assert.Equal(reducesBeforeIdle + 1, resizeApi.CallLog.Count(static c => c == "reduce_memory_use"));
            Assert.Equal(demandsBeforeIdle, resizeApi.CallLog.Count(static c => c == "demand_frame"));

            // Explicit ReduceMemoryUse + OS malloc relief helper execute cleanly.
            resizeEngine.ReduceMemoryUse();
            Assert.Equal(reducesBeforeIdle + 2, resizeApi.CallLog.Count(static c => c == "reduce_memory_use"));
            MapLibreNativeCallbacks.ReleaseOsMallocPressure();

            // Also verify MapLibreController.ReduceMemoryUse() forwards to IMapLibreEngine.
            var mockForMem = new MockMapLibreEngine();
            using var ctrlForMem = new MapLibreController(engineFactory: _ => mockForMem);
            ctrlForMem.ReduceMemoryUse();
            Assert.Equal(1, mockForMem.ReduceMemoryUseCount);
        }

        // 5. UnsupportedFormat from TryImportAppleIoSurface must NOT mark BudgetExceeded; real BudgetExceeded MUST.
        var fmtBackend = new CapturingViewportBackend { ImportSucceeds = false, ImportBudgetExceeded = false };
        using var fmtMgr = new GpuViewportManager(fmtBackend);
        var host = new ComponentHost();
        host.AttachViewportManager(fmtMgr);
        using var arena = new FrameArena();
        using var gpuCtx = new Ravia.Gpu.RaviaGpuContext();
        host.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        var dummyVp = new MockMapLibreEngine();
        using var dummyCtrl = new MapLibreController(engineFactory: _ => dummyVp);
        var dummyView = new MapLibreView { Controller = dummyCtrl, Style = StyleOverride.Empty.WithWidth(Dimension.Px(64f)).WithHeight(Dimension.Px(64f)) };
        ComponentId rid = host.MountRoot(dummyView);
        InteractionSnapshot snap = default;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(64f, 64f, 1f, in snap, host);
        host.RenderRoot(ref fb, rid);
        gpuCtx.ComputeLayout(arena);
        fmtMgr.PrepareViewports(arena, host.ViewportSlots);
        GpuViewportHandle vh = host.ViewportSlots.SlotsSpan[0].Handle;
        Assert.True(vh.IsValid);

        Assert.False(fmtMgr.TryImportAppleIoSurfaceLocked(fmtBackend, vh, new nint(0x1234), 64, 64, GpuViewportFlags.PremultipliedAlpha, 0, 0));
        Assert.False(host.ViewportSlots.SlotsSpan[0].BudgetExceeded);

        fmtBackend.ImportBudgetExceeded = true;
        Assert.False(fmtMgr.TryImportAppleIoSurfaceLocked(fmtBackend, vh, new nint(0x1234), 64, 64, GpuViewportFlags.PremultipliedAlpha, 0, 0));
        Assert.True(host.ViewportSlots.SlotsSpan[0].BudgetExceeded);
        host.Clear();
    }

    [Fact]
    public async Task NativeEngine_ExternalReviewRegressions_DeferredFitBounds_ReadbackRecovery_AndDisposeCompletions()
    {
        var okRes = new MlnCompletionResult { Status = MlnStatus.Ok };

        // 1. FitBounds called before map ready is retained and flushed once map becomes ready (superseding initial JumpTo).
        var fitApi = new FakeNativeApi();
        using (var fitEngine = new NativeMapLibreEngine(MapLibreOptions.Default, fitApi, useAppleIoSurface: true))
        {
            var initialCam = new MapCameraState(new GeoPoint(50.0, 20.0), 10.0);
            fitEngine.JumpTo(in initialCam);
            fitEngine.FitBounds(new GeoBounds(50.0, 19.9, 50.1, 20.0), paddingPt: 24f, maxZoom: 15.0, bearing: 0.0, pitch: 20.0, durationMs: 300);
            Assert.DoesNotContain("fit_bounds", fitApi.CallLog);

            fitEngine.HandleMapCreatedCompletion(in okRes);
            fitEngine.DrainEventsOnUiThread();
            Assert.Contains("fit_bounds", fitApi.CallLog);
            Assert.DoesNotContain(fitApi.CallLog, static c => c.StartsWith("update_camera:", StringComparison.Ordinal));
        }

        // 2. Session recovery resets _readbackInFlight, rejects late Session A callback EVEN AFTER Session B starts a new readback, and unblocks Session B!
        var rbApi = new FakeNativeApi();
        var rbEvents = new List<MapLibreEngineEvent>();
        using (var rbEngine = new NativeMapLibreEngine(MapLibreOptions.Default, rbApi, useAppleIoSurface: false))
        {
            rbEngine.AttachHost(null, rbEvents.Add);
            rbEngine.HandleMapCreatedCompletion(in okRes);
            rbEngine.HandleSessionAttachedCompletion(in okRes);
            rbEngine.DrainEventsOnUiThread();

            // Session A starts offscreen readback -> capture Session A's exact native attach & readback MlnCompletion!
            MlnCompletion sessionAAttachComp = rbApi.LastSessionAttachedCompletion;
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 11.0;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(1, rbApi.CallLog.Count(static c => c == "read_texture"));
            MlnCompletion sessionAComp = rbApi.LastReadTextureCompletion;

            // Trigger TargetLost recovery -> disposes Session A & reattaches Session B (NOT yet attached!).
            rbApi.FailNextDemandWithTargetLost = true;
            rbEngine.RequestDemand();
            rbEngine.DemandFrameOnUiThread();
            MlnCompletion sessionBAttachComp = rbApi.LastSessionAttachedCompletion;
            Assert.NotEqual(sessionAAttachComp.UserData, sessionBAttachComp.UserData);

            // A stale attach completion from Session A MUST be rejected and NOT mark Session B attached!
            InvokeVoidOrAttachCallback(sessionAAttachComp, in okRes);
            rbEngine.DrainEventsOnUiThread();
            Assert.False(rbEngine.IsSessionAttached);

            // Session B's own attach completion marks Session B attached cleanly.
            InvokeVoidOrAttachCallback(sessionBAttachComp, in okRes);
            rbEngine.DrainEventsOnUiThread();
            Assert.True(rbEngine.IsSessionAttached);

            // Session B starts its OWN readback (lat 22.0) -> _readbackInFlight is now 1 for Session B!
            rbApi.NextFrameResult.View.Camera.Center.Latitude = 22.0;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(2, rbApi.CallLog.Count(static c => c == "read_texture"));
            MlnCompletion sessionBComp = rbApi.LastReadTextureCompletion;
            Assert.NotEqual(sessionAComp.UserData, sessionBComp.UserData);

            // NOW Session A's late callback fires via the real unmanaged ReadTextureCompletionCallbackPtr!
            // It MUST be rejected: must NOT mark pending readback, must NOT accept lat 11.0, and must NOT clear Session B's _readbackInFlight!
            InvokeReadTextureCallback(sessionAComp, red: 255, green: 0);
            Assert.Equal(MapLibreFrameAcquireOutcome.None, rbEngine.AcquireAndStashFrameOnUiThread());

            // Another frame wake while Session B is still in flight must NOT dispatch read_texture #3 (proving Session A did NOT clear Session B's _readbackInFlight!).
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.Equal(2, rbApi.CallLog.Count(static c => c == "read_texture"));

            // Now Session B's real completion fires -> accepted cleanly with lat 22.0 and green (not Session A's red!) pixels!
            InvokeReadTextureCallback(sessionBComp, red: 0, green: 255);
            Assert.Equal(MapLibreFrameAcquireOutcome.ViewChanged, rbEngine.AcquireAndStashFrameOnUiThread());
            Assert.Equal(22.0, rbEngine.RenderedCamera.Center.Latitude, precision: 2);
            var capRbBackend = new CapturingViewportBackend();
            using var capRbMgr = new GpuViewportManager(capRbBackend);
            var capRbCtx = new GpuViewportRenderContext(capRbMgr, capRbBackend, new GpuViewportHandle(1, 1), 2, 2, 2f, 2f, 1f, 1, false);
            Assert.True(rbEngine.TryPresentStashedFrame(ref capRbCtx));
            Assert.Equal(0, capRbBackend.Uploads[0].Pixels[0]);
            Assert.Equal(255, capRbBackend.Uploads[0].Pixels[1]);

            // Drain any followup readback queued by the extra frame wake before testing Busy -> NativeError.
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            rbEngine.HandleReadTextureCompletion(rbEngine.CurrentReadbackEpoch, new MlnCompletionResult { Status = MlnStatus.Cancelled });

            // 3. Non-TargetLost read_texture dispatch failures surface Error; Busy re-arms followup readback.
            rbApi.NextReadTextureStatus = MlnStatus.Busy;
            rbEngine.HandleFrameWake();
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            Assert.True(rbEngine.HasPendingWork);

            // Followup retry hits NativeError -> surfaces MapLibreEngineEventKind.Error.
            rbApi.NextReadTextureStatus = MlnStatus.NativeError;
            _ = rbEngine.AcquireAndStashFrameOnUiThread();
            rbEngine.DrainEventsOnUiThread();
            Assert.Contains(rbEvents, static e => e.Kind == MapLibreEngineEventKind.Error && (e.Message?.Contains("NativeError", StringComparison.Ordinal) ?? false));
        }

        // 4. Disposing Engine 1 settles its pending async ops, AND generation-tagged engine/completion tokens prevent cross-lifetime interference with Engine 2!
        var dispApi1 = new FakeNativeApi { LeaveAddLayerPending = true, LeaveQueryPending = true };
        Task pendingLayerTask1;
        Task<IReadOnlyList<MapRenderedFeature>> pendingQueryTask1;
        int engine1Token;
        using (var dispEngine1 = new NativeMapLibreEngine(MapLibreOptions.Default, dispApi1, useAppleIoSurface: true))
        {
            engine1Token = dispEngine1.EngineToken;
            dispEngine1.HandleMapCreatedCompletion(in okRes);
            dispEngine1.HandleSessionAttachedCompletion(in okRes);
            dispEngine1.DrainEventsOnUiThread();

            pendingLayerTask1 = dispEngine1.AddLayerAsync(new MapLayerSpec("pending-l", MapLayerKind.Line, "src"));
            pendingQueryTask1 = dispEngine1.QueryRenderedFeaturesAsync(100f, 100f);
            Assert.False(pendingLayerTask1.IsCompleted);
            Assert.False(pendingQueryTask1.IsCompleted);
        }

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => pendingLayerTask1);
        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => pendingQueryTask1);

        // Engine 2 reuses Engine 1's slot index (token & 0x3F), but gets a distinct generation-tagged EngineToken!
        var dispApi2 = new FakeNativeApi { LeaveAddLayerPending = true };
        using (var dispEngine2 = new NativeMapLibreEngine(MapLibreOptions.Default, dispApi2, useAppleIoSurface: true))
        {
            Assert.NotEqual(engine1Token, dispEngine2.EngineToken);
            dispEngine2.HandleMapCreatedCompletion(in okRes);
            dispEngine2.HandleSessionAttachedCompletion(in okRes);
            dispEngine2.DrainEventsOnUiThread();

            Task engine2Task = dispEngine2.AddLayerAsync(new MapLayerSpec("e2-layer", MapLayerKind.Line, "src"));
            // Sweeping Engine 1's old token must NOT touch Engine 2's active completion!
            MapLibreNativeCallbacks.FailPendingCompletionsForEngine(engine1Token);
            Assert.False(engine2Task.IsCompleted);

            // Stale completion token from an earlier generation on the same slot index must NOT fire a newly allocated completion!
            int oldSlotToken = MapLibreNativeCallbacks.AllocateCompletionSlot(dispEngine2.EngineToken, static _ => { });
            MapLibreNativeCallbacks.CancelCompletionSlot(oldSlotToken);
            bool newSlotFired = false;
            int newSlotToken = MapLibreNativeCallbacks.AllocateCompletionSlot(dispEngine2.EngineToken, _ => newSlotFired = true);
            MapLibreNativeCallbacks.InvokeCompletionForTesting(oldSlotToken, in okRes);
            Assert.False(newSlotFired);
            MapLibreNativeCallbacks.CancelCompletionSlot(newSlotToken);

            // Stale retirement token from an earlier generation must NOT release a newly allocated retirement slot's frame!
            int[] retireBox = new int[1];
            int oldRetireToken = MapLibreNativeCallbacks.AllocateRetirementSlot(901UL, dispApi2, retireBox);
            MapLibreNativeCallbacks.CancelRetirementSlot(oldRetireToken);
            int newRetireToken = MapLibreNativeCallbacks.AllocateRetirementSlot(902UL, dispApi2, retireBox);
            Assert.Equal(1, retireBox[0]);
            MapLibreNativeCallbacks.InvokeRetirementForTesting((nint)oldRetireToken);
            Assert.Equal(1, retireBox[0]);
            Assert.DoesNotContain(902UL, dispApi2.ReleasedFrames);
            MapLibreNativeCallbacks.InvokeRetirementForTesting((nint)newRetireToken);
            Assert.Equal(0, retireBox[0]);
            Assert.Contains(902UL, dispApi2.ReleasedFrames);
        }

        // 5. Explicit resolver registration is idempotent without [ModuleInitializer] / CA2255 suppression.
        MapLibreNativeLoader.EnsureResolverRegistered();
        MapLibreNativeLoader.EnsureResolverRegistered();
    }

    private static unsafe void InvokeVoidOrAttachCallback(MlnCompletion comp, in MlnCompletionResult result)
    {
        MlnCompletionResult copy = result;
        var fn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)comp.Callback;
        fn(comp.UserData, &copy);
    }

    private static unsafe void InvokeReadTextureCallback(MlnCompletion comp, byte red, byte green)
    {
        byte* px = stackalloc byte[16];
        for (int i = 0; i < 16; i += 4)
        {
            px[i] = red;
            px[i + 1] = green;
            px[i + 2] = 0;
            px[i + 3] = 255;
        }

        MlnTextureReadbackResult rb = new()
        {
            Data = MlnBufferView.FromPointer(px, 16),
            Info = new MlnTextureImageInfo { Width = 2, Height = 2, Stride = 8, ByteLength = 16 },
        };
        MlnCompletionResult res = new()
        {
            Size = (uint)sizeof(MlnCompletionResult),
            Status = MlnStatus.Ok,
            ValueSize = (uint)sizeof(MlnTextureReadbackResult),
            Value = (byte*)&rb,
            ValueCount = 1,
        };
        var fn = (delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)comp.Callback;
        fn(comp.UserData, &res);
    }
}
