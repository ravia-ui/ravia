namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM9c3RegistrationAndDiagnosticsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneEM9c3RegistrationAndDiagnosticsTestsSupport
{
    internal sealed class DeltaDistinctViewPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.DistinctView", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
    }
}
