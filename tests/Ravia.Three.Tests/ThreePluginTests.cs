using Ravia.Testing;
using Ravia.Three.Addons;
using Xunit;

namespace Ravia.Three.Tests;

public sealed class ThreePluginTests
{
    [Fact]
    public void UseThree_RegistersPlugin_WhichRunsOnHostStartup()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseThree().UseRoot<EmptyRoot>();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        ThreePlugin plugin = Assert.IsType<ThreePlugin>(Assert.Single(config.Plugins));
        Assert.Equal(0, plugin.RegisterCount);

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.Equal(1, plugin.RegisterCount);
        _ = Assert.Throws<ArgumentNullException>(() => plugin.Register(null!));
    }

    [Fact]
    public void UseThree_NullBuilder_Throws_AndAddonsReferenceCore()
    {
        _ = Assert.Throws<ArgumentNullException>(() => ThreePluginExtensions.UseThree(null!));
        Assert.Equal("Ravia.Three", AddonsAssemblyMarker.CorePackage);
    }

    public sealed class EmptyRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default;
            b.Box(in s, selfId.Value, 1u);
        }
    }
}
