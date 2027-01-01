using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class ComponentRuntimeAndCodegenTests
{
    [Fact]
    public void RaviaKeys_Combine_HandlesNullableValueTypesWithoutBoxingOrAllocation()
    {
        int? nullInt = null;
        int? someInt = 42;
        Guid? nullGuid = null;
        Guid? someGuid = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");

        uint kNullInt = RaviaKeys.Combine(10u, nullInt);
        uint kSomeInt = RaviaKeys.Combine(10u, someInt);
        uint kNullGuid = RaviaKeys.Combine(10u, nullGuid);
        uint kSomeGuid = RaviaKeys.Combine(10u, someGuid);

        Assert.NotEqual(0u, kNullInt);
        Assert.NotEqual(0u, kSomeInt);
        Assert.NotEqual(kNullInt, kSomeInt);
        Assert.NotEqual(kNullGuid, kSomeGuid);

        long before = GC.GetAllocatedBytesForCurrentThread();
        uint acc = 0;
        for (int i = 0; i < 1000; i++)
        {
            acc ^= RaviaKeys.Combine(10u, nullInt);
            acc ^= RaviaKeys.Combine(10u, someInt);
            acc ^= RaviaKeys.Combine(10u, someGuid);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.NotEqual(0u, acc ^ 1u);
    }
}
