namespace Ravia.Tests;

/// <summary>Helpers of the <c>Wave3B3EdgeCaseCoverageTests</c> cases, used by more than one suite.</summary>
internal static class Wave3B3EdgeCaseCoverageTestsSupport
{
    internal static T WithInlineSyncContext<T>(Func<T> factory)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        try
        {
            return factory();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    internal sealed class InlineSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }
}
