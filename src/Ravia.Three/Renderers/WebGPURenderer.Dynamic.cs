using System.Runtime.InteropServices;

namespace Ravia.Three;

public partial class WebGPURenderer
{
    internal SafeHandle? DynamicHandle => _native?.DynamicHandle;
    internal bool WantsVideoTick => _tracker.WantsVideoTick;
    internal bool TickVideo(float delta) => _tracker.TickVideo(delta);
    internal void SuspendVideo() => _tracker.SuspendVideo();
}
