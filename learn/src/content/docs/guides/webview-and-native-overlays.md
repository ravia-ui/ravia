---
title: WebView & Interactive Native Overlays
description: Embed a platform web view (WKWebView, Android WebView) for 3-D Secure, SSO and legacy pages with URL interception, an origin-gated string bridge, and the NativeHost interactive-overlay z-order rules.
---

`<WebView>` (package `Ravia.WebView`) embeds the operating system's own web engine inside a Ravia layout for the few flows that genuinely need a browser surface: card 3-D Secure challenges, identity-provider pages, and legacy web content. Ravia itself still renders with zero embedded browser; the web view is an opt-in **interactive native overlay** that only exists while the component is mounted.

| Platform | Engine | Package |
|---|---|---|
| macOS 13+ | `WKWebView` (Swift `@_cdecl` bridge) | `Ravia.WebView.Apple` |
| iOS 16+ | `WKWebView` (Swift `@_cdecl` bridge) | `Ravia.WebView.Apple` |
| Android 9+ (API 28) | `android.webkit.WebView` + AndroidX WebKit `addWebMessageListener` | `Ravia.WebView.Android` |
| Windows, Linux, Web | not supported in this release: the component renders an empty surface box | — |

## Registering the service

```csharp
// macOS: RaviaApp.Run has no plugin pipeline, so compose the bridge in BridgeFactory.
static IRaviaBridge ComposeBridge(IBridgeHostContext context)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(context);
    if (bridge is RaviaBridgeServices services)
    {
        _ = services.RegisterAppleWebView(); // lazy: WebKit loads on the first <WebView>
    }

    return bridge;
}

// iOS / Android heads (inside their BridgeFactory, where `services` is the head's RaviaBridgeServices)
_ = services.RegisterAppleWebView();
_ = services.RegisterAndroidWebView(hostContext);
```

Apps that use the plugin pipeline call `builder.UseAppleWebView()` or `builder.UseAndroidWebView()` instead. All of these register a lazy factory, so WebKit or Chromium is only loaded when a `<WebView>` first renders.

Without a registered service `<WebView>` falls back to `UnsupportedWebViewService` and renders a plain surface box, so shared `.ravia` views stay portable. Android needs `<uses-permission android:name="android.permission.INTERNET" />`; a sandboxed macOS app needs the `com.apple.security.network.client` entitlement. On iOS and macOS, App Transport Security applies to the web view: load `https://` pages, or add a narrowly scoped `NSAppTransportSecurity` exception (prefer `NSExceptionDomains` over `NSAllowsArbitraryLoadsInWebContent`) to `Info.plist` for a legacy `http://` host. No usage-description keys are needed, because page requests for the camera or microphone are denied.

## Using `<WebView>`

```razor
<WebView Source="@_url" Controller="@_web" AllowedBridgeOrigins="@s_origins"
         AccessibilityLabel="Card verification"
         OnNavigating="HandleNavigating" OnMessage="HandleMessage"
         Class="w-full flex-1 min-h-0" />
```

Typed callbacks are bound by bare method name. `Html` (plus `HtmlBaseUrl`) takes precedence over `Source`. Changing `JavaScriptEnabled`, the set of `AllowedBridgeOrigins` or `UserAgentSuffix` recreates the native view. Origins are compared by content, so passing a new list with the same entries on every render is fine. `Hidden="true"` removes the native view from the window but keeps its page and history alive. A `WebViewController` exposes `Navigate`, `LoadHtml`, `GoBack`/`GoForward`, `Reload`, `Stop`, `EvaluateJavaScriptAsync` and `PostMessage`, plus `Url`, `Title`, `Progress`, `IsLoading` and `CanGoBack`. While the page can go back, the component registers as an `IBackHandler`, so the Android back gesture and Escape navigate the page first.

## 3-D Secure and SSO: URL interception is authoritative

Treat the final redirect to your own scheme as the completion signal and cancel it. Never trust a JavaScript message for completion.

```csharp
private void HandleNavigating(WebViewNavigatingArgs e)
{
    if (e.Url.Scheme == "myapp" && e.Url.Host == "3ds-complete")
    {
        e.Cancel = true;            // the page never leaves the challenge
        CompletePayment(e.Url.Query);
    }
}
```

The default navigation policy runs after your handler, for links and redirects in the page **and** for your own `Source` changes and `controller.Navigate(...)` calls:

- `http`/`https`, `about:blank`, `about:srcdoc` and `blob:` are allowed.
- `file:` and `intent:` are always cancelled. `javascript:` and `data:` are cancelled in the main frame.
- Any other scheme is cancelled unless the handler calls `e.AllowCustomScheme()`.

`target="_blank"` and `window.open` load in the same view with `Type == NewWindow`. For plain OAuth sign-in prefer the system authenticator (`IWebAuthenticator`); use `<WebView>` only when the identity provider must be embedded.

## The string bridge

The bridge is disabled unless `AllowedBridgeOrigins` lists exact `scheme://host[:port]` origins (http/https only, no wildcards, no paths). Pages on an allowlisted origin get a frozen `window.ravia.postMessage(string)` in the top frame only. `OnMessage` receives `WebViewMessage(Origin, Body)` only from the main frame of an allowlisted origin. `controller.PostMessage(text)` dispatches a `ravia-message` `MessageEvent` on `window` (`event.data` is the string), and it returns `false` unless the current main-frame origin is allowlisted. The injected script checks the origin again when it runs (reading only the unforgeable `window.top` and `location.origin`, so a page can't spoof the check by replacing globals), so a page that navigated away in the meantime never receives the message. Both directions carry strings: serialize JSON yourself.

## Z-order and occlusion rules

A web view is a real platform view composited **above** the Ravia GPU surface, clipped to the `<WebView>` layout box and the rectangular clip of its ancestors.

- Ravia content drawn *inside* the box cannot appear above the page.
- A later `OverlayPortal` (popover, menu, sheet, modal) that intersects the box hides the native view for that frame and shows the component's surface colour instead. Input inside the box then goes to Ravia, and keyboard focus returns to Ravia once.
- A web view placed *inside* an overlay (for example a sheet hosting the checkout) is not hidden by its own ancestor overlay.
- Mouse drags keep their origin: a drag that starts in the page stays with the page outside its box, and a drag that starts in Ravia never reaches the page.

Interactive overlays never switch the swapchain to transparent mode. Only true underlays (DRM video, camera preview) do.

## Forms and the on-screen keyboard

Focus is owned by the operating system: tapping a field in the page moves focus out of any Ravia `<TextInput>` (which blurs as usual), and tapping a Ravia field moves it back. Keyboard avoidance is owned by Ravia layout. Put the `<WebView>` inside a container with the `pb-keyboard` utility so its box shrinks above the keyboard:

```razor
<Col Class="w-full h-full pb-keyboard">
    <Text Class="text-lg p-4">Card verification</Text>
    <WebView Source="@_url" Class="w-full flex-1 min-h-0" />
</Col>
```

The web view itself does not add a second inset (`WKWebView` uses `contentInsetAdjustmentBehavior = .never`, and the Android overlay passes insets through). WebKit and Chromium still scroll the focused field into their resized viewport.

## Testing

`InMemoryWebViewService` runs the same navigation policy, bridge policy and state machine as the platform adapters, with `Simulate*` hooks:

```csharp
var service = new InMemoryWebViewService();
IWebViewInstance created = service.Create(new WebViewOptions(AllowedBridgeOrigins: ["https://pay.example.com"]), sink);
using var instance = (InMemoryWebViewInstance)created;
bool allowed = instance.SimulateNavigation("myapp://3ds-complete?status=ok"); // false: your handler cancelled it
bool delivered = instance.SimulateMessage("https://evil.example", "spoof");   // false: origin not allowlisted
```

## Limits in this release

- Windows and Linux have no web view backend yet.
- A `<WebView>` inside a `<ScrollView>` is not supported (nested scrolling conflicts, and the native view can trail the scroll by a frame). Give the web view its own region of the layout and let the page scroll itself.
- Pages cannot be drawn into Ravia effects (blur, opacity, transforms). The native view is always fully opaque and axis-aligned.
- Rounded corners on the `<WebView>` box are not applied to the native view.
- Each web view adds the platform engine's own memory, which is outside Ravia's resident-memory budget.
