using Ravia.Gpu;

namespace Ravia.Host;

internal enum SurfaceParkReason { None, Timeout, Expired, Error, Suspended }

public sealed partial class FrameLoopController
{
    internal SurfaceRecoveryPump Recovery { get; } = new();
    internal int SurfaceTimeoutCount { get; private set; }
    internal long LastTimeoutTicks { get; private set; }
    internal bool LastTimeoutCached { get; private set; }
    internal SurfaceParkReason ParkReason { get; private set; }
    internal bool IsSurfaceIsolated => _isolated;
    internal Action? AttachmentChanged { get; set; }
    private volatile bool _isolated;
    private bool _zeroSize;
    private bool _hidden;
    internal void SetSurfaceHidden(bool hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        if (hidden) SuspendRecovery();
        else
        {
            RestoreRecovery();
            MarkDirty();
        }
    }

    internal bool SurfaceEligible => !_hidden && !_zeroSize && _surfaceAttached && _lifecycleState != AppLifecycleState.Background;
    internal bool OrdinaryFrameAllowed => SurfaceEligible && (!_isolated || _freshBudget) && Recovery.Ticket == 0 && Recovery.Eligible;
    private bool _preparedViewports;
    private bool _preparedVideos;
    private bool _stepping;
    private long _stepEpoch;

    // A callback can hide and immediately restore a surface during one synchronous frame.
    // Eligibility alone would then let the previous attachment publish its work.
    private bool StepInvalidated => _stepEpoch != Recovery.Epoch || !SurfaceEligible || !Recovery.Eligible;

    private bool _nestedDirty;
    private bool _automatic;
    private bool _probe;
    private bool _freshBudget;
    private long _start;
    private long _probeDue;
    private HostDeadline _deadline;
    private HostSubmission _submission;

    internal FrameStepResult StepScheduledFrame(long ticket) => ticket == 0 ? default : Step(ticket);

    private FrameStepResult Step(long ticket)
    {
        if (_stepping)
        {
            _nestedDirty |= ticket == 0;
            return default;
        }

        if (!SurfaceEligible || !Recovery.Eligible)
            return default;

        if (ticket != 0)
        {
            if (!Recovery.Consume(ticket)) return default;
        }
        else if (_isolated && !_freshBudget)
        {
            return default;
        }

        if (_freshBudget) ParkReason = SurfaceParkReason.None;
        _freshBudget = false;
        _probe = ticket != 0 && !_automatic;
        _deadline = _automatic ? new(Recovery.Clock, _start) : default;
        if (_automatic && Recovery.Clock.GetElapsedTime(_start) >= TimeSpan.FromMilliseconds(1250))
        {
            _automatic = false;
            ParkReason = SurfaceParkReason.Expired;
            return default;
        }

        bool retry = _automatic;
        _automatic = false;
        if (!retry) _start = Recovery.Clock.GetTimestamp();
        _stepEpoch = Recovery.Epoch;
        _stepping = true;
        _submission = default;
        try
        {
            if (_isolated && PlacementManager is { } manager)
            {
                manager.Staging = true;
                manager.HasOverlaySink = NativeOverlaySink is not null;
            }

            FrameStepResult result = StepCore();
            if (_submission.Expired || _submission.Status == RaviaStatus.SurfaceTimeout)
            {
                return FailSubmission(retry);
            }

            if (StepInvalidated)
            {
                _layoutDirty = _themeDirty = true;
                _lastRenderedFrameGeneration = 0;
                if (_preparedVideos || _preparedViewports) RestorePreparedProducers();
                return default;
            }

            return result;
        }
        catch
        {
            if (_isolated)
            {
                if (ParkReason != SurfaceParkReason.Suspended) ParkReason = SurfaceParkReason.Error;
                _layoutDirty = _themeDirty = true;
                if (_probe && ParkReason != SurfaceParkReason.Suspended) _probeDue = Recovery.Clock.GetTimestamp() + Recovery.Clock.TimestampFrequency;
            }

            if (_preparedVideos || _preparedViewports)
            {
                try { RestorePreparedProducers(); }
                catch { /* Preserve the original submission or cancellation error. */ }
            }
            throw;
        }
        finally
        {
            if (PlacementManager is { Staging: true } manager) manager.Staging = false;
            _stepping = false;
            _layoutDirty |= _nestedDirty;
            _nestedDirty = false;
            _probe = false;
        }
    }

    private void RestorePreparedProducers()
    {
        bool viewports = _preparedViewports;
        bool videos = _preparedVideos;
        _preparedVideos = _preparedViewports = false;
        if (_scene is ISurfaceInputCancellation component)
        {
            component.RestorePreparedProducers(viewports, videos);
            return;
        }

        RestoreDirtyProducers(viewports, videos);
    }

    private void RestoreDirtyProducers(bool viewports, bool videos)
    {
        Exception? first = null;
        try { if (viewports) _scene.RestoreViewportDirtyAfterFailedRedraw(); }
        catch (Exception ex) { first = ex; }
        try { if (videos) _scene.RestoreVideoDirtyAfterFailedRedraw(); }
        catch (Exception ex) { first ??= ex; }
        if (first is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
    }

    private void EnterFailureIfNeeded()
    {
        _layoutDirty = _themeDirty = true;
        _lastRenderedFrameGeneration = 0;
        if (!_submission.Expired)
        {
            SurfaceTimeoutCount++;
            LastTimeoutTicks = Recovery.Clock.GetTimestamp() - _start;
        }

        if (!_isolated) BeginIsolation();
    }

    private void BeginIsolation()
    {
        _isolated = true;
        EnterInputIsolation();
    }

    private FrameStepResult FailSubmission(bool retry)
    {
        bool expired = _submission.Expired;
        if (_preparedVideos || _preparedViewports) RestorePreparedProducers();

        // A blur/cancel callback may have suspended the host while isolating the failed frame.
        if (ParkReason == SurfaceParkReason.Suspended)
            return expired ? default : new(FrameStepKind.SurfaceTimeout, default);

        ParkReason = expired ? SurfaceParkReason.Expired : SurfaceParkReason.Timeout;
        if (_probe)
        {
            _probeDue = Recovery.Clock.GetTimestamp() + Recovery.Clock.TimestampFrequency;
        }
        else if (!retry && !expired && Recovery.Clock.GetElapsedTime(_start) < TimeSpan.FromMilliseconds(1250))
        {
            _automatic = true;
            if (Recovery.Request(Recovery.Clock.GetTimestamp())) ParkReason = SurfaceParkReason.None;
            else _automatic = false;
        }

        return expired ? default : new(FrameStepKind.SurfaceTimeout, default);
    }

    internal bool RequestSurfaceProbe()
    {
        if (!_isolated) return false;
        if (!_stepping && !_freshBudget && ParkReason is SurfaceParkReason.Timeout or SurfaceParkReason.Expired or SurfaceParkReason.Error)
            Recovery.Request(Math.Max(_probeDue, Recovery.Clock.GetTimestamp()));
        return true;
    }

    internal void SuspendRecovery()
    {
        Recovery.Cancel();
        _automatic = _freshBudget = false;
        _probeDue = 0;
        if (_isolated) ParkReason = SurfaceParkReason.Suspended;
    }

    internal void RestoreRecovery()
    {
        if (!_isolated || ParkReason != SurfaceParkReason.Suspended) return;
        _freshBudget = true;
        _layoutDirty = _themeDirty = true;
    }

    private RaviaRenderStats PresentFull(out long generation)
    {
        if (StepInvalidated)
        {
            generation = 0;
            return default;
        }

        if (_renderer is not ISurfaceFramePresenter presenter)
            return _renderer.RenderFrame(_arena, in _activePalette, out generation);

        _submission = presenter.Present(_arena, in _activePalette, in _deadline, out generation, out var stats);
        if (_submission.Status == RaviaStatus.SurfaceTimeout) LastTimeoutCached = false;
        else RaviaNativeException.ThrowIfFailed("ravia_surface_render_frame", _submission.Status);
        if (StepInvalidated) _submission = default;
        else if (SubmissionFailed) EnterFailureIfNeeded();
        return stats;
    }

    private bool PresentCached(out RaviaRenderStats stats)
    {
        if (StepInvalidated)
        {
            stats = default;
            return false;
        }

        if (_renderer is not ISurfaceFramePresenter presenter)
            return _renderer.TryRedrawCached(_lastRenderedFrameGeneration, in _activePalette, out stats);

        _submission = presenter.PresentCached(_lastRenderedFrameGeneration, in _activePalette, out stats);
        if (_submission.Status == RaviaStatus.CacheInvalidated) return false;
        if (_submission.Status == RaviaStatus.SurfaceTimeout)
        {
            if (StepInvalidated)
            {
                _submission = default;
                return false;
            }
            LastTimeoutCached = true;
            EnterFailureIfNeeded();
            return false;
        }

        RaviaNativeException.ThrowIfFailed("ravia_surface_redraw_cached", _submission.Status);
        return true;
    }

    private bool SubmissionFailed => StepInvalidated || _submission.Expired || _submission.Status == RaviaStatus.SurfaceTimeout;

    private bool RestoreNativePlacements()
    {
        _scene.SyncNativeHosts(_arena, _transparentSwapchainSupported || NativeOverlaySink is not null);
        if (StepInvalidated) return false;
        NativeOverlaySink?.OnNativeHostsSynced(_arena, _transparentSwapchainActive);
        if (StepInvalidated) return false;
        if (!_draining) (NativeOverlaySink as ISurfaceFailureSink)?.SetSurfaceHidden(false);
        return !StepInvalidated;
    }

    private bool TryCommitRecovery()
    {
        if (!_isolated) return true;
        if (PlacementManager is { } manager) manager.Staging = false;
        bool restored;
        try
        {
            restored = RestoreNativePlacements();
        }
        catch
        {
            // A callback can throw after publishing only part of the native hierarchy.
            try { AbortPlacement(); }
            catch { /* Preserve the original placement error. */ }
            throw;
        }

        if (!restored) return AbortPlacement();
        _isolated = false;
        _probeDue = 0;
        ParkReason = SurfaceParkReason.None;
        try
        {
            ExitInputIsolation();
        }
        catch
        {
            // Exit callbacks can fail after revealing the views but before recovery commits.
            try { BeginIsolation(); }
            catch { /* Isolation already attempted every cleanup. Keep the exit error. */ }
            if (_stepEpoch != Recovery.Epoch)
            {
                ParkReason = SurfaceParkReason.Suspended;
                if (SurfaceEligible) RestoreRecovery();
            }
            throw;
        }

        if (StepInvalidated)
        {
            // Exit notifications can synchronously suspend or replace the surface.
            ParkReason = SurfaceParkReason.Suspended;
            BeginIsolation();
            if (SurfaceEligible) RestoreRecovery();
            return false;
        }

        return true;
    }

    private bool AbortPlacement()
    {
        // Placement can synchronously hide or replace the attachment.
        try { (NativeOverlaySink as ISurfaceFailureSink)?.SetSurfaceHidden(true); }
        finally { _scene.HideNativeHosts(); }
        return false;
    }
}
