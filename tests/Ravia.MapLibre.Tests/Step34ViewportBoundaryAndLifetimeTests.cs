using System.Reflection;
using System.Xml.Linq;
using Ravia.MapLibre.Native;
using Ravia.Maps;
using Xunit;

namespace Ravia.MapLibre.Tests;

/// <summary>
/// DX2 Step 3.4 managed-only boundary and texture-lifetime tests verifying that
/// <see cref="MapLibreViewportBridge"/> stays strictly on the generic <see cref="IGpuViewport"/>
/// contract, <c>Ravia.Gpu</c> imports zero map domain types, and device loss, resize, stationary
/// tile redraw, external-backing disposal, and native retirement slots leak zero handles.
/// </summary>
public sealed class Step34ViewportBoundaryAndLifetimeTests
{
    private sealed class RecordingViewportBackend : IGpuViewportBackend
    {
        private readonly HashSet<GpuViewportHandle> _liveHandles = [];
        private uint _nextHandle = 1u;

        public int CreatedCount { get; private set; }
        public int DestroyedCount { get; private set; }
        public int UploadRgba8Count { get; private set; }
        public uint LastUploadWidth { get; private set; }
        public uint LastUploadHeight { get; private set; }
        public int ClearExternalBackingCount { get; private set; }
        public GpuViewportHandle LastClearedHandle { get; private set; }
        public int PollExternalRetirementsCount { get; private set; }
        public int ActiveViewportCount => _liveHandles.Count;

        public void SetViewportBudget(ulong maxBytes) => _ = maxBytes;

        public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
        {
            _ = options;
            CreatedCount++;
            uint id = _nextHandle++;
            var handle = new GpuViewportHandle(id, generation: 1u);
            _ = _liveHandles.Add(handle);
            return handle;
        }

        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) =>
            _ = (handle, physicalWidth, physicalHeight);

        public void DestroyViewport(GpuViewportHandle handle)
        {
            if (_liveHandles.Remove(handle))
            {
                DestroyedCount++;
            }
        }

        public void PurgeViewports(bool aggressive) => _ = aggressive;

        public GpuViewportStats GetViewportStats() => default;

        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => GpuPipelineHandle.None;

        public void DestroyPipeline(GpuPipelineHandle handle) => _ = handle;

        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) =>
            GpuBufferHandle.None;

        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) =>
            _ = (handle, offsetBytes, data.Length);

        public void DestroyBuffer(GpuBufferHandle handle) => _ = handle;

        public void ExecuteViewportPass(
            GpuViewportHandle handle,
            ReadOnlySpan<GpuDrawCommand> commands,
            ReadOnlySpan<byte> inlineUniformBytes,
            float clearR,
            float clearG,
            float clearB,
            float clearA,
            float clearDepth,
            GpuLoadOp loadOp,
            GpuDepthLoadOp depthLoadOp) =>
            _ = (handle, commands.Length, inlineUniformBytes.Length, clearR, clearG, clearB, clearA, clearDepth, loadOp, depthLoadOp);

        public bool TryUploadViewportRgba8(
            GpuViewportHandle handle,
            ReadOnlySpan<byte> rgba8,
            uint width,
            uint height,
            uint strideBytes,
            GpuViewportFlags flags)
        {
            if (!_liveHandles.Contains(handle) || rgba8.IsEmpty || width == 0 || height == 0 || strideBytes < width * 4u)
            {
                return false;
            }

            _ = flags;
            UploadRgba8Count++;
            LastUploadWidth = width;
            LastUploadHeight = height;
            return true;
        }

        public void ClearExternalViewportBacking(GpuViewportHandle handle)
        {
            ClearExternalBackingCount++;
            LastClearedHandle = handle;
        }

        public void PollExternalViewportRetirements() => PollExternalRetirementsCount++;
    }

    private sealed class RecordingInvalidationHost : IGpuViewportInvalidationHost
    {
        public int RedrawCount { get; private set; }
        public int WakeCount { get; private set; }
        public int PollRetirementsCount { get; private set; }
        public int ClearExternalBackingCount { get; private set; }
        public GpuViewportHandle LastClearedHandle { get; private set; }

        public void RequestRedraw() => RedrawCount++;
        public void RequestRedraw(IGpuViewport viewport) => RedrawCount++;
        public void RequestWake() => WakeCount++;
        public void PollExternalRetirements() => PollRetirementsCount++;

        public void ClearExternalBacking(GpuViewportHandle handle)
        {
            ClearExternalBackingCount++;
            LastClearedHandle = handle;
        }
    }

    private sealed class SingleBridgeRoot(IGpuViewport viewport) : RaviaComponent
    {
        public uint ViewportNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ViewportNodeIndex = b.OpenGpuViewport(Style.Default, viewport, b.OwnerId.Value, stableKey: 1u);
            b.CloseGpuViewport();
        }
    }

    private sealed unsafe class LifetimeFakeNativeApi : IMapLibreNativeApi
    {
        public int RuntimeDisposeCount;
        public int MapDisposeCount;
        public int SessionDisposeCount;
        public int ProjectionReleaseCount;
        public int AcquiredFrameReleaseCount;
        public ulong LastReleasedFrameHandle;

        public uint CVersion() => MapLibreNativeLoader.ExpectedCAbiVersion;
        public MlnStatus RuntimeCreate(MlnRuntimeOptions* options, ulong* outRuntime, MlnDiagnostic* outDiagnostic) { *outRuntime = 10; return MlnStatus.Ok; }
        public MlnStatus RuntimeDispose(ulong runtime, MlnDiagnostic* outDiagnostic) { RuntimeDisposeCount++; return MlnStatus.Ok; }
        public MlnStatus RuntimeSetEventHandler(ulong runtime, MlnRuntimeEventHandler* handler, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeSetMaximumAmbientCacheSize(ulong runtime, ulong sizeBytes, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RuntimeCreateMap(ulong runtime, MlnMapOptions* options, ulong* outMap, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { *outMap = 20; return MlnStatus.Ok; }
        public MlnStatus MapDispose(ulong map, MlnDiagnostic* outDiagnostic) { MapDisposeCount++; return MlnStatus.Ok; }
        public MlnStatus MapAttach(ulong map, MlnRenderTarget* target, ulong device, MlnRenderSessionAttachOptions* options, ulong* outSession, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) { *outSession = 30; return MlnStatus.Ok; }
        public MlnStatus RenderSessionDispose(ulong session, MlnDiagnostic* outDiagnostic) { SessionDisposeCount++; return MlnStatus.Ok; }
        public MlnStatus RenderSessionResize(ulong session, MlnLogicalExtent extent, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionDemandFrame(ulong session, MlnFrameDemand* demand, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionDrainFrameResults(ulong session, ulong* outBatch, MlnRenderFrameBatchView* outView, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public void RenderFrameBatchRelease(ulong batch) { }
        public MlnStatus RenderSessionAcquireFrame(ulong session, ulong* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.NotFound;
        public MlnStatus AcquiredFrameGetResult(ulong frame, MlnRenderFrameResult* outResult, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus AcquiredFrameGetIoSurface(ulong frame, MlnIoSurfaceFrame* outFrame, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;

        public MlnStatus AcquiredFrameRelease(ulong frame, MlnGpuSync* consumerCompletion, MlnDiagnostic* outDiagnostic)
        {
            AcquiredFrameReleaseCount++;
            LastReleasedFrameHandle = frame;
            return MlnStatus.Ok;
        }

        public MlnStatus RenderSessionReadTexture(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetSnapshot(ulong session, MlnRenderSessionSnapshot* outSnapshot, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionGetFailure(ulong session, byte* outMessage, nuint capacity, nuint* outLength, MlnDiagnostic* outDiagnostic) { *outLength = 0; return MlnStatus.Ok; }
        public MlnStatus RenderSessionReduceMemoryUse(ulong session, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionCreate(ulong map, MlnMapView* view, ulong* outProjection, MlnDiagnostic* outDiagnostic) { *outProjection = 40; return MlnStatus.Ok; }
        public void MapProjectionRelease(ulong projection) => ProjectionReleaseCount++;
        public MlnStatus MapProjectionPixelForLatLng(ulong projection, MlnLatLng coordinate, MlnScreenPoint* outPoint, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionIsLocationOccluded(ulong projection, MlnLatLng coordinate, byte* outOccluded, MlnDiagnostic* outDiagnostic) { *outOccluded = 0; return MlnStatus.Ok; }
        public MlnStatus MapProjectionLatLngForPixel(ulong projection, MlnScreenPoint point, MlnLatLng* outCoordinate, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapProjectionMetersPerPixelAtLatitude(ulong projection, double latitude, double* outMetersPerPixel, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleUrl(ulong map, MlnBufferView url, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleJson(ulong map, MlnBufferView json, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleRootProperty(ulong map, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapUpdateCamera(ulong map, MlnCameraUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapApplyCameraDelta(ulong map, MlnCameraDelta* delta, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapCancelCameraTransitions(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapFitCameraToLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitUpdate* update, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetTileOptions(ulong map, MlnMapTileOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAddGeoJsonSource(ulong map, MlnBufferView sourceId, MlnGeoJsonSourceOptions* options, MlnBufferView attribution, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetGeoJsonSourceData(ulong map, MlnBufferView sourceId, MlnBufferView dataJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAddStyleSourceJson(ulong map, MlnBufferView sourceId, MlnBufferView sourceJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapRemoveStyleSource(ulong map, MlnBufferView sourceId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapAddStyleLayerJson(ulong map, MlnBufferView layerJson, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapRemoveStyleLayer(ulong map, MlnBufferView layerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus RenderSessionQueryRenderedFeatures(ulong session, MlnRenderedQueryGeometry* geometry, MlnRenderedFeatureQueryOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetBounds(ulong map, MlnBoundOptions* options, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapLatLngBoundsForCamera(ulong map, MlnCameraOptions* camera, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapCameraForLatLngBounds(ulong map, MlnLatLngBounds bounds, MlnCameraFitOptions* fitOptions, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapListStyleSources(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapMoveStyleLayer(ulong map, MlnBufferView layerId, MlnBufferView beforeLayerId, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapListStyleLayers(ulong map, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnBufferView valueJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapGetStyleLayerProperty(ulong map, MlnBufferView layerId, MlnBufferView propertyName, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapSetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnBufferView stateJson, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapGetFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
        public MlnStatus MapRemoveFeatureState(ulong map, MlnFeatureStateSelector* selector, MlnCompletion* completion, MlnDiagnostic* outDiagnostic) => MlnStatus.Ok;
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
    }

    [Fact]
    public void GpuViewportContracts_AndRaviaGpu_ContainZeroMapDomainTypes()
    {
        // 1. Generic IGpuViewport contracts in Ravia must not reference any Maps/MapLibre domain type.
        Type[] genericContracts =
        [
            typeof(IGpuViewport),
            typeof(IGpuViewportBackend),
            typeof(IGpuViewportInvalidationHost),
            typeof(GpuViewportRenderContext),
            typeof(GpuViewportManager),
        ];

        foreach (Type contract in genericContracts)
        {
            foreach (MethodInfo method in contract.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                AssertNoMapType(method.ReturnType, $"{contract.Name}.{method.Name} return");
                foreach (ParameterInfo p in method.GetParameters())
                {
                    AssertNoMapType(p.ParameterType, $"{contract.Name}.{method.Name}({p.Name})");
                }
            }
        }

        // 2. Ravia.Gpu.csproj has zero reference to Ravia.Maps or Ravia.MapLibre.
        string repoRoot = LocateRepoRoot();
        XDocument gpuCsproj = XDocument.Load(Path.Combine(repoRoot, "src/Ravia.Gpu/Ravia.Gpu.csproj"));
        string[] gpuRefs = gpuCsproj.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToArray();
        Assert.DoesNotContain(gpuRefs, p => p.Contains("Ravia.Maps", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(gpuRefs, p => p.Contains("Ravia.MapLibre", StringComparison.OrdinalIgnoreCase));

        // 3. MapLibreViewportBridge exposes generic ExternalBacking | PremultipliedAlpha | PixelCentered options.
        using var controller = new MapLibreController(engineFactory: static _ => new MockMapLibreEngine());
        IGpuViewport viewport = controller.Bridge;
        Assert.Equal(GpuViewportDepthFormat.None, viewport.Options.DepthFormat);
        Assert.Equal(1u, viewport.Options.SampleCount);
        Assert.Equal(
            GpuViewportFlags.ExternalBacking | GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.PixelCentered,
            viewport.Options.Flags);
    }

    [Fact]
    public unsafe void MapLibreViewportBridge_RenderResizeDeviceLossAndDisposal_ManagesExternalBackingWithoutLeaks()
    {
        var mockEngine = new MockMapLibreEngine();
        using var controller = new MapLibreController(
            center: new GeoPoint(52.2297, 21.0122),
            zoom: 11.0,
            engineFactory: _ => mockEngine);

        var backend = new RecordingViewportBackend();
        using var manager = new GpuViewportManager(backend);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachViewportManager(manager);

        var root = new SingleBridgeRoot(controller.Bridge);
        _ = host.MountRoot(root);

        // Frame 1: 320x240 @ 2.0x -> uploads 640x480 external backing texture.
        RenderAndPrepare(host, arena, root, width: 320f, height: 240f, dpiScale: 2f);
        Assert.Equal(1, backend.CreatedCount);
        Assert.Equal(1, backend.ActiveViewportCount);
        Assert.Equal(1, backend.UploadRgba8Count);
        Assert.Equal(640u, backend.LastUploadWidth);
        Assert.Equal(480u, backend.LastUploadHeight);
        Assert.Equal(320f, controller.ViewportWidth, precision: 1);
        Assert.Equal(240f, controller.ViewportHeight, precision: 1);

        // Frame 2: Resize to 500x300 @ 1.5x -> updates controller metrics and uploads 750x450 without leaking handles.
        host.MarkComponentDirty(host.RootId);
        RenderAndPrepare(host, arena, root, width: 500f, height: 300f, dpiScale: 1.5f);
        Assert.Equal(1, backend.ActiveViewportCount);
        Assert.Equal(2, backend.UploadRgba8Count);
        Assert.Equal(750u, backend.LastUploadWidth);
        Assert.Equal(450u, backend.LastUploadHeight);
        Assert.Equal(500f, controller.ViewportWidth, precision: 1);
        Assert.Equal(300f, controller.ViewportHeight, precision: 1);

        // Device loss: invalidates handle, notifies MapLibreViewportBridge.OnGpuDeviceLost -> NotifySurfacePurged,
        // and next frame recreates a fresh handle cleanly.
        uint epochBefore = manager.DeviceEpoch;
        manager.NotifyDeviceLost();
        Assert.Equal(epochBefore + 1u, manager.DeviceEpoch);

        host.MarkComponentDirty(host.RootId);
        RenderAndPrepare(host, arena, root, width: 500f, height: 300f, dpiScale: 1.5f);
        Assert.Equal(3, backend.UploadRgba8Count);
        Assert.Equal(1, backend.ActiveViewportCount);

        // Controller disposal clears external backing on the active handle exactly once (idempotent on second Dispose).
        controller.Dispose();
        Assert.Equal(1, backend.ClearExternalBackingCount);
        Assert.True(backend.LastClearedHandle.IsValid);

        controller.Dispose();
        Assert.Equal(1, backend.ClearExternalBackingCount);

        // Host & manager teardown releases every remaining viewport handle (0 leaked handles).
        host.Clear();
        manager.Dispose();
        Assert.Equal(0, backend.ActiveViewportCount);
        Assert.Equal(backend.CreatedCount, backend.DestroyedCount);
    }

    [Fact]
    public void MapLibreViewportBridge_StationaryTileUpdate_VsCameraMove_AndZeroGcIdleTick()
    {
        var mockEngine = new MockMapLibreEngine();
        using var controller = new MapLibreController(
            center: new GeoPoint(52.2297, 21.0122),
            zoom: 11.0,
            engineFactory: _ => mockEngine);

        var invHost = new RecordingInvalidationHost();
        controller.Bridge.AttachInvalidationHost(invHost);

        // Settle initial JumpTo demand.
        for (int i = 0; i < 4; i++)
        {
            controller.Bridge.Tick(1f / 60f);
        }

        Assert.False(controller.Bridge.WantsAnimationTick);

        // 1. Stationary tile update -> ViewUnchanged: requests redraw WITHOUT bumping ProjectionVersion.
        uint projVersionBeforeTile = controller.ProjectionVersion;
        int redrawsBeforeTile = invHost.RedrawCount;
        mockEngine.SimulateStationaryTileUpdate();
        Assert.True(controller.Bridge.WantsAnimationTick);
        controller.Bridge.Tick(1f / 60f);

        Assert.Equal(redrawsBeforeTile + 1, invHost.RedrawCount);
        Assert.Equal(projVersionBeforeTile, controller.ProjectionVersion);

        // Drain idle event cleanly.
        controller.Bridge.Tick(1f / 60f);
        Assert.False(controller.Bridge.WantsAnimationTick);

        // 2. Camera move -> ViewChanged: bumps ProjectionVersion AND requests redraw.
        uint projVersionBeforeMove = controller.ProjectionVersion;
        int redrawsBeforeMove = invHost.RedrawCount;
        controller.JumpTo(new GeoPoint(50.0647, 19.9450), zoom: 13.0);
        controller.Bridge.Tick(1f / 60f); // demands frame
        controller.Bridge.Tick(1f / 60f); // acquires completed ViewChanged frame

        Assert.True(controller.ProjectionVersion > projVersionBeforeMove);
        Assert.True(invHost.RedrawCount > redrawsBeforeMove);

        // Settle completely.
        for (int i = 0; i < 4; i++)
        {
            controller.Bridge.Tick(1f / 60f);
        }

        Assert.False(controller.Bridge.WantsAnimationTick);

        // 3. Steady-state idle Tick allocates 0 B GC and emits 0 wake/redraw notifications.
        int redrawsIdle = invHost.RedrawCount;
        int wakesIdle = invHost.WakeCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            controller.Bridge.Tick(1f / 60f);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(redrawsIdle, invHost.RedrawCount);
        Assert.Equal(wakesIdle, invHost.WakeCount);
    }

    [Fact]
    public unsafe void NativeMapLibreEngine_RetirementSlotsAndPostDisposeCallbacks_LeakZeroHandles()
    {
        var api = new LifetimeFakeNativeApi();
        int[] inFlightBox = [0];

        // 1. Allocate two retirement slots -> in-flight count == 2; invoking external callback retires exactly once.
        int slotA = MapLibreNativeCallbacks.AllocateRetirementSlot(frameHandle: 0x1001UL, api, inFlightBox);
        int slotB = MapLibreNativeCallbacks.AllocateRetirementSlot(frameHandle: 0x1002UL, api, inFlightBox);
        Assert.True(slotA >= 0);
        Assert.True(slotB >= 0);
        Assert.Equal(2, Volatile.Read(ref inFlightBox[0]));

        delegate* unmanaged[Cdecl]<nint, void> retireFn =
            (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.ExternalFrameRetiredCallbackPtr;

        // First retirement for slotA releases frame handle 0x1001 once and decrements in-flight to 1.
        retireFn((nint)slotA);
        Assert.Equal(1, api.AcquiredFrameReleaseCount);
        Assert.Equal(0x1001UL, api.LastReleasedFrameHandle);
        Assert.Equal(1, Volatile.Read(ref inFlightBox[0]));

        // Duplicate / stale retirement for already-released slotA is a safe no-op (zero double-release).
        retireFn((nint)slotA);
        Assert.Equal(1, api.AcquiredFrameReleaseCount);
        Assert.Equal(1, Volatile.Read(ref inFlightBox[0]));

        // Cancel slotB (simulating failed TryImportAppleIoSurface): decrements in-flight without calling AcquiredFrameRelease.
        MapLibreNativeCallbacks.CancelRetirementSlot(slotB);
        Assert.Equal(1, api.AcquiredFrameReleaseCount);
        Assert.Equal(0, Volatile.Read(ref inFlightBox[0]));

        // 2. NativeMapLibreEngine + MapLibreViewportBridge disposal & post-disposal stale callback safety.
        using var controller = new MapLibreController(
            center: new GeoPoint(52.2297, 21.0122),
            zoom: 10.0,
            engineFactory: opts => new NativeMapLibreEngine(opts, api, useAppleIoSurface: false));

        var invHost = new RecordingInvalidationHost();
        controller.Bridge.AttachInvalidationHost(invHost);

        var nativeEngine = Assert.IsType<NativeMapLibreEngine>(controller.Engine);
        int staleToken = nativeEngine.EngineToken;

        controller.Bridge.OnGpuDeviceLost();
        controller.Dispose();

        Assert.Equal(1, api.MapDisposeCount);
        Assert.Equal(1, api.RuntimeDisposeCount);

        // Stale native wake callbacks & post-disposal Tick / OnGpuDeviceLost must be safe no-ops.
        delegate* unmanaged[Cdecl]<nint, void> redrawWake =
            (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.RedrawWakeCallbackPtr;
        delegate* unmanaged[Cdecl]<nint, void> frameWake =
            (delegate* unmanaged[Cdecl]<nint, void>)MapLibreNativeCallbacks.FrameWakeCallbackPtr;
        redrawWake((nint)staleToken);
        frameWake((nint)staleToken);

        controller.Bridge.OnGpuDeviceLost();
        controller.Bridge.Tick(1f / 60f);
        Assert.False(controller.Bridge.WantsAnimationTick);
    }

    private static unsafe void RenderAndPrepare(
        ComponentHost host,
        FrameArena arena,
        SingleBridgeRoot root,
        float width,
        float height,
        float dpiScale)
    {
        var interaction = default(InteractionSnapshot);
        SafeAreaInsets safe = SafeAreaInsets.Zero;
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, dpiScale, in interaction, host, in safe);
        host.RenderRoot(ref fb, host.RootId);
        host.PruneUnvisitedChildren();
        FramePacket packet = arena.BuildPacket();
        packet.LayoutBoxesOut[root.ViewportNodeIndex] = new LayoutBox(0f, 0f, width, height, width, height);
        host.PrepareGpuViewports(arena);
    }

    private static void AssertNoMapType(Type type, string site)
    {
        Type check = type.IsByRef || type.IsArray || type.IsPointer ? type.GetElementType() ?? type : type;
        string fullName = check.FullName ?? check.Name;
        Assert.False(
            fullName.StartsWith("Ravia.Maps", StringComparison.Ordinal) ||
            fullName.StartsWith("Ravia.MapLibre", StringComparison.Ordinal),
            $"Generic viewport contract leaked map domain type '{fullName}' at {site}.");
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
