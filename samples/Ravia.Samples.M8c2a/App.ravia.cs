using Ravia.Bridge;
using Ravia.WebView;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// M8c2a Media Lab: the WebLab tab exercises the <c>&lt;WebView&gt;</c> overlay, bridge, interception and occlusion;
/// the CameraLab tab exercises lens enumeration/switching, photo capture and recording; the AudioLab tab exercises UI sound
/// effects, streaming playback with Now Playing and the microphone level meter.
/// </summary>
public partial class App
{
    private const string LocalBundleUrl = "ravia-asset://weblab/index.html";

    private static readonly IReadOnlyList<IWebViewAssetBundle> s_bundles =
    [
        EmbeddedWebViewAssetBundle.FromAssembly(
            typeof(App).Assembly,
            packageId: "weblab",
            rootPrefix: "assets/weblab"),
    ];

    private static readonly string[] s_bridgeOrigins = ["ravia-asset://weblab", "https://ravia.local"];

    private readonly WebViewController _web = new();
    private readonly Action<WindowMaterial> _handleWindowMaterialChanged;
    private string? _html;
    private string? _source;
    private int _tab;
    private WindowMaterial _windowMaterial;
    private bool _modalOpen;
    private bool _compact;
    private bool _hidden;
    private bool _ephemeral;
    private int _modalClicks;
    private int _raviaClicks;
    private int _selectedPoint;
    private string _raviaNote = string.Empty;
    private string _lastMessage = "-";
    private string _lastIntercept = "-";
    private string _lastEval = "-";
    private string _lastNavigation = "-";

    /// <summary>
    /// Creates the lab, optionally starting at <paramref name="startUrl"/> instead of the embedded <c>weblab</c> bundle
    /// and on tab <paramref name="startTab"/> (0 WebLab, 1 CameraLab, 2 AudioLab, 3 BillingLab, 4 PushLab, 5 LifecycleLab, 6 NativeViewLab, 7 SqliteLab, 8 MaterialLab).
    /// </summary>
    public App(string? startUrl = null, int startTab = 0, WindowMaterial initialMaterial = WindowMaterial.None)
    {
        _handleWindowMaterialChanged = HandleWindowMaterialChanged;
        _tab = startTab is >= 0 and <= 8 ? startTab : 0;
        _windowMaterial = initialMaterial;
        _source = startUrl ?? LocalBundleUrl;
    }

    // The status line is an inline @($"...") in App.ravia, formatted straight into the frame arena (0 B per frame);
    // these return existing strings only (Uri caches AbsoluteUri).
    private string LoadingWord => _web.IsLoading ? "loading" : "idle";

    private string TitleText => _web.Title ?? "(no title)";

    private string UrlText => _web.Url?.AbsoluteUri ?? "-";

    private void ShowWebLab()
    {
        _tab = 0;
        StateHasChanged();
    }

    private void ShowCameraLab()
    {
        _tab = 1;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowAudioLab()
    {
        _tab = 2;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowBillingLab()
    {
        _tab = 3;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowPushLab()
    {
        _tab = 4;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowLifecycleLab()
    {
        _tab = 5;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowNativeViewLab()
    {
        _tab = 6;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowSqliteLab()
    {
        _tab = 7;
        _modalOpen = false;
        StateHasChanged();
    }

    private void ShowMaterialLab()
    {
        _tab = 8;
        _modalOpen = false;
        StateHasChanged();
    }

    private void HandleWindowMaterialChanged(WindowMaterial material)
    {
        if (_windowMaterial != material)
        {
            _windowMaterial = material;
            StateHasChanged();
        }
    }

    private void ToggleModal()
    {
        _modalOpen = !_modalOpen;
        StateHasChanged();
    }

    private void ModalAction()
    {
        _modalClicks++;
        StateHasChanged();
    }

    private void CountRavia()
    {
        _raviaClicks++;
        StateHasChanged();
    }

    private void GoBack() => _web.GoBack();

    private void GoForward() => _web.GoForward();

    private void Reload() => _web.Reload();

    private void LoadLocalBundle()
    {
        bool unchanged = string.Equals(_source, LocalBundleUrl, StringComparison.Ordinal) && _html is null;
        _html = null;
        _source = LocalBundleUrl;
        if (unchanged)
        {
            _web.Navigate(LocalBundleUrl);
        }

        StateHasChanged();
    }

    private void LoadLab()
    {
        // <WebView> reloads on its own when Html changes; an explicit reload is only needed when it is unchanged.
        bool unchanged = ReferenceEquals(_html, LabHtml);
        _source = null;
        _html = LabHtml;
        if (unchanged)
        {
            _web.LoadHtml(LabHtml, new Uri("https://ravia.local/"));
        }

        StateHasChanged();
    }

    private void LoadExample()
    {
        _html = null;
        _source = "https://example.com/";
        StateHasChanged();
    }

    private void SendTypedCommand()
    {
        _selectedPoint = (_selectedPoint + 1) % 7;
        bool sent = _web.PostJson(
            new ChartCommand("highlight", _selectedPoint),
            WebLabJsonContext.Default.ChartCommand);
        _lastMessage = sent
            ? $"sent ChartCommand(highlight, {_selectedPoint})"
            : "RPC refused (origin not allowlisted)";
        StateHasChanged();
    }

    private void ToggleEphemeral()
    {
        _ephemeral = !_ephemeral;
        _lastMessage = _ephemeral ? "switched to ephemeral store" : "switched to default store";
        StateHasChanged();
    }

    private void ClearSiteData() => RunAsync(async () =>
    {
        await _web.ClearSiteDataAsync(WebViewSiteDataKinds.Cache | WebViewSiteDataKinds.Cookies);
        _lastMessage = "cleared cache + cookies";
        StateHasChanged();
    });

    private void ReadTitle() => RunAsync(async () =>
    {
        WebViewScriptResult result = await _web.EvaluateJavaScriptAsync("document.title");
        _lastEval = result.Succeeded ? result.Json ?? "null" : $"error: {result.Error}";
        StateHasChanged();
    });

    private void ToggleSize()
    {
        _compact = !_compact;
        StateHasChanged();
    }

    private void ToggleHidden()
    {
        _hidden = !_hidden;
        StateHasChanged();
    }

    private void HandleNavigating(WebViewNavigatingArgs e)
    {
        _lastNavigation = $"{e.Type} {e.RawUrl}";
        if (e.Url.Scheme == "myapp")
        {
            e.Cancel = true;
            _lastIntercept = $"{e.Url.Host}{e.Url.Query}";
            StateHasChanged();
        }
    }

    private void HandleNavigated(WebViewNavigationResult result)
    {
        _lastNavigation = result.Succeeded ? $"loaded {result.Url}" : $"failed {result.ErrorCode}: {result.Error}";
        StateHasChanged();
    }

    private void HandleMessage(WebViewMessage message)
    {
        if (message.TryDeserialize(WebLabJsonContext.Default.ChartSelectionEvent, out ChartSelectionEvent? evt))
        {
            _selectedPoint = evt.Index;
            _lastMessage = $"{message.Origin}: selected #{evt.Index} = {evt.Value} ({evt.Source})";
        }
        else
        {
            _lastMessage = $"{message.Origin}: {message.Body}";
        }

        StateHasChanged();
    }

    private void HandleStateChanged(WebViewController controller) => StateHasChanged();

    private const string LabHtml = """
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>WebLab page</title>
        <style>
          body { font: 14px -apple-system, sans-serif; margin: 0; background: #fff7d6; color: #222; }
          header { background: #ff3b30; color: white; padding: 12px 16px; font-weight: 700; }
          main { padding: 12px 16px; }
          button, input, textarea { font: inherit; margin: 4px 0; }
          textarea { width: 90%; height: 60px; }
          #log { background: #222; color: #9f9; padding: 6px; min-height: 2em; white-space: pre-wrap; }
          p { line-height: 1.5; }
        </style></head>
        <body>
        <header id="banner">WEB CONTENT (WKWebView overlay)</header>
        <main>
          <div>Bridge available: <b id="bridge">?</b> · clicks: <b id="clicks">0</b></div>
          <button id="post" onclick="post()">Post message to Ravia</button>
          <button onclick="document.getElementById('clicks').textContent = ++window.c">Count web click</button>
          <div><a href="myapp://3ds-complete?status=ok&amp;txn=42">Finish 3-D Secure (myapp://3ds-complete)</a></div>
          <div><a href="https://example.com/" target="_blank">Open example.com in a new window (target=_blank)</a></div>
          <div><a href="file:///etc/hosts">Blocked file: link</a></div>
          <div><input id="field" placeholder="Type here (IME, Cmd+C/V/X/A/Z)" size="40"></div>
          <textarea id="area">Select this text and copy it with Cmd+C.</textarea>
          <div id="log">ravia-message log</div>
          <p id="p1">Scroll content 1 — Lorem ipsum dolor sit amet, consectetur adipiscing elit.</p>
          <p>Scroll content 2 — Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.</p>
          <p>Scroll content 3 — Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris.</p>
          <p>Scroll content 4 — Duis aute irure dolor in reprehenderit in voluptate velit esse.</p>
          <p>Scroll content 5 — Excepteur sint occaecat cupidatat non proident.</p>
          <p>Scroll content 6 — Sunt in culpa qui officia deserunt mollit anim id est laborum.</p>
          <p>Scroll content 7 — Curabitur pretium tincidunt lacus, nulla gravida orci.</p>
          <p>Scroll content 8 — Nulla facilisi, sed at justo id elit accumsan pharetra.</p>
          <p>Scroll content 9 — Integer vitae libero ac risus egestas placerat.</p>
          <p>Scroll content 10 — End of the page.</p>
        </main>
        <script>
          window.c = 0;
          document.getElementById('bridge').textContent = (window.ravia && typeof window.ravia.postMessage === 'function') ? 'yes' : 'no';
          function post() { if (window.ravia) { window.ravia.postMessage(JSON.stringify({ step: 'challenge-shown', at: Date.now() })); } }
          window.addEventListener('ravia-message', function (e) { document.getElementById('log').textContent = 'from Ravia: ' + e.data; });
        </script>
        </body></html>
        """;
}
