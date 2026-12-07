using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private static readonly byte[] s_stillGlobeProjectionUtf8 = """{"type":"globe"}"""u8.ToArray();

    private HashSet<StillImageJob>? _activeStillImageJobs;

    /// <inheritdoc />
    public Task<MapStillImage> RequestStillImageAsync(MapStillImageRequest resolvedRequest, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ThrowIfDisposed();
        resolvedRequest.ValidateResolvedOrThrow(nameof(resolvedRequest));
        return StillImagePipeline.RunAsync(this, resolvedRequest, ct);
    }

    private StillImageJob[]? DetachActiveStillImageJobsUnderLock()
    {
        if (_activeStillImageJobs is null || _activeStillImageJobs.Count == 0)
        {
            return null;
        }

        var snapshot = new StillImageJob[_activeStillImageJobs.Count];
        _activeStillImageJobs.CopyTo(snapshot);
        _activeStillImageJobs.Clear();
        return snapshot;
    }

    internal void UnregisterStillImageJob(StillImageJob job)
    {
        lock (_runtimeLock)
        {
            _ = _activeStillImageJobs?.Remove(job);
        }
    }

    internal StillImageJob CreateStillImageJob(CancellationToken ct) => new(_api, ct);

    internal Task CreateStaticMapUnderRuntimeLock(StillImageJob job, MapStillImageRequest request, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_runtime_create_map(static)",
            (compPtr, diagPtr) =>
            {
                MlnMapOptions mapOpts = MlnMapOptions.Create(
                    request.Width,
                    request.Height,
                    request.ScaleFactor,
                    tileCacheEnabled: false);
                mapOpts.MapMode = MlnMapMode.Static;
                mapOpts.EventMask = MlnRuntimeEventFlags.None;
                ApplyTerrainMapOptions(ref mapOpts);

                lock (_runtimeLock)
                {
                    if (_runtime == 0 || Volatile.Read(ref _disposed) != 0)
                    {
                        return MlnStatus.InvalidState;
                    }

                    ulong staticMap = 0;
                    MlnStatus status = _api.RuntimeCreateMap(_runtime, &mapOpts, &staticMap, compPtr, diagPtr);
                    if (status == MlnStatus.Ok && staticMap != 0)
                    {
                        job.SetMapHandle(staticMap);
                        _activeStillImageJobs ??= new HashSet<StillImageJob>();
                        _ = _activeStillImageJobs.Add(job);
                    }

                    return status;
                }
            },
            ct);

    internal Task AttachStaticSessionAsync(StillImageJob job, uint width, uint height, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_attach(static)",
            (compPtr, diagPtr) =>
                job.AttachSessionUnderLock(map =>
                {
                    MlnRenderTarget target = MlnRenderTarget.CreateOffscreen(width, height);
                    MlnRenderSessionAttachOptions attachOpts = MlnRenderSessionAttachOptions.Create();
                    ulong session = 0;
                    MlnStatus status = _api.MapAttach(map, &target, device: 0, &attachOpts, &session, compPtr, diagPtr);
                    return (status, session);
                }),
            ct);

    internal Task LoadStaticStyleAsync(StillImageJob job, MapStillImageRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.StyleJson))
        {
            byte[] jsonBytes = Encoding.UTF8.GetBytes(request.StyleJson);
            return RunAsyncCommand(
                "mln_map_set_style_json(static)",
                (compPtr, diagPtr) =>
                    job.WithMapHandle(map =>
                    {
                        fixed (byte* ptr = jsonBytes)
                        {
                            return _api.MapSetStyleJson(map, MlnBufferView.FromPointer(ptr, jsonBytes.Length), compPtr, diagPtr);
                        }
                    }),
                ct);
        }

        byte[] urlBytes = Encoding.UTF8.GetBytes(request.StyleUrl!);
        return RunAsyncCommand(
            "mln_map_set_style_url(static)",
            (compPtr, diagPtr) =>
                job.WithMapHandle(map =>
                {
                    fixed (byte* ptr = urlBytes)
                    {
                        return _api.MapSetStyleUrl(map, MlnBufferView.FromPointer(ptr, urlBytes.Length), compPtr, diagPtr);
                    }
                }),
            ct);
    }

    internal Task SetStaticGlobeProjectionAsync(StillImageJob job, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_set_style_root_property(static:projection)",
            (compPtr, diagPtr) =>
                job.WithMapHandle(map =>
                {
                    fixed (byte* propPtr = s_projectionPropUtf8)
                    fixed (byte* valPtr = s_stillGlobeProjectionUtf8)
                    {
                        return _api.MapSetStyleRootProperty(
                            map,
                            MlnBufferView.FromPointer(propPtr, s_projectionPropUtf8.Length),
                            MlnBufferView.FromPointer(valPtr, s_stillGlobeProjectionUtf8.Length),
                            compPtr,
                            diagPtr);
                    }
                }),
            ct);

    internal Task JumpStaticCameraAsync(StillImageJob job, MapCameraState camera, MapEdgeInsets padding, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_update_camera(static)",
            (compPtr, diagPtr) =>
                job.WithMapHandle(map =>
                {
                    MlnCameraUpdate update = MlnCameraUpdate.Create(MlnCameraUpdateMode.Jump);
                    update.Camera.Fields =
                        MlnCameraOptionFields.Center |
                        MlnCameraOptionFields.Zoom |
                        MlnCameraOptionFields.Bearing |
                        MlnCameraOptionFields.Pitch |
                        MlnCameraOptionFields.Padding;
                    update.Camera.Center = new MlnLatLng { Latitude = camera.Center.Latitude, Longitude = camera.Center.Longitude };
                    update.Camera.Zoom = camera.Zoom;
                    update.Camera.Bearing = camera.Bearing;
                    update.Camera.Pitch = camera.Pitch;
                    update.Camera.Padding = padding.ToMlnEdgeInsets();

                    return _api.MapUpdateCamera(map, &update, compPtr, diagPtr);
                }),
            ct);

    internal Task RequestStaticStillImageAsync(StillImageJob job, CancellationToken ct) =>
        RunAsyncCommand(
            "mln_map_request_still_image",
            (compPtr, diagPtr) => job.WithMapHandle(map => _api.MapRequestStillImage(map, compPtr, diagPtr)),
            ct);

    internal Task<OwnedRgbaBuffer> ReadStaticSessionPixelsAsync(StillImageJob job, CancellationToken ct) =>
        RunAsyncQuery(
            "mln_render_session_read_texture(static)",
            (compPtr, diagPtr) => job.WithSessionHandle(session => _api.RenderSessionReadTexture(session, compPtr, diagPtr)),
            static (in MlnCompletionResult result) =>
            {
                if (result.Value is null ||
                    result.ValueCount == 0 ||
                    result.ValueSize < (uint)sizeof(MlnTextureReadbackResult))
                {
                    throw new InvalidOperationException(
                        $"Static snapshot readback payload size ({result.ValueSize} B) is smaller than MlnTextureReadbackResult ({sizeof(MlnTextureReadbackResult)} B).");
                }

                MlnTextureReadbackResult* rb = (MlnTextureReadbackResult*)result.Value;
                return OwnedRgbaBuffer.CreateFromPremultipliedPtr(
                    rb->Data.Data,
                    rb->Data.Size,
                    rb->Info.Width,
                    rb->Info.Height,
                    rb->Info.Stride);
            },
            ct);

    internal sealed class StillImageJob(IMapLibreNativeApi api, CancellationToken callerToken)
    {
        private readonly Lock _handleLock = new();
        private readonly CancellationTokenSource _cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        private ulong _mapHandle;
        private ulong _sessionHandle;
        private bool _disposed;

        public CancellationToken Token => _cts.Token;

        public MlnStatus WithMapHandle(Func<ulong, MlnStatus> action)
        {
            lock (_handleLock)
            {
                if (_disposed || _mapHandle == 0)
                {
                    return MlnStatus.Cancelled;
                }

                return action(_mapHandle);
            }
        }

        public MlnStatus AttachSessionUnderLock(Func<ulong, (MlnStatus Status, ulong Session)> attach)
        {
            lock (_handleLock)
            {
                if (_disposed || _mapHandle == 0)
                {
                    return MlnStatus.Cancelled;
                }

                (MlnStatus status, ulong session) = attach(_mapHandle);
                if (status == MlnStatus.Ok && session != 0)
                {
                    _sessionHandle = session;
                }

                return status;
            }
        }

        public MlnStatus WithSessionHandle(Func<ulong, MlnStatus> action)
        {
            lock (_handleLock)
            {
                if (_disposed || _sessionHandle == 0)
                {
                    return MlnStatus.Cancelled;
                }

                return action(_sessionHandle);
            }
        }

        public void SetMapHandle(ulong map)
        {
            lock (_handleLock)
            {
                if (_disposed)
                {
                    if (map != 0)
                    {
                        MlnDiagnostic diag = MlnDiagnostic.Create();
                        _ = api.MapDispose(map, &diag);
                    }

                    return;
                }

                _mapHandle = map;
            }
        }

        public void DisposeHandles()
        {
            bool shouldCancel = false;
            lock (_handleLock)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    shouldCancel = true;
                    ulong session = _sessionHandle;
                    ulong map = _mapHandle;
                    _sessionHandle = 0;
                    _mapHandle = 0;

                    MlnDiagnostic diag = MlnDiagnostic.Create();
                    if (session != 0)
                    {
                        _ = api.RenderSessionDispose(session, &diag);
                    }

                    if (map != 0)
                    {
                        _ = api.MapDispose(map, &diag);
                    }
                }
            }

            if (shouldCancel)
            {
                try
                {
                    _cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // Pipeline finally already disposed the CTS.
                }
            }
        }

        public void ReleaseCancellationSource() => _cts.Dispose();
    }
}

/// <summary>Safe (non-unsafe) async state-machine orchestrator for <see cref="NativeMapLibreEngine.RequestStillImageAsync"/>.</summary>
internal static class StillImagePipeline
{
    public static async Task<MapStillImage> RunAsync(
        NativeMapLibreEngine engine,
        MapStillImageRequest resolvedRequest,
        CancellationToken ct)
    {
        NativeMapLibreEngine.StillImageJob job = engine.CreateStillImageJob(ct);
        CancellationTokenRegistration cancelReg = default;
        try
        {
            CancellationToken jobToken = job.Token;
            Task mapCreatedTask = engine.CreateStaticMapUnderRuntimeLock(job, resolvedRequest, jobToken);
            if (ct.CanBeCanceled)
            {
                cancelReg = ct.Register(static state => ((NativeMapLibreEngine.StillImageJob)state!).DisposeHandles(), job);
            }

            await mapCreatedTask.ConfigureAwait(false);
            jobToken.ThrowIfCancellationRequested();

            await engine.AttachStaticSessionAsync(job, resolvedRequest.Width, resolvedRequest.Height, jobToken).ConfigureAwait(false);
            jobToken.ThrowIfCancellationRequested();

            await engine.LoadStaticStyleAsync(job, resolvedRequest, jobToken).ConfigureAwait(false);
            jobToken.ThrowIfCancellationRequested();

            MapCameraState camera = (resolvedRequest.Camera ?? engine.RenderedCamera).Normalized();
            if (camera.Projection == MapProjectionKind.Globe)
            {
                await engine.SetStaticGlobeProjectionAsync(job, jobToken).ConfigureAwait(false);
                jobToken.ThrowIfCancellationRequested();
            }

            MapEdgeInsets padding = resolvedRequest.Padding ?? engine.RenderedPadding;
            await engine.JumpStaticCameraAsync(job, camera, padding, jobToken).ConfigureAwait(false);
            jobToken.ThrowIfCancellationRequested();

            await engine.RequestStaticStillImageAsync(job, jobToken).ConfigureAwait(false);
            jobToken.ThrowIfCancellationRequested();

            OwnedRgbaBuffer pixels = await engine.ReadStaticSessionPixelsAsync(job, jobToken).ConfigureAwait(false);
            return new MapStillImage(pixels, resolvedRequest.ScaleFactor, isPremultiplied: true);
        }
        finally
        {
            cancelReg.Dispose();
            // Dispose handles BEFORE unregistering so NativeMapLibreEngine.Dispose() can never race ahead to RuntimeDispose().
            job.DisposeHandles();
            engine.UnregisterStillImageJob(job);
            job.ReleaseCancellationSource();
        }
    }
}
