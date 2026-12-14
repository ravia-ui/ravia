using Ravia.WebView;

namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Mobile Media Lab (Lane D Wave 3a). The <c>&lt;WebView&gt;</c> section is a 3-D Secure style checkout page with
/// <c>myapp://</c> return-URL interception, the origin-gated string bridge and a <c>pb-keyboard</c> form; the camera
/// section (<see cref="MediaLabCamera"/>) covers lens switching, photos and recordings; the audio section
/// (<see cref="MediaLabAudio"/>) covers UI sound effects, streaming playback and the microphone meter.
/// </summary>
public partial class MediaLabPage
{
    private static readonly string[] s_bridgeOrigins = ["https://ravia.local"];

    private readonly WebViewController _web = new();
    private string? _html = CheckoutHtml;
    private string? _source;
    private string _lastEvent = "ready";
    private int _pings;
    private int _tab;

    // The status line is an inline @($"...") in MediaLabPage.ravia, formatted straight into the frame arena (0 B per
    // frame); these return existing strings only.
    private string LoadingWord => _web.IsLoading ? "loading" : "idle";

    private string TitleText => _web.Title ?? "-";

    private void ShowWeb()
    {
        _tab = 0;
        StateHasChanged();
    }

    private void ShowCamera()
    {
        _tab = 1;
        StateHasChanged();
    }

    private void ShowAudio()
    {
        _tab = 2;
        StateHasChanged();
    }

    private void ShowStore()
    {
        _tab = 3;
        StateHasChanged();
    }

    private void ShowLifecycle()
    {
        _tab = 4;
        StateHasChanged();
    }

    private void ShowNativeView()
    {
        _tab = 5;
        StateHasChanged();
    }

    private void ShowSqlite()
    {
        _tab = 6;
        StateHasChanged();
    }

    private void GoBack() => _web.GoBack();

    private void Reload() => _web.Reload();

    private void LoadLab()
    {
        // <WebView> reloads on its own when Html changes; an explicit reload is only needed when it is unchanged.
        bool unchanged = ReferenceEquals(_html, CheckoutHtml);
        _source = null;
        _html = CheckoutHtml;
        if (unchanged)
        {
            _web.LoadHtml(CheckoutHtml, new Uri("https://ravia.local/"));
        }

        StateHasChanged();
    }

    private void LoadExample()
    {
        _html = null;
        _source = "https://example.com/";
        StateHasChanged();
    }

    private void PingPage()
    {
        _pings++;
        _lastEvent = _web.PostMessage($"ping #{_pings}") ? $"sent ping #{_pings}" : "ping refused (origin)";
        StateHasChanged();
    }

    // Authoritative completion signal: URL interception (never the JS bridge).
    private void HandleNavigating(WebViewNavigatingArgs e)
    {
        if (e.Url.Scheme == "myapp" && e.Url.Host == "3ds-complete")
        {
            e.Cancel = true;
            _lastEvent = $"3DS complete {e.Url.Query}";
            StateHasChanged();
        }
    }

    private void HandleNavigated(WebViewNavigationResult result)
    {
        _lastEvent = result.Succeeded ? "loaded" : $"failed: {result.Error}";
        StateHasChanged();
    }

    private void HandleMessage(WebViewMessage message)
    {
        _lastEvent = $"bridge: {message.Body}";
        StateHasChanged();
    }

    private void HandleStateChanged(WebViewController controller) => StateHasChanged();

    private const string CheckoutHtml = """
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Checkout lab</title>
        <style>body{font:16px -apple-system,Roboto,sans-serif;margin:12px;background:#fff7d6}input{font:inherit;width:90%;margin:6px 0;padding:8px}button{font:inherit;padding:8px}</style>
        </head><body>
        <h3>Card verification (simulated 3-D Secure)</h3>
        <p>Bridge: <b id="b">?</b></p>
        <input placeholder="One-time code (keyboard avoidance)" inputmode="numeric">
        <p><button onclick="window.ravia &amp;&amp; window.ravia.postMessage('challenge-shown')">Notify app</button></p>
        <p><a href="myapp://3ds-complete?status=ok">Complete verification</a></p>
        <p id="log"></p>
        <script>
          document.getElementById('b').textContent = window.ravia ? 'yes' : 'no';
          window.addEventListener('ravia-message', function (e) { document.getElementById('log').textContent = 'from app: ' + e.data; });
        </script>
        </body></html>
        """;
}
