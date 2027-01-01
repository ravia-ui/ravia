namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a1CoverageAndEdgeCasesTests</c> cases, used by more than one suite.</summary>
internal static partial class M6a1CoverageAndEdgeCasesTestsSupport
{
    internal sealed class LazyService(int id, Action? onDispose = null) : ILazyService, IDisposable
    {
        public int Id => id;
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            onDispose?.Invoke();
        }
    }
}
