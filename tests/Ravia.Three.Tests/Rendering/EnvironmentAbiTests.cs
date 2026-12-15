using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

public sealed unsafe class EnvironmentAbiTests
{
    [Fact]
    public void RecordLayoutMatchesNative()
    {
        Assert.Equal(128, sizeof(RaviaThreeEnvironmentRecord));
        string[] fields = ["Kind", "Slot", "Source", "Flags", "A", "B", "C", "D", "P", "Data", "Length", "Result", "Reserved"];
        int[] offsets = [0, 4, 8, 12, 16, 20, 24, 28, 32, 96, 104, 112, 120];
        for (int i = 0; i < fields.Length; i++)
            Assert.Equal(offsets[i], (int)Marshal.OffsetOf<RaviaThreeEnvironmentRecord>(fields[i]));
    }

    [Fact]
    public void ShortHeaderAndInvalidJobsNeverMutateOutputs()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            ulong* old = stackalloc ulong[43];
            uint* header = (uint*)old;
            header[0] = 4;
            header[1] = 344;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit((RaviaThreeFrameDesc*)old));
            header[0] = 5;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit((RaviaThreeFrameDesc*)old));

            RaviaThreeFrameDesc frame = new() { AbiVersion = 5, StructSize = 360, EnvironmentCount = 1 };
            RaviaThreeInfo state = new() { Errors = 42 };
            frame.InfoOut = (ulong)&state;
            frame.Environment = ulong.MaxValue - 7;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&frame));
            RaviaThreeEnvironmentRecord* records = stackalloc RaviaThreeEnvironmentRecord[2];
            frame.Environment = (ulong)records;
            records[0] = new() { Kind = 4, Source = 1, Slot = 2, Flags = 1, A = 16, Result = frame.InfoOut };
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&frame));
            records[0].Result = frame.Environment;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&frame));
            uint result = 0;
            records[0].Result = (ulong)&result;
            records[1] = records[0];
            records[1].Slot = 3;
            frame.EnvironmentCount = 2;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&frame));
            frame.EnvironmentCount = 1;
            records[0].A = 17;
            Assert.Equal(ThreeNativeStatus.InvalidArgument, renderer.Submit(&frame));
            Assert.Equal(42u, state.Errors);
            records[0].A = 16;
            Assert.Equal(ThreeNativeStatus.Ok, renderer.Submit(&frame));
            Assert.Equal(0u, result);
            Assert.Equal(ThreeAbi.InfoUploadsDeferred, state.Flags);
        }
    }

    [Fact]
    public void ResultAddressesAreResolvedAfterWriterGrowth()
    {
        using var writer = new DrawListWriter();
        for (int i = 0; i < 250; i++)
            Assert.Equal(i, writer.AddDynamic(new RaviaThreeEnvironmentRecord { Kind = 6 }, new RaviaThreeTexture { Slot = (uint)i }));
        RaviaThreeFrameDesc desc = default;
        writer.ResolveEnvironment(ref desc);
        Assert.Equal(250u, desc.EnvironmentCount);
        for (int i = 0; i < 250; i++)
        {
            var row = ((RaviaThreeEnvironmentRecord*)desc.Environment)[i];
            Assert.Equal((uint)i, ((RaviaThreeTexture*)row.Data)->Slot);
            *(uint*)row.Result = (uint)i;
            Assert.Equal((uint)i, writer.EnvironmentResult(i));
        }
        writer.Reset();
        writer.ResolveEnvironment(ref desc);
        Assert.Equal(0u, desc.EnvironmentCount);
    }
}
