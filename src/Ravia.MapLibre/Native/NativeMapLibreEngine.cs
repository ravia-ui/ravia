using System.Runtime.InteropServices;
using System.Text;
using Ravia.Maps;

namespace Ravia.MapLibre.Native;

/// <summary>
/// Production NativeAOT <see cref="IMapLibreEngine"/> backed by pinned <c>maplibre-native-c</c>
/// <c>v0.202612.2</c>. Uses Apple <c>ExportedRing</c> zero-copy <c>IOSurfaceRef</c> import on
/// macOS/iOS and async <c>mln_render_session_read_texture</c> into a reusable unmanaged
/// <see cref="NativeMemory"/> staging slab on other platforms (or when
/// <see cref="MapLibreOptions.ForceOffscreenCpuReadback"/> is set).
/// </summary>
internal sealed unsafe partial class NativeMapLibreEngine : IMapLibreEngine, IMapProjector
{
    private const uint DefaultInitialWidth = 512;
    private const uint DefaultInitialHeight = 512;
    private const uint ExportedRingTextureCount = 3;

    private readonly IMapLibreNativeApi _api;
    private readonly MapLibreOptions _options;
    private readonly bool _useAppleIoSurface;
    private readonly int _engineToken;
    private readonly int[] _inFlightBox = new int[1];

    private readonly Lock _eventLock = new();
    private readonly Queue<MapLibreEngineEvent> _eventQueue = new(8);

    private readonly Lock _readbackLock = new();
    private byte* _readbackSlab;
    private nuint _readbackSlabBytes;
    private uint _readbackWidth;
    private uint _readbackHeight;
    private uint _readbackStride;
    private MlnRenderFrameResult _inFlightReadbackResult;
    private MlnRenderFrameResult _completedReadbackResult;
    private MlnRenderFrameResult _followupReadbackResult;
    private int _readbackEpoch;

    private readonly Lock _geoJsonLock = new();
    private readonly HashSet<string> _addedGeoJsonSources = new(StringComparer.Ordinal);

    private IGpuViewportInvalidationHost? _host;
    private Action<MapLibreEngineEvent>? _onEvent;

    private ulong _runtime;
    private ulong _map;
    private ulong _session;
    private ulong _projectionHandle;
    private ulong _stashedAcquiredFrame;
    private ulong _demandToken;

    private MlnRenderFrameResult _stashedResult;
    private bool _hasStashedAppleFrame;
    private bool _hasStashedOffscreenFrame;

    private int _isMapReady;
    private int _isSessionAttached;
    private int _sessionAttachEpoch;
    private int _pendingMapReadyFlush;
    private int _pendingSessionAttachFlush;
    private int _needsDemand;
    private int _hasPendingFrameWake;
    private int _hasPendingEvents;
    private int _hasPendingReadback;
    private int _needsFollowupReadback;
    private int _readbackInFlight;
    private int _disposed;

    private bool _isStyleLoaded;
    private bool _isIdle = true;
    private float _logicalWidth = DefaultInitialWidth;
    private float _logicalHeight = DefaultInitialHeight;
    private float _dpiScale = 1f;
    private bool _hasPendingResize;

    private MapCameraState _renderedCamera = MapCameraState.Default;
    private MlnLogicalExtent _renderedExtent;
    private string? _deferredStyleUrl;
    private string? _deferredStyleJson;
    private MapProjectionKind? _deferredProjection;
    private MapCameraState? _deferredJumpCamera;
    private DeferredFitBounds? _deferredFitBounds;

    internal NativeMapLibreEngine(
        MapLibreOptions options,
        IMapLibreNativeApi? api = null,
        bool? useAppleIoSurface = null)
    {
        _options = options ?? MapLibreOptions.Default;
        _api = api ?? MapLibreNativeApi.Instance;
        _useAppleIoSurface = useAppleIoSurface
            ?? (!_options.ForceOffscreenCpuReadback && (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()));

        uint abiVersion = _api.CVersion();
        if (abiVersion != MapLibreNativeLoader.ExpectedCAbiVersion)
        {
            throw new InvalidOperationException(
                $"maplibre-native-c ABI mismatch: mln_c_version() returned {abiVersion}, expected {MapLibreNativeLoader.ExpectedCAbiVersion} ({MapLibreNativeLoader.PinnedReleaseTag}).");
        }

        _engineToken = MapLibreNativeCallbacks.RegisterEngine(this);
        try
        {
            InitializeRuntimeAndMap();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal int InFlightExternalFrames => Volatile.Read(ref _inFlightBox[0]);
    internal bool IsMapReady => Volatile.Read(ref _isMapReady) != 0;
    internal bool IsSessionAttached => Volatile.Read(ref _isSessionAttached) != 0;
    internal ulong ProjectionHandle => _projectionHandle;
    internal int CurrentReadbackEpoch => Volatile.Read(ref _readbackEpoch);
    internal int EngineToken => _engineToken;

    /// <inheritdoc />
    public bool IsStyleLoaded => _isStyleLoaded;

    /// <inheritdoc />
    public bool HasPendingWork =>
        Volatile.Read(ref _disposed) == 0 &&
        (Volatile.Read(ref _pendingMapReadyFlush) != 0 ||
         Volatile.Read(ref _pendingSessionAttachFlush) != 0 ||
         Volatile.Read(ref _needsDemand) != 0 ||
         Volatile.Read(ref _hasPendingFrameWake) != 0 ||
         Volatile.Read(ref _hasPendingEvents) != 0 ||
         Volatile.Read(ref _hasPendingReadback) != 0 ||
         Volatile.Read(ref _needsFollowupReadback) != 0 ||
         Volatile.Read(ref _inFlightBox[0]) >= 2);

    /// <inheritdoc />
    public bool IsIdle => _isIdle;

    /// <inheritdoc />
    public MapCameraState RenderedCamera => _renderedCamera;

    /// <inheritdoc />
    public IMapProjector CurrentProjector => this;

    /// <inheritdoc />
    public void AttachHost(IGpuViewportInvalidationHost? host, Action<MapLibreEngineEvent>? onEvent)
    {
        Volatile.Write(ref _host, host);
        Volatile.Write(ref _onEvent, onEvent);
        if (host is not null && HasPendingWork)
        {
            host.RequestWake();
        }
    }

    /// <inheritdoc />
    public void SetViewportSize(float logicalWidth, float logicalHeight, float dpiScale)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            !float.IsFinite(logicalWidth) || !float.IsFinite(logicalHeight) ||
            logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return;
        }

        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint w = Math.Max(1u, (uint)MathF.Round(logicalWidth));
        uint h = Math.Max(1u, (uint)MathF.Round(logicalHeight));
        uint curW = (uint)MathF.Round(_logicalWidth);
        uint curH = (uint)MathF.Round(_logicalHeight);
        if (w == curW && h == curH && MathF.Abs(_dpiScale - safeDpi) <= 0.001f)
        {
            return;
        }

        _logicalWidth = w;
        _logicalHeight = h;
        _dpiScale = safeDpi;

        if (Volatile.Read(ref _isSessionAttached) != 0 && _session != 0)
        {
            SendSessionResize(w, h, safeDpi);
            DemandFrameOnUiThread();
        }
        else
        {
            _hasPendingResize = true;
        }
    }

    /// <inheritdoc />
    public void PollRetirements(IGpuViewportInvalidationHost? host)
    {
        if (Volatile.Read(ref _inFlightBox[0]) >= 2)
        {
            host?.PollExternalRetirements();
        }
    }

    /// <inheritdoc />
    public void DrainEventsOnUiThread()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _pendingMapReadyFlush, 0) != 0 && _map != 0)
        {
            Volatile.Write(ref _isMapReady, 1);
            FlushDeferredMapCommands();
        }

        if (Interlocked.Exchange(ref _pendingSessionAttachFlush, 0) != 0 && _session != 0)
        {
            Volatile.Write(ref _isSessionAttached, 1);
            if (_hasPendingResize)
            {
                _hasPendingResize = false;
                SendSessionResize((uint)MathF.Round(_logicalWidth), (uint)MathF.Round(_logicalHeight), _dpiScale);
            }

            FlushDeferredQueriesIfReady();
            RequestDemand();
        }

        if (Interlocked.Exchange(ref _hasPendingEvents, 0) == 0)
        {
            return;
        }

        Action<MapLibreEngineEvent>? sink = Volatile.Read(ref _onEvent);
        while (true)
        {
            MapLibreEngineEvent ev;
            lock (_eventLock)
            {
                if (_eventQueue.Count == 0)
                {
                    break;
                }

                ev = _eventQueue.Dequeue();
            }

            if (ev.Kind == MapLibreEngineEventKind.StyleLoaded)
            {
                _isStyleLoaded = true;
            }
            else if (ev.Kind == MapLibreEngineEventKind.StyleLoadFailed)
            {
                _isStyleLoaded = false;
            }
            else if (ev.Kind == MapLibreEngineEventKind.MapIdle)
            {
                _isIdle = Volatile.Read(ref _needsDemand) == 0 &&
                          Volatile.Read(ref _hasPendingFrameWake) == 0 &&
                          Volatile.Read(ref _hasPendingReadback) == 0 &&
                          Volatile.Read(ref _needsFollowupReadback) == 0;
                if (_isIdle)
                {
                    OnMapIdleMemoryTrim();
                }
            }

            sink?.Invoke(ev);
        }
    }

    /// <inheritdoc />
    public MapLibreFrameAcquireOutcome AcquireAndStashFrameOnUiThread()
    {
        if (Volatile.Read(ref _disposed) != 0 || _session == 0)
        {
            return MapLibreFrameAcquireOutcome.None;
        }

        MapLibreFrameAcquireOutcome outcome = MapLibreFrameAcquireOutcome.None;

        // Consume any completed CPU readback BEFORE starting a new readback so Frame N+1's view
        // and pixels can never overwrite Frame N before Frame N is uploaded.
        if (!_useAppleIoSurface && Interlocked.Exchange(ref _hasPendingReadback, 0) != 0)
        {
            MlnRenderFrameResult completed;
            lock (_readbackLock)
            {
                completed = _completedReadbackResult;
            }

            bool changed = UpdateRenderedViewAndProjection(in completed.View);
            _hasStashedOffscreenFrame = true;
            outcome = changed ? MapLibreFrameAcquireOutcome.ViewChanged : MapLibreFrameAcquireOutcome.ViewUnchanged;
        }

        bool hadFrameWake = Interlocked.Exchange(ref _hasPendingFrameWake, 0) != 0;
        if (hadFrameWake)
        {
            MapLibreFrameAcquireOutcome wakeOutcome = ProcessFrameWakeOnUiThread();
            if (wakeOutcome != MapLibreFrameAcquireOutcome.None)
            {
                outcome = wakeOutcome;
            }
        }

        if (!_useAppleIoSurface && !hadFrameWake && !_hasStashedOffscreenFrame && Volatile.Read(ref _needsFollowupReadback) != 0)
        {
            TryStartFollowupOffscreenReadback();
        }

        return outcome;
    }

    /// <inheritdoc />
    public void DemandFrameOnUiThread()
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            Volatile.Read(ref _isSessionAttached) == 0 ||
            _session == 0 ||
            Interlocked.Exchange(ref _needsDemand, 0) == 0)
        {
            return;
        }

        _isIdle = false;
        ulong token = ++_demandToken;
        MlnFrameDemand demand = MlnFrameDemand.Create(token);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus status = _api.RenderSessionDemandFrame(_session, &demand, &diag);
        if (status == MlnStatus.TargetLost)
        {
            RecoverFromSessionFailure($"Render target lost on demand_frame: {diag.GetMessage()}");
        }
        else if (status == MlnStatus.Busy)
        {
            // Re-arm demand so rapid resize/pan updates are never silently dropped while a prior frame renders.
            Volatile.Write(ref _needsDemand, 1);
            Volatile.Read(ref _host)?.RequestWake();
        }
        else if (status != MlnStatus.Ok)
        {
            EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_render_session_demand_frame failed ({status}): {diag.GetMessage()}");
        }
    }

    /// <inheritdoc />
    public bool TryPresentStashedFrame(ref GpuViewportRenderContext context)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        if (_useAppleIoSurface)
        {
            if (!_hasStashedAppleFrame || _stashedAcquiredFrame == 0)
            {
                return true; // Idempotent on FrameLoopController retry
            }

            ulong frame = _stashedAcquiredFrame;
            _stashedAcquiredFrame = 0;
            _hasStashedAppleFrame = false;

            MlnIoSurfaceFrame ioFrame = MlnIoSurfaceFrame.Create();
            MlnDiagnostic diag = MlnDiagnostic.Create();
            MlnStatus ioStatus = _api.AcquiredFrameGetIoSurface(frame, &ioFrame, &diag);
            if (ioStatus != MlnStatus.Ok || ioFrame.Surface == 0)
            {
                ReleaseAcquiredFrameImmediate(frame);
                EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_acquired_frame_get_io_surface failed ({ioStatus}): {diag.GetMessage()}");
                return false;
            }

            int retireSlot = MapLibreNativeCallbacks.AllocateRetirementSlot(frame, _api, _inFlightBox);
            if (retireSlot < 0)
            {
                ReleaseAcquiredFrameImmediate(frame);
                return false;
            }

            bool imported;
            try
            {
                imported = context.TryImportAppleIoSurface(
                    ioFrame.Surface,
                    ioFrame.Width,
                    ioFrame.Height,
                    GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.PixelCentered,
                    MapLibreNativeCallbacks.ExternalFrameRetiredCallbackPtr,
                    (nint)retireSlot);
            }
            catch
            {
                MapLibreNativeCallbacks.CancelRetirementSlot(retireSlot);
                ReleaseAcquiredFrameImmediate(frame);
                throw;
            }

            if (!imported)
            {
                MapLibreNativeCallbacks.CancelRetirementSlot(retireSlot);
                ReleaseAcquiredFrameImmediate(frame);
                return false;
            }

            return true;
        }

        if (!_hasStashedOffscreenFrame)
        {
            return true; // Idempotent on retry
        }

        lock (_readbackLock)
        {
            if (_readbackSlab is null || _readbackWidth == 0 || _readbackHeight == 0)
            {
                return false;
            }

            nuint bytes = (nuint)_readbackStride * _readbackHeight;
            if (bytes == 0 || bytes > _readbackSlabBytes || bytes > int.MaxValue)
            {
                return false;
            }

            var span = new ReadOnlySpan<byte>(_readbackSlab, (int)bytes);
            bool uploaded = context.TryUploadRgba8(
                span,
                _readbackWidth,
                _readbackHeight,
                _readbackStride,
                GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.PixelCentered);
            if (uploaded)
            {
                _hasStashedOffscreenFrame = false;
                if (Volatile.Read(ref _needsFollowupReadback) != 0)
                {
                    Volatile.Read(ref _host)?.RequestWake();
                }
            }

            return uploaded;
        }
    }

    /// <inheritdoc />
    public void NotifySurfacePurged()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ReleaseStashedAppleFrame();
        _hasStashedOffscreenFrame = false;
        if (_session != 0 && Volatile.Read(ref _isSessionAttached) != 0)
        {
            ReduceMemoryUse();
            RequestDemand();
        }
    }

    /// <inheritdoc />
    public void ClearExternalBacking(IGpuViewportInvalidationHost? host, GpuViewportHandle handle)
    {
        ReleaseStashedAppleFrame();
        _hasStashedOffscreenFrame = false;
        if (handle.IsValid)
        {
            host?.ClearExternalBacking(handle);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Volatile.Write(ref _host, null);
        Volatile.Write(ref _onEvent, null);

        ReleaseStashedAppleFrame();
        ResetReadbackState();
        _ = Interlocked.Increment(ref _sessionAttachEpoch);

        MlnDiagnostic diag = MlnDiagnostic.Create();
        if (_session != 0)
        {
            ulong s = _session;
            _session = 0;
            _ = _api.RenderSessionDispose(s, &diag);
        }

        if (_projectionHandle != 0)
        {
            ulong p = _projectionHandle;
            _projectionHandle = 0;
            _api.MapProjectionRelease(p);
        }

        if (_map != 0)
        {
            ulong m = _map;
            _map = 0;
            _ = _api.MapDispose(m, &diag);
        }

        if (_runtime != 0)
        {
            ulong r = _runtime;
            _runtime = 0;
            _ = _api.RuntimeDispose(r, &diag);
        }

        // Settle pending async completions BEFORE unregistering the generation-tagged engine token.
        FailDeferredQueriesOnDispose();
        MapLibreNativeCallbacks.FailPendingCompletionsForEngine(_engineToken);
        MapLibreNativeCallbacks.UnregisterEngine(_engineToken, this);

        lock (_readbackLock)
        {
            if (_readbackSlab is not null)
            {
                NativeMemory.Free(_readbackSlab);
                _readbackSlab = null;
                _readbackSlabBytes = 0;
            }
        }
    }

    internal void HandleRedrawWake()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        RequestDemand();
    }

    internal void HandleFrameWake()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Volatile.Write(ref _hasPendingFrameWake, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    internal void HandleRuntimeEvent(in MlnRuntimeEvent ev)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        switch (ev.Type)
        {
            case MlnRuntimeEventType.MapStyleLoaded:
                EnqueueEvent(MapLibreEngineEventKind.StyleLoaded, null);
                RequestDemand();
                break;

            case MlnRuntimeEventType.MapLoadingFailed:
                EnqueueEvent(MapLibreEngineEventKind.StyleLoadFailed, ev.Message.DecodeUtf8());
                break;

            case MlnRuntimeEventType.MapIdle:
                EnqueueEvent(MapLibreEngineEventKind.MapIdle, null);
                break;

            case MlnRuntimeEventType.MapRenderError:
                EnqueueEvent(MapLibreEngineEventKind.Error, ev.Message.DecodeUtf8());
                break;

            default:
                HandleParityRuntimeEvent(in ev);
                break;
        }
    }

    internal void HandleMapCreatedCompletion(in MlnCompletionResult result)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (result.Status != MlnStatus.Ok)
        {
            EnqueueEvent(MapLibreEngineEventKind.StyleLoadFailed, $"mln_runtime_create_map failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}");
            return;
        }

        Volatile.Write(ref _pendingMapReadyFlush, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    internal void HandleSessionAttachedCompletion(in MlnCompletionResult result) =>
        HandleSessionAttachedCompletion(Volatile.Read(ref _sessionAttachEpoch), in result);

    internal void HandleSessionAttachedCompletion(int callbackEpoch, in MlnCompletionResult result)
    {
        if (Volatile.Read(ref _disposed) != 0 || callbackEpoch != Volatile.Read(ref _sessionAttachEpoch))
        {
            return;
        }

        if (result.Status != MlnStatus.Ok)
        {
            EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_map_attach failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}");
            return;
        }

        Volatile.Write(ref _pendingSessionAttachFlush, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    internal void HandleReadTextureCompletion(int callbackEpoch, in MlnCompletionResult result)
    {
        bool matchedEpoch = false;
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (callbackEpoch != Volatile.Read(ref _readbackEpoch))
            {
                return;
            }

            matchedEpoch = true;

            if (result.Status != MlnStatus.Ok ||
                result.Value is null ||
                result.ValueCount == 0 ||
                result.ValueSize < (uint)sizeof(MlnTextureReadbackResult))
            {
                if (result.Status != MlnStatus.Ok && result.Status != MlnStatus.Cancelled)
                {
                    EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_render_session_read_texture failed ({result.Status}): {result.Diagnostic.DecodeUtf8()}");
                }

                return;
            }

            MlnTextureReadbackResult* rb = (MlnTextureReadbackResult*)result.Value;
            if (rb->Data.Data is null || rb->Data.Size == 0 || rb->Info.Width == 0 || rb->Info.Height == 0)
            {
                return;
            }

            nuint copyBytes = rb->Data.Size;
            lock (_readbackLock)
            {
                if (Volatile.Read(ref _disposed) != 0 || callbackEpoch != Volatile.Read(ref _readbackEpoch))
                {
                    matchedEpoch = false;
                    return;
                }

                if (_readbackSlab is null || _readbackSlabBytes < copyBytes)
                {
                    if (_readbackSlab is not null)
                    {
                        NativeMemory.Free(_readbackSlab);
                    }

                    _readbackSlab = (byte*)NativeMemory.Alloc(copyBytes);
                    _readbackSlabBytes = copyBytes;
                }

                // Copy pixels synchronously inside the completion callback per mln_texture.h:337.
                Buffer.MemoryCopy(rb->Data.Data, _readbackSlab, _readbackSlabBytes, copyBytes);
                _readbackWidth = rb->Info.Width;
                _readbackHeight = rb->Info.Height;
                _readbackStride = rb->Info.Stride > 0 ? rb->Info.Stride : rb->Info.Width * 4u;
                _completedReadbackResult = _inFlightReadbackResult;
            }

            Volatile.Write(ref _hasPendingReadback, 1);
            Volatile.Read(ref _host)?.RequestWake();
        }
        finally
        {
            if (matchedEpoch && Volatile.Read(ref _disposed) == 0 && callbackEpoch == Volatile.Read(ref _readbackEpoch))
            {
                Volatile.Write(ref _readbackInFlight, 0);
                if (Volatile.Read(ref _needsFollowupReadback) != 0)
                {
                    Volatile.Read(ref _host)?.RequestWake();
                }
            }
        }
    }

    private void InitializeRuntimeAndMap()
    {
        byte[]? assetBytes = string.IsNullOrWhiteSpace(_options.AssetPath) ? null : Encoding.UTF8.GetBytes(_options.AssetPath);
        byte[]? cacheBytes = null;
        if (!string.IsNullOrWhiteSpace(_options.CachePath))
        {
            string? dir = Path.GetDirectoryName(_options.CachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            cacheBytes = Encoding.UTF8.GetBytes(_options.CachePath);
        }

        byte[]? uaBytes = string.IsNullOrWhiteSpace(_options.UserAgent) ? null : Encoding.UTF8.GetBytes(_options.UserAgent);

        MlnDiagnostic diag = MlnDiagnostic.Create();
        fixed (byte* assetPtr = assetBytes)
        fixed (byte* cachePtr = cacheBytes)
        fixed (byte* uaPtr = uaBytes)
        {
            MlnRuntimeOptions rtOpts = MlnRuntimeOptions.Create();
            if (assetBytes is not null)
            {
                rtOpts.AssetPath = MlnBufferView.FromPointer(assetPtr, assetBytes.Length);
            }

            if (cacheBytes is not null)
            {
                rtOpts.CachePath = MlnBufferView.FromPointer(cachePtr, cacheBytes.Length);
            }

            if (uaBytes is not null)
            {
                rtOpts.UserAgent = MlnBufferView.FromPointer(uaPtr, uaBytes.Length);
            }

            ulong rt = 0;
            MlnStatus st = _api.RuntimeCreate(&rtOpts, &rt, &diag);
            if (st != MlnStatus.Ok || rt == 0)
            {
                throw new InvalidOperationException($"mln_runtime_create failed ({st}): {diag.GetMessage()}");
            }

            _runtime = rt;
        }

        MlnRuntimeEventHandler evHandler = MlnRuntimeEventHandler.Create(
            MapLibreNativeCallbacks.RuntimeEventCallbackPtr,
            (nint)_engineToken);
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnStatus evStatus = _api.RuntimeSetEventHandler(_runtime, &evHandler, &voidComp, &diag);
        if (evStatus != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_runtime_set_event_handler failed ({evStatus}): {diag.GetMessage()}");
        }

        ApplyRuntimeCachePolicy();

        MlnMapOptions mapOpts = MlnMapOptions.Create(DefaultInitialWidth, DefaultInitialHeight, _dpiScale, _options.TileCacheEnabled);
        MlnCompletion mapCreatedComp = MlnCompletion.Create(
            MapLibreNativeCallbacks.MapCreatedCompletionCallbackPtr,
            (nint)_engineToken);
        ulong map = 0;
        MlnStatus mapStatus = _api.RuntimeCreateMap(_runtime, &mapOpts, &map, &mapCreatedComp, &diag);
        if (mapStatus != MlnStatus.Ok || map == 0)
        {
            throw new InvalidOperationException($"mln_runtime_create_map failed ({mapStatus}): {diag.GetMessage()}");
        }

        _map = map;
        AttachRenderSession(DefaultInitialWidth, DefaultInitialHeight);
    }

    private void AttachRenderSession(uint width, uint height)
    {
        MlnRenderTarget target = _useAppleIoSurface
            ? MlnRenderTarget.CreateExportedRingIoSurface(width, height, ExportedRingTextureCount)
            : MlnRenderTarget.CreateOffscreen(width, height);

        MlnRenderSessionAttachOptions attachOpts = MlnRenderSessionAttachOptions.Create();
        attachOpts.FrameWake = new MlnWake
        {
            Callback = MapLibreNativeCallbacks.FrameWakeCallbackPtr,
            UserData = (nint)_engineToken,
        };
        attachOpts.RedrawWake = new MlnWake
        {
            Callback = MapLibreNativeCallbacks.RedrawWakeCallbackPtr,
            UserData = (nint)_engineToken,
        };

        int attachEpoch = Interlocked.Increment(ref _sessionAttachEpoch);
        MlnCompletion attachedComp = MlnCompletion.Create(
            MapLibreNativeCallbacks.SessionAttachedCompletionCallbackPtr,
            MapLibreNativeCallbacks.PackEngineEpochUserData(_engineToken, attachEpoch));
        MlnDiagnostic diag = MlnDiagnostic.Create();
        ulong session = 0;
        MlnStatus st = _api.MapAttach(_map, &target, device: 0, &attachOpts, &session, &attachedComp, &diag);
        if (st != MlnStatus.Ok || session == 0)
        {
            throw new InvalidOperationException($"mln_map_attach failed ({st}): {diag.GetMessage()}");
        }

        _session = session;
    }

    private MapLibreFrameAcquireOutcome ProcessFrameWakeOnUiThread()
    {
        ulong batch = 0;
        MlnRenderFrameBatchView batchView = MlnRenderFrameBatchView.Create();
        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus drainStatus = _api.RenderSessionDrainFrameResults(_session, &batch, &batchView, &diag);
        bool anyRendered = false;
        bool anyFailed = false;
        bool needsRepaint = false;
        MlnRenderFrameResult latestResult = default;

        try
        {
            if (drainStatus == MlnStatus.Ok && batchView.Results is not null && batchView.ResultCount > 0)
            {
                nuint stride = batchView.ResultSize >= (uint)sizeof(MlnRenderFrameResult)
                    ? batchView.ResultSize
                    : (uint)sizeof(MlnRenderFrameResult);
                for (nuint i = 0; i < batchView.ResultCount; i++)
                {
                    MlnRenderFrameResult* r = (MlnRenderFrameResult*)(batchView.Results + (i * stride));
                    if (r->Disposition == MlnRenderResult.Rendered)
                    {
                        anyRendered = true;
                        latestResult = *r;
                    }
                    else if (r->Disposition == MlnRenderResult.Failed)
                    {
                        anyFailed = true;
                    }

                    if (r->NeedsRepaint != 0)
                    {
                        needsRepaint = true;
                    }
                }
            }
            else if (drainStatus == MlnStatus.TargetLost)
            {
                anyFailed = true;
            }
        }
        finally
        {
            if (batch != 0)
            {
                _api.RenderFrameBatchRelease(batch);
            }
        }

        if (anyFailed)
        {
            CheckSessionFailureAndRecover();
            return MapLibreFrameAcquireOutcome.None;
        }

        if (needsRepaint)
        {
            RequestDemand();
        }

        if (_useAppleIoSurface)
        {
            ulong frame = 0;
            MlnStatus acq = _api.RenderSessionAcquireFrame(_session, &frame, &diag);
            if (acq != MlnStatus.Ok || frame == 0)
            {
                return MapLibreFrameAcquireOutcome.None;
            }

            MlnRenderFrameResult frameResult = MlnRenderFrameResult.Create();
            MlnStatus resSt = _api.AcquiredFrameGetResult(frame, &frameResult, &diag);
            if (resSt != MlnStatus.Ok)
            {
                ReleaseAcquiredFrameImmediate(frame);
                return MapLibreFrameAcquireOutcome.None;
            }

            ReleaseStashedAppleFrame();
            _stashedAcquiredFrame = frame;
            _stashedResult = frameResult;
            _hasStashedAppleFrame = true;

            bool viewChanged = UpdateRenderedViewAndProjection(in frameResult.View);
            return viewChanged
                ? MapLibreFrameAcquireOutcome.ViewChanged
                : MapLibreFrameAcquireOutcome.ViewUnchanged;
        }

        if (anyRendered)
        {
            if (!_hasStashedOffscreenFrame && Interlocked.CompareExchange(ref _readbackInFlight, 1, 0) == 0)
            {
                StartOffscreenReadback(in latestResult);
            }
            else
            {
                lock (_readbackLock)
                {
                    _followupReadbackResult = latestResult;
                }

                Volatile.Write(ref _needsFollowupReadback, 1);
            }
        }

        return MapLibreFrameAcquireOutcome.None;
    }

    private void SendSessionResize(uint width, uint height, float dpiScale)
    {
        var extent = new MlnLogicalExtent { Width = width, Height = height, ScaleFactor = dpiScale };
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.RenderSessionResize(_session, extent, &voidComp, &diag);
        RequestDemand();
    }

    internal void RequestDemand()
    {
        _isIdle = false;
        Volatile.Write(ref _needsDemand, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    private void EnqueueEvent(MapLibreEngineEventKind kind, string? message, bool isAnimated = false)
    {
        lock (_eventLock)
        {
            _eventQueue.Enqueue(new MapLibreEngineEvent(kind, message, isAnimated));
        }

        Volatile.Write(ref _hasPendingEvents, 1);
        Volatile.Read(ref _host)?.RequestWake();
    }

    private void ReleaseStashedAppleFrame()
    {
        ulong frame = _stashedAcquiredFrame;
        _stashedAcquiredFrame = 0;
        _hasStashedAppleFrame = false;
        if (frame != 0)
        {
            ReleaseAcquiredFrameImmediate(frame);
        }
    }

    private void ReleaseAcquiredFrameImmediate(ulong frame)
    {
        MlnGpuSync sync = MlnGpuSync.CpuComplete();
        _ = _api.AcquiredFrameRelease(frame, &sync, null);
    }
}
