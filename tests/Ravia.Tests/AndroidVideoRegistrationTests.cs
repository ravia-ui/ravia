using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host.Android;
using Ravia.Video;
using Xunit;

namespace Ravia.Tests
{
    /// <summary>Exercise the shipped plugin on desktop with only the platform hooks and decoder substituted.</summary>
    public sealed class AndroidVideoRegistrationTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RegistrationIsLazyAndRequiresHostHooks(bool available)
        {
            var host = new HostStub(available);
            using var bridge = new RaviaBridgeServices();
            using var textures = new ExternalTextureHost();
            var config = RaviaAppBuilder.Create().BuildConfiguration();
            var context = new RaviaPluginContext(host, bridge, textures, config);
            new AndroidVideoPlugin().Register(context);

            Assert.Equal(0, host.ActivityReads);
            if (!available)
            {
                Assert.Null(context.VideoPlayerFactory);
                Assert.Null(bridge.GetService<IVideoPlayerFactory>());
                return;
            }

            Assert.NotNull(context.VideoPlayerFactory);
            IVideoPlayerFactory factory = context.VideoPlayerFactory();
            Assert.Same(RaviaVideo.CreateSyntheticFactory(), factory);
            Assert.Same(factory, bridge.GetService<IVideoPlayerFactory>());
            Assert.Equal(2, host.ActivityReads);
        }

        private sealed class HostStub(bool available) : IBridgeHostContext, IAndroidHostHooks
        {
            public int ActivityReads { get; private set; }

            public IVideoPlayerFactory CurrentActivity
            {
                get
                {
                    ActivityReads++;
                    return RaviaVideo.CreateSyntheticFactory();
                }
            }

            public nint WindowHandle => 0;
            public nint ViewHandle => 0;
            public nint ApplicationHandle => 0;
            public string ApplicationTitle => "Android video";
            public bool IsMainThread => true;
            public void PostMainThreadAction(Action action) => action();
            public void RequestClose() { }
            public void GetLogicalContentSize(out float width, out float height) => (width, height) = (320, 240);

            public bool TryGetHostExtension<T>([MaybeNullWhen(false)] out T extension) where T : class
            {
                extension = available ? this as T : null;
                return extension is not null;
            }
        }
    }
}

namespace Ravia.Host.Android
{
    // The device probe exercises the real Activity and MediaPlayer. Desktop only needs factory identity.
    internal interface IAndroidHostHooks
    {
        IVideoPlayerFactory CurrentActivity { get; }
    }

    internal static class AndroidRaviaVideo
    {
        public static IVideoPlayerFactory CreateDefaultFactory(IVideoPlayerFactory factory) => factory;
    }
}
