namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM9c3RegistrationAndDiagnosticsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneEM9c3RegistrationAndDiagnosticsTestsSupport
{
    internal interface ISamplePluginService
    {
        string Source { get; }
    }

    internal sealed class SamplePluginService(string source) : ISamplePluginService
    {
        public string Source { get; } = source;
    }

    internal readonly record struct SampleViewProps(int Value);

    internal sealed class AlphaGeneratedPlugin : IRaviaPlugin, IDisposable
    {
        public static int RegisterCalls;
        public static int DisposeCalls;

        public void Register(RaviaPluginContext context)
        {
            RegisterCalls++;
            context.Bridge.RegisterOrUpdateDefault<ISamplePluginService>(new SamplePluginService("alpha"), ownsLifetime: false);
            context.Bridge.RegisterNativeView<SampleViewProps>("Sample.View", static () => new InMemoryNativeViewAdapter<SampleViewProps>());
        }

        public void Dispose() => DisposeCalls++;
    }
}
