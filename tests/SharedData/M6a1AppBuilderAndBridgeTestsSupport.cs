namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a1AppBuilderAndBridgeTests</c> cases, used by more than one suite.</summary>
internal static class M6a1AppBuilderAndBridgeTestsSupport
{
    internal interface ITestCustomPluginService
    {
        string Name { get; }
    }

    internal sealed class TestCustomPluginService(string name, List<string>? disposeLog = null)
        : ITestCustomPluginService, IDisposable
    {
        public string Name { get; } = name;
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            disposeLog?.Add($"service:{Name}");
        }
    }
}
