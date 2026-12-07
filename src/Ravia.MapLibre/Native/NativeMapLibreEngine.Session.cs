using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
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

    private void ResetReadbackState()
    {
        _ = Interlocked.Increment(ref _readbackEpoch);
        Volatile.Write(ref _readbackInFlight, 0);
        Volatile.Write(ref _needsFollowupReadback, 0);
        Volatile.Write(ref _hasPendingReadback, 0);
        _hasStashedOffscreenFrame = false;
        lock (_readbackLock)
        {
            _inFlightReadbackResult = default;
            _completedReadbackResult = default;
            _followupReadbackResult = default;
        }
    }

    private void TryStartFollowupOffscreenReadback()
    {
        if (_session == 0 || Interlocked.CompareExchange(ref _readbackInFlight, 1, 0) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _needsFollowupReadback, 0) == 0)
        {
            Volatile.Write(ref _readbackInFlight, 0);
            return;
        }

        MlnRenderFrameResult followup;
        lock (_readbackLock)
        {
            followup = _followupReadbackResult;
        }

        StartOffscreenReadback(in followup);
    }

    private void StartOffscreenReadback(in MlnRenderFrameResult frameResult)
    {
        int epoch = Interlocked.Increment(ref _readbackEpoch);
        lock (_readbackLock)
        {
            _inFlightReadbackResult = frameResult;
        }

        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnCompletion rbComp = MlnCompletion.Create(
            MapLibreNativeCallbacks.ReadTextureCompletionCallbackPtr,
            MapLibreNativeCallbacks.PackEngineEpochUserData(_engineToken, epoch));
        MlnStatus rbStatus = _api.RenderSessionReadTexture(_session, &rbComp, &diag);
        if (rbStatus != MlnStatus.Ok)
        {
            Volatile.Write(ref _readbackInFlight, 0);
            if (rbStatus == MlnStatus.TargetLost)
            {
                RecoverFromSessionFailure($"Render target lost on read_texture: {diag.GetMessage()}");
            }
            else if (rbStatus == MlnStatus.Busy)
            {
                lock (_readbackLock)
                {
                    _followupReadbackResult = frameResult;
                }

                Volatile.Write(ref _needsFollowupReadback, 1);
                Volatile.Read(ref _host)?.RequestWake();
            }
            else
            {
                EnqueueEvent(MapLibreEngineEventKind.Error, $"mln_render_session_read_texture dispatch failed ({rbStatus}): {diag.GetMessage()}");
            }
        }
    }

    private void CheckSessionFailureAndRecover()
    {
        MlnRenderSessionSnapshot snap = MlnRenderSessionSnapshot.Create();
        MlnDiagnostic diag = MlnDiagnostic.Create();
        if (_api.RenderSessionGetSnapshot(_session, &snap, &diag) == MlnStatus.Ok &&
            snap.State != MlnRenderSessionState.Failed &&
            snap.FailureStatus == MlnStatus.Ok)
        {
            return;
        }

        byte* msgBuf = stackalloc byte[512];
        nuint msgLen = 0;
        string msg = "Render session failed.";
        if (_api.RenderSessionGetFailure(_session, msgBuf, 512, &msgLen, &diag) == MlnStatus.Ok && msgLen > 0)
        {
            int count = (int)Math.Min(msgLen, 512u);
            msg = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(msgBuf, count));
        }

        RecoverFromSessionFailure(msg);
    }

    private void RecoverFromSessionFailure(string message)
    {
        EnqueueEvent(MapLibreEngineEventKind.Error, message);
        _ = Interlocked.Increment(ref _sessionAttachEpoch);
        Volatile.Write(ref _isSessionAttached, 0);
        Volatile.Write(ref _pendingSessionAttachFlush, 0);
        ReleaseStashedAppleFrame();
        ResetReadbackState();

        if (_session != 0)
        {
            ulong oldSession = _session;
            _session = 0;
            MlnDiagnostic diag = MlnDiagnostic.Create();
            _ = _api.RenderSessionDispose(oldSession, &diag);
        }

        if (_map != 0 && Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                AttachRenderSession((uint)MathF.Round(_logicalWidth), (uint)MathF.Round(_logicalHeight));
            }
            catch (Exception ex)
            {
                EnqueueEvent(MapLibreEngineEventKind.Error, $"Failed to re-attach render session: {ex.Message}");
            }
        }
    }
}
