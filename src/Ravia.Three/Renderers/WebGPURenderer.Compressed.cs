// Ravia addition (plan m10c F3a-3 K7/K9): the precompressed sampling capabilities of the renderer's device.
using Ravia.Three.Interop;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    /// <summary>The RGBA8 capability bit: every device samples uncompressed chains.</summary>
    internal const uint AssetCapsRgba8 = 1u << 3;

    private bool _capsKnown;
    private bool _capsReady;
    private uint _capsEpoch;

    /// <summary>
    /// The sampling mask of the cached device (bit 0 ASTC 4×4, 1 BC7, 2 ETC2 RGBA8, 3 RGBA8); RGBA8 only until
    /// <see cref="DeviceReady"/>, a native mismatch or a headless renderer.
    /// </summary>
    internal uint AssetMask { get; set; } = AssetCapsRgba8;

    /// <summary>Whether the native engine lacks <c>ravia_three_asset_caps</c> (mismatched builds; plan K9 fail-closed).</summary>
    internal bool AssetCapsMismatch { get; set; }

    /// <summary>Re-reads the mask when the device became ready or the resync epoch moved. Allocation-free.</summary>
    private void RefreshAssetCaps(uint epoch)
    {
        if (_native is null || AssetCapsMismatch || (_capsKnown && _capsReady == DeviceReady && _capsEpoch == epoch)) return;
        ThreeNativeStatus status = _native.AssetCaps(out uint mask, out uint _);
        ApplyAssetCaps(status, mask, epoch);
    }

    // One-shot wake-up for re-opens deferred by admission (F3 review): created on first use, armed only while a chain waits.
    private System.Threading.Timer? _reopenTimer;
    private int _reopenWakeArmed;
    private long _reopenWakeAt;
    private bool _reopenWakeSuspended;

    /// <summary>Whether a wake-up is scheduled (tests).</summary>
    internal bool ReopenWakeArmed => Volatile.Read(ref _reopenWakeArmed) != 0;

    /// <summary>Admission deferred a re-open this renderer waits for until <paramref name="retryAt"/> (owner thread).</summary>
    internal void ReopenDeferred(long retryAt) => ScheduleReopenWake(_tracker.DeferredWakeAt(retryAt));

    /// <summary>
    /// Wakes the view once at <paramref name="at"/> (<see cref="Environment.TickCount64"/>), or earlier if a wake-up is
    /// already due before. Nothing is scheduled without a view, in <see cref="FrameLoop.Never"/> (the app draws) or
    /// while suspended; the next drawn frame schedules again if a chain still waits.
    /// </summary>
    internal void ScheduleReopenWake(long at)
    {
        if (_disposed || _reopenWakeSuspended || View is null or { FrameLoop: FrameLoop.Never }) return;
        if (ReopenWakeArmed && _reopenWakeAt <= at) return;
        _reopenWakeAt = at;
        Volatile.Write(ref _reopenWakeArmed, 1);
        _reopenTimer ??= new System.Threading.Timer(
            static state => ((WebGPURenderer)state!).OnReopenWake(), this, Timeout.Infinite, Timeout.Infinite);
        _ = _reopenTimer.Change(Math.Max(1, at - Environment.TickCount64), Timeout.Infinite);
    }

    /// <summary>
    /// Cancels the wake-up: the view unmounted, the device changed or, with <paramref name="suspend"/>, the textures were
    /// purged without a frame (background, critical memory) and nothing may be scheduled until the next drawn frame.
    /// </summary>
    internal void CancelReopenWake(bool suspend = false)
    {
        _reopenWakeSuspended |= suspend;
        Volatile.Write(ref _reopenWakeArmed, 0);
        _ = _reopenTimer?.Change(Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>A frame was drawn: wake-ups may be scheduled again.</summary>
    internal void ResumeReopenWake() => _reopenWakeSuspended = false;

    private void DisposeReopenWake()
    {
        Volatile.Write(ref _reopenWakeArmed, 0);
        _reopenTimer?.Dispose();
        _reopenTimer = null;
    }

    // Timer thread. A callback already queued when the wake-up was cancelled finds it disarmed.
    private void OnReopenWake()
    {
        if (Interlocked.Exchange(ref _reopenWakeArmed, 0) != 0) WakeFromAnyThread();
    }

    /// <summary>Applies a caps query result: a missing export fails closed to RGBA8 (plan K9); other errors retry.</summary>
    internal void ApplyAssetCaps(ThreeNativeStatus status, uint mask, uint epoch)
    {
        if (status == ThreeNativeStatus.Unsupported)
        {
            AssetCapsMismatch = true;
            AssetMask = AssetCapsRgba8;
            return;
        }

        if (status != ThreeNativeStatus.Ok) return;
        AssetMask = mask | AssetCapsRgba8;
        _capsKnown = true;
        _capsReady = DeviceReady;
        _capsEpoch = epoch;
    }
}
