using Ravia.Three.Addons.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class MeshoptTests
{
    [Fact]
    public async Task RequiredCompressionAndPlaceholderSurviveDocumentSharing()
    {
        using var loop = new DocumentTests.Loop();
        byte[] bytes = SceneTests.Fixture("meshopt.glb");
        using var opened = new ManualResetEventSlim(false);
        var loader = new GLTFLoader((_, _) =>
        {
            if (!opened.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return new MemoryStream(bytes, writable: false);
        }, loop.Manager);
        const string address = "asset://Demo/models/meshopt.glb";
        var first = loader.ParseAsync(address);
        var second = loader.LoadAsync(address);
        var third = loader.LoadAsync(address);
        opened.Set();
        loop.Wait(() => first.IsCompleted && second.IsCompleted && third.IsCompleted);
        using var doc = await first;
        using var asset = await second;
        using var other = await third;
        Assert.Contains("EXT_meshopt_compression", doc.RequiredExtensions);
        var a = Assert.IsType<GltfMesh>(asset.Scene.Children[0].Children[0]);
        var b = Assert.IsType<GltfMesh>(other.Scene.Children[0].Children[0]);
        Assert.NotSame(a, b);
        Assert.Same(a.Geometry, b.Geometry);
        Assert.Equal(a.SourceIds, b.SourceIds);
    }
}
