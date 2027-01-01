using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Lane D Wave 3a review round 2 regressions: microphone ownership on stop after a failure (A-M2), the unforgeable
/// PostMessage origin self-check (B-M1), re-entrant programmatic navigation (L3) and native-boundary source scans
/// (A-M1, B-M2, L1, L2, L4, L5, L6).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound2Tests
{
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
        Assert.Contains("NoteMainFrameRequest(targetUrl);", androidInstance, StringComparison.Ordinal);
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
}
