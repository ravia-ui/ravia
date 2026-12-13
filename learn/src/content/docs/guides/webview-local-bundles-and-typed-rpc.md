---
title: WebView Local Bundles, Occlusion Snapshots & Typed JSON RPC
description: Host multi-file ES-module web widgets offline via ravia-asset://, render 1-shot frozen occlusion snapshots, and exchange zero-reflection JsonTypeInfo<T> messages.
---

`Ravia.WebView` v1.1 adds three production capabilities for embedded web widgets while preserving Ravia's **0 B steady-state GC**, **NativeAOT zero-reflection**, and **0% idle CPU** invariants:

1. **Local multi-file bundle hosting (`ravia-asset://`)** — serve `<RaviaAsset>` HTML, ES modules (`.mjs`), CSS, images, and `.wasm` directly from your assembly without running a local HTTP server or leaking requests to DNS.
2. **Typed `JsonTypeInfo<T>` RPC** — send and receive strongly typed JSON payloads over the origin-gated bridge with zero `IL2026`/`IL3050` trim warnings.
3. **Optional 1-shot frozen occlusion snapshot backdrop** — keep your UI visually cohesive while an `OverlayPortal` (modal, popover, sheet) covers `<WebView>`, capped at `1024` px (`≤ 4 MiB` unmanaged memory, zero LOH `byte[]`) and released the instant occlusion ends.

---

## 1. Embed a Multi-File Web Bundle (`<RaviaAsset>`)

Add your web widget files to your `.csproj` using `<RaviaAsset>`:

```xml
<ItemGroup>
  <RaviaAsset Include="assets/weblab/**" />
</ItemGroup>
```

Build a zero-reflection `EmbeddedWebViewAssetBundle` scoped strictly under `rootPrefix` so sibling assembly resources outside `assets/weblab/` are unreachable:

```csharp
private static readonly IReadOnlyList<IWebViewAssetBundle> s_bundles =
[
    EmbeddedWebViewAssetBundle.FromAssembly(
        typeof(MyApp).Assembly,
        packageId: "weblab",
        rootPrefix: "assets/weblab"),
];

private static readonly IReadOnlyList<string> s_origins = ["ravia-asset://weblab"];
```

### Portable Origins Across Apple & Android

Your app code always uses the same logical URL and origin (`ravia-asset://weblab/index.html` and `ravia-asset://weblab`):

| Platform | Transport | Browser DOM `location.origin` | Public Ravia `Url` / `WebViewMessage.Origin` |
|---|---|---|---|
| **macOS / iOS** | `WKURLSchemeHandler` returning `HTTPURLResponse` (`200`/`403`/`404`/`405`, `Content-Type`, `Content-Length`, exact-origin CORS, `X-Content-Type-Options: nosniff`) | `ravia-asset://weblab` | `ravia-asset://weblab` |
| **Android** | `WebViewClient.ShouldInterceptRequest` intercepting **all** `*.appassets.ravia.local` (never returning `null`, zero DNS leakage) | `https://weblab.appassets.ravia.local` | `ravia-asset://weblab` |

Ravia automatically translates `ravia-asset://{pkg}` to the platform DOM origin inside `WebViewCompat.AddWebMessageListener` and `PostMessage`/`PostJson` guards, and normalizes incoming messages and URLs back to logical `ravia-asset://{pkg}`.

---

## 2. Typed Zero-Reflection JSON RPC (`JsonTypeInfo<T>`)

Define a source-generated `JsonSerializerContext`:

```csharp
[JsonSerializable(typeof(ChartCommand))]
[JsonSerializable(typeof(ChartSelectionEvent))]
internal sealed partial class WebLabJsonContext : JsonSerializerContext;
```

Send commands with `PostJson<T>` (which short-circuits before serializing when detached or when the current page origin is not allowlisted) and decode incoming messages or script results with null-safe `TryDeserialize<T>`:

```csharp
_web.PostJson(new ChartCommand("highlight", 3), WebLabJsonContext.Default.ChartCommand);

private void HandleMessage(WebViewMessage message)
{
    if (message.TryDeserialize(WebLabJsonContext.Default.ChartSelectionEvent, out ChartSelectionEvent? evt))
    {
        _selectedPoint = evt.Index;
        StateHasChanged();
    }
}
```

`TryDeserialize<T>` returns `false` on malformed JSON, empty bodies, JSON `"null"` (including JS `undefined`), or failed `WebViewScriptResult` values.

---

## 3. Optional 1-Shot Occlusion Snapshot Backdrop

Because native web views sit above Ravia's GPU swapchain as `InteractiveOverlay` views, Ravia hides the native view whenever an `OverlayPortal` (Popover, Modal, Sheet, ContextMenu) intersects it.

Opt into a single frozen snapshot backdrop by setting `OcclusionSnapshot="@WebViewOcclusionSnapshotMode.OneShot"`:

```razor
<WebView Source="ravia-asset://weblab/index.html"
         AssetBundles="@s_bundles"
         AllowedBridgeOrigins="@s_origins"
         Ephemeral="@_ephemeral"
         CookiePolicy="@WebViewCookiePolicy.BlockThirdParty"
         OcclusionSnapshot="@WebViewOcclusionSnapshotMode.OneShot"
         Controller="@_web"
         OnMessage="HandleMessage"
         Class="w-full flex-1 min-h-0" />
```

### Memory & Lifecycle Guarantees
- **Capped at `1024` px longest edge (`≤ 4 MiB`)** in an unmanaged `UnmanagedByteBuffer` (zero managed LOH `byte[]`).
- **Rendered at `0 B` steady-state GC** and `0.0%` idle CPU via `ImageSource.FromHandle`.
- **Immediately evicted and released** on un-occlude, window resize while occluded, `AppLifecycleState.Background`, OS memory pressure, unmount, or `ImageCacheManager.Dispose()`.
- Toggling `OcclusionSnapshot` between `Disabled` and `OneShot` never recreates the underlying native web view.

---

## 4. Ephemeral Sessions, Cookie Policy & Site Data Cleanup

- `Ephemeral="true"` uses `WKWebsiteDataStore.nonPersistent()` on Apple and `CacheModes.NoCache` + dispose-time cache/history cleanup on Android.
- `CookiePolicy` supports `Default`, `BlockThirdParty`, and `BlockAll` (using cached `WKContentRuleList` on iOS 16+ / macOS + `WKHTTPCookieStore.setCookiePolicy` on iOS 17+ / macOS 14+, and explicit `CookieManager` settings on Android).
- `await _web.ClearSiteDataAsync(WebViewSiteDataKinds.Cache | WebViewSiteDataKinds.Cookies)` clears only the requested categories.
