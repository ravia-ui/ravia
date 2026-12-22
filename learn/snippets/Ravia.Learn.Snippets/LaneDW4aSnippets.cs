using System.Text.Json.Serialization;
using Ravia.WebView;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked Learn snippets for Wave 4B Slice D4a (local ravia-asset:// bundles, typed JSON RPC, occlusion snapshots).</summary>
public static class LaneDW4aSnippets
{
    public sealed record ChartCommand(
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("index")] int Index);

    public sealed record ChartSelectionEvent(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("value")] int Value);

    public static IReadOnlyList<IWebViewAssetBundle> CreateBundles() =>
    [
        new InMemoryWebViewAssetBundle("weblab")
            .AddText("index.html", "<!doctype html><script type=\"module\" src=\"./app.mjs\"></script>")
            .AddText("app.mjs", "export const ready = true;"),
    ];

    public static WebViewOptions CreateConfiguredOptions() => new(
        JavaScriptEnabled: true,
        AllowedBridgeOrigins: ["ravia-asset://weblab"],
        Ephemeral: true,
        CookiePolicy: WebViewCookiePolicy.BlockThirdParty,
        OcclusionSnapshot: WebViewOcclusionSnapshotMode.OneShot,
        AssetBundles: CreateBundles());

    public static bool SendHighlight(WebViewController controller, int index) =>
        controller.PostJson(new ChartCommand("highlight", index), LaneDW4aSnippetJsonContext.Default.ChartCommand);

    public static bool TryReadSelection(WebViewMessage message, out int selectedIndex)
    {
        if (message.TryDeserialize(LaneDW4aSnippetJsonContext.Default.ChartSelectionEvent, out ChartSelectionEvent? evt))
        {
            selectedIndex = evt.Index;
            return true;
        }

        selectedIndex = -1;
        return false;
    }

    public static ValueTask ClearCacheAndCookiesAsync(WebViewController controller, CancellationToken ct = default) =>
        controller.ClearSiteDataAsync(WebViewSiteDataKinds.Cache | WebViewSiteDataKinds.Cookies, ct);

    public sealed class WebLabHostComponent : RaviaComponent
    {
        private static readonly IReadOnlyList<IWebViewAssetBundle> s_bundles = CreateBundles();
        private static readonly IReadOnlyList<string> s_origins = ["ravia-asset://weblab"];
        private readonly WebViewController _web = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out Ravia.WebView.WebView? child, out ComponentId childId))
            {
                child = new Ravia.WebView.WebView();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            child.Source = "ravia-asset://weblab/index.html";
            child.AssetBundles = s_bundles;
            child.AllowedBridgeOrigins = s_origins;
            child.Ephemeral = false;
            child.CookiePolicy = WebViewCookiePolicy.BlockThirdParty;
            child.OcclusionSnapshot = WebViewOcclusionSnapshotMode.OneShot;
            child.Controller = _web;
            b.RenderChild(child, childId, paramsChanged: true);
        }
    }
}

[JsonSerializable(typeof(LaneDW4aSnippets.ChartCommand))]
[JsonSerializable(typeof(LaneDW4aSnippets.ChartSelectionEvent))]
internal sealed partial class LaneDW4aSnippetJsonContext : JsonSerializerContext;
