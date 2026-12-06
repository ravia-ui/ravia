using System.Diagnostics;

namespace Ravia.MapLibre.Native;

internal sealed unsafe partial class NativeMapLibreEngine
{
    private static readonly long s_idleMemoryTrimMinIntervalTicks = (long)(Stopwatch.Frequency * 1.5);

    private bool _cameraMovedSinceMemoryTrim;
    private long _lastMemoryTrimTicks;

    /// <inheritdoc />
    public void ReduceMemoryUse()
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            _session == 0 ||
            Volatile.Read(ref _isSessionAttached) == 0)
        {
            return;
        }

        _cameraMovedSinceMemoryTrim = false;
        _lastMemoryTrimTicks = Stopwatch.GetTimestamp();

        MlnCompletion reliefComp = MlnCompletion.Create(
            MapLibreNativeCallbacks.MemoryReliefCompletionCallbackPtr,
            (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.RenderSessionReduceMemoryUse(_session, &reliefComp, &diag);
    }

    private void ApplyRuntimeCachePolicy()
    {
        if (_runtime == 0)
        {
            return;
        }

        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.RuntimeSetMaximumAmbientCacheSize(_runtime, _options.MaxAmbientCacheBytes, &voidComp, &diag);
    }

    private void ApplyMapTilePolicy()
    {
        if (_map == 0)
        {
            return;
        }

        MlnMapTileOptions tileOpts = MlnMapTileOptions.CreatePrefetchZoomDelta(_options.PrefetchZoomDelta);
        MlnCompletion voidComp = MlnCompletion.Create(MapLibreNativeCallbacks.VoidCompletionCallbackPtr, (nint)_engineToken);
        MlnDiagnostic diag = MlnDiagnostic.Create();
        _ = _api.MapSetTileOptions(_map, &tileOpts, &voidComp, &diag);
    }

    private void NotifyCameraMovedForMemoryTrim()
    {
        _cameraMovedSinceMemoryTrim = true;
    }

    private void OnMapIdleMemoryTrim()
    {
        if (!_options.AutoReduceMemoryOnIdle || !_cameraMovedSinceMemoryTrim)
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_lastMemoryTrimTicks != 0 && (now - _lastMemoryTrimTicks) < s_idleMemoryTrimMinIntervalTicks)
        {
            return;
        }

        ReduceMemoryUse();
    }
}
