using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>M10d F3b-5: optional engine parts reach the live font context through the text service.</summary>
public sealed class NativeTextContextTests
{
    [Fact]
    public void AcquireTextContext_ReturnsTheLiveHandle_AndZeroAfterDispose()
    {
        var context = new RaviaGpuContext();
        INativeTextContext service = context;
        nint handle = service.AcquireTextContext();
        Assert.NotEqual(0, handle);
        Assert.Equal(handle, service.AcquireTextContext());
        context.Dispose();
        Assert.Equal(0, service.AcquireTextContext());
    }

    [Fact]
    public void AcquireTextContext_AllocatesNothingWhenFontsAreUnchanged()
    {
        using var context = new RaviaGpuContext();
        INativeTextContext service = context;
        for (int i = 0; i < 100; i++) _ = service.AcquireTextContext();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) _ = service.AcquireTextContext();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
