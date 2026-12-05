using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Diagnostics;

public sealed partial class RaviaDiagnosticsAgent
{
    internal static float ValidatePinchScaleDelta(float scaleDelta)
    {
        if (!float.IsFinite(scaleDelta) || scaleDelta <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleDelta), "Pinch scaleDelta must be positive and finite.");
        }

        return scaleDelta;
    }

    private async Task ExecutePinchRpcAsync(
        UiPoint focalPoint,
        float scaleDelta,
        int steps,
        double? durationSeconds,
        CancellationToken ct)
    {
        ValidateFinitePoint(focalPoint, nameof(focalPoint));
        float targetScale = ValidatePinchScaleDelta(scaleDelta);
        RaviaDiagnosticsAgent.ValidateDragSteps(steps);
        int clampedSteps = Math.Max(1, steps);
        float totalSeconds = ValidateGestureDurationSeconds(durationSeconds, defaultSeconds: clampedSteps * (1f / 60f));
        float dt = totalSeconds / clampedSteps;

        bool started = false;
        bool completed = false;
        float lastCumulativeScale = 1f;

        if (_currentModality == InputModality.Touch)
        {
            const float BaseHalfSpan = 60f;
            const int FingerA = 1;
            const int FingerB = 2;

            try
            {
                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    double t = _virtualClockSeconds;
                    _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, FingerA, focalPoint.X - BaseHalfSpan, focalPoint.Y, t));
                    _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, FingerB, focalPoint.X + BaseHalfSpan, focalPoint.Y, t));
                    StepIfManualClockOnUi();
                }), ct).ConfigureAwait(false);
                started = true;

                for (int i = 1; i <= clampedSteps; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_dispatcher.IsLiveClockHost)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(dt), ct).ConfigureAwait(false);
                    }

                    float frac = (float)i / clampedSteps;
                    float scale = 1f + ((targetScale - 1f) * frac);
                    lastCumulativeScale = scale;
                    float halfSpan = BaseHalfSpan * scale;
                    await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                    {
                        _virtualClockSeconds += dt;
                        double t = _virtualClockSeconds;
                        _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, FingerA, focalPoint.X - halfSpan, focalPoint.Y, t));
                        _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, FingerB, focalPoint.X + halfSpan, focalPoint.Y, t));
                        if (!_dispatcher.IsLiveClockHost)
                        {
                            StepVirtualTimeOnUi(dt);
                        }
                    }), ct).ConfigureAwait(false);
                }

                float finalHalfSpan = BaseHalfSpan * targetScale;
                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    double t = _virtualClockSeconds;
                    _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, FingerB, focalPoint.X + finalHalfSpan, focalPoint.Y, t));
                    _ = _touchRecognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, FingerA, focalPoint.X - finalHalfSpan, focalPoint.Y, t));
                    StepIfManualClockOnUi();
                }), ct).ConfigureAwait(false);
                completed = true;
            }
            finally
            {
                if (started && !completed)
                {
                    await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                    {
                        _touchRecognizer.Reset();
                        StepIfManualClockOnUi();
                    }), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
        else
        {
            try
            {
                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    var began = new PinchInputEvent(GesturePhase.Began, focalPoint.X, focalPoint.Y, scaleDelta: 1f, modality: InputModality.Pointer, cumulativeScale: 1f);
                    _ = _controller.HandlePinchEvent(in began);
                    StepIfManualClockOnUi();
                }), ct).ConfigureAwait(false);
                started = true;

                float prevCumulative = 1f;
                for (int i = 1; i <= clampedSteps; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_dispatcher.IsLiveClockHost)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(dt), ct).ConfigureAwait(false);
                    }

                    float frac = (float)i / clampedSteps;
                    float nextCumulative = 1f + ((targetScale - 1f) * frac);
                    float stepDelta = nextCumulative / MathF.Max(0.01f, prevCumulative);
                    prevCumulative = nextCumulative;
                    lastCumulativeScale = nextCumulative;
                    await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                    {
                        var changed = new PinchInputEvent(GesturePhase.Changed, focalPoint.X, focalPoint.Y, scaleDelta: stepDelta, modality: InputModality.Pointer, cumulativeScale: nextCumulative);
                        _ = _controller.HandlePinchEvent(in changed);
                        if (!_dispatcher.IsLiveClockHost)
                        {
                            StepVirtualTimeOnUi(dt);
                        }
                    }), ct).ConfigureAwait(false);
                }

                await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                {
                    var ended = new PinchInputEvent(GesturePhase.Ended, focalPoint.X, focalPoint.Y, scaleDelta: 1f, modality: InputModality.Pointer, cumulativeScale: targetScale);
                    _ = _controller.HandlePinchEvent(in ended);
                    StepIfManualClockOnUi();
                }), ct).ConfigureAwait(false);
                completed = true;
            }
            finally
            {
                if (started && !completed)
                {
                    await RunOnUiAsync(() => ExecuteGuardedUiDispatch(() =>
                    {
                        var cancelled = new PinchInputEvent(GesturePhase.Cancelled, focalPoint.X, focalPoint.Y, scaleDelta: 1f, modality: InputModality.Pointer, cumulativeScale: lastCumulativeScale);
                        _ = _controller.HandlePinchEvent(in cancelled);
                        StepIfManualClockOnUi();
                    }), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }
}
