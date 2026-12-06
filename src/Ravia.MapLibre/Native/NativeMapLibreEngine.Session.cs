using System.Text;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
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
