using System.Collections.Concurrent;
using System.Text;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class AssetPumpTests
{
    [Theory]
    [InlineData(FrameLoop.Demand)]
    [InlineData(FrameLoop.Never)]
    public async Task CanvasPublishesOnlyAfterTickAndReturnsToIdle(FrameLoop mode)
    {
        var page = new SpikeScene { Loop = mode };
        using var rig = new CanvasTestRig<SpikeScene>(page);
        _ = rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        var posts = new ConcurrentQueue<Action>();
        using var manager = new LoadingManager(state, CancellationToken.None, action =>
        {
            posts.Enqueue(action);
            return true;
        });

        var loader = new GLTFLoader((pkg, path) =>
        {
            Assert.Equal("Demo", pkg);
            Assert.Equal("models/a.gltf", path);
            return new MemoryStream(Encoding.UTF8.GetBytes("""{"asset":{"version":"2.0"},"nodes":[{}]}"""));
        }, manager)
        { Path = "asset://Demo/models" };
        var task = loader.ParseAsync("a.gltf");
        void DrainUntil(Func<bool> done)
        {
            long until = Environment.TickCount64 + 10000;
            while (!done())
            {
                while (posts.TryDequeue(out var callback)) callback();
                Assert.True(Environment.TickCount64 < until);
                Thread.Sleep(1);
            }
        }

        DrainUntil(() => manager.Pump.Count != 0);
        Assert.False(task.IsCompleted);
        if (mode == FrameLoop.Never)
        {
            Assert.True(rig.IsIdle);
            state.Advance(100);
        }
        else
        {
            Assert.False(rig.IsIdle);
            _ = rig.RunUntilIdle();
        }

        Assert.False(task.IsCompleted);
        DrainUntil(() => task.IsCompleted);
        using var document = await task;
        Assert.Equal(1, document.NodeCount);
        Assert.Null(state.AssetPump);
        _ = rig.RunUntilIdle();
        Assert.True(rig.IsIdle);
    }
}
