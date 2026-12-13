namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    /// <summary>Most recently active window <see cref="InputModality"/> (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public InputModality ActiveInputModality => _activeInputModality;

    /// <summary>Updates the tracked <see cref="InputModality"/> and marks layout dirty when the modality flips.</summary>
    public void UpdateActiveInputModality(InputModality modality)
    {
        if (_activeInputModality == modality)
        {
            return;
        }

        _activeInputModality = modality;
        _layoutDirty = true;
    }

    private bool ShouldRunPrePresentSettlePass() =>
        (!_hasRenderedInitialFrame && _scene.NeedsInitialLayoutSettle(_arena)) ||
        _scene.HasPendingPostLayoutSettle ||
        (_viewportOrSafeAreaChanged && _scene.HasLayoutSettleWaiters);

    private bool RunPrePresentSettlePassIfNeeded(
        in SafeAreaInsets activeSafeArea,
        bool recordPhaseTimings,
        ref long buildTicks,
        ref long layoutTicks)
    {
        if (!ShouldRunPrePresentSettlePass())
        {
            return false;
        }

        bool hasFreshLayout = false;
        const int MaxInitialSettlePasses = 2;
        for (int settle = 0; settle < MaxInitialSettlePasses; settle++)
        {
            if (!RunComputeLayoutOnlyTimed(recordPhaseTimings, ref layoutTicks))
            {
                break;
            }

            hasFreshLayout = true;
            _scene.OnAfterRender(_arena);
            if (!_scene.HasPendingUpdates)
            {
                break;
            }

            FrameBuilder settleBuilder = _arena.BeginFrame(
                _metrics.LogicalWidth,
                _metrics.LogicalHeight,
                _metrics.DpiScale,
                in activeSafeArea,
                _activeInputModality);
            long settleBuildStart = recordPhaseTimings ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            _scene.Render(ref settleBuilder, _metrics);
            if (recordPhaseTimings)
            {
                buildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - settleBuildStart;
            }

            hasFreshLayout = false;
        }

        return hasFreshLayout;
    }
}
