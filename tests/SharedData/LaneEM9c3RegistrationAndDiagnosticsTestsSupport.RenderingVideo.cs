namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM9c3RegistrationAndDiagnosticsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneEM9c3RegistrationAndDiagnosticsTestsSupport
{
    internal sealed class NativeImageFakePlugin(Func<IImageFetcher> factory) : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) => context.SetImageFetcherFactory(factory);
    }

    internal sealed class FakeImageFetcher : IImageFetcher
    {
        public ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct) =>
            ValueTask.FromResult<UnmanagedByteBuffer?>(null);
    }
}
