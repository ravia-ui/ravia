using Ravia.WebView;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW3aWebViewTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW3aWebViewTestsSupport
{
    internal sealed class NullSink : IWebViewEventSink
    {
        public void OnNavigating(WebViewNavigatingArgs args)
        {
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

    internal sealed class CapturingSink : IWebViewEventSink
    {
        public string? CancelScheme { get; set; }
        public bool AllowCustom { get; set; }
        public Uri? LastUrl { get; private set; }
        public WebViewNavigatingArgs? LastArgs { get; private set; }
        public int Messages { get; private set; }
        public WebViewMessage LastMessage { get; private set; }
        public int StateChanges { get; private set; }
        public int Navigated { get; private set; }
        public WebViewNavigationResult LastResult { get; private set; }

        public void OnNavigating(WebViewNavigatingArgs args)
        {
            LastArgs = args;
            LastUrl = args.Url;
            if (CancelScheme is not null && args.Url.Scheme == CancelScheme)
            {
                args.Cancel = true;
            }

            if (AllowCustom)
            {
                args.AllowCustomScheme();
            }
        }

        public void OnNavigated(in WebViewNavigationResult result)
        {
            Navigated++;
            LastResult = result;
        }

        public void OnStateChanged() => StateChanges++;

        public void OnMessage(in WebViewMessage message)
        {
            Messages++;
            LastMessage = message;
        }
    }
}
