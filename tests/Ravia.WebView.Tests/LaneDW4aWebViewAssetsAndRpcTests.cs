using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ravia.Host;
using Ravia.Tests;
using Ravia.WebView.Apple;
using Xunit;
using static Ravia.Tests.LaneDW4aWebViewAssetsAndRpcTestsSupport;

namespace Ravia.WebView.Tests;

/// <summary>
/// Lane D Wave 4A/4B Slice D4a (<c>M11c</c>) — Must-Fail #1–#8 plus edge cases for local <c>ravia-asset://</c>
/// bundle hosting, 1-shot zero-LOH occlusion snapshots, typed <c>JsonTypeInfo&lt;T&gt;</c> RPC, ephemeral/cookie
/// policies, macOS overlay input hardening, and Apple Swift ABI parity.
/// </summary>
public sealed partial class LaneDW4aWebViewAssetsAndRpcTests
{
    // ---- Must-Fail #1 ---------------------------------------------------------------------------------------------

    [Fact]
    public void AssetBundle_ResolvesMultiFilePathsRootIndexMimeTypes_AndBlocksTraversalAndSiblings()
    {
        var fakeAssembly = new FakeManifestAssembly(new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["assets/weblab/index.html"] = Encoding.UTF8.GetBytes("<!doctype html><h1>WebLab</h1>"),
            ["assets/weblab/app.mjs"] = Encoding.UTF8.GetBytes("import { x } from './sub/math.mjs'; export const ok = x;"),
            ["assets/weblab/sub/index.html"] = Encoding.UTF8.GetBytes("<h1>Sub</h1>"),
            ["assets/weblab/bin/engine.wasm"] = [0x00, 0x61, 0x73, 0x6D],
            ["assets/weblab-secret/token.txt"] = Encoding.UTF8.GetBytes("DO-NOT-EXPOSE"),
            ["assets/other/private.json"] = Encoding.UTF8.GetBytes("{\"secret\":true}"),
        });

        EmbeddedWebViewAssetBundle bundle = EmbeddedWebViewAssetBundle.FromAssembly(
            fakeAssembly,
            packageId: "WebLab",
            rootPrefix: "/assets/weblab/");

        Assert.Equal("weblab", bundle.PackageId);
        Assert.Equal(4, bundle.ResourceCount);

        IWebViewAssetBundle[] bundles = [bundle];

        // index.html + query/fragment stripping
        Assert.Equal(
            WebViewAssetLookupStatus.Ok,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/index.html?v=42#section", "GET", "same-origin", out WebViewAssetResource? indexRes));
        using (indexRes)
        {
            Assert.NotNull(indexRes);
            Assert.Equal("text/html; charset=utf-8", indexRes.ContentType);
            Assert.Equal("index.html", indexRes.RelativePath);
            Assert.True(indexRes.ContentLength > 0);
        }

        // Root "/" and subdirectory trailing "/" resolve to index.html
        Assert.Equal(
            WebViewAssetLookupStatus.Ok,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/", "GET", "same-origin", out WebViewAssetResource? rootRes));
        using (rootRes)
        {
            Assert.NotNull(rootRes);
            Assert.Equal("index.html", rootRes.RelativePath);
        }

        Assert.Equal(
            WebViewAssetLookupStatus.Ok,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/sub/", "HEAD", "same-origin", out WebViewAssetResource? subRes));
        using (subRes)
        {
            Assert.NotNull(subRes);
            Assert.Equal("sub/index.html", subRes.RelativePath);
        }

        // ES module (.mjs) & WebAssembly (.wasm) MIME types
        Assert.Equal(
            WebViewAssetLookupStatus.Ok,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/app.mjs", "GET", "same-origin", out WebViewAssetResource? mjsRes));
        using (mjsRes)
        {
            Assert.NotNull(mjsRes);
            Assert.Equal("text/javascript; charset=utf-8", mjsRes.ContentType);
        }

        Assert.Equal(
            WebViewAssetLookupStatus.Ok,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/bin/engine.wasm", "GET", "same-origin", out WebViewAssetResource? wasmRes));
        using (wasmRes)
        {
            Assert.NotNull(wasmRes);
            Assert.Equal("application/wasm", wasmRes.ContentType);
            Assert.Equal(4L, wasmRes.ContentLength);
        }

        // Traversal, encoded traversal, backslashes, NUL bytes -> 403 Forbidden
        string[] blockedPaths =
        [
            "/../weblab-secret/token.txt",
            "/sub/../../other/private.json",
            "/%2e%2e/weblab-secret/token.txt",
            "/%2E%2E/other/private.json",
            "/app.mjs%00.html",
            "/sub\\index.html",
            "/sub%5cindex.html",
            "/sub%2findex.html",
            "/./index.html",
        ];
        foreach (string badPath in blockedPaths)
        {
            Assert.Equal(
                WebViewAssetLookupStatus.Forbidden,
                WebViewAssetPath.ResolveRequest(bundles, "weblab", badPath, "GET", "same-origin", out WebViewAssetResource? badRes));
            Assert.Null(badRes);
        }

        // Sibling resources outside rootPrefix + "/" are completely absent (404)
        Assert.Equal(
            WebViewAssetLookupStatus.NotFound,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/weblab-secret/token.txt", "GET", "same-origin", out WebViewAssetResource? siblingRes));
        Assert.Null(siblingRes);

        // Non-GET/HEAD -> 405 Method Not Allowed
        Assert.Equal(
            WebViewAssetLookupStatus.MethodNotAllowed,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/index.html", "POST", "same-origin", out WebViewAssetResource? postRes));
        Assert.Null(postRes);

        // Unregistered package -> 403 Forbidden
        Assert.Equal(
            WebViewAssetLookupStatus.Forbidden,
            WebViewAssetPath.ResolveRequest(bundles, "otherpkg", "/index.html", "GET", "same-origin", out WebViewAssetResource? unregRes));
        Assert.Null(unregRes);

        // Empty rootPrefix is rejected
        _ = Assert.Throws<ArgumentException>(() => EmbeddedWebViewAssetBundle.FromAssembly(fakeAssembly, "weblab", "/"));
    }

    // ---- Must-Fail #2 ---------------------------------------------------------------------------------------------

    [Fact]
    public void AssetOrigin_AndroidDomOriginTranslation_AndExactCorsPolicy()
    {
        var bundle = new InMemoryWebViewAssetBundle("weblab")
            .AddText("index.html", "<!doctype html><title>Lab</title>");
        IWebViewAssetBundle[] bundles = [bundle];

        // Logical <-> Android virtual HTTPS origin & URL translation
        Assert.True(WebViewAssetOrigin.TryTranslateLogicalOriginToAndroid("ravia-asset://weblab", out string androidOrigin));
        Assert.Equal("https://weblab.appassets.ravia.local", androidOrigin);
        Assert.True(WebViewAssetOrigin.TryTranslateAndroidOriginToLogical(androidOrigin, out string roundTripLogical));
        Assert.Equal("ravia-asset://weblab", roundTripLogical);

        // Bridge policy normalizes both logical and Android virtual origin to logical ravia-asset://weblab
        var policy = new WebViewBridgePolicy(["ravia-asset://weblab"]);
        Assert.True(policy.IsAllowed("ravia-asset://weblab"));
        Assert.True(policy.IsAllowed("https://weblab.appassets.ravia.local"));
        Assert.False(policy.IsAllowed("http://weblab.appassets.ravia.local"));
        Assert.False(policy.IsAllowed("https://a.b.appassets.ravia.local"));
        Assert.False(policy.IsAllowed("ravia-asset://*"));

        // Navigation policy scopes ravia-asset:// and *.appassets.ravia.local to registered bundles
        Assert.Equal(WebViewNavigationDecision.Allow, WebViewNavigationPolicy.Evaluate(new Uri("ravia-asset://weblab/index.html"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("ravia-asset://unknown/index.html"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Allow, WebViewNavigationPolicy.Evaluate(new Uri("https://weblab.appassets.ravia.local/index.html"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("https://unknown.appassets.ravia.local/index.html"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("http://weblab.appassets.ravia.local/index.html"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("file:///etc/passwd"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("javascript:alert(1)"), true, bundles));
        Assert.Equal(WebViewNavigationDecision.Cancel, WebViewNavigationPolicy.Evaluate(new Uri("data:text/html,<h1>x</h1>"), true, bundles));

        // Android intercepts ALL *.appassets.ravia.local hosts (never leaks to DNS) and blocks Sec-Fetch-Site: cross-site
        Assert.True(WebViewAssetOrigin.IsAndroidVirtualHost("weblab.appassets.ravia.local"));
        Assert.True(WebViewAssetOrigin.IsAndroidVirtualHost("unknown.appassets.ravia.local"));
        Assert.True(WebViewAssetOrigin.IsAndroidVirtualHost("nested.sub.appassets.ravia.local"));
        Assert.True(WebViewAssetOrigin.IsAndroidVirtualHost("appassets.ravia.local"));
        Assert.False(WebViewAssetOrigin.IsAndroidVirtualHost("example.com"));

        Assert.Equal(
            WebViewAssetLookupStatus.Forbidden,
            WebViewAssetPath.ResolveRequest(bundles, "weblab", "/index.html", "GET", "cross-site", out WebViewAssetResource? crossSite));
        Assert.Null(crossSite);

        // Simulate Android DOM origin translation inside PostMessage + incoming message logical origin normalization
        var sink = new LaneDW3aWebViewTestsSupport.CapturingSink();
        using var instance = new InMemoryWebViewInstance(
            new WebViewOptions(
                JavaScriptEnabled: true,
                AllowedBridgeOrigins: ["ravia-asset://weblab"],
                AssetBundles: bundles),
            sink)
        {
            DomOriginResolver = static logical =>
                WebViewAssetOrigin.TryTranslateLogicalOriginToAndroid(logical, out string mapped) ? mapped : logical,
        };

        // Platform reports Android virtual URL -> public Url & CurrentOrigin are logical ravia-asset://weblab
        instance.SimulateLoaded("https://weblab.appassets.ravia.local/index.html?x=1#top", "WebLab");
        Assert.Equal("ravia-asset://weblab/index.html?x=1#top", instance.Url?.AbsoluteUri);
        Assert.Equal("ravia-asset://weblab", instance.CurrentOrigin);

        // PostMessage emits JS guard matching Android DOM origin https://weblab.appassets.ravia.local
        Assert.True(instance.PostMessage("hello"));
        string postedScript = Assert.Single(instance.PostedScripts);
        Assert.Contains("\"https://weblab.appassets.ravia.local\"", postedScript, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ravia-asset://weblab\"", postedScript, StringComparison.Ordinal);

        // Incoming Android WebMessageListener origin normalizes to logical ravia-asset://weblab
        Assert.True(instance.SimulateMessage("https://weblab.appassets.ravia.local", "{\"index\":2,\"value\":41}"));
        Assert.Equal("ravia-asset://weblab", sink.LastMessage.Origin);
    }

    // ---- Must-Fail #3 ---------------------------------------------------------------------------------------------

    [Fact]
    public void TypedJsonRpc_PostJsonShortCircuits_AndTryDeserializeRejectsNullAndMalformed()
    {
        var controller = new WebViewController();
        var throwingPayload = new ThrowingOnSerializePayload();

        // Detached controller short-circuits BEFORE serialization
        Assert.False(controller.PostJson(throwingPayload, LaneDW4aTestJsonContext.Default.ThrowingOnSerializePayload));

        var sink = new LaneDW3aWebViewTestsSupport.CapturingSink();
        using var instance = new InMemoryWebViewInstance(
            new WebViewOptions(JavaScriptEnabled: true, AllowedBridgeOrigins: ["ravia-asset://weblab"]),
            sink);
        controller.Attach(instance);

        // Disallowed / missing origin short-circuits BEFORE serialization
        Assert.False(controller.PostJson(throwingPayload, LaneDW4aTestJsonContext.Default.ThrowingOnSerializePayload));
        instance.SimulateMainFrameOrigin("https://untrusted.example/page");
        Assert.False(controller.PostJson(throwingPayload, LaneDW4aTestJsonContext.Default.ThrowingOnSerializePayload));
        Assert.Empty(instance.PostedScripts);

        // Allowlisted origin serializes and dispatches cleanly
        instance.SimulateMainFrameOrigin("ravia-asset://weblab/index.html");
        Assert.True(controller.PostJson(new RpcCommand("highlight", 5), LaneDW4aTestJsonContext.Default.RpcCommand));
        string script = Assert.Single(instance.PostedScripts);
        Assert.Contains("highlight", script, StringComparison.Ordinal);
        Assert.Contains("5", script, StringComparison.Ordinal);

        // TryDeserialize on WebViewMessage: valid payload succeeds
        var validMsg = new WebViewMessage("ravia-asset://weblab", "{\"index\":3,\"value\":86}");
        Assert.True(validMsg.TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? sel));
        Assert.NotNull(sel);
        Assert.Equal(3, sel.Index);
        Assert.Equal(86, sel.Value);

        // TryDeserialize rejects JSON "null", whitespace, empty, malformed JSON
        Assert.False(new WebViewMessage("ravia-asset://weblab", "null").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? nullSel));
        Assert.Null(nullSel);
        Assert.False(new WebViewMessage("ravia-asset://weblab", "   ").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? wsSel));
        Assert.Null(wsSel);
        Assert.False(new WebViewMessage("ravia-asset://weblab", "{broken").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? badSel));
        Assert.Null(badSel);

        // TryDeserialize on WebViewScriptResult: valid succeeds; failed or "null" fails safely
        Assert.True(new WebViewScriptResult(true, "{\"index\":1,\"value\":58}").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? scriptSel));
        Assert.Equal(1, scriptSel.Index);
        Assert.False(new WebViewScriptResult(false, "{\"index\":1,\"value\":58}", "boom").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? failedSel));
        Assert.Null(failedSel);
        Assert.False(new WebViewScriptResult(true, "null").TryDeserialize(LaneDW4aTestJsonContext.Default.RpcSelection, out RpcSelection? undefSel));
        Assert.Null(undefSel);
    }

    // ---- Must-Fail #7 ---------------------------------------------------------------------------------------------

    [Fact]
    public void MacOsOverlayInputRouter_HardeningAndSyntheticDragCompatibility()
    {
        var snap = default(OverlayInputSnapshot);
        Assert.True(snap.TryAddOverlay(new OverlayRect(100, 0, 200, 200), blockerMask: 0, occluded: false));

        var state = default(OverlayRouterState);
        byte heldButtons = 0;

        // 1) Synthetic NSEvent drag (hardware pressedButtonsMask == 0): Down -> Drag -> Up keeps capture intact
        OverlayInputRouter.ReconcileBeforeMouseDown(ref state, ref heldButtons, buttonBit: 1, pressedButtonsMask: 0);
        Assert.Equal((byte)1, heldButtons);
        OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 150, 50, heldButtons));
        Assert.Equal(OverlayTarget.Web, down.Target);
        Assert.Equal(OverlayCapture.Web, state.Capture);

        OverlayRoute drag = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Drag, 10, 50, heldButtons));
        Assert.Equal(OverlayTarget.Web, drag.Target);

        heldButtons &= unchecked((byte)~1);
        OverlayRoute up = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 10, 50, heldButtons));
        Assert.Equal(OverlayTarget.Web, up.Target);
        Assert.Equal(OverlayCapture.None, state.Capture);

        // 2) Swallowed LeftMouseUp (titlebar / native menu): stuck Ravia capture clears on MouseMoved
        OverlayInputRouter.ReconcileBeforeMouseDown(ref state, ref heldButtons, buttonBit: 1, pressedButtonsMask: 1);
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, heldButtons));
        Assert.Equal(OverlayCapture.Ravia, state.Capture);

        OverlayInputRouter.ResetTransientCapture(ref state, ref heldButtons);
        Assert.Equal((byte)0, heldButtons);
        Assert.Equal(OverlayCapture.None, state.Capture);
        Assert.Equal(OverlayTarget.Web, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Move, 150, 50, heldButtons)).Target);

        // 3) Swallowed LeftMouseUp followed directly by another LeftMouseDown (without intervening MouseMoved)
        OverlayInputRouter.ReconcileBeforeMouseDown(ref state, ref heldButtons, buttonBit: 1, pressedButtonsMask: 1);
        _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 10, 10, heldButtons));
        Assert.Equal(OverlayCapture.Ravia, state.Capture);

        OverlayInputRouter.ReconcileBeforeMouseDown(ref state, ref heldButtons, buttonBit: 1, pressedButtonsMask: 1);
        Assert.Equal(OverlayCapture.None, state.Capture); // stale pre-existing bit reset before DecideDown
        Assert.Equal(OverlayTarget.Web, OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, 150, 50, heldButtons)).Target);

        // 4) Window resign-key / last-overlay detach full reset
        OverlayInputRouter.ResetAllState(ref state, ref heldButtons);
        Assert.Equal((byte)0, heldButtons);
        Assert.Equal(OverlayCapture.None, state.Capture);
        Assert.False(state.HoverInWeb);
        Assert.False(state.WebHasKeyFocus);

        // 5) Guarded WebViewController.Detach ignores stale instances
        var controller = new WebViewController();
        var sink = new LaneDW3aWebViewTestsSupport.NullSink();
        using var inst1 = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        using var inst2 = new InMemoryWebViewInstance(new WebViewOptions(), sink);
        controller.Attach(inst1);
        controller.Attach(inst2);
        controller.Detach(inst1); // stale instance must NOT clear active inst2
        Assert.Same(inst2, controller.Instance);
        controller.Detach(inst2);
        Assert.Null(controller.Instance);

        // 6) LoadHtml(html, null) immediately clears stale allowlisted CurrentOrigin; allowlisted baseUrl seeds immediately
        using var bridged = new InMemoryWebViewInstance(
            new WebViewOptions(JavaScriptEnabled: true, AllowedBridgeOrigins: ["https://ravia.local"]),
            sink);
        bridged.LoadHtml("<p>trusted</p>", new Uri("https://ravia.local/"));
        Assert.Equal("https://ravia.local", bridged.CurrentOrigin);
        Assert.True(bridged.PostMessage("cold-load-ok"));

        bridged.LoadHtml("<p>untrusted</p>", baseUrl: null);
        Assert.Null(bridged.Url);
        Assert.Null(bridged.CurrentOrigin);
        Assert.False(bridged.PostMessage("must-block"));

        // 7) Raw string TryParseLogicalUrl preserves %2e%2e, .., and backslashes so Apple OnAssetRequest returns 403.
        Assert.True(WebViewAssetOrigin.TryParseLogicalUrl("ravia-asset://weblab/%2e%2e/index.html", out string p1, out string r1));
        Assert.Equal("weblab", p1);
        Assert.Equal("/%2e%2e/index.html", r1);
        Assert.False(WebViewAssetPath.TryNormalizeRelativePath(r1, out _, out bool forbidden1));
        Assert.True(forbidden1);

        Assert.True(WebViewAssetOrigin.TryParseLogicalUrl("ravia-asset://weblab/sub\\index.html", out string p2, out string r2));
        Assert.Equal("weblab", p2);
        Assert.Equal("/sub\\index.html", r2);
        Assert.False(WebViewAssetPath.TryNormalizeRelativePath(r2, out _, out bool forbidden2));
        Assert.True(forbidden2);

        // 8) Verify macOS initial-occlusion edge, per-entry BlockerMask snapshot sync, Apple non-global cookie policy,
        //    and Android EncodedPath + non-wildcard CORS + ravia-asset:// link rewrite contracts.
        string repoRoot = LaneDW3aTestSupport.LocateRepoRoot();
        string macOverlay = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.NativeOverlay.cs"));
        Assert.Contains("if (occluded != entry.Occluded)", macOverlay, StringComparison.Ordinal);
        Assert.Contains("SyncOverlaySnapshotRects()", macOverlay, StringComparison.Ordinal);
        Assert.Contains("entry.BlockerMask = blockerMask;", macOverlay, StringComparison.Ordinal);

        string androidClients = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.WebView.Android", "AndroidWebViewClients.cs"));
        Assert.Contains("uri.EncodedPath ?? uri.Path", androidClients, StringComparison.Ordinal);
        Assert.Contains("TryRewriteLogicalUrlToAndroid(target, out string androidUrl)", androidClients, StringComparison.Ordinal);
        Assert.DoesNotContain("Access-Control-Allow-Origin\"] = \"*\"", androidClients, StringComparison.Ordinal);

        string swiftHost = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.WebView.Apple", "native", "Sources", "RaviaWebViewApple", "WebViewHost.swift"));
        Assert.Contains("if ephemeral {", swiftHost, StringComparison.Ordinal);
        Assert.Contains("host.pendingLoad = nil", swiftHost, StringComparison.Ordinal);
    }

    // ---- Must-Fail #8 ---------------------------------------------------------------------------------------------

    [Fact]
    public void AppleWebViewNativeAbi_EntryPointsMatchSwiftCDeclExports()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.WebView.Apple", "native", "Sources", "RaviaWebViewApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in SwiftCdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.WebView.Apple", "AppleWebViewNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in CSharpEntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Contains("ravia_webview_apple_respond_asset", exported);
        Assert.Contains("ravia_webview_apple_take_snapshot", exported);
        Assert.Contains("ravia_webview_apple_clear_site_data", exported);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleWebViewNativeMethods.EntryPoints, StringComparer.Ordinal));
    }

    // ---- Nice-to-have & Edge-Case Coverage Tests ------------------------------------------------------------------

    [Fact]
    public unsafe void SnapshotHelper_UnpremultiplyAndDimensionCap_MathAccuracy()
    {
        Assert.Equal((0u, 0u), WebViewSnapshotHelper.ComputeCappedDimensions(0, 100));
        Assert.Equal((0u, 0u), WebViewSnapshotHelper.ComputeCappedDimensions(double.NaN, 100));
        Assert.Equal((500u, 300u), WebViewSnapshotHelper.ComputeCappedDimensions(500, 300));
        Assert.Equal((1024u, 512u), WebViewSnapshotHelper.ComputeCappedDimensions(2048, 1024));
        Assert.Equal((512u, 1024u), WebViewSnapshotHelper.ComputeCappedDimensions(1024, 2048));

        // Premultiplied RGBA8 -> straight RGBA8:
        // pixel 0: fully transparent (50, 60, 70, 0) -> (0, 0, 0, 0)
        // pixel 1: 50% alpha (64, 32, 16, 128) -> (~128, ~64, ~32, 128)
        // pixel 2: opaque (10, 20, 30, 255) -> unchanged
        byte[] premul = [50, 60, 70, 0, 64, 32, 16, 128, 10, 20, 30, 255, 255, 255, 255, 128];
        fixed (byte* ptr = premul)
        {
            using WebViewSnapshotResult? snap = WebViewSnapshotHelper.CopyFromNativeRgba8(ptr, premul.Length, 2, 2, isPremultiplied: true);
            Assert.NotNull(snap);
            ReadOnlySpan<byte> rgba = snap.Rgba8;
            Assert.Equal((byte)0, rgba[0]);
            Assert.Equal((byte)0, rgba[1]);
            Assert.Equal((byte)0, rgba[2]);
            Assert.Equal((byte)0, rgba[3]);

            Assert.InRange(rgba[4], (byte)127, (byte)128);
            Assert.InRange(rgba[5], (byte)63, (byte)64);
            Assert.InRange(rgba[6], (byte)31, (byte)32);
            Assert.Equal((byte)128, rgba[7]);

            Assert.Equal((byte)10, rgba[8]);
            Assert.Equal((byte)20, rgba[9]);
            Assert.Equal((byte)30, rgba[10]);
            Assert.Equal((byte)255, rgba[11]);

            // Clamped overflow channel stays <= 255
            Assert.Equal((byte)255, rgba[12]);
        }

        Assert.Null(WebViewSnapshotHelper.CopyFromNativeRgba8(null, 16, 2, 2));
        fixed (byte* ptr = premul)
        {
            Assert.Null(WebViewSnapshotHelper.CopyFromNativeRgba8(ptr, 4, 2, 2));
            Assert.Null(WebViewSnapshotHelper.CopyFromNativeRgba8(ptr, premul.Length, 1025, 1));
        }
    }

    [GeneratedRegex("""@_cdecl\("([^"]+)"\)""")]
    private static partial Regex SwiftCdeclRegex();

    [GeneratedRegex("""EntryPoint\s*=\s*"([^"]+)""")]
    private static partial Regex CSharpEntryPointRegex();

    // ---- Test Doubles ---------------------------------------------------------------------------------------------

    internal sealed record RpcCommand(
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("index")] int Index);

    internal sealed record RpcSelection(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("value")] int Value);

    internal sealed class ThrowingOnSerializePayload
    {
        public string Boom => throw new InvalidOperationException("Serialization must have been short-circuited!");
    }

    private sealed class FakeManifestAssembly(Dictionary<string, byte[]> resources) : Assembly
    {
        public override string[] GetManifestResourceNames() => [.. resources.Keys];

        public override Stream? GetManifestResourceStream(string name) =>
            resources.TryGetValue(name, out byte[]? data) ? new MemoryStream(data, writable: false) : null;
    }

    [Fact]
    public void RawOnlyScene_DrainEvictionsPrunesEvictedRawHandle_AndLogicalUrlRejectsAuthorityWhitespace()
    {
        var decoder = new RecordingRawImageDecoder();
        using var cache = new ImageCacheManager(decoder);
        var compHost = new ComponentHost();

        byte[] rgba = [255, 0, 0, 255];
        Assert.True(cache.TryStageRawRgba8(rgba, 1, 1, out ImageHandle h));
        Assert.Equal(1, cache.RawImageCount);

        // Scene has zero regular <Image>, placeholder, or ImageSlots entries — DrainEvictions must still run!
        decoder.Evictions.Enqueue(h);
        int drained = cache.DrainEvictionsOnUiThread(compHost);
        Assert.Equal(1, drained);
        Assert.Equal(0, cache.RawImageCount);

        // Authority with leading/trailing whitespace must be rejected by raw-string TryParseLogicalUrl.
        Assert.False(WebViewAssetOrigin.TryParseLogicalUrl("ravia-asset:// weblab /index.html", out _, out _));
        Assert.False(WebViewAssetOrigin.TryParseLogicalUrl("ravia-asset://weblab /index.html", out _, out _));
    }
}

[JsonSerializable(typeof(LaneDW4aWebViewAssetsAndRpcTests.RpcCommand))]
[JsonSerializable(typeof(LaneDW4aWebViewAssetsAndRpcTests.RpcSelection))]
[JsonSerializable(typeof(LaneDW4aWebViewAssetsAndRpcTests.ThrowingOnSerializePayload))]
internal sealed partial class LaneDW4aTestJsonContext : JsonSerializerContext;
