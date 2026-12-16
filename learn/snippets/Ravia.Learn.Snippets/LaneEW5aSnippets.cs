using Ravia.Bridge;
using Ravia.Diagnostics;
using Ravia.Web;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets illustrating Lane E5a (<c>M12e.1</c>) APIs:
/// CNG Web startup with <see cref="RaviaAppConfiguration.ApplyToHost"/> and loopback
/// <see cref="WebDiagnosticsRelayServer"/> origin pinning.
/// </summary>
public static class LaneEW5aSnippets
{
    #region WebCngBootstrapExample
    /// <summary>
    /// Demonstrates the cross-platform <c>App.Configure</c> + <c>ApplyToHost</c> pipeline executed
    /// by Ravia CNG Web entrypoints for <c>dotnet new ravia --web</c> and <c>ravia add web|webgpu</c>.
    /// </summary>
    public static RaviaWebHost CreateHeadlessWebHostFromBuilder(Action<RaviaAppBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        configure(builder);
        RaviaAppConfiguration config = builder.BuildConfiguration();

        var bridges = new RaviaBridgeServices();
        var externalTextures = new ExternalTextureHost(maxStagingBytes: config.MaxExternalTextureStagingBytes);
        var pluginDisposables = new List<IDisposable>();
        _ = config.ApplyToHost(new SnippetWebHostContext(config.Title), bridges, externalTextures, pluginDisposables);

        var backend = new InMemoryWebDomBackend();
        var host = new RaviaWebHost(backend, bridges, services: config.Services);
        if (config.FocusRingMode.HasValue)
        {
            host.Components.FocusRingMode = config.FocusRingMode.Value;
        }

        if (config.RootFactory is not null)
        {
            host.MountRoot(config.RootFactory(config.Services ?? bridges), "app");
        }

        return host;
    }
    #endregion

    #region WebDiagnosticsRelayOriginPinExample
    /// <summary>
    /// Validates loopback <c>Origin</c> pinning on <see cref="WebDiagnosticsRelayServer"/>
    /// (zero argv secrets, strict scheme + port match across <c>127.0.0.1</c> / <c>localhost</c> / <c>[::1]</c>).
    /// </summary>
    public static async Task<bool> StartPinnedRelayAsync(Uri devServerListeningUri)
    {
        await using WebDiagnosticsRelayServer relay = WebDiagnosticsRelayServer.Start(port: 0);
        relay.PinAllowedBrowserOrigin(devServerListeningUri);
        return WebDiagnosticsRelayServer.IsOriginAllowedForPinnedServer(
            $"http://localhost:{devServerListeningUri.Port}",
            devServerListeningUri);
    }
    #endregion

    private sealed class SnippetWebHostContext(string title) : IBridgeHostContext
    {
        public nint WindowHandle => nint.Zero;
        public nint ViewHandle => nint.Zero;
        public nint ApplicationHandle => nint.Zero;
        public string ApplicationTitle => title;
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 1024f;
            height = 680f;
        }
    }
}
