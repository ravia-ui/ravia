using Ravia.Audio;
using Ravia.Bridge;
using Ravia.WebView;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3a review round 2 regressions: microphone ownership on stop after a failure (A-M2), the unforgeable
/// PostMessage origin self-check (B-M1), re-entrant programmatic navigation (L3) and native-boundary source scans
/// (A-M1, B-M2, L1, L2, L4, L5, L6).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound2Tests
{
    // ---- A-M2: a stop after a failure never releases a microphone another instance now owns ----

    [Fact]
    public async Task MicCapture_StopAfterFailure_DoesNotReleaseAnotherInstancesMicrophone()
    {
        var arbiter = new MicrophoneArbiter();
        var a = new InMemoryAudioService();
        var b = new InMemoryAudioService();
        var c = new InMemoryAudioService();
        a.Microphone.Arbiter = arbiter;
        b.Microphone.Arbiter = arbiter;
        c.Microphone.Arbiter = arbiter;
        var sink = new NullCaptureSink();

        Assert.Equal(AudioCaptureStatus.Started, await a.Microphone.StartStreamAsync(default, sink));
        a.Microphone.SimulateFailure();
        Assert.Equal(AudioCaptureState.Failed, a.Microphone.State);
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);

        Assert.Equal(AudioCaptureStatus.Started, await b.Microphone.StartStreamAsync(default, sink));
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);

        // A's stop (Failed -> Idle) and repeated stops must leave B's ownership untouched.
        await a.Microphone.StopAsync();
        await a.Microphone.StopAsync();
        Assert.Equal(AudioCaptureState.Idle, a.Microphone.State);
        Assert.Equal(MicrophoneClient.AudioCapture, arbiter.Owner);
        Assert.Equal(AudioCaptureStatus.Busy, await c.Microphone.StartStreamAsync(default, sink));
        Assert.True(b.Microphone.PumpSine(440, 0.5f, 256));

        await b.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
        Assert.Equal(AudioCaptureStatus.Started, await c.Microphone.StartStreamAsync(default, sink));
        await c.Microphone.StopAsync();
        Assert.Equal(MicrophoneClient.None, arbiter.Owner);
    }

    // ---- B-M1: the in-page origin self-check never calls a page-replaceable global ----

    [Theory]
    [InlineData("https://a.com:8443")]
    [InlineData("http://localhost:5173")]
    public void PostMessageScript_OriginCheck_UsesOnlyUnforgeableReads(string origin)
    {
        string script = WebViewScript.BuildPostMessageScript("hi", origin);
        int end = script.IndexOf("){return;}", StringComparison.Ordinal);
        Assert.True(end > 0, script);
        string check = script[..end];

        Assert.Contains("window.top!==window||location.origin!==\"" + origin + "\"", check, StringComparison.Ordinal);
        Assert.DoesNotContain("String(", check, StringComparison.Ordinal);
        Assert.DoesNotContain("toString", check, StringComparison.Ordinal);
        Assert.DoesNotContain("==\"", check.Replace("!==\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    // ---- L3: a handler re-entering Navigate cannot launder the outer blocked URL ----

    [Fact]
    public void ProgrammaticNavigation_ReentrantNavigateFromOnNavigating_DoesNotLoadOuterBlockedUrl()
    {
        var sink = new ReentrantSink();
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        sink.Instance = instance;
        sink.ReentrantUrl = new Uri("https://safe.example/");

        instance.Navigate(new Uri("javascript:alert(1)"));

        Assert.Equal(["https://safe.example/"], instance.Navigations);
        Assert.Equal(2, sink.Seen.Count);
        Assert.Equal("javascript:alert(1)", sink.Seen[0]);
        Assert.Equal("https://safe.example/", sink.Seen[1]);
    }

    [Fact]
    public void ProgrammaticNavigation_ReentrantNavigate_KeepsOuterCancelAndCustomSchemeDecisions()
    {
        // Outer request cancelled by the app while an inner allowed request runs: the outer stays cancelled.
        var sink = new ReentrantSink { CancelOuter = true };
        var instance = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        sink.Instance = instance;
        sink.ReentrantUrl = new Uri("https://inner.example/");
        instance.Navigate(new Uri("https://outer.example/"));
        Assert.Equal(["https://inner.example/"], instance.Navigations);

        // An inner custom-scheme opt-in never leaks into the outer custom-scheme request.
        var sink2 = new ReentrantSink { AllowCustomOnInner = true };
        var instance2 = new InMemoryWebViewInstance(new WebViewOptions(), sink2);
        sink2.Instance = instance2;
        sink2.ReentrantUrl = new Uri("myapp://inner");
        instance2.Navigate(new Uri("otherapp://outer"));
        Assert.Equal(["myapp://inner/"], instance2.Navigations);

        // Steady state (no re-entrancy) still reuses one args instance.
        var plain = new LaneDW3aWebViewTests.CapturingSink();
        var instance3 = new InMemoryWebViewInstance(new WebViewOptions(), plain);
        instance3.Navigate(new Uri("https://a.example/"));
        WebViewNavigatingArgs? first = plain.LastArgs;
        instance3.Navigate(new Uri("https://b.example/"));
        Assert.Same(first, plain.LastArgs);
    }

    // ---- A-M1 / B-M2 / L1 / L2 / L4 / L5 / L6: native-boundary source scans ----

    [Fact]
    public void NativeSources_CarryRound2Fixes()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string src = Path.Combine(root, "src");

        string androidCamera = File.ReadAllText(Path.Combine(src, "Ravia.Camera.Android", "AndroidCameraSession.Capture.cs"));
        Assert.Equal(1, Count(androidCamera, "RecordingCompleted?.Invoke("));
        int raise = androidCamera.IndexOf("private void RaiseRecordingCompleted(", StringComparison.Ordinal);
        Assert.True(raise > 0);
        string raiseBody = androidCamera[raise..androidCamera.IndexOf("\n    }\n", raise, StringComparison.Ordinal)];
        Assert.Contains("try", raiseBody, StringComparison.Ordinal);
        Assert.Contains("catch", raiseBody, StringComparison.Ordinal);
        Assert.Contains("RecordingCompleted?.Invoke(done)", raiseBody, StringComparison.Ordinal);

        string appleCapture = File.ReadAllText(Path.Combine(src, "Ravia.Audio.Apple", "AppleAudioCapture.cs"));
        Assert.Contains("Interlocked.Exchange(ref _micHeld, 0) != 0", appleCapture, StringComparison.Ordinal);
        Assert.Equal(1, Count(appleCapture, "MicrophoneArbiter.Shared.Release("));
        Assert.Contains("Interlocked.CompareExchange(ref _permission, tcs, null)", appleCapture, StringComparison.Ordinal);
        Assert.Contains("Interlocked.Exchange(ref self._permission, null)", appleCapture, StringComparison.Ordinal);
        Assert.Contains("Interlocked.Exchange(ref self._freeOnPermission, 0)", appleCapture, StringComparison.Ordinal);

        string androidCapture = File.ReadAllText(Path.Combine(src, "Ravia.Audio.Android", "AndroidAudioCapture.cs"));
        Assert.Contains("ReferenceEquals(_run, run)", androidCapture, StringComparison.Ordinal);
        Assert.Contains("IAudioCaptureSink? sink = run.Sink;", androidCapture, StringComparison.Ordinal);
        Assert.Contains("AudioCaptureOptions options = run.Options;", androidCapture, StringComparison.Ordinal);
        Assert.DoesNotContain("_onFailure", androidCapture, StringComparison.Ordinal);

        string androidWeb = File.ReadAllText(Path.Combine(src, "Ravia.WebView.Android", "AndroidWebViewClients.cs"));
        string androidInstance = File.ReadAllText(Path.Combine(src, "Ravia.WebView.Android", "AndroidWebViewInstance.cs"));
        Assert.Contains("string.Equals(failed, owner.LastMainFrameRequest, StringComparison.Ordinal)", androidWeb, StringComparison.Ordinal);
        Assert.Equal(2, Count(androidWeb, "owner.NoteMainFrameRequest("));
        Assert.Contains("NoteMainFrameRequest(absoluteUrl);", androidInstance, StringComparison.Ordinal);
        Assert.Contains("owner.TrackPopup(popup);", androidWeb, StringComparison.Ordinal);
        Assert.Contains("settings.JavaScriptEnabled = false;", androidWeb, StringComparison.Ordinal);
        Assert.Contains("settings.DomStorageEnabled = false;", androidWeb, StringComparison.Ordinal);
        Assert.Contains("MainHandler.PostDelayed(client.Expire, PopupGraceMs)", androidWeb, StringComparison.Ordinal);
        Assert.Matches(@"_view\.Destroy\(\);\s*for \(int i = _popups\.Count - 1; i >= 0; i--\)\s*\{\s*ReleasePopup\(_popups\[i\]\);", androidInstance);

        string delegates = File.ReadAllText(Path.Combine(src, "Ravia.WebView.Apple", "native", "Sources", "RaviaWebViewApple", "WebViewDelegates.swift"));
        Assert.Contains("approvedNewWindowNavigation = webView.load(navigationAction.request)", delegates, StringComparison.Ordinal);
        Assert.Equal(3, Count(delegates, "clearNewWindowApproval(ifFor: navigation)"));
    }

    private static int Count(string text, string needle)
    {
        int n = 0;
        for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    private sealed class NullCaptureSink : IAudioCaptureSink
    {
        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
        }
    }

    /// <summary>Re-enters <see cref="WebViewInstanceBase.Navigate"/> from the first (outer) OnNavigating only.</summary>
    private sealed class ReentrantSink : IWebViewEventSink
    {
        public InMemoryWebViewInstance? Instance { get; set; }

        public Uri? ReentrantUrl { get; set; }

        public bool CancelOuter { get; set; }

        public bool AllowCustomOnInner { get; set; }

        public List<string> Seen { get; } = [];

        public void OnNavigating(WebViewNavigatingArgs args)
        {
            Seen.Add(args.RawUrl);
            if (Seen.Count == 1)
            {
                Instance!.Navigate(ReentrantUrl!);
                if (CancelOuter)
                {
                    args.Cancel = true;
                }

                return;
            }

            if (AllowCustomOnInner)
            {
                args.AllowCustomScheme();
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
