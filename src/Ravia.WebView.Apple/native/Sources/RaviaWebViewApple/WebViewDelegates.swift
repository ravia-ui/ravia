import Foundation
import WebKit

extension RaviaWebViewHost: WKNavigationDelegate, WKUIDelegate {
    /// Synchronous policy decision: the C# app callback + `WebViewNavigationPolicy` answer on the main thread.
    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        let isMainFrame = navigationAction.targetFrame?.isMainFrame ?? true
        if isMainFrame, let approved = approvedNewWindowURL {
            approvedNewWindowURL = nil
            approvedNewWindowNavigation = nil
            if approved == navigationAction.request.url {
                decisionHandler(.allow)
                return
            }
        }

        let allowed = ask(
            url: navigationAction.request.url,
            kind: RaviaWebViewNavigationKind.from(navigationAction.navigationType),
            isMainFrame: isMainFrame,
            isNewWindow: false)
        decisionHandler(allowed ? .allow : .cancel)
    }

    /// `window.open` / `target=_blank`: reported as a new-window navigation and loaded in the same view unless cancelled.
    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        if ask(
            url: navigationAction.request.url,
            kind: RaviaWebViewNavigationKind.from(navigationAction.navigationType),
            isMainFrame: true,
            isNewWindow: true) {
            approvedNewWindowURL = navigationAction.request.url
            approvedNewWindowNavigation = webView.load(navigationAction.request)
        }

        return nil
    }

    /// Camera/microphone requests from page content are denied: the embedded web view is for checkout/SSO pages, and
    /// device capture belongs to Ravia.Camera / Ravia.Audio under the app's own permission flow.
    @available(macOS 12.0, iOS 15.0, *)
    func webView(
        _ webView: WKWebView,
        requestMediaCapturePermissionFor origin: WKSecurityOrigin,
        initiatedByFrame frame: WKFrameInfo,
        type: WKMediaCaptureType,
        decisionHandler: @escaping (WKPermissionDecision) -> Void
    ) {
        decisionHandler(.deny)
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        clearNewWindowApproval(ifFor: navigation)
        emit(.finished, text: webView.url?.absoluteString ?? "")
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        clearNewWindowApproval(ifFor: navigation)
        reportFailure(error)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        clearNewWindowApproval(ifFor: navigation)
        reportFailure(error)
    }

    /// TLS is never bypassed: every authentication challenge uses the system default handling.
    func webView(
        _ webView: WKWebView,
        didReceive challenge: URLAuthenticationChallenge,
        completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void
    ) {
        completionHandler(.performDefaultHandling, nil)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        emit(.failed, text: "WebContent process terminated", num: -1)
    }

    func didReceive(_ message: WKScriptMessage) {
        guard !destroyed, let callback = messageCallback else { return }
        let origin = raviaOriginString(message.frameInfo.securityOrigin)
        let body = (message.body as? String) ?? String(describing: message.body)
        let isMainFrame: Int32 = message.frameInfo.isMainFrame ? 1 : 0
        withRaviaUtf8(origin) { oPtr, oLen in
            withRaviaUtf8(body) { bPtr, bLen in
                callback(userData, oPtr, oLen, bPtr, bLen, isMainFrame)
            }
        }
    }

    private func ask(url: URL?, kind: RaviaWebViewNavigationKind, isMainFrame: Bool, isNewWindow: Bool) -> Bool {
        guard !destroyed, let callback = navigationCallback else { return true }
        let text = url?.absoluteString ?? "about:blank"
        return withRaviaUtf8(text) { ptr, len in
            callback(userData, ptr, len, kind.rawValue, isMainFrame ? 1 : 0, isNewWindow ? 1 : 0) != 0
        }
    }

    /// A new-window pre-approval is scoped to its own `load`: once that navigation ends without its policy decision
    /// having consumed the approval, a later navigation to the same URL must be asked again.
    private func clearNewWindowApproval(ifFor navigation: WKNavigation?) {
        guard let navigation, let approved = approvedNewWindowNavigation, approved === navigation else { return }
        approvedNewWindowURL = nil
        approvedNewWindowNavigation = nil
    }

    private func reportFailure(_ error: Error) {
        let nsError = error as NSError
        // NSURLErrorCancelled (-999) is the normal outcome of a cancelled policy decision or a superseded load.
        if nsError.domain == NSURLErrorDomain && nsError.code == NSURLErrorCancelled {
            return
        }

        emit(.failed, text: nsError.localizedDescription, num: Double(nsError.code))
    }
}
