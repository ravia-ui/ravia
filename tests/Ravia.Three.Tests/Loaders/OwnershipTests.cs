using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class OwnershipTests
{
    [Fact]
    public void SelectedRootCannotReleaseAssetArrays()
    {
        using var loop = new DocumentTests.Loop();
        long baseline = AssetWorker.Retained.Used;
        using var asset = SceneTests.LoadBytes(loop, "roots.gltf", """
            {"asset":{"version":"2.0"},"scenes":[{},{}],"scene":1,
             "cameras":[{"type":"perspective","perspective":{"znear":0.1,"yfov":1}}]}
            """u8.ToArray());
        long before = AssetWorker.Retained.Used;
        asset.Scene.Dispose();
        Assert.Equal(1024 + 256, before - AssetWorker.Retained.Used);
        Assert.Single(asset.Cameras);
        using (var copy = asset.Scenes[0].Clone()) Assert.Equal(0, copy.Children.Count);
        asset.Dispose();
        Assert.Equal(baseline, AssetWorker.Retained.Used);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetachedTargetsAreChargedAndNestedCopiesReleaseTogether(bool spot)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        using var nested = asset.Scene.Clone(false);
        var target = new Group();
        target.Add(nested);
        Light light = spot ? new SpotLight { Target = target } : new DirectionalLight { Target = target };
        asset.Scene.Add(light);
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        var copy = asset.Scene.Clone();
        long small = AssetWorker.Retained.Used - retained;
        Assert.Single(copy.CloneWarnings);
        GltfScene.DisposeRoots(copy);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Same(target, nested.Parent);

        for (int i = 0; i < 32; i++) target.Add(new Group());
        long fill = AssetWorker.Retained.Limit - retained - small;
        Assert.True(AssetWorker.Retained.TryReserve(fill));
        try
        {
            Assert.Equal(5, Assert.Throws<AssetFailure>(() => asset.Scene.Clone()).Status);
            Assert.Equal(assets, F3Admission.Assets.Used);
            Assert.Equal(retained + fill, AssetWorker.Retained.Used);
        }
        finally
        {
            AssetWorker.Retained.Release(fill);
        }

        copy = asset.Scene.Clone();
        Assert.True(AssetWorker.Retained.Used > retained + small);
        GltfScene.DisposeRoots(copy);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    [Theory]
    [InlineData(nameof(DirectionalLight))]
    [InlineData(nameof(SpotLight))]
    [InlineData(nameof(PointLight))]
    public void ShadowCameraChildrenStayWithSourceOnCloneAndRollback(string kind)
    {
        static LightShadow Shadow(Object3D node) => node switch
        {
            DirectionalLight directional => directional.Shadow,
            SpotLight spot => spot.Shadow,
            PointLight point => point.Shadow,
            _ => throw new InvalidOperationException()
        };

        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        using var root = asset.Scene.Clone(false);
        using var nested = asset.Scene.Clone(false);
        Light light = kind switch
        {
            nameof(DirectionalLight) => new DirectionalLight(),
            nameof(SpotLight) => new SpotLight(),
            nameof(PointLight) => new PointLight(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        root.Add(light);
        var source = Shadow(light);
        source.Camera.Position.Set(2, 3, 4);
        source.Bias = 0.125f;
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        long cost;
        using (var plain = root.Clone()) cost = AssetWorker.Retained.Used - retained;

        source.Camera.Add(new Group(), nested);
        var destination = source.Clone();
        var existing = new Group();
        Assert.Equal(0, destination.Camera.Children.Count);
        destination.Camera.Add(existing);
        destination.Copy(source);
        Assert.Equal(1, destination.Camera.Children.Count);
        Assert.Same(existing, destination.Camera.Children[0]);

        // Leave exactly the budget needed before attaching camera children.
        long fill = AssetWorker.Retained.Limit - retained - cost;
        Assert.True(AssetWorker.Retained.TryReserve(fill));
        try
        {
            using var copy = root.Clone();
            var shadow = Shadow(copy.Children[0]);
            Assert.NotSame(source.Camera, shadow.Camera);
            Assert.Equal(source.Camera.Position, shadow.Camera.Position);
            Assert.Equal(source.Bias, shadow.Bias);
            Assert.Equal(0, shadow.Camera.Children.Count);
            Assert.Equal(AssetWorker.Retained.Limit, AssetWorker.Retained.Used);
        }
        finally
        {
            AssetWorker.Retained.Release(fill);
        }

        Assert.Equal(assets, F3Admission.Assets.Used);
        root.Add(new Throwing());
        Assert.Throws<InvalidOperationException>(() => root.Clone());
        Assert.Same(source.Camera, nested.Parent);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    private sealed class Throwing : Object3D
    {
        public override Object3D Clone(bool recursive = true) => throw new InvalidOperationException();
    }

    [Fact]
    public void ReparentedLeasesSurviveFormerHostDisposal()
    {
        using var loop = new DocumentTests.Loop();
        long baseline = F3Admission.Assets.Used;
        using var asset = SceneTests.Load(loop, "scene.glb");
        using var shallow = asset.Scene.Clone(false);
        Assert.Equal(0, shallow.Children.Count);
        using var nested = asset.Scene.Clone();
        var light = new SpotLight { Target = nested };
        asset.Scene.Add(light, nested);
        using var cloned = asset.Scene.Clone();
        var copyLight = Assert.IsType<SpotLight>(cloned.Children[1]);
        using var moved = Assert.IsType<GltfScene>(cloned.Children[2]);
        Assert.Same(moved, copyLight.Target);
        var replacement = new Group();
        replacement.Add(moved);
        GltfScene.DisposeRoots(cloned);
        Assert.Same(replacement, moved.Parent);
        using var stillLive = moved.Clone();
        GltfScene.DisposeRoots(replacement);
        Assert.Throws<ObjectDisposedException>(() => moved.Clone());
        stillLive.Dispose();
        nested.Dispose();
        shallow.Dispose();
        asset.Dispose();
        Assert.Equal(baseline, F3Admission.Assets.Used);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LaterSiblingFailureReleasesDetachedTargetLease(bool spot)
    {
        using var loop = new DocumentTests.Loop();
        using var model = SceneTests.Load(loop, "scene.glb");
        Light light = spot ? new SpotLight { Target = model.Scene } : new DirectionalLight { Target = model.Scene };
        var host = new Group();
        host.Add(light, new Throwing());
        long active = F3Admission.Assets.Used;
        Assert.Throws<InvalidOperationException>(() => host.Clone());
        Assert.Equal(active, F3Admission.Assets.Used);
        Assert.Null(model.Scene.Parent);
        using var copy = model.Scene.Clone();
        Assert.Equal(model.Scene.Children.Count, copy.Children.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetachedLightTargetFailureRollsBackChildren(bool spot)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        var target = new Group();
        target.Add(asset.Scene, new Throwing());
        Light source = spot ? new SpotLight { Target = target } : new DirectionalLight { Target = target };
        using var child = asset.Scene.Clone();
        source.Add(child);
        Light destination = spot ? new SpotLight() : new DirectionalLight();
        var existing = new Group();
        destination.Add(existing);
        Object3D old = destination is SpotLight a ? a.Target : ((DirectionalLight)destination).Target;
        long before = F3Admission.Assets.Used;
        Assert.Throws<InvalidOperationException>(() => destination.Copy(source));
        Assert.Equal(1, destination.Children.Count);
        Assert.Same(existing, destination.Children[0]);
        Assert.Same(old, destination is SpotLight b ? b.Target : ((DirectionalLight)destination).Target);
        Assert.Equal(before, F3Admission.Assets.Used);
    }

    [Fact]
    public void SecondCloneDenialRollsBackFirstLease()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "scene.glb");
        long used = AssetWorker.Retained.Used;
        using var first = asset.Scene.Clone();
        long lease = AssetWorker.Retained.Used - used;
        var parent = new Group();
        parent.Add(asset.Scene, first);
        long fill = AssetWorker.Retained.Limit - AssetWorker.Retained.Used - lease;
        Assert.True(AssetWorker.Retained.TryReserve(fill));
        try
        {
            long before = F3Admission.Assets.Used;
            Assert.Throws<AssetFailure>(() => parent.Clone());
            Assert.Equal(before, F3Admission.Assets.Used);
            Assert.Equal(AssetWorker.Retained.Limit - lease, AssetWorker.Retained.Used);
        }
        finally
        {
            AssetWorker.Retained.Release(fill);
        }

        first.Dispose();
        Assert.Equal(used, AssetWorker.Retained.Used);
        Assert.Equal(1, parent.Children.Count);
        Assert.Same(asset.Scene, parent.Children[0]);
    }

    [Fact]
    public void ParentCloneRollsBackAndLiveCopySurvives()
    {
        using var loop = new DocumentTests.Loop();
        long before = F3Admission.Assets.Used;
        using var asset = SceneTests.Load(loop, "scene.glb");
        var parent = new Group();
        parent.Add(asset.Scene, new Throwing());
        long active = F3Admission.Assets.Used;
        var existing = new Group();
        var destination = new Group();
        destination.Add(existing);
        Assert.Throws<InvalidOperationException>(() => destination.Copy(parent));
        Assert.Equal(1, destination.Children.Count);
        Assert.Same(existing, destination.Children[0]);
        Assert.Equal(active, F3Admission.Assets.Used);
        using var copy = asset.Scene.Clone();
        asset.Dispose();
        Assert.True(copy.Children.Count > 0);
        copy.Dispose();
        Assert.Equal(before, F3Admission.Assets.Used);
    }
}
