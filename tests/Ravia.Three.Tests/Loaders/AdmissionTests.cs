using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class AdmissionTests
{
    [Fact]
    public void ReservationsAreIndependentAndBounded()
    {
        var counter = new F3Admission.Partition(1, 1);
        Assert.True(counter.TryReserve(counter.Limit));
        Assert.False(counter.TryReserve(long.MaxValue));
        Assert.Throws<InvalidOperationException>(() => counter.Release(counter.Limit + 1));
        counter.Release(counter.Limit);
        Assert.Equal(0, counter.Used);
        Assert.NotSame(F3Admission.Assets, F3Admission.Interaction);
    }
}
