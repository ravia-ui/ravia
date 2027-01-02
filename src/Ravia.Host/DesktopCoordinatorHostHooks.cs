using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// OS-specific startup, bridge-default, and teardown hooks injected into <see cref="DesktopWindowCoordinator"/>
/// by a desktop host adapter (<c>Ravia.Host.MacOS</c>, <c>Ravia.Host.Windows</c>, <c>Ravia.Host.Linux</c>,
/// or deterministic conformance fakes) (<c>M9.1D</c>).
/// </summary>
internal sealed class DesktopCoordinatorHostHooks
{
    internal required IDesktopEventPump EventPump { get; init; }
    internal required Func<WindowOptions, bool, bool, INativeWindowBackend> CreateBackend { get; init; }
    internal required Func<INativeWindowBackend, WindowOptions, ViewportMetrics, IDesktopRendererStartupProbe> CreateStartupProbe { get; init; }
    internal required Func<bool, IRendererFailureReporter> GetDefaultFailureReporter { get; init; }
    internal required bool UsesNativeGpuContext { get; init; }
    internal Func<bool>? QueryIsSoftwareCompiled { get; init; }
    internal Func<RaviaSoftwareRendererPolicyState>? QuerySoftwarePolicy { get; init; }
    internal Action<INativeWindowBackend>? OnPrimaryBackendCreated { get; init; }
    internal Func<DesktopWindowCoordinator, IBridgeHostContext>? CreateAppHostContext { get; init; }
    internal Action<RaviaBridgeServices, IBridgeHostContext>? ConfigureDefaultBridgeServices { get; init; }
    internal Action? FlushAppRestoration { get; init; }
    internal Action? ReleaseAppWideResources { get; init; }
    internal Func<DesktopWindowSession, IDiagnosticsHostDispatcher>? CreateDiagnosticsDispatcher { get; init; }
}
