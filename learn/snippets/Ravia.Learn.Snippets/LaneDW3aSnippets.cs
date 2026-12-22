using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.WebView;
using WebViewComponent = Ravia.WebView.WebView;

namespace Ravia.Learn.Snippets;

#region WebViewCheckout
public sealed class CheckoutWebViewSnippetComponent : RaviaComponent
{
    private static readonly string[] s_bridgeOrigins = ["https://pay.example.com"];

    private readonly WebViewController _web = new();
    private WebViewComponent? _view;
    private string _status = "Waiting for the bank";

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            GapRow = 8f,
        };
        _ = b.OpenCol(in root, selfId.Value, 1u);
        Style textStyle = Style.Default with { FontSize = 14f };
        _ = b.Text(in textStyle, $"{_status}");

        if (!b.TryGetChild(selfId, 2u, 0u, out WebViewComponent? view, out ComponentId viewId))
        {
            view = _view ??= new WebViewComponent
            {
                Source = "https://pay.example.com/3ds/challenge",
                Controller = _web,
                AllowedBridgeOrigins = s_bridgeOrigins,
                AccessibilityLabel = "Card verification",
                OnNavigating = new RaviaCallback<WebViewNavigatingArgs>(this, static (owner, e) =>
                    ((CheckoutWebViewSnippetComponent)owner).OnNavigating(e)),
                OnMessage = new RaviaCallback<WebViewMessage>(this, static (owner, m) =>
                    ((CheckoutWebViewSnippetComponent)owner).OnMessage(m)),
            };
            viewId = b.MountChild(selfId, 2u, 0u, view);
        }

        b.RenderChild(view, viewId, paramsChanged: false);
        b.CloseCol();
    }

    // URL interception is the authoritative completion signal; the bridge is only for progress hints.
    private void OnNavigating(WebViewNavigatingArgs e)
    {
        if (e.Url.Scheme == "myapp" && e.Url.Host == "3ds-complete")
        {
            e.Cancel = true;
            _status = $"Verified: {e.Url.Query}";
            StateHasChanged();
        }
    }

    private void OnMessage(WebViewMessage message)
    {
        _status = $"{message.Origin}: {message.Body}";
        _ = _web.PostMessage("ack");
        StateHasChanged();
    }
}
#endregion

#region WebViewTesting
public static class WebViewTestingSnippet
{
    public static bool ReturnUrlIsIntercepted()
    {
        var service = new InMemoryWebViewService();
        var sink = new ReturnUrlSink();
        IWebViewInstance created = service.Create(
            new WebViewOptions(AllowedBridgeOrigins: ["https://pay.example.com"]),
            sink);
        using var instance = (InMemoryWebViewInstance)created;
        bool allowed = instance.SimulateNavigation("myapp://3ds-complete?status=ok");
        bool delivered = instance.SimulateMessage("https://evil.example", "spoof");
        return !allowed && !delivered && sink.Completed;
    }

    private sealed class ReturnUrlSink : IWebViewEventSink
    {
        public bool Completed { get; private set; }

        public void OnNavigating(WebViewNavigatingArgs args)
        {
            if (args.Url.Scheme == "myapp")
            {
                args.Cancel = true;
                Completed = true;
            }
        }

        public void OnNavigated(in WebViewNavigationResult result)
        {
        }

        public void OnStateChanged()
        {
        }

        public void OnMessage(in WebViewMessage message)
        {
        }
    }
}
#endregion

#region CameraCapture
public sealed class CameraCaptureSnippetComponent : RaviaComponent
{
    private CameraView? _camera;
    private string? _deviceId;
    private string _status = "Ready";

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in root, selfId.Value, 1u);
        Style textStyle = Style.Default with { FontSize = 14f };
        _ = b.Text(in textStyle, $"{_status}");

        if (!b.TryGetChild(selfId, 2u, 0u, out CameraView? camera, out ComponentId cameraId))
        {
            camera = _camera ??= new CameraView
            {
                // Photo + Video: the stream plan drops the barcode analyzer and sizes stills to the record size.
                CaptureModes = CameraCaptureModes.Photo | CameraCaptureModes.Video,
                OnRecordingCompleted = new RaviaCallback<CameraRecordingResult>(this, static (owner, r) =>
                    ((CameraCaptureSnippetComponent)owner).OnRecorded(r)),
            };
            cameraId = b.MountChild(selfId, 2u, 0u, camera);
        }

        // Changing only DeviceId switches lenses on the running session (no teardown).
        camera.DeviceId = _deviceId;
        b.RenderChild(camera, cameraId, paramsChanged: false, forceRender: true);
        b.CloseCol();
    }

    public void UseUltraWide()
    {
        if (Bridge.TryGetService<ICameraService>(out ICameraService? service))
        {
            foreach (CameraDeviceInfo device in service.GetAvailableDevices())
            {
                if (device.Lens == CameraLensKind.UltraWide)
                {
                    _deviceId = device.DeviceId;
                    StateHasChanged();
                    return;
                }
            }
        }
    }

    public async Task TakePhotoAsync()
    {
        if (_camera is null)
        {
            return;
        }

        CameraPhotoResult photo = await _camera.CapturePhotoAsync(new CameraPhotoOptions(Flash: CameraFlashMode.Auto));
        _status = photo.Status == CameraCaptureStatus.Succeeded ? $"Saved {photo.FilePath}" : $"Photo: {photo.Status}";
        StateHasChanged();
    }

    public async Task RecordClipAsync()
    {
        if (_camera is null)
        {
            return;
        }

        CameraCaptureStatus status = await _camera.StartRecordingAsync(
            new CameraRecordingOptions(IncludeAudio: true, MaxDuration: TimeSpan.FromSeconds(30)));
        _status = status == CameraCaptureStatus.MicrophoneBusy
            ? "The microphone is in use by audio capture"
            : $"Recording: {status}";
        StateHasChanged();
    }

    private void OnRecorded(CameraRecordingResult result)
    {
        _status = $"{result.StopReason}: {result.FilePath} ({result.Duration.TotalSeconds:0.0} s)";
        StateHasChanged();
    }
}
#endregion

#region CameraCaptureTesting
public static class CameraCaptureTestingSnippet
{
    public static async Task<bool> RecordingAutoStopsAsync(string outputDirectory)
    {
        var arbiter = new MicrophoneArbiter();
        var service = new InMemoryCameraService { Arbiter = arbiter, OutputDirectory = outputDirectory };
        using var session = (InMemoryCameraSession)service.CreateSession(
            new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video });
        await session.StartAsync();

        CameraRecordingResult? finished = null;
        session.RecordingCompleted += r => finished = r;
        CameraCaptureStatus started = await session.StartRecordingAsync(
            new CameraRecordingOptions(IncludeAudio: true, MaxDuration: TimeSpan.FromSeconds(30)));
        bool micOwnedByCamera = !arbiter.TryAcquire(MicrophoneClient.AudioCapture);
        _ = session.SimulateRecordingElapsed(TimeSpan.FromSeconds(31));

        return started == CameraCaptureStatus.Succeeded &&
            micOwnedByCamera &&
            finished?.StopReason == CameraRecordingStopReason.MaxDurationReached &&
            arbiter.Owner == MicrophoneClient.None;
    }
}
#endregion

#region AudioSfxAndStreaming
public sealed class AudioPlayerSnippetComponent : RaviaComponent
{
    private IAudioService _audio = UnsupportedAudioService.Instance;
    private SoundEffectId _tap;
    private IAudioPlayer? _player;
    private NowPlayingBinder? _nowPlaying;
    private string _status = "Idle";

    public override void Render(scoped ref FrameBuilder b)
    {
        Style textStyle = Style.Default with { FontSize = 14f };
        _ = b.Text(in textStyle, $"{_status}");
    }

    protected override async void OnInitialized()
    {
        _audio = Bridge.TryGetService<IAudioService>(out IAudioService? audio) ? audio : UnsupportedAudioService.Instance;

        // Short UI clips are decoded once; SoundPool rejects clips above ~1 MiB of PCM with TooLarge.
        SoundEffectLoadResult tap = await _audio.SoundEffects.LoadAsync(AudioClipSource.FromFile("/path/to/tap.wav"));
        _tap = tap.Id;
    }

    // Call from a button handler: one native call, 0 B. Returns false when every voice is busy (RejectNew).
    public bool PlayTap() => _audio.SoundEffects.Play(_tap, volume: 0.8f);

    public async Task PlayStreamAsync()
    {
        _player ??= _audio.CreatePlayer(new AudioPlayerOptions(PositionUpdateInterval: TimeSpan.FromMilliseconds(500)));
        _player.StateChanged += state =>
        {
            _status = $"{state} {_player.PositionSeconds:0}/{_player.DurationSeconds:0} s";
            StateHasChanged();
        };

        // Lock screen / Control Center / media keys drive the player through the binder (Apple; no-op on Android).
        _nowPlaying ??= new NowPlayingBinder(_audio.NowPlaying, _player, new NowPlayingInfo("Episode 12", "Ravia Radio"));
        if (await _player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://cdn.example.com/episode-12.mp3"))))
        {
            _player.Play();
        }
    }

    public override void OnUnmount()
    {
        _nowPlaying?.Dispose();
        _player?.Dispose();
    }
}
#endregion

#region AudioMicCapture
public sealed class MicMeterSnippetComponent : RaviaComponent, IAudioCaptureSink
{
    private readonly AudioLevelMeter _meter = new();
    private IAudioService _audio = UnsupportedAudioService.Instance;
    private AudioUiNotifier? _notifier;
    private string _status = "Microphone off";

    public override void Render(scoped ref FrameBuilder b)
    {
        Style textStyle = Style.Default with { FontSize = 14f };
        _ = b.Text(in textStyle, $"{_status} · {_meter.RmsDecibels:0.0} dBFS");
    }

    public async Task StartAsync()
    {
        _audio = Bridge.TryGetService<IAudioService>(out IAudioService? audio) ? audio : UnsupportedAudioService.Instance;

        // At most one UI refresh per 33 ms, however many buffers arrive; the static lambda captures nothing.
        _notifier ??= _audio.CreateUiNotifier(this, static owner => ((MicMeterSnippetComponent)owner).StateHasChanged());
        AudioCaptureStatus status = await _audio.Microphone.StartStreamAsync(
            new AudioCaptureOptions(SampleRate: 16_000, Channels: 1, Format: AudioSampleFormat.Int16), this);
        _status = status switch
        {
            AudioCaptureStatus.Started => "Listening",
            AudioCaptureStatus.Busy => "The microphone is in use (camera recording)",
            AudioCaptureStatus.PermissionDenied => "Microphone permission denied",
            _ => $"Microphone: {status}",
        };
        StateHasChanged();
    }

    public ValueTask StopAsync() => _audio.Microphone.StopAsync();

    // Audio thread: the span is only valid during the call. Meter it (or copy it to your own ring buffer) and signal.
    void IAudioCaptureSink.OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
    {
        _meter.Update(interleavedPcm, info.Format);
        _ = _notifier?.Signal();
    }
}
#endregion

#region AudioTesting
public static class AudioTestingSnippet
{
    public static async Task<bool> SoundEffectsAndFocusAsync(string clipPath)
    {
        var audio = new InMemoryAudioService(maxPolyphony: 2);
        SoundEffectId tap = (await audio.SoundEffects.LoadAsync(AudioClipSource.FromFile(clipPath))).Id;
        bool allThree = audio.SoundEffects.Play(tap) & audio.SoundEffects.Play(tap) & audio.SoundEffects.Play(tap);

        // Simulated time drives voice ends, the 2 s idle engine stop and player position ticks.
        audio.AdvanceTime(TimeSpan.FromSeconds(3));
        bool engineStopped = !audio.SoundEffects.IsEngineRunning;

        using InMemoryAudioPlayer player = audio.CreatePlayer();
        _ = await player.OpenAsync(AudioMediaSource.FromUri(new Uri("https://cdn.example.com/a.mp3")));
        player.Play();
        audio.SimulateFocusChange(AudioFocusCodes.LossTransient); // e.g. a phone call
        bool paused = player.State == AudioPlayerState.Paused;
        audio.SimulateFocusChange(AudioFocusCodes.Gain);

        return !allThree && engineStopped && paused && player.State == AudioPlayerState.Playing;
    }
}
#endregion
