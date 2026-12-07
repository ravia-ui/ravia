using System.Runtime.InteropServices;
using System.Text;
using Ravia.MapLibre;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.Tests;

public sealed class M5c3cMapLibreTier3NativeTests
{
    private sealed unsafe class Tier3FakeNativeApi : IMapLibreNativeApi
    {
        private ulong _nextMapHandle = 100UL;
        private ulong _nextSessionHandle = 200UL;

        public ulong RuntimeHandle { get; } = 777UL;
        public ulong MainMapHandle { get; private set; }
        public ulong LastStaticMapHandle { get; private set; }
        public ulong LastStaticSessionHandle { get; private set; }
        public MlnMapMode LastCreatedMapMode { get; private set; }
        public MlnRuntimeEventFlags LastCreatedMapEventMask { get; private set; }
        public MlnMapOptionFields MainMapFields { get; private set; }
        public uint MainMapSkirtLength { get; private set; }
        public ulong MainMapDrapeMemoryLimit { get; private set; }

        public MlnNetworkStatus CurrentNetworkStatus = MlnNetworkStatus.Online;
        public MapCacheDatabaseOperation? LastCacheOp;
        public ulong LastAmbientCacheLimit;
        public readonly List<string> CallLog = [];
        public readonly Dictionary<string, string> StyleRootProperties = new(StringComparer.Ordinal);
        public readonly Dictionary<string, byte[]> StyleRootRawBytes = new(StringComparer.Ordinal);
        public readonly List<(string SourceId, string Json)> AddedSources = [];

        public MlnCameraDelta LastCameraDelta;
        public MlnCameraDeltaFields LastCameraDeltaFields;
        public MlnAnimationOptions LastCameraDeltaAnimation;

        public bool DeferStaticStyleLoad;
        public int PendingStaticStyleCompletionSlot;
        public bool DeferStillImageCompletion;
        public int PendingStillImageCompletionSlot;
        public bool FailStillImageAsync;
        public bool FailOfflineGetNotFound;
        public bool FailOfflineDeleteCancelled;
        public bool ReturnStridedStillImage = true;
        public bool RuntimeDisposed;
        public bool StaticDisposedBeforeRuntimeDispose;
        public ManualResetEventSlim? SessionDisposeEntered;
        public ManualResetEventSlim? ReleaseSessionDispose;

        public uint CVersion() => 0u;

        public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic)
        {
            *outRuntime = RuntimeHandle;
            CallLog.Add("runtime_create");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic)
        {
            StaticDisposedBeforeRuntimeDispose =
                LastStaticMapHandle == 0 ||
                (CallLog.Contains($"session_dispose:{LastStaticSessionHandle}") &&
                 CallLog.Contains($"map_dispose:{LastStaticMapHandle}"));
            RuntimeDisposed = true;
            CallLog.Add("runtime_dispose");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastAmbientCacheLimit = sizeBytes;
            CallLog.Add($"ambient_limit:{sizeBytes}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            ulong h = _nextMapHandle++;
            *outMap = h;
            LastCreatedMapMode = options->MapMode;
            LastCreatedMapEventMask = options->EventMask;
            if (options->MapMode == MlnMapMode.Continuous && MainMapHandle == 0)
            {
                MainMapHandle = h;
                MainMapFields = options->Fields;
                MainMapSkirtLength = options->TerrainSkirtLength;
                MainMapDrapeMemoryLimit = options->TerrainDrapeMemoryLimit;
            }
            else if (options->MapMode == MlnMapMode.Static)
            {
                LastStaticMapHandle = h;
            }

            CallLog.Add($"create_map:{options->MapMode}:{h}:mask={(ulong)options->EventMask}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"map_dispose:{map}");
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
            ulong h = _nextSessionHandle++;
            *outSession = h;
            if (map == LastStaticMapHandle)
            {
                LastStaticSessionHandle = h;
            }

            CallLog.Add($"map_attach:{map}:{h}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic)
        {
            if (session == LastStaticSessionHandle && SessionDisposeEntered is not null)
            {
                SessionDisposeEntered.Set();
                _ = ReleaseSessionDispose?.Wait(TimeSpan.FromSeconds(5));
            }

            CallLog.Add($"session_dispose:{session}");
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void RenderFrameBatchRelease(ulong batch) { }
        public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.NotFound;
        public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;
        public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"read_texture:{session}");
            uint w = 4;
            uint h = 3;
            uint stride = ReturnStridedStillImage ? (w * 4u) + 8u : w * 4u; // 8-byte padding per row!
            byte[] pixels = new byte[stride * h];
            for (uint y = 0; y < h; y++)
            {
                for (uint x = 0; x < w; x++)
                {
                    uint idx = (y * stride) + (x * 4u);
                    pixels[idx + 0] = (byte)(10 + (x * 20) + y);
                    pixels[idx + 1] = (byte)(30 + (y * 40));
                    pixels[idx + 2] = (byte)(60 + (x * 15));
                    pixels[idx + 3] = 255;
                }

                if (ReturnStridedStillImage)
                {
                    for (uint pad = w * 4u; pad < stride; pad++)
                    {
                        pixels[(y * stride) + pad] = 0xEE;
                    }
                }
            }

            fixed (byte* pPixels = pixels)
            {
                MlnTextureReadbackResult rb = new()
                {
                    Info = new MlnTextureImageInfo
                    {
                        Width = w,
                        Height = h,
                        Stride = stride,
                        ByteLength = (nuint)pixels.Length,
                    },
                    Data = MlnBufferView.FromPointer(pPixels, pixels.Length),
                };
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&rb,
                    ValueSize = (uint)sizeof(MlnTextureReadbackResult),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic) => MlnStatus.NotFound;
        public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;
        public void MapProjectionRelease(ulong projection) { }
        public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;
        public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;
        public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;
        public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic) => MlnStatus.Unsupported;

        public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_style_url:{map}:{url.DecodeUtf8()}");
            if (map == LastStaticMapHandle && DeferStaticStyleLoad)
            {
                PendingStaticStyleCompletionSlot = (int)completion->UserData;
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"set_style_json:{map}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            string key = propertyName.DecodeUtf8();
            byte[] raw = valueJson.Size > 0 && valueJson.Data is not null
                ? new ReadOnlySpan<byte>(valueJson.Data, (int)valueJson.Size).ToArray()
                : Array.Empty<byte>();
            StyleRootRawBytes[key] = raw;
            string text = Encoding.UTF8.GetString(raw);
            if (text == "null")
            {
                StyleRootProperties.Remove(key);
            }
            else
            {
                StyleRootProperties[key] = text;
            }

            CallLog.Add($"set_root_prop:{map}:{key}:{text}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"update_camera:{map}:mode={update->Mode}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastCameraDelta = *delta;
            LastCameraDeltaFields = delta->Fields;
            LastCameraDeltaAnimation = delta->Animation;
            CallLog.Add($"apply_camera_delta:{map}:dur={delta->Animation.DurationMs}:fields={(ulong)delta->Fields}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }

        public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            string id = sourceId.DecodeUtf8();
            string payload = sourceJson.DecodeUtf8();
            AddedSources.Add((id, payload));
            CallLog.Add($"add_source_json:{id}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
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
        public MlnStatus RenderSessionQueryRenderedFeatures(ulong session, MlnRenderedQueryGeometry* geometry, MlnRenderedFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetGeoJsonSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetGeoJsonSourceSynchronousTiling(ulong map, MlnBufferView sourceId, byte enabled, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionQuerySourceFeatures(ulong session, MlnBufferView sourceId, MlnSourceFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionGetClusterChildren(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionGetClusterLeaves(ulong session, MlnBufferView sourceId, uint clusterId, uint limit, uint offset, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RenderSessionGetClusterExpansionZoom(ulong session, MlnBufferView sourceId, uint clusterId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetStyleImage(ulong map, MlnBufferView imageId, MlnPremultipliedRgba8Image* image, MlnStyleImageOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapRemoveStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapGetStyleImage(ulong map, MlnBufferView imageId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapAddImageSourceImage(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetImageSourceUrl(ulong map, MlnBufferView sourceId, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetImageSourceImage(ulong map, MlnBufferView sourceId, MlnPremultipliedRgba8Image* image, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapSetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnLatLng* coordinates, nuint coordinateCount, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus MapGetImageSourceCoordinates(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeSetHttpHeaderTransform(ulong runtime, MlnHttpHeaderTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeClearHttpHeaderTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus HttpHeaderTransformResponseSetHeader(MlnHttpHeaderTransformResponse* response, MlnBufferView name, MlnBufferView value, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetResourceTransform(ulong runtime, MlnResourceTransform* transform, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus RuntimeClearResourceTransform(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { CompleteOk(completion); return MlnStatus.Ok; }
        public MlnStatus ResourceTransformRequestComplete(ulong request, MlnBufferView url, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus ResourceTransformRequestFail(ulong request, MlnResourceTransformError* error, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void ResourceTransformRequestRelease(ulong request) { }

        public MlnStatus NetworkGetStatus(MlnNetworkStatus* outStatus, MlnDiagnostic* outDiagnostic)
        {
            *outStatus = CurrentNetworkStatus;
            CallLog.Add($"network_get:{CurrentNetworkStatus}");
            return MlnStatus.Ok;
        }

        public MlnStatus NetworkSetStatus(MlnNetworkStatus status, MlnDiagnostic* outDiagnostic)
        {
            CurrentNetworkStatus = status;
            CallLog.Add($"network_set:{status}");
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeRunCacheDatabaseOperation(ulong runtime, MlnCacheDatabaseOperation operation, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            LastCacheOp = (MapCacheDatabaseOperation)(byte)operation;
            CallLog.Add($"cache_op:{operation}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeCreateOfflineRegion(ulong runtime, MlnOfflineRegionDefinition* definition, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_create:{definition->Type}:meta={metadataSize}");
            MlnOfflineRegionInfo info = new()
            {
                Id = definition->Type == MlnOfflineRegionDefinitionType.TilePyramid ? 11 : 22,
                Definition = *definition,
                Metadata = metadata,
                MetadataSize = metadataSize,
            };
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&info,
                ValueSize = (uint)sizeof(MlnOfflineRegionInfo),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeGetOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_get:{regionId}");
            if (FailOfflineGetNotFound)
            {
                MlnCompletionResult nf = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.NotFound };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in nf);
                return MlnStatus.Ok;
            }

            byte[] url = "https://style.example/map.json"u8.ToArray();
            byte[] meta = "meta"u8.ToArray();
            fixed (byte* pUrl = url)
            fixed (byte* pMeta = meta)
            {
                MlnOfflineRegionInfo info = BuildSamplePyramidInfo(regionId, pUrl, url.Length, pMeta, (nuint)meta.Length);
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&info,
                    ValueSize = (uint)sizeof(MlnOfflineRegionInfo),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeListOfflineRegions(ulong runtime, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add("offline_list");
            return CompleteStridedRegionList(completion, stridePaddingBytes: 16);
        }

        public MlnStatus RuntimeMergeOfflineRegions(ulong runtime, MlnBufferView sideDatabasePath, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_merge:{sideDatabasePath.DecodeUtf8()}");
            return CompleteStridedRegionList(completion, stridePaddingBytes: 8);
        }

        public MlnStatus RuntimeUpdateOfflineRegionMetadata(ulong runtime, long regionId, byte* metadata, nuint metadataSize, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_update_meta:{regionId}:len={metadataSize}");
            byte[] url = "https://style.example/map.json"u8.ToArray();
            fixed (byte* pUrl = url)
            {
                MlnOfflineRegionInfo info = BuildSamplePyramidInfo(regionId, pUrl, url.Length, metadata, metadataSize);
                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = (byte*)&info,
                    ValueSize = (uint)sizeof(MlnOfflineRegionInfo),
                    ValueCount = 1,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeGetOfflineRegionStatus(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_status:{regionId}");
            MlnOfflineRegionStatus st = new()
            {
                DownloadState = MlnOfflineRegionDownloadState.Active,
                CompletedResourceCount = 5,
                CompletedResourceSize = 1024,
                CompletedTileCount = 4,
                RequiredTileCount = 10,
                CompletedTileSize = 800,
                RequiredResourceCount = 12,
                RequiredResourceCountIsPrecise = 1,
                Complete = 0,
            };
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&st,
                ValueSize = (uint)sizeof(MlnOfflineRegionStatus),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeGetOfflineRegionExpiry(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_expiry:{regionId}");
            MlnOfflineRegionExpiry ex = new()
            {
                Fields = MlnOfflineRegionExpiryFields.StaleAfter | MlnOfflineRegionExpiryFields.UsableOfflineUntil,
                StaleAfterUnixMs = 1_800_000_000_000L,
                UsableOfflineUntilUnixMs = 1_900_000_000_000L,
                StaleResourceCount = 3,
                UnusableResourceCount = 1,
            };
            MlnCompletionResult res = new()
            {
                Size = (uint)sizeof(MlnCompletionResult),
                Status = MlnStatus.Ok,
                Value = (byte*)&ex,
                ValueSize = (uint)sizeof(MlnOfflineRegionExpiry),
                ValueCount = 1,
            };
            MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetOfflineRegionObserved(ulong runtime, long regionId, MlnRuntimeEventFlags events, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_observe:{regionId}:{(ulong)events}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeSetOfflineRegionDownloadState(ulong runtime, long regionId, MlnOfflineRegionDownloadState state, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_state:{regionId}:{state}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeInvalidateOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_invalidate:{regionId}");
            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus RuntimeDeleteOfflineRegion(ulong runtime, long regionId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"offline_delete:{regionId}");
            if (FailOfflineDeleteCancelled)
            {
                MlnCompletionResult cancelled = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Cancelled };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in cancelled);
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        public MlnStatus MapGetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            string key = propertyName.DecodeUtf8();
            CallLog.Add($"get_root_prop:{key}");
            if (!StyleRootProperties.TryGetValue(key, out string? json))
            {
                CompleteOk(completion);
                return MlnStatus.Ok;
            }

            byte[] bytes = Encoding.UTF8.GetBytes(json);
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

            return MlnStatus.Ok;
        }

        public MlnStatus MapRequestStillImage(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic)
        {
            CallLog.Add($"request_still_image:{map}");
            if (DeferStillImageCompletion)
            {
                PendingStillImageCompletionSlot = (int)completion->UserData;
                return MlnStatus.Ok;
            }

            if (FailStillImageAsync)
            {
                MlnCompletionResult err = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.InvalidState };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in err);
                return MlnStatus.Ok;
            }

            CompleteOk(completion);
            return MlnStatus.Ok;
        }

        private static MlnOfflineRegionInfo BuildSamplePyramidInfo(long id, byte* pUrl, int urlLen, byte* pMeta, nuint metaLen)
        {
            var pyramid = new MlnOfflineTilePyramidRegionDefinition
            {
                StyleUrl = MlnBufferView.FromPointer(pUrl, urlLen),
                Bounds = new MlnLatLngBounds
                {
                    Southwest = new MlnLatLng { Latitude = 50.0, Longitude = 19.8 },
                    Northeast = new MlnLatLng { Latitude = 50.1, Longitude = 20.0 },
                },
                MinZoom = 10.0,
                MaxZoom = 14.0,
                PixelRatio = 2f,
                IncludeIdeographs = 1,
            };
            return new MlnOfflineRegionInfo
            {
                Id = id,
                Definition = MlnOfflineRegionDefinition.CreateTilePyramid(in pyramid),
                Metadata = pMeta,
                MetadataSize = metaLen,
            };
        }

        private static MlnStatus CompleteStridedRegionList(MlnCompletion* completion, int stridePaddingBytes)
        {
            int elemStride = sizeof(MlnOfflineRegionInfo) + stridePaddingBytes;
            byte[] url = "https://style.example/map.json"u8.ToArray();
            byte[] geom = """{"type":"Point","coordinates":[19.9,50.0]}"""u8.ToArray();
            byte[] meta = "tag"u8.ToArray();
            byte[] buffer = new byte[elemStride * 2];

            fixed (byte* pUrl = url)
            fixed (byte* pGeom = geom)
            fixed (byte* pMeta = meta)
            fixed (byte* pBuf = buffer)
            {
                MlnOfflineRegionInfo r0 = BuildSamplePyramidInfo(101, pUrl, url.Length, pMeta, (nuint)meta.Length);
                var geomDef = new MlnOfflineGeometryRegionDefinition
                {
                    StyleUrl = MlnBufferView.FromPointer(pUrl, url.Length),
                    Geometry = MlnBufferView.FromPointer(pGeom, geom.Length),
                    MinZoom = 8.0,
                    MaxZoom = 12.0,
                    PixelRatio = 1f,
                    IncludeIdeographs = 0,
                };
                MlnOfflineRegionInfo r1 = new()
                {
                    Id = 202,
                    Definition = MlnOfflineRegionDefinition.CreateGeometry(in geomDef),
                    Metadata = null,
                    MetadataSize = 0,
                };

                Buffer.MemoryCopy(&r0, pBuf, elemStride, sizeof(MlnOfflineRegionInfo));
                Buffer.MemoryCopy(&r1, pBuf + elemStride, elemStride, sizeof(MlnOfflineRegionInfo));

                MlnCompletionResult res = new()
                {
                    Size = (uint)sizeof(MlnCompletionResult),
                    Status = MlnStatus.Ok,
                    Value = pBuf,
                    ValueSize = (uint)elemStride,
                    ValueCount = 2,
                };
                MapLibreNativeCallbacks.InvokeCompletionForTesting((int)completion->UserData, in res);
            }

            return MlnStatus.Ok;
        }

        private static void CompleteOk(MlnCompletion* completion)
        {
            if (completion is null || completion->Callback == 0)
            {
                return;
            }

            MlnCompletionResult ok = new() { Size = (uint)sizeof(MlnCompletionResult), Status = MlnStatus.Ok };
            ((delegate* unmanaged[Cdecl]<nint, MlnCompletionResult*, void>)completion->Callback)(completion->UserData, &ok);
        }
    }

    private sealed class CountingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int WakeCount;
        public int RedrawCount;
        public void RequestRedraw() => RedrawCount++;
        public void RequestWake() => WakeCount++;
        public void PollExternalRetirements() { }
        public void ClearExternalBacking(GpuViewportHandle handle) { }
    }

    private static void DispatchRuntimeEvent(NativeMapLibreEngine engine, MlnRuntimeEvent ev)
    {
        engine.HandleRuntimeEvent(in ev);
    }

    private static unsafe void DispatchOfflineErrorEvent(NativeMapLibreEngine engine, ulong source, long regionId, MlnResourceErrorReason reason, string message)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(message);
        fixed (byte* pMsg = bytes)
        {
            MlnRuntimeEvent ev = default;
            ev.Type = MlnRuntimeEventType.OfflineRegionResponseError;
            ev.PayloadType = MlnRuntimeEventPayloadType.OfflineRegionResponseError;
            ev.Source = source;
            ev.Message = MlnBufferView.FromPointer(pMsg, bytes.Length);
            ev.OfflineRegionResponseError.RegionId = regionId;
            ev.OfflineRegionResponseError.Reason = reason;
            engine.HandleRuntimeEvent(in ev);
        }
    }

    // Must-Fail #2: Exact C-ABI struct sizes & field offsets matching clang -std=c23 against pinned maplibre-native-c v0.202612.2.
    [Fact]
    public unsafe void M5c3c_NativeCAbi_StructSizesAndOffsets_MatchClangC23()
    {
        Assert.Equal(72, sizeof(MlnOfflineTilePyramidRegionDefinition));
        Assert.Equal(56, sizeof(MlnOfflineGeometryRegionDefinition));
        Assert.Equal(72, sizeof(MlnOfflineRegionDefinitionData));
        Assert.Equal(80, sizeof(MlnOfflineRegionDefinition));
        Assert.Equal(104, sizeof(MlnOfflineRegionInfo));
        Assert.Equal(64, sizeof(MlnOfflineRegionStatus));
        Assert.Equal(40, sizeof(MlnOfflineRegionExpiry));
        Assert.Equal(72, sizeof(MlnRuntimeEventOfflineRegionStatus));
        Assert.Equal(16, sizeof(MlnRuntimeEventOfflineRegionResponseError));
        Assert.Equal(120, sizeof(MlnRuntimeEvent));
        Assert.Equal(176, sizeof(MlnCameraDelta));
        Assert.Equal(80, sizeof(MlnMapOptions));

        Assert.Equal(48, (int)Marshal.OffsetOf<MlnRuntimeEvent>(nameof(MlnRuntimeEvent.OfflineRegionStatus)));
        Assert.Equal(48, (int)Marshal.OffsetOf<MlnRuntimeEvent>(nameof(MlnRuntimeEvent.OfflineRegionResponseError)));
        Assert.Equal(8, (int)Marshal.OffsetOf<MlnOfflineRegionDefinition>(nameof(MlnOfflineRegionDefinition.Data)));
        Assert.Equal(8, (int)Marshal.OffsetOf<MlnOfflineRegionInfo>(nameof(MlnOfflineRegionInfo.Definition)));
        Assert.Equal(88, (int)Marshal.OffsetOf<MlnOfflineRegionInfo>(nameof(MlnOfflineRegionInfo.Metadata)));
        Assert.Equal(96, (int)Marshal.OffsetOf<MlnOfflineRegionInfo>(nameof(MlnOfflineRegionInfo.MetadataSize)));
        Assert.Equal(68, (int)Marshal.OffsetOf<MlnMapOptions>(nameof(MlnMapOptions.TerrainSkirtLength)));
        Assert.Equal(72, (int)Marshal.OffsetOf<MlnMapOptions>(nameof(MlnMapOptions.TerrainDrapeMemoryLimit)));
    }

    // Must-Fail #3: Offline region lifecycle (TilePyramid & Geometry), nullable GetOfflineRegionAsync (hit/miss),
    // ValueSize-strided List/Merge, metadata, status, expiry, observe, start/pause, invalidate, delete,
    // OFFLINE_REGION_STATUS_CHANGED / OFFLINE_REGION_RESPONSE_ERROR with 0 RequestDemand & 0 NotifyChanged,
    // cache DB ops, ambient cache size, network status, and non-zero mismatched-source filtering.
    [Fact]
    public async Task M5c3c_NativeEngine_OfflineRegions_Events_ZeroIdleCpu_CacheOps_And_NetworkStatus()
    {
        var api = new Tier3FakeNativeApi();
        var host = new CountingInvalidationHost();
        using var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false);

        int engineEventCount = 0;
        engine.AttachHost(host, _ => engineEventCount++);

        MapOfflineRegionStatusEvent? receivedStatus = null;
        MapOfflineRegionErrorEvent? receivedError = null;
        engine.AttachOfflineEventHandlers(
            onStatusChanged: ev => receivedStatus = ev,
            onError: ev => receivedError = ev);

        // Network status round-trip.
        Assert.Equal(MapNetworkStatus.Online, engine.GetNetworkStatus());
        engine.SetNetworkStatus(MapNetworkStatus.Offline);
        Assert.Equal(MapNetworkStatus.Offline, engine.GetNetworkStatus());
        engine.SetNetworkStatus(MapNetworkStatus.Online);

        // Create TilePyramid & Geometry regions.
        var bounds = new GeoBounds(50.0, 19.8, 50.1, 20.0);
        MapOfflineRegionDefinition pyramidDef = MapOfflineRegionDefinition.FromBounds("https://style.example/map.json", bounds, 10, 14, 2f, true);
        MapOfflineRegionInfo createdPyramid = await engine.CreateOfflineRegionAsync(pyramidDef, "m1"u8.ToArray());
        Assert.Equal(11L, createdPyramid.Id);
        Assert.Equal("m1", Encoding.UTF8.GetString(createdPyramid.Metadata));

        MapOfflineRegionDefinition geomDef = MapOfflineRegionDefinition.FromGeometry(
            "https://style.example/map.json",
            """{"type":"Point","coordinates":[19.9,50.0]}""");
        MapOfflineRegionInfo createdGeom = await engine.CreateOfflineRegionAsync(geomDef);
        Assert.Equal(22L, createdGeom.Id);
        Assert.Empty(createdGeom.Metadata);

        // Nullable GetOfflineRegionAsync (hit and NotFound -> null).
        MapOfflineRegionInfo? hit = await engine.GetOfflineRegionAsync(11L);
        Assert.NotNull(hit);
        Assert.Equal(11L, hit.Value.Id);
        api.FailOfflineGetNotFound = true;
        Assert.Null(await engine.GetOfflineRegionAsync(999L));
        api.FailOfflineGetNotFound = false;

        // ValueSize-strided List & Merge decode both TilePyramid and Geometry elements accurately.
        IReadOnlyList<MapOfflineRegionInfo> listed = await engine.ListOfflineRegionsAsync();
        Assert.Equal(2, listed.Count);
        Assert.Equal(101L, listed[0].Id);
        Assert.Equal(MapOfflineRegionDefinitionKind.TilePyramid, listed[0].Definition.Kind);
        Assert.Equal(202L, listed[1].Id);
        Assert.Equal(MapOfflineRegionDefinitionKind.Geometry, listed[1].Definition.Kind);

        IReadOnlyList<MapOfflineRegionInfo> merged = await engine.MergeOfflineRegionsAsync("/tmp/pack.sqlite");
        Assert.Equal(2, merged.Count);

        // Metadata update (non-empty and empty), status, expiry, observe, state, invalidate, delete.
        MapOfflineRegionInfo updatedMeta = await engine.UpdateOfflineRegionMetadataAsync(11L, "updated"u8.ToArray());
        Assert.Equal("updated", Encoding.UTF8.GetString(updatedMeta.Metadata));
        MapOfflineRegionInfo clearedMeta = await engine.UpdateOfflineRegionMetadataAsync(11L, ReadOnlyMemory<byte>.Empty);
        Assert.Empty(clearedMeta.Metadata);

        MapOfflineRegionStatus status = await engine.GetOfflineRegionStatusAsync(11L);
        Assert.Equal(MapOfflineRegionDownloadState.Active, status.DownloadState);
        Assert.Equal(4UL, status.CompletedTileCount);
        Assert.True(status.RequiredResourceCountIsPrecise);

        MapOfflineRegionExpiry expiry = await engine.GetOfflineRegionExpiryAsync(11L);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000L), expiry.StaleAfter);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_900_000_000_000L), expiry.UsableOfflineUntil);
        Assert.Equal(3UL, expiry.StaleResourceCount);
        Assert.Equal(1UL, expiry.UnusableResourceCount);

        await engine.SetOfflineRegionObservedAsync(11L, observed: true);
        await engine.SetOfflineRegionDownloadStateAsync(11L, MapOfflineRegionDownloadState.Active);
        await engine.SetOfflineRegionDownloadStateAsync(11L, MapOfflineRegionDownloadState.Inactive);
        await engine.InvalidateOfflineRegionAsync(11L);
        await engine.DeleteOfflineRegionAsync(11L);

        // Native MlnStatus.Cancelled resolves cleanly to OperationCanceledException.
        api.FailOfflineDeleteCancelled = true;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.DeleteOfflineRegionAsync(11L));
        api.FailOfflineDeleteCancelled = false;

        // Cache DB ops & ambient cache size.
        await engine.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Clear);
        Assert.Equal(MapCacheDatabaseOperation.Clear, api.LastCacheOp);
        await engine.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Invalidate);
        await engine.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Pack);
        await engine.RunCacheDatabaseOperationAsync(MapCacheDatabaseOperation.Reset);
        await engine.SetMaximumAmbientCacheSizeAsync(64UL * 1024UL * 1024UL);
        Assert.Equal(64UL * 1024UL * 1024UL, api.LastAmbientCacheLimit);

        // Offline runtime events: route via dedicated zero-boxing queues, wake host, ZERO RequestRedraw, ZERO generic events, ZERO frame demands!
        engine.DrainEventsOnUiThread();
        int redrawsBefore = host.RedrawCount;
        int eventsBefore = engineEventCount;
        int wakesBefore = host.WakeCount;
        bool hadPendingBefore = engine.HasPendingWork;

        // Mismatched non-zero runtime source handle MUST be ignored.
        MlnRuntimeEvent wrongSourceEv = default;
        wrongSourceEv.Type = MlnRuntimeEventType.OfflineRegionStatusChanged;
        wrongSourceEv.PayloadType = MlnRuntimeEventPayloadType.OfflineRegionStatus;
        wrongSourceEv.Source = api.RuntimeHandle + 999UL;
        wrongSourceEv.OfflineRegionStatus.RegionId = 999L;
        DispatchRuntimeEvent(engine, wrongSourceEv);
        engine.DrainEventsOnUiThread();
        Assert.Null(receivedStatus);

        // Matching runtime source handle delivers status & error cleanly with 0 redraws / 0 generic events.
        MlnRuntimeEvent statusEv = default;
        statusEv.Type = MlnRuntimeEventType.OfflineRegionStatusChanged;
        statusEv.PayloadType = MlnRuntimeEventPayloadType.OfflineRegionStatus;
        statusEv.Source = api.RuntimeHandle;
        statusEv.OfflineRegionStatus.RegionId = 11L;
        statusEv.OfflineRegionStatus.Status = new MlnOfflineRegionStatus
        {
            DownloadState = MlnOfflineRegionDownloadState.Active,
            CompletedResourceCount = 9,
            RequiredResourceCount = 10,
            RequiredResourceCountIsPrecise = 1,
            Complete = 0,
        };
        DispatchRuntimeEvent(engine, statusEv);
        DispatchOfflineErrorEvent(engine, api.RuntimeHandle, 11L, MlnResourceErrorReason.Connection, "Connection reset");

        engine.DrainEventsOnUiThread();
        Assert.True(host.WakeCount > wakesBefore, "Offline event should wake UI thread to drain callback.");
        Assert.Equal(hadPendingBefore, engine.HasPendingWork);
        Assert.Equal(redrawsBefore, host.RedrawCount);
        Assert.Equal(eventsBefore, engineEventCount);
        Assert.Equal(11L, receivedStatus?.RegionId);
        Assert.Equal(9UL, receivedStatus?.Status.CompletedResourceCount);
        Assert.Equal(11L, receivedError?.RegionId);
        Assert.Equal(MapResourceErrorReason.Connection, receivedError?.Reason);
        Assert.Equal("Connection reset", receivedError?.Message);
    }

    // Must-Fail #6: AddRasterDemSourceAsync, SetTerrainAsync/SetSkyAsync/SetLightAsync pre-style buffering & FIFO flush,
    // NOT replayed across style reload, "null"u8 4-byte reset, Get*Async decode & empty-result null,
    // MlnMapOptions TerrainSkirtLength / TerrainDrapeMemoryLimit, and animated ApplyCameraDelta anchor guard.
    [Fact]
    public async Task M5c3c_NativeEngine_TerrainSkyLight_MapOptions_And_AnimatedCameraDelta()
    {
        var api = new Tier3FakeNativeApi();
        var opts = new MapLibreOptions
        {
            TerrainSkirtLength = MapTerrainSkirtLength.None,
            TerrainDrapeMemoryLimitBytes = 48UL * 1024UL * 1024UL,
        };
        using var engine = new NativeMapLibreEngine(opts, api, useAppleIoSurface: false);
        using var ctrl = new MapLibreController(
            center: new GeoPoint(50.0647, 19.9450),
            zoom: 12.0,
            engineFactory: _ => engine);

        // Verify MlnMapOptions terrain fields populated on RuntimeCreateMap.
        Assert.True((api.MainMapFields & MlnMapOptionFields.TerrainSkirtLength) != 0);
        Assert.True((api.MainMapFields & MlnMapOptionFields.TerrainDrapeMemoryLimit) != 0);
        Assert.Equal((uint)MlnTerrainSkirtLength.None, api.MainMapSkirtLength);
        Assert.Equal(48UL * 1024UL * 1024UL, api.MainMapDrapeMemoryLimit);

        // Queue DEM/terrain/sky/light BEFORE style loads -> buffered FIFO!
        Task tDem = ctrl.AddRasterDemSourceAsync(new MapRasterDemSourceSpec("dem", Url: "https://dem.example/tiles.json", Encoding: MapRasterDemEncoding.Mapbox, TileSize: 512));
        Task tTerrain = ctrl.SetTerrainAsync(new MapTerrainSpec("dem", Exaggeration: 1.8));
        Task tSky = ctrl.SetSkyAsync(new MapSkySpec(SkyColor: "#112233", AtmosphereBlend: 0.7));
        Task tLight = ctrl.SetLightAsync(new MapLightSpec(Anchor: "map", Color: "#ffeecc", Intensity: 0.6, PositionRadial: 1.5, PositionAzimuthal: 180, PositionPolar: 45));
        Assert.False(tDem.IsCompleted);

        // Simulate style load event on main map.
        MlnRuntimeEvent styleEv = default;
        styleEv.Type = MlnRuntimeEventType.MapStyleLoaded;
        styleEv.Source = api.MainMapHandle;
        DispatchRuntimeEvent(engine, styleEv);
        engine.DrainEventsOnUiThread();

        await Task.WhenAll(tDem, tTerrain, tSky, tLight);

        int idxDem = api.CallLog.IndexOf("add_source_json:dem");
        int idxTer = api.CallLog.FindIndex(s => s.StartsWith($"set_root_prop:{api.MainMapHandle}:terrain:", StringComparison.Ordinal));
        int idxSky = api.CallLog.FindIndex(s => s.StartsWith($"set_root_prop:{api.MainMapHandle}:sky:", StringComparison.Ordinal));
        int idxLight = api.CallLog.FindIndex(s => s.StartsWith($"set_root_prop:{api.MainMapHandle}:light:", StringComparison.Ordinal));
        Assert.True(idxDem >= 0 && idxTer > idxDem && idxSky > idxTer && idxLight > idxSky, "Pre-style ops must flush in strict FIFO order.");

        // Get*Async decodes normalized JSON back to typed specs.
        Assert.Equal(new MapTerrainSpec("dem", 1.8), await ctrl.GetTerrainAsync());
        MapSkySpec? sky = await ctrl.GetSkyAsync();
        Assert.Equal("#112233", sky?.SkyColor);
        Assert.Equal(0.7, sky?.AtmosphereBlend);
        MapLightSpec? light = await ctrl.GetLightAsync();
        Assert.Equal("map", light?.Anchor);
        Assert.Equal(0.6, light?.Intensity);

        // Reset with null passes exact 4-byte "null"u8 UTF-8 literal!
        await ctrl.SetTerrainAsync(null);
        await ctrl.SetSkyAsync(null);
        await ctrl.SetLightAsync(null);
        Assert.Equal("null"u8.ToArray(), api.StyleRootRawBytes["terrain"]);
        Assert.Equal("null"u8.ToArray(), api.StyleRootRawBytes["sky"]);
        Assert.Equal("null"u8.ToArray(), api.StyleRootRawBytes["light"]);
        Assert.Null(await ctrl.GetTerrainAsync());
        Assert.Null(await ctrl.GetSkyAsync());
        Assert.Null(await ctrl.GetLightAsync());

        // Switching style does NOT replay old style mutations.
        int callCountBeforeReload = api.CallLog.Count;
        ctrl.SetStyleUrl("https://style.example/v2.json");
        DispatchRuntimeEvent(engine, styleEv);
        engine.DrainEventsOnUiThread();
        Assert.DoesNotContain(api.CallLog.Skip(callCountBeforeReload), s => s.StartsWith("add_source_json:dem", StringComparison.Ordinal));

        // Animated ApplyCameraDelta sets Duration + UnitBezier ease-out AND omits Anchor when Offset + DurationMs combine!
        var animatedWithOffsetAndAnchor = new MapLibreCameraDelta(
            PanX: -100,
            PanY: 50,
            AnchorX: 320,
            AnchorY: 240,
            DurationMs: 250,
            UseEaseOut: true);
        engine.ApplyCameraDelta(in animatedWithOffsetAndAnchor);
        Assert.Equal(250.0, api.LastCameraDeltaAnimation.DurationMs);
        Assert.True((api.LastCameraDeltaAnimation.Fields & MlnAnimationOptionFields.Duration) != 0);
        Assert.True((api.LastCameraDeltaAnimation.Fields & MlnAnimationOptionFields.Easing) != 0);
        Assert.True((api.LastCameraDeltaFields & MlnCameraDeltaFields.Offset) != 0);
        Assert.True((api.LastCameraDeltaFields & MlnCameraDeltaFields.Anchor) == 0, "Anchor MUST be omitted when Offset + DurationMs > 0 combine!");
        Assert.Equal(0.25, api.LastCameraDeltaAnimation.Easing.X1);
        Assert.Equal(1.0, api.LastCameraDeltaAnimation.Easing.Y1);
    }

    // Must-Fail #7 (Native half): Ephemeral MLN_MAP_MODE_STATIC pipeline, EventMask==None,
    // style load await before Globe projection, JumpTo camera/padding, MapRequestStillImage,
    // row-strided ReadTexture copy (Stride > Width*4), cancellation, error, and engine Dispose()
    // tearing down active StillImageJobs BEFORE RuntimeDispose.
    [Fact]
    public async Task M5c3c_NativeEngine_StillImage_Pipeline_StrideCopy_Cancel_Error_And_TeardownSafety()
    {
        // 1. Happy path with Globe projection, Padding, and row-strided readback.
        var api = new Tier3FakeNativeApi { ReturnStridedStillImage = true };
        using (var engine = new NativeMapLibreEngine(MapLibreOptions.Default, api, useAppleIoSurface: false))
        {
            engine.SetProjection(MapProjectionKind.Globe);
            var req = new MapStillImageRequest(
                Width: 4,
                Height: 3,
                ScaleFactor: 1f,
                Camera: new MapCameraState(new GeoPoint(50.06, 19.94), Zoom: 12.0, Pitch: 15.0, Bearing: 30.0, Projection: MapProjectionKind.Globe),
                Padding: new MapEdgeInsets(Top: 10, Right: 20, Bottom: 30, Left: 40),
                StyleUrl: "https://style.example/globe.json");

            using MapStillImage img = await engine.RequestStillImageAsync(req);
            Assert.Equal(4u, img.Width);
            Assert.Equal(3u, img.Height);
            Assert.Equal(4 * 3 * 4, img.Pixels.Length);
            // Verify sentinel padding bytes (0xEE) did NOT leak into tightly packed buffer!
            Assert.DoesNotContain((byte)0xEE, img.Pixels.ToArray());
            Assert.Equal((byte)10, img.Pixels[0]);
            Assert.Equal((byte)30, img.Pixels[1]);

            Assert.Equal(MlnMapMode.Static, api.LastCreatedMapMode);
            Assert.Equal(MlnRuntimeEventFlags.None, api.LastCreatedMapEventMask);

            int idxStyle = api.CallLog.FindIndex(s => s.StartsWith($"set_style_url:{api.LastStaticMapHandle}:", StringComparison.Ordinal));
            int idxProj = api.CallLog.FindIndex(s => s.StartsWith($"set_root_prop:{api.LastStaticMapHandle}:projection:", StringComparison.Ordinal));
            int idxCam = api.CallLog.FindIndex(s => s.StartsWith($"update_camera:{api.LastStaticMapHandle}:", StringComparison.Ordinal));
            int idxReq = api.CallLog.IndexOf($"request_still_image:{api.LastStaticMapHandle}");
            int idxRead = api.CallLog.IndexOf($"read_texture:{api.LastStaticSessionHandle}");
            int idxSessDisp = api.CallLog.IndexOf($"session_dispose:{api.LastStaticSessionHandle}");
            int idxMapDisp = api.CallLog.IndexOf($"map_dispose:{api.LastStaticMapHandle}");
            Assert.True(idxStyle >= 0 && idxProj > idxStyle && idxCam > idxProj && idxReq > idxCam && idxRead > idxReq);
            Assert.True(idxSessDisp > idxRead && idxMapDisp > idxSessDisp);

            // Must-Fail #7: non-zero mismatched-source map events (e.g. from static snapshot map) MUST be ignored by live engine,
            // while Source == 0 and Source == MainMapHandle still deliver normally.
            var deliveredEvents = new List<MapLibreEngineEventKind>();
            var host = new CountingInvalidationHost();
            engine.AttachHost(host, ev => deliveredEvents.Add(ev.Kind));
            engine.DrainEventsOnUiThread();
            deliveredEvents.Clear();

            MlnRuntimeEvent staticMapStyleEv = default;
            staticMapStyleEv.Type = MlnRuntimeEventType.MapStyleLoaded;
            staticMapStyleEv.Source = api.LastStaticMapHandle;
            DispatchRuntimeEvent(engine, staticMapStyleEv);

            MlnRuntimeEvent staticMapErrEv = default;
            staticMapErrEv.Type = MlnRuntimeEventType.MapRenderError;
            staticMapErrEv.Source = api.LastStaticMapHandle;
            DispatchRuntimeEvent(engine, staticMapErrEv);
            engine.DrainEventsOnUiThread();
            Assert.Empty(deliveredEvents);

            MlnRuntimeEvent syntheticZeroEv = default;
            syntheticZeroEv.Type = MlnRuntimeEventType.MapIdle;
            syntheticZeroEv.Source = 0;
            DispatchRuntimeEvent(engine, syntheticZeroEv);

            MlnRuntimeEvent mainMapEv = default;
            mainMapEv.Type = MlnRuntimeEventType.MapStyleLoaded;
            mainMapEv.Source = api.MainMapHandle;
            DispatchRuntimeEvent(engine, mainMapEv);
            engine.DrainEventsOnUiThread();
            Assert.Contains(MapLibreEngineEventKind.MapIdle, deliveredEvents);
            Assert.Contains(MapLibreEngineEventKind.StyleLoaded, deliveredEvents);
        }

        // 2. Async render error cleans up static session & map.
        var apiErr = new Tier3FakeNativeApi { FailStillImageAsync = true };
        using (var engineErr = new NativeMapLibreEngine(MapLibreOptions.Default, apiErr, useAppleIoSurface: false))
        {
            var req = new MapStillImageRequest(4, 3, 1f, StyleJson: """{"version":8,"sources":{},"layers":[]}""");
            await Assert.ThrowsAsync<InvalidOperationException>(() => engineErr.RequestStillImageAsync(req));
            Assert.Contains($"session_dispose:{apiErr.LastStaticSessionHandle}", apiErr.CallLog);
            Assert.Contains($"map_dispose:{apiErr.LastStaticMapHandle}", apiErr.CallLog);
        }

        // 3. Cancellation mid-flight disposes static session & map cleanly.
        var apiCancel = new Tier3FakeNativeApi { DeferStillImageCompletion = true };
        using (var engineCancel = new NativeMapLibreEngine(MapLibreOptions.Default, apiCancel, useAppleIoSurface: false))
        {
            using var cts = new CancellationTokenSource();
            var req = new MapStillImageRequest(4, 3, 1f, StyleUrl: "https://style.example/a.json");
            Task<MapStillImage> pending = engineCancel.RequestStillImageAsync(req, cts.Token);
            Assert.False(pending.IsCompleted);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Contains($"session_dispose:{apiCancel.LastStaticSessionHandle}", apiCancel.CallLog);
            Assert.Contains($"map_dispose:{apiCancel.LastStaticMapHandle}", apiCancel.CallLog);
        }

        // 4. Engine Dispose() while a StillImageJob is still in-flight MUST tear down staticSession & staticMap BEFORE RuntimeDispose!
        var apiTeardown = new Tier3FakeNativeApi { DeferStaticStyleLoad = true };
        var engineTeardown = new NativeMapLibreEngine(MapLibreOptions.Default, apiTeardown, useAppleIoSurface: false);
        var reqTeardown = new MapStillImageRequest(4, 3, 1f, StyleUrl: "https://style.example/slow.json");
        Task<MapStillImage> inFlight = engineTeardown.RequestStillImageAsync(reqTeardown);
        Assert.False(inFlight.IsCompleted);

        engineTeardown.Dispose();
        Assert.True(apiTeardown.RuntimeDisposed);
        Assert.True(apiTeardown.StaticDisposedBeforeRuntimeDispose, "Active StillImageJob staticSession & staticMap MUST be disposed BEFORE RuntimeDispose!");
        await Assert.ThrowsAnyAsync<Exception>(() => inFlight);

        // 5. Concurrent cancellation mid-RenderSessionDispose MUST block NativeMapLibreEngine.Dispose() until
        //    both RenderSessionDispose and MapDispose finish BEFORE RuntimeDispose executes!
        using var enteredSessionDispose = new ManualResetEventSlim(false);
        using var releaseSessionDispose = new ManualResetEventSlim(false);
        var apiRace = new Tier3FakeNativeApi
        {
            DeferStillImageCompletion = true,
            SessionDisposeEntered = enteredSessionDispose,
            ReleaseSessionDispose = releaseSessionDispose,
        };
        var engineRace = new NativeMapLibreEngine(MapLibreOptions.Default, apiRace, useAppleIoSurface: false);
        using var raceCts = new CancellationTokenSource();
        Task<MapStillImage> raceTask = engineRace.RequestStillImageAsync(
            new MapStillImageRequest(4, 3, 1f, StyleUrl: "https://style.example/race.json"),
            raceCts.Token);

        Task cancelThread = Task.Run(() => raceCts.Cancel());
        Assert.True(enteredSessionDispose.Wait(TimeSpan.FromSeconds(5)));

        Task disposeThread = Task.Run(() => engineRace.Dispose());
        await Task.Delay(50);
        // RuntimeDispose MUST still be blocked waiting on StillImageJob._handleLock!
        Assert.False(apiRace.RuntimeDisposed, "RuntimeDispose MUST wait for in-flight static session/map teardown to complete!");

        releaseSessionDispose.Set();
        await Task.WhenAll(cancelThread, disposeThread);
        Assert.True(apiRace.RuntimeDisposed);
        Assert.True(apiRace.StaticDisposedBeforeRuntimeDispose);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => raceTask);
    }
}
