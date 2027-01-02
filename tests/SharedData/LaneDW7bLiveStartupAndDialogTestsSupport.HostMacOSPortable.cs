using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW7bLiveStartupAndDialogTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneDW7bLiveStartupAndDialogTestsSupport
{
    internal sealed class DelegateStartupProbe(
        bool isSoftwareCompiled,
        int maxHardwareAttempts,
        Func<int, bool, RaviaStartupProbeOutcome> hardware,
        Func<RaviaStartupProbeOutcome> systemSoftware,
        Func<uint, uint, ulong, RaviaStartupProbeOutcome> builtInCpu,
        Func<uint, uint, float, RaviaStartupProbeOutcome> presenter,
        Action? onDispose = null,
        RaviaSoftwareRendererPolicyState? softwarePolicy = null) : IRendererStartupProbe, ISoftwareRendererPolicySource, IDisposable
    {
        public bool IsSoftwareCompiled => isSoftwareCompiled;
        public RaviaSoftwareRendererPolicyState SoftwarePolicy => softwarePolicy ?? RaviaSoftwareRendererPolicy.Current;
        public int MaxHardwareAttempts => maxHardwareAttempts;
        public RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter) =>
            hardware(attemptIndex, disallowSystemSoftwareAdapter);
        public RaviaStartupProbeOutcome TryCreateSystemSoftware() => systemSoftware();
        public RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes) =>
            builtInCpu(physicalWidth, physicalHeight, maxImageCacheBytes);
        public RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale) =>
            presenter(physicalWidth, physicalHeight, dpiScale);
        public void Dispose() => onDispose?.Invoke();
    }
}
