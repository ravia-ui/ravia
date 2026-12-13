import Foundation
import WebKit

/// Owns one `WKWebView` (default persistent data store), its KVO observations and its delegates.
final class RaviaWebViewHost: NSObject {
    static let bridgeHandlerName = "raviaBridge"

    let webView: WKWebView
    let eventCallback: RaviaWebViewEventCallback?
    let navigationCallback: RaviaWebViewNavigationCallback?
    let messageCallback: RaviaWebViewMessageCallback?
    let userData: UnsafeMutableRawPointer?
    var observations: [NSKeyValueObservation] = []
    var destroyed = false
    /// URL of a `window.open` navigation the app already approved in `createWebViewWith`; the re-entrant
    /// `decidePolicyFor` for that same load is allowed without asking the app a second time.
    var approvedNewWindowURL: URL?
    /// The `load` that carries `approvedNewWindowURL`: its terminal callback clears a pre-approval that was never consumed.
    var approvedNewWindowNavigation: WKNavigation?

    init(
        javaScriptEnabled: Bool,
        userAgentSuffix: String,
        inspectable: Bool,
        bootstrapScript: String,
        eventCallback: RaviaWebViewEventCallback?,
        navigationCallback: RaviaWebViewNavigationCallback?,
        messageCallback: RaviaWebViewMessageCallback?,
        userData: UnsafeMutableRawPointer?
    ) {
        self.eventCallback = eventCallback
        self.navigationCallback = navigationCallback
        self.messageCallback = messageCallback
        self.userData = userData

        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = WKWebsiteDataStore.default()
        configuration.defaultWebpagePreferences.allowsContentJavaScript = javaScriptEnabled
        // Popups only from a user gesture (macOS defaults this to true; iOS to false).
        configuration.preferences.javaScriptCanOpenWindowsAutomatically = false
        if !userAgentSuffix.isEmpty {
            configuration.applicationNameForUserAgent = userAgentSuffix
        }

        let proxy = RaviaWeakMessageProxy()
        if javaScriptEnabled && !bootstrapScript.isEmpty {
            // Page world: page scripts must reach window.ravia; the shim is frozen and self-disabling, and the
            // native side re-checks isMainFrame + securityOrigin on every message.
            let script = WKUserScript(source: bootstrapScript, injectionTime: .atDocumentStart, forMainFrameOnly: true)
            configuration.userContentController.addUserScript(script)
            configuration.userContentController.add(proxy, name: RaviaWebViewHost.bridgeHandlerName)
        }

        webView = WKWebView(frame: CGRect(x: 0, y: 0, width: 1, height: 1), configuration: configuration)
        super.init()
        proxy.target = self
        webView.navigationDelegate = self
        webView.uiDelegate = self
#if os(iOS)
        webView.scrollView.contentInsetAdjustmentBehavior = .never
#endif
        if #available(macOS 13.3, iOS 16.4, *) {
            webView.isInspectable = inspectable
        }

        observe()
    }

    private func observe() {
        observations.append(webView.observe(\.url, options: [.new]) { [weak self] view, _ in
            self?.emit(.url, text: view.url?.absoluteString ?? "")
        })
        observations.append(webView.observe(\.title, options: [.new]) { [weak self] view, _ in
            self?.emit(.title, text: view.title ?? "")
        })
        observations.append(webView.observe(\.estimatedProgress, options: [.new]) { [weak self] view, _ in
            self?.emit(.progress, num: view.estimatedProgress)
        })
        observations.append(webView.observe(\.isLoading, options: [.new]) { [weak self] view, _ in
            self?.emit(.loading, num: view.isLoading ? 1 : 0)
        })
        observations.append(webView.observe(\.canGoBack, options: [.new]) { [weak self] view, _ in
            self?.emit(.canGoBack, num: view.canGoBack ? 1 : 0)
        })
        observations.append(webView.observe(\.canGoForward, options: [.new]) { [weak self] view, _ in
            self?.emit(.canGoForward, num: view.canGoForward ? 1 : 0)
        })
    }

    func emit(_ kind: RaviaWebViewEventKind, text: String = "", num: Double = 0, requestId: Int64 = 0) {
        guard !destroyed, let callback = eventCallback else { return }
        withRaviaUtf8(text) { ptr, len in
            callback(userData, kind.rawValue, ptr, len, num, requestId)
        }
    }

    func evaluate(_ script: String, requestId: Int64) {
        webView.evaluateJavaScript(script) { [weak self] result, error in
            guard let self = self else { return }
            if let error = error {
                self.emit(.scriptError, text: error.localizedDescription, requestId: requestId)
            } else {
                self.emit(.scriptResult, text: raviaJsonString(result), requestId: requestId)
            }
        }
    }

    func destroy() {
        destroyed = true
        observations.forEach { $0.invalidate() }
        observations.removeAll()
        webView.stopLoading()
        webView.navigationDelegate = nil
        webView.uiDelegate = nil
        webView.configuration.userContentController.removeScriptMessageHandler(forName: RaviaWebViewHost.bridgeHandlerName)
        webView.removeFromSuperview()
    }
}

/// Breaks the `WKUserContentController` → handler retain cycle.
final class RaviaWeakMessageProxy: NSObject, WKScriptMessageHandler {
    weak var target: RaviaWebViewHost?

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        target?.didReceive(message)
    }
}

@_cdecl("ravia_webview_apple_create")
public func ravia_webview_apple_create(
    _ javaScriptEnabled: Int32,
    _ userAgent: UnsafePointer<UInt8>?,
    _ userAgentLength: Int32,
    _ inspectable: Int32,
    _ bootstrapScript: UnsafePointer<UInt8>?,
    _ bootstrapLength: Int32,
    _ eventCallback: RaviaWebViewEventCallback?,
    _ navigationCallback: RaviaWebViewNavigationCallback?,
    _ messageCallback: RaviaWebViewMessageCallback?,
    _ userData: UnsafeMutableRawPointer?
) -> UInt64 {
    let host = RaviaWebViewHost(
        javaScriptEnabled: javaScriptEnabled != 0,
        userAgentSuffix: raviaString(userAgent, userAgentLength),
        inspectable: inspectable != 0,
        bootstrapScript: raviaString(bootstrapScript, bootstrapLength),
        eventCallback: eventCallback,
        navigationCallback: navigationCallback,
        messageCallback: messageCallback,
        userData: userData)
    return RaviaWebViewRegistry.add(host)
}

@_cdecl("ravia_webview_apple_get_view")
public func ravia_webview_apple_get_view(_ handle: UInt64) -> UnsafeMutableRawPointer? {
    guard let host = RaviaWebViewRegistry.get(handle) else { return nil }
    return Unmanaged.passUnretained(host.webView).toOpaque()
}

@_cdecl("ravia_webview_apple_navigate")
public func ravia_webview_apple_navigate(_ handle: UInt64, _ url: UnsafePointer<UInt8>?, _ length: Int32) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    guard let target = URL(string: raviaString(url, length)) else { return -2 }
    host.webView.load(URLRequest(url: target))
    return 0
}

@_cdecl("ravia_webview_apple_load_html")
public func ravia_webview_apple_load_html(
    _ handle: UInt64,
    _ html: UnsafePointer<UInt8>?,
    _ htmlLength: Int32,
    _ baseUrl: UnsafePointer<UInt8>?,
    _ baseLength: Int32
) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    let base = baseLength > 0 ? URL(string: raviaString(baseUrl, baseLength)) : nil
    host.webView.loadHTMLString(raviaString(html, htmlLength), baseURL: base)
    return 0
}

@_cdecl("ravia_webview_apple_go_back")
public func ravia_webview_apple_go_back(_ handle: UInt64) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    return host.webView.goBack() == nil ? 1 : 0
}

@_cdecl("ravia_webview_apple_go_forward")
public func ravia_webview_apple_go_forward(_ handle: UInt64) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    return host.webView.goForward() == nil ? 1 : 0
}

@_cdecl("ravia_webview_apple_reload")
public func ravia_webview_apple_reload(_ handle: UInt64) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    _ = host.webView.reload()
    return 0
}

@_cdecl("ravia_webview_apple_stop")
public func ravia_webview_apple_stop(_ handle: UInt64) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    host.webView.stopLoading()
    return 0
}

@_cdecl("ravia_webview_apple_evaluate")
public func ravia_webview_apple_evaluate(
    _ handle: UInt64,
    _ script: UnsafePointer<UInt8>?,
    _ length: Int32,
    _ requestId: Int64
) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    host.evaluate(raviaString(script, length), requestId: requestId)
    return 0
}

@_cdecl("ravia_webview_apple_post_message")
public func ravia_webview_apple_post_message(_ handle: UInt64, _ script: UnsafePointer<UInt8>?, _ length: Int32) -> Int32 {
    guard let host = RaviaWebViewRegistry.get(handle) else { return -1 }
    host.webView.evaluateJavaScript(raviaString(script, length), completionHandler: nil)
    return 0
}

@_cdecl("ravia_webview_apple_destroy")
public func ravia_webview_apple_destroy(_ handle: UInt64) {
    RaviaWebViewRegistry.remove(handle)?.destroy()
}
