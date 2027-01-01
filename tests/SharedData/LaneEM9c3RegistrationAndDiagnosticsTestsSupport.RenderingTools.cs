using Ravia.Bridge;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM9c3RegistrationAndDiagnosticsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneEM9c3RegistrationAndDiagnosticsTestsSupport
{
    internal sealed class EagerProbeRoot(ISamplePluginService? service) : RaviaComponent
    {
        public ISamplePluginService? InjectedService { get; } = service;
        public IRaviaBridge? ObservedBridge { get; private set; }
        public string? ObservedSampleSource { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ObservedBridge ??= Bridge;
            if (ObservedSampleSource is null && Bridge.TryGetService<ISamplePluginService>(out ISamplePluginService? sample))
            {
                ObservedSampleSource = sample.Source;
            }

            b.Text(Style.Default, InjectedService is not null ? "ok"u8 : "missing"u8, b.OwnerId.Value, 1u);
        }
    }
}
