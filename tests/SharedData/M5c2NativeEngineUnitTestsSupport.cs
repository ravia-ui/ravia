using System.Runtime.CompilerServices;
using System.Text;
using Ravia.MapLibre.Native;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5c2NativeEngineUnitTests</c> cases, used by more than one suite.</summary>
internal static class M5c2NativeEngineUnitTestsSupport
{
    internal sealed unsafe class FakeNativeApi : IMapLibreNativeApi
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
        public bool NextProjectionOccluded { get; set; }
        public nint NextIoSurfacePtr = 0x123456;
        public bool FailNextAddGeoJson;
        public bool FailRuntimeCreate { get; set; }
        public bool FailSetEventHandler { get; set; }
        public bool FailCreateMap { get; set; }
        public bool FailMapAttach { get; set; }
        public bool FailGetIoSurface { get; set; }
        public bool FailQueryDispatch { get; set; }
        public bool CompleteQueryWithError { get; set; }
        public bool CompleteQueryEmpty { get; set; }
        public bool CompleteAddLayerWithError { get; set; }
        public bool LeaveAddLayerPending { get; set; }
        public bool LeaveQueryPending { get; set; }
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

    internal sealed class RecordingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int WakeCount;
        public int RedrawCount;
        public int PollCount;
        public int ClearCount;
        public bool ThrowOnRequestWake { get; set; }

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

    internal sealed class CapturingViewportBackend : IGpuViewportBackend
    {
        public bool ImportSucceeds = true;
        public bool ImportBudgetExceeded { get; set; }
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

    internal static unsafe MlnCompletionResult CreateOkCompletionResult() =>
        new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
}
