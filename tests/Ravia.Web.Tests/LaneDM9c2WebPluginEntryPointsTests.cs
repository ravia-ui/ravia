using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Ravia.Audio;
using Ravia.Audio.Web;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.Camera.Web;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane D (<c>M9c.2</c>) <c>MF8</c> verification for promoted first-party Web plugins
/// (<see cref="WebCameraPlugin"/> and <see cref="WebAudioPlugin"/>): explicit public 0-arg
/// constructors, <see cref="RaviaWebHost"/> extension lookup via
/// <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/>, DOM adapter &amp; demand-frame
/// wakeup wiring, and graceful bridge-only fallback when <see cref="RaviaWebHost"/> is absent.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneDM9c2WebPluginEntryPointsTests
{
    private sealed class WebHostExtensionContext(RaviaWebHost? webHost) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "LaneDM9c2WebHost";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 800f;
            height = 600f;
        }

        public bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (webHost is TExtension matched)
            {
                extension = matched;
                return true;
            }

            extension = null;
            return false;
        }
    }

    private sealed class CameraProbeRoot : RaviaComponent, IRaviaWebRenderable
    {
        public CameraView? MountedCamera { get; private set; }

        public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Style.Default, b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId id)
        {
            if (!b.TryGetChild(id, 1u, 1u, out CameraView? view, out ComponentId childId))
            {
                view = new CameraView();
                childId = b.MountChild(id, 1u, 1u, view);
            }

            MountedCamera = view;
            view.Active = true;
            view.Facing = CameraFacing.Back;
            b.RenderChild(view, childId, paramsChanged: true);
        }
    }

    [Fact]
    public void MF8_WebPlugins_ExposeExplicitPublicParameterlessConstructors()
    {
        ConstructorInfo? cameraCtor = typeof(WebCameraPlugin).GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null);
        Assert.NotNull(cameraCtor);

        ConstructorInfo? audioCtor = typeof(WebAudioPlugin).GetConstructor(
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null);
        Assert.NotNull(audioCtor);

        IRaviaPlugin cameraPlugin = new WebCameraPlugin();
        IRaviaPlugin audioPlugin = new WebAudioPlugin();
        Assert.IsType<WebCameraPlugin>(cameraPlugin);
        Assert.IsType<WebAudioPlugin>(audioPlugin);

        // Parameterless plugins execute cleanly on non-browser hosts without throwing.
        using var bridge = new RaviaBridgeServices();
        using var extTex = new ExternalTextureHost();
        var hostCtx = new WebHostExtensionContext(webHost: null);
        var disposables = new List<IDisposable>();
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UsePlugin(cameraPlugin)
            .UsePlugin(audioPlugin)
            .BuildConfiguration();
        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);
        Assert.Empty(disposables);
    }

    [Fact]
    public async Task MF8_WebCameraPlugin_WithRaviaWebHostExtension_WiresDomAdapterAndWakeup()
    {
        using var interop = new InMemoryWebCameraInterop();
        var backend = new InMemoryWebDomBackend();
        using var bridge = new RaviaBridgeServices();
        using var webHost = new RaviaWebHost(backend, bridge);

        int wakeupCount = 0;
        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UsePlugin(new WebCameraPlugin(options: null, interop: interop, onAfterEvent: () => wakeupCount++))
            .BuildConfiguration();

        var hostCtx = new WebHostExtensionContext(webHost);
        using var extTex = new ExternalTextureHost();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? camera));
        Assert.IsType<BrowserCameraService>(camera);
        Assert.True(bridge.TryGetService<IWebCameraBlobStore>(out IWebCameraBlobStore? blobStore));
        Assert.NotNull(blobStore);

        // Prove WebCameraPlugin delegated to webHost.UseWebCamera(...) by mounting <CameraView>
        // and confirming the CameraView DOM adapter attaches a live preview session and wakes on events.
        var root = new CameraProbeRoot();
        webHost.MountRoot(root, "#app");
        webHost.RenderFrame();
        Assert.NotNull(root.MountedCamera);
        Assert.Equal(1, interop.ActiveSessionCount);
        Assert.Equal(1, interop.AttachedPreviewCount);

        // Trigger a camera session start + barcode event and verify the demand-frame wakeup fires.
        using ICameraSession session = camera!.CreateSession(new CameraOptions(CameraFacing.Back));
        await session.StartAsync();
        interop.SimulateBarcode(((BrowserCameraSession)session).SessionId, BarcodeFormat.QrCode, "M9C2-WEB-QR");
        Assert.True(wakeupCount >= 1, "WebCameraPlugin must wire the after-event wakeup when RaviaWebHost is present.");
    }

    [Fact]
    public async Task MF8_WebCameraPlugin_WithoutRaviaWebHost_FallsBackToBridgeRegistration()
    {
        using var interop = new InMemoryWebCameraInterop();
        using var bridge = new RaviaBridgeServices();
        using var extTex = new ExternalTextureHost();
        int wakeupCount = 0;

        RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
            .UseWebCamera(options: null, interop: interop, onAfterEvent: () => wakeupCount++)
            .BuildConfiguration();

        var hostCtx = new WebHostExtensionContext(webHost: null);
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

        Assert.True(bridge.TryGetService<ICameraService>(out ICameraService? camera));
        Assert.IsType<BrowserCameraService>(camera);

        using ICameraSession session = camera!.CreateSession(new CameraOptions(CameraFacing.Back));
        await session.StartAsync();
        interop.SimulateBarcode(((BrowserCameraSession)session).SessionId, BarcodeFormat.QrCode, "M9C2-BRIDGE-ONLY");
        Assert.True(wakeupCount >= 1);
    }

    [Fact]
    public async Task MF8_WebAudioPlugin_WithAndWithoutRaviaWebHost_WiresServiceAndWakeup()
    {
        // 1. With RaviaWebHost attached via IBridgeHostContext.TryGetHostExtension<RaviaWebHost>.
        var backend = new InMemoryWebDomBackend();
        using (var interop = new InMemoryWebAudioInterop())
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        using (var webHost = new RaviaWebHost(backend, bridge))
        {
            int wakeupCount = 0;
            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UsePlugin(new WebAudioPlugin(
                    new WebAudioOptions { EnableMediaSession = true },
                    interop,
                    () => wakeupCount++))
                .BuildConfiguration();

            var hostCtx = new WebHostExtensionContext(webHost);
            var disposables = new List<IDisposable>();
            _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

            Assert.True(bridge.TryGetService<IAudioService>(out IAudioService? audio));
            Assert.IsType<BrowserAudioService>(audio);

            using IAudioPlayer player = audio!.CreatePlayer();
            Assert.True(await player.OpenAsync(WebAudioMediaSource.FromUrl("/audio/m9c2.mp3")));
            using var binder = new NowPlayingBinder(audio.NowPlaying, player, new NowPlayingInfo("M9c2 Track"));
            interop.SimulateRemoteCommand(RemoteCommands.Play);
            Assert.Equal(AudioPlayerState.Playing, player.State);
            Assert.True(wakeupCount >= 1, "WebAudioPlugin must wire demand-frame wakeup callback when RaviaWebHost is present.");
        }

        // 2. Graceful bridge-only fallback when RaviaWebHost is absent.
        using (var interop = new InMemoryWebAudioInterop())
        using (var bridge = new RaviaBridgeServices())
        using (var extTex = new ExternalTextureHost())
        {
            int wakeupCount = 0;
            RaviaAppConfiguration cfg = RaviaAppBuilder.Create()
                .UseWebAudio(
                    new WebAudioOptions { EnableMediaSession = true },
                    interop,
                    () => wakeupCount++)
                .BuildConfiguration();

            var hostCtx = new WebHostExtensionContext(webHost: null);
            var disposables = new List<IDisposable>();
            _ = cfg.ApplyToHost(hostCtx, bridge, extTex, disposables);

            Assert.True(bridge.TryGetService<IAudioService>(out IAudioService? audio));
            Assert.IsType<BrowserAudioService>(audio);

            using IAudioPlayer player = audio!.CreatePlayer();
            Assert.True(await player.OpenAsync(WebAudioMediaSource.FromUrl("/audio/fallback.mp3")));
            using var binder = new NowPlayingBinder(audio.NowPlaying, player, new NowPlayingInfo("Fallback Track"));
            interop.SimulateRemoteCommand(RemoteCommands.Play);
            Assert.True(wakeupCount >= 1);
        }
    }
}
