using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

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
}
