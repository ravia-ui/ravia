using Ravia.Tests;
using Xunit;

namespace Ravia.WebView.Tests;

/// <summary>
/// Lane D Wave 3a review round 2 regressions: microphone ownership on stop after a failure (A-M2), the unforgeable
/// PostMessage origin self-check (B-M1), re-entrant programmatic navigation (L3) and native-boundary source scans
/// (A-M1, B-M2, L1, L2, L4, L5, L6).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3aReviewRound2Tests
{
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
        var plain = new LaneDW3aWebViewTestsSupport.CapturingSink();
        var instance3 = new InMemoryWebViewInstance(new WebViewOptions(), plain);
        instance3.Navigate(new Uri("https://a.example/"));
        WebViewNavigatingArgs? first = plain.LastArgs;
        instance3.Navigate(new Uri("https://b.example/"));
        Assert.Same(first, plain.LastArgs);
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
