using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host;
using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneDW3cRestorationTests
{
    [Fact]
    public void UseMacOsBridge_PreservesCustomUseRestorationOptionsFromHostSource()
    {
        var customOptions = new RestorationOptions(MaxTotalBytes: 16 * 1024, MaxEntryBytes: 2 * 1024).Normalize();
        using var hostSource = new MacOsRestorationHostSource("ravia-test-budget", customOptions);
        var hostContext = new RestorationStubHostContext(hostSource);

        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseRestoration(customOptions)
            .UseMacOsBridge()
            .BuildConfiguration();

        using var services = new RaviaBridgeServices();
        services.RegisterOrUpdateDefault<IRestorationState>(() => new HostRestorationState(hostSource, customOptions));
        using var extTextures = new ExternalTextureHost(static a => { a(); return true; });
        var pluginDisposables = new List<IDisposable>();
        _ = config.ApplyToHost(hostContext, services, extTextures, pluginDisposables);

        Assert.Equal(16 * 1024, services.Restoration.MaxTotalBytes);
    }

    private sealed class RestorationStubHostContext(IRestorationHostSource source) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "ravia-test-budget";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 320f; height = 240f; }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (source is TExtension typed)
            {
                extension = typed;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
