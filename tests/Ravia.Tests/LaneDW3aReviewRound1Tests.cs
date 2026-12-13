using Ravia.Audio;
using Ravia.Bridge;
using Ravia.Camera;
using Ravia.WebView;
using Ravia.WebView.Apple;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3a review round 1 regressions: capture start recovery (H1), exclusive microphone arbitration (L1/M1),
/// interruption resume ordering (M8), WebView origin content comparison (M9), programmatic navigation policy (M10),
/// origin-pinned PostMessage (M11), lazy WebView registration (M12), moving-placement 0 B (M14) and native-boundary
/// source scans (M2, M3, M5, L7, L8).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound1Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ravia-lanedw3a-r1-" + Guid.NewGuid().ToString("N"));

    public LaneDW3aReviewRound1Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- H1: a cancelled / throwing permission wait never wedges capture in Starting ----

    [Fact]
    public async Task MicCapture_CancelledPermissionPrompt_ReturnsToIdle_AndNextStartSucceeds()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        audio.Microphone.Permissions = null; // native fallback path
        var states = new List<AudioCaptureState>();
        audio.Microphone.StateChanged += states.Add;
        var sink = new NullCaptureSink();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await audio.Microphone.StartStreamAsync(default, sink, cts.Token));
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
        Assert.Equal([AudioCaptureState.Starting, AudioCaptureState.Idle], states);
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);

        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(AudioCaptureState.Streaming, audio.Microphone.State);
        await audio.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);
    }

    [Fact]
    public async Task MicCapture_ThrowingPermissionService_ReturnsToIdle_AndNextStartSucceeds()
    {
        var audio = new InMemoryAudioService();
        audio.Microphone.Arbiter = new MicrophoneArbiter();
        audio.Microphone.Permissions = new ThrowingPermissions();
        var sink = new NullCaptureSink();

        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () => await audio.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(AudioCaptureState.Idle, audio.Microphone.State);
        Assert.Equal(MicrophoneClient.None, audio.Microphone.Arbiter.Owner);

        audio.Microphone.Permissions = null;
        Assert.Equal(AudioCaptureStatus.Started, await audio.Microphone.StartStreamAsync(default, sink));
        await audio.Microphone.StopAsync();
    }

    // ---- L1 / M1: exclusive arbitration — one owner's release never frees a microphone another instance uses ----

    [Fact]
    public async Task MicrophoneArbiter_SecondCameraSessionWithAudio_IsMicrophoneBusy_AndFirstReleaseIsClean()
    {
        var arbiter = new MicrophoneArbiter();
        Assert.True(arbiter.TryAcquire(MicrophoneClient.CameraRecording));
        Assert.False(arbiter.TryAcquire(MicrophoneClient.CameraRecording)); // not re-entrant
        Assert.False(arbiter.Release(MicrophoneClient.AudioCapture));
        Assert.True(arbiter.Release(MicrophoneClient.CameraRecording));
        Assert.False(arbiter.Release(MicrophoneClient.CameraRecording)); // double release is a no-op

        var service = new InMemoryCameraService { Arbiter = arbiter, OutputDirectory = _dir };
        var video = new CameraOptions(CameraFacing.Back) with { CaptureModes = CameraCaptureModes.Video };
        using var first = (InMemoryCameraSession)service.CreateSession(video);
        using var second = (InMemoryCameraSession)service.CreateSession(video);
        await first.StartAsync();
        await second.StartAsync();

        Assert.Equal(CameraCaptureStatus.Succeeded, await first.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.Equal(CameraCaptureStatus.MicrophoneBusy, await second.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        Assert.False(second.IsRecording);
        Assert.Equal(MicrophoneClient.CameraRecording, arbiter.Owner);

        _ = await first.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        Assert.Equal(CameraCaptureStatus.Succeeded, await second.StartRecordingAsync(new CameraRecordingOptions(IncludeAudio: true)));
        _ = await second.StopRecordingAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
    }

    // ---- M8: OS pause reported before the interruption-began notification still arms the resume ----

    [Fact]
    public void FocusPolicy_OsPauseBeforeInterruptionBegan_StillResumes()
    {
        var policy = new AudioFocusPolicy();
        policy.ObserveState(AudioPlayerState.Playing);
        policy.ObserveState(AudioPlayerState.Paused); // AVPlayer paused by the OS; KVO arrived first
        Assert.True(policy.PlaybackIntended);

        Assert.Equal(AudioFocusAction.Pause, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began), isPlaying: false));
        Assert.True(policy.ResumeArmed);
        Assert.Equal(
            AudioFocusAction.Resume,
            policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: true), isPlaying: false));
        Assert.False(policy.PlaybackIntended); // re-armed only when the resumed player reports Playing again

        // Buffering counts as intended playback too.
        policy.ObserveState(AudioPlayerState.Buffering);
        Assert.Equal(AudioFocusAction.Pause, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began), isPlaying: false));
        _ = policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Ended, ShouldResume: false), isPlaying: false);
    }

    [Fact]
    public void FocusPolicy_UserPauseRouteLossAndTerminalStates_ClearPlaybackIntent()
    {
        var policy = new AudioFocusPolicy();
        var began = new AudioInterruption(AudioInterruptionKind.Began);

        policy.ObserveState(AudioPlayerState.Playing);
        policy.Reset(); // explicit user Pause()/Stop()
        policy.ObserveState(AudioPlayerState.Paused);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(in began, isPlaying: false));
        Assert.False(policy.ResumeArmed);

        policy.ObserveState(AudioPlayerState.Playing);
        policy.ObserveState(AudioPlayerState.Paused);
        _ = policy.OnRouteChange(new AudioRouteChange(AudioRouteChangeReason.OldDeviceUnavailable, AudioOutputPort.BuiltInSpeaker), isPlaying: false);
        Assert.False(policy.PlaybackIntended);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(in began, isPlaying: false));

        foreach (AudioPlayerState terminal in new[] { AudioPlayerState.Ended, AudioPlayerState.Failed, AudioPlayerState.Ready, AudioPlayerState.Idle })
        {
            policy.ObserveState(AudioPlayerState.Playing);
            policy.ObserveState(terminal);
            Assert.False(policy.PlaybackIntended);
        }

        // Suspended-app interruption: never acts even with intent.
        policy.ObserveState(AudioPlayerState.Playing);
        Assert.Equal(AudioFocusAction.None, policy.OnInterruption(new AudioInterruption(AudioInterruptionKind.Began, WasSuspended: true), isPlaying: false));
    }

    // ---- M9: AllowedBridgeOrigins compared by content ----

    [Fact]
    public void WebView_NewOriginListEachRender_SameContent_DoesNotRecreate_AndIsZeroGc()
    {
        using var fx = new WebViewFixture();
        string[] a = ["https://pay.example.com", "https://bank.example"];
        string[] b = ["https://pay.example.com", "https://bank.example"];
        fx.Web.Source = "https://pay.example.com/";
        fx.Web.AllowedBridgeOrigins = a;
        for (int i = 0; i < 8; i++)
        {
            fx.Web.AllowedBridgeOrigins = (i & 1) == 0 ? b : a;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Web.AllowedBridgeOrigins = (i & 1) == 0 ? b : a;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);

        // Same effective set spelled differently (order, case, explicit default port): still no recreate.
        fx.Web.AllowedBridgeOrigins = ["HTTPS://BANK.EXAMPLE:443", "https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Single(fx.Service.Instances);

        // A different set recreates exactly once.
        fx.Web.AllowedBridgeOrigins = ["https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, fx.Service.Instances.Count);
        fx.Web.AllowedBridgeOrigins = ["https://pay.example.com"];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(2, fx.Service.Instances.Count);

        // null ↔ empty is the same (no bridge either way).
        fx.Web.AllowedBridgeOrigins = null;
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        int count = fx.Service.Instances.Count;
        fx.Web.AllowedBridgeOrigins = [];
        fx.Host.Touch();
        _ = fx.Loop.StepIfDirty();
        Assert.Equal(count, fx.Service.Instances.Count);
    }

    // ---- M10: programmatic navigation goes through OnNavigating + the policy ----

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///android_asset/index.html")]
    [InlineData("file:///etc/passwd")]
    [InlineData("intent://scan/#Intent;scheme=zxing;end")]
    [InlineData("myapp://3ds-complete")]
    [InlineData("data:text/html,<p>x</p>")]
    public void ProgrammaticNavigation_BlockedSchemes_NeverReachThePlatform(string url)
    {
        var sink = new LaneDW3aWebViewTests.CapturingSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        var controller = new WebViewController();
        controller.Attach(instance);

        controller.Navigate(url);
        instance.Navigate(new Uri(url));
        Assert.Empty(instance.Navigations);
        Assert.NotNull(sink.LastArgs); // the app saw it first
        Assert.Equal(WebViewNavigationType.Other, sink.LastArgs!.Type);
        Assert.True(sink.LastArgs.IsMainFrame);
    }

    [Fact]
    public void ProgrammaticNavigation_AppCancelAndCustomSchemeOptIn_AreHonored_ViaSourceAndController()
    {
        using var fx = new WebViewFixture();
        var sink = new LaneDW3aWebViewTests.CapturingSink { CancelScheme = "https" };
        fx.Web.OnNavigating = new RaviaCallback<WebViewNavigatingArgs>(sink, static (s, e) => ((LaneDW3aWebViewTests.CapturingSink)s).OnNavigating(e));
        fx.Web.Source = "javascript:alert(document.cookie)";
        _ = fx.Loop.StepIfDirty();
        InMemoryWebViewInstance instance = Assert.Single(fx.Service.Instances);
        Assert.Empty(instance.Navigations);

        fx.Controller.Navigate("https://cancelled.example/");
        Assert.Empty(instance.Navigations); // the app cancelled it

        sink.CancelScheme = null;
        fx.Controller.Navigate("myapp://callback");
        Assert.Empty(instance.Navigations); // custom scheme without opt-in

        sink.AllowCustom = true;
        fx.Controller.Navigate("myapp://callback");
        Assert.Equal(["myapp://callback/"], instance.Navigations);

        fx.Controller.Navigate("https://allowed.example/");
        Assert.Equal("https://allowed.example/", instance.Navigations[^1]);

        fx.Controller.Navigate(new Uri("relative/path", UriKind.Relative));
        Assert.Equal(2, instance.Navigations.Count);
    }

    // ---- M11: PostMessage script self-checks the origin ----

    [Fact]
    public void PostMessage_EmitsOriginPinnedTopFrameScript_WithEscapedLiterals()
    {
        var sink = new LaneDW3aWebViewTests.NullSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(AllowedBridgeOrigins: ["https://a.com:8443"]), sink);
        instance.SimulateMainFrameOrigin("https://A.com:8443/checkout?x=1");
        Assert.True(instance.PostMessage("</script>\"'\u2028"));

        string script = Assert.Single(instance.PostedScripts);
        Assert.StartsWith("(function(){'use strict';if(window.top!==window||location.origin!==\"https://a.com:8443\"){return;}", script, StringComparison.Ordinal);
        Assert.Contains("window.dispatchEvent(new MessageEvent(\"ravia-message\",{data:", script, StringComparison.Ordinal);
        Assert.DoesNotContain("</script>", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\u2028", script, StringComparison.Ordinal);
        Assert.EndsWith("})();", script, StringComparison.Ordinal);
        Assert.Equal(script, WebViewScript.BuildPostMessageScript("</script>\"'\u2028", "https://a.com:8443"));

        // The origin literal itself is escaped (defense in depth; normalized origins never contain quotes).
        Assert.Contains("!==\"x\\u0027y\"", WebViewScript.BuildPostMessageScript("m", "x'y"), StringComparison.Ordinal);
        _ = Assert.Throws<ArgumentNullException>(() => WebViewScript.BuildPostMessageScript("m", null!));

        instance.SimulateMainFrameOrigin("https://evil.example/");
        Assert.False(instance.PostMessage("nope"));
        Assert.Single(instance.PostedScripts);
    }

    // ---- M12: WebView registration is lazy ----

    [Fact]
    public void RegisterAppleWebView_AndPlugin_AreLazy_UntilFirstResolve()
    {
        int before = AppleWebViewService.ConstructedCount;
        var bridge = new RaviaBridgeServices();
        Assert.Same(bridge, bridge.RegisterAppleWebView());
        Assert.Equal(before, AppleWebViewService.ConstructedCount);

        var builder = RaviaAppBuilder.Create();
        Assert.Same(builder, builder.UseAppleWebView());
        Assert.Equal(before, AppleWebViewService.ConstructedCount);

        IWebViewService resolved = bridge.GetWebView();
        _ = Assert.IsType<AppleWebViewService>(resolved);
        Assert.Equal(before + 1, AppleWebViewService.ConstructedCount);
        Assert.Same(resolved, bridge.GetWebView());
        Assert.Equal(before + 1, AppleWebViewService.ConstructedCount);
    }

    // ---- M14: moving placement stays 0 B and keeps updating the native frame ----

    [Fact]
    public void ZeroGc_WebViewMovingPlacement_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        fx.Host.SpacerHeight = 0f;
        for (int i = 0; i < 8; i++)
        {
            fx.Host.SpacerHeight = i * 3f;
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        int updatesBefore = fx.Backend.UpdateCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Host.SpacerHeight = 10f + (i % 40);
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);
        Assert.True(fx.Backend.UpdateCount - updatesBefore >= 100, $"updates: {fx.Backend.UpdateCount - updatesBefore}");
    }

    // ---- M2 / M3 / M5 / L7 / L8: native-boundary source scans ----

    [Fact]
    public void EveryUnmanagedCallersOnlyCallback_InAppleMediaAdapters_GuardsWithTryCatch()
    {
        string src = Path.Combine(LaneDW3aTestSupport.LocateRepoRoot(), "src");
        int scanned = 0;
        foreach (string project in new[] { "Ravia.Audio.Apple", "Ravia.WebView.Apple", "Ravia.Camera.Apple" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(src, project), "*.cs", SearchOption.TopDirectoryOnly))
            {
                string text = File.ReadAllText(file);
                int at = 0;
                while ((at = text.IndexOf("[UnmanagedCallersOnly(", at, StringComparison.Ordinal)) >= 0)
                {
                    int open = text.IndexOf('{', at);
                    string body = MethodBody(text, open);
                    string name = Path.GetFileName(file) + "@" + text[at..Math.Min(text.Length, at + 160)].Split('\n')[1].Trim();
                    Assert.True(body.Contains("try", StringComparison.Ordinal) && body.Contains("catch", StringComparison.Ordinal), name);
                    scanned++;
                    at = open;
                }
            }
        }

        Assert.True(scanned >= 13, $"scanned {scanned}");
    }

    [Fact]
    public void NativeSources_CarryRound1Fixes()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string kotlin = Path.Combine(root, "src", "Ravia.Camera.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "camera");
        string capture = File.ReadAllText(Path.Combine(kotlin, "RaviaCameraCapture.kt"));
        string facade = File.ReadAllText(Path.Combine(kotlin, "RaviaCameraFacade.kt"));
        Assert.Contains("override fun onCaptureSequenceAborted", capture, StringComparison.Ordinal);
        Assert.Contains("internal fun abortPhoto(", capture, StringComparison.Ordinal);
        Assert.Contains("if (!state.photoInFlight) return", capture, StringComparison.Ordinal);
        Assert.Contains("RaviaCameraCapture.abortPhoto(state, \"Lens switched", facade, StringComparison.Ordinal);
        Assert.Contains("RaviaCameraCapture.abortPhoto(state, \"Session closed", facade, StringComparison.Ordinal);

        string swiftCamera = Path.Combine(root, "src", "Ravia.Camera.Apple", "native", "Sources", "RaviaCameraApple");
        string recorder = File.ReadAllText(Path.Combine(swiftCamera, "CameraRecorder.swift"));
        string bridge = File.ReadAllText(Path.Combine(swiftCamera, "CameraBridge.swift"));
        string photo = File.ReadAllText(Path.Combine(swiftCamera, "CameraPhotoCapture.swift"));
        Assert.DoesNotContain("rec.finish(reason: reason) { [weak self]", recorder, StringComparison.Ordinal);
        Assert.Matches(@"finishRecordingLocked\(reason: 4\)\s*(//[^\n]*\n\s*)*detachAudioLocked\(\)", bridge);
        Assert.Contains("appendingPathExtension(\"jpg\")", photo, StringComparison.Ordinal);

        string swiftWeb = Path.Combine(root, "src", "Ravia.WebView.Apple", "native", "Sources", "RaviaWebViewApple");
        string host = File.ReadAllText(Path.Combine(swiftWeb, "WebViewHost.swift"));
        string delegates = File.ReadAllText(Path.Combine(swiftWeb, "WebViewDelegates.swift"));
        Assert.Contains("javaScriptCanOpenWindowsAutomatically = false", host, StringComparison.Ordinal);
        Assert.Contains("decisionHandler(.deny)", delegates, StringComparison.Ordinal);
        Assert.Contains("approvedNewWindowURL = navigationAction.request.url", delegates, StringComparison.Ordinal);

        string androidCamera = File.ReadAllText(Path.Combine(root, "src", "Ravia.Camera.Android", "AndroidCameraSession.Capture.cs"));
        Assert.Contains("Interlocked.CompareExchange(ref _startingRecording, 1, 0)", androidCamera, StringComparison.Ordinal);
        Assert.Contains("Path.ChangeExtension(path, \".jpg\")", androidCamera, StringComparison.Ordinal);

        string androidWeb = File.ReadAllText(Path.Combine(root, "src", "Ravia.WebView.Android", "AndroidWebViewClients.cs"));
        Assert.Contains("WebMessageCompat.TypeString", androidWeb, StringComparison.Ordinal);
        Assert.Contains("WebViewTransport", androidWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("GetHitTestResult", androidWeb, StringComparison.Ordinal);

        string androidCsproj = File.ReadAllText(Path.Combine(root, "src", "Ravia.WebView.Android", "Ravia.WebView.Android.csproj"));
        Assert.Contains("'$(RaviaPackWebViewNative)' == 'true'", androidCsproj, StringComparison.Ordinal);
    }

    private static string MethodBody(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}' && --depth == 0)
            {
                return text[open..(i + 1)];
            }
        }

        return text[open..];
    }

    private sealed class NullCaptureSink : IAudioCaptureSink
    {
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
        }
    }

    private sealed class ThrowingPermissions : IPermissions
    {
        public bool IsSupported => true;

        public ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("permission service failure");

        public ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("permission service failure");

        public bool ShouldShowRationale(AppPermission permission) => false;
    }
}
