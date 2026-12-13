import CoreGraphics
import Foundation
import WebKit
#if os(macOS)
import AppKit
#else
import UIKit
#endif

/// `WKURLSchemeHandler` serving `ravia-asset://{packageId}/...` with proper `HTTPURLResponse` headers
/// (`Content-Type`, `Content-Length`, exact-origin CORS, `X-Content-Type-Options: nosniff`) so WebKit ES modules
/// and `fetch()` succeed cleanly, while tracking `stop(_:)` and guarding `destroyed` against freed `GCHandle` UB.
final class RaviaAssetSchemeHandler: NSObject, WKURLSchemeHandler {
    static let scheme = "ravia-asset"

    weak var host: RaviaWebViewHost?
    private var activeTasks: [UInt64: WKURLSchemeTask] = [:]
    private var nextTaskId: UInt64 = 1

    func webView(_ webView: WKWebView, start urlSchemeTask: WKURLSchemeTask) {
        guard let host = host, !host.destroyed, let callback = host.assetCallback else {
            finishSynthetic(task: urlSchemeTask, statusCode: 404, contentType: "text/plain; charset=utf-8", corsOrigin: "", data: nil, declaredLength: 0)
            return
        }

        let taskId = nextTaskId
        nextTaskId &+= 1
        if nextTaskId == 0 { nextTaskId = 1 }
        activeTasks[taskId] = urlSchemeTask

        let urlText = urlSchemeTask.request.url?.absoluteString ?? ""
        let method = urlSchemeTask.request.httpMethod ?? "GET"
        let secFetchSite = urlSchemeTask.request.value(forHTTPHeaderField: "Sec-Fetch-Site") ?? ""

        withRaviaUtf8(urlText) { uPtr, uLen in
            withRaviaUtf8(method) { mPtr, mLen in
                withRaviaUtf8(secFetchSite) { sPtr, sLen in
                    callback(host.userData, taskId, uPtr, uLen, mPtr, mLen, sPtr, sLen)
                }
            }
        }

        // If managed code caught an exception before calling ravia_webview_apple_respond_asset, finish cleanly so WebKit never hangs.
        if let leftover = activeTasks.removeValue(forKey: taskId) {
            finishSynthetic(task: leftover, statusCode: 500, contentType: "text/plain; charset=utf-8", corsOrigin: "", data: nil, declaredLength: 0)
        }
    }

    func webView(_ webView: WKWebView, stop urlSchemeTask: WKURLSchemeTask) {
        let targetId = ObjectIdentifier(urlSchemeTask as AnyObject)
        if let key = activeTasks.first(where: { ObjectIdentifier($0.value as AnyObject) == targetId })?.key {
            activeTasks.removeValue(forKey: key)
        }
    }

    func respond(
        taskId: UInt64,
        statusCode: Int32,
        contentType: String,
        corsOrigin: String,
        bytes: UnsafePointer<UInt8>?,
        byteLength: Int32,
        declaredLength: Int64
    ) -> Int32 {
        guard let host = host, !host.destroyed, let task = activeTasks.removeValue(forKey: taskId) else {
            return -1
        }

        let data: Data? = (bytes != nil && byteLength > 0) ? Data(bytes: bytes!, count: Int(byteLength)) : nil
        let len = declaredLength >= 0 ? declaredLength : Int64(max(0, byteLength))
        finishSynthetic(
            task: task,
            statusCode: Int(statusCode),
            contentType: contentType.isEmpty ? "application/octet-stream" : contentType,
            corsOrigin: corsOrigin,
            data: data,
            declaredLength: len)
        return 0
    }

    func cancelAll() {
        activeTasks.removeAll()
    }

    private func finishSynthetic(
        task: WKURLSchemeTask,
        statusCode: Int,
        contentType: String,
        corsOrigin: String,
        data: Data?,
        declaredLength: Int64
    ) {
        let url = task.request.url ?? URL(string: "ravia-asset://invalid/")!
        var headers: [String: String] = [
            "Content-Type": contentType,
            "Content-Length": String(max(0, declaredLength)),
            "X-Content-Type-Options": "nosniff",
            "Cache-Control": "no-store",
        ]
        if !corsOrigin.isEmpty {
            headers["Access-Control-Allow-Origin"] = corsOrigin
            headers["Vary"] = "Origin"
        }

        if let response = HTTPURLResponse(
            url: url,
            statusCode: statusCode,
            httpVersion: "HTTP/1.1",
            headerFields: headers) {
            task.didReceive(response)
        } else {
            task.didReceive(URLResponse(url: url, mimeType: contentType, expectedContentLength: Int(max(0, declaredLength)), textEncodingName: nil))
        }

        if let data = data, !data.isEmpty {
            task.didReceive(data)
        }

        task.didFinish()
    }
}

/// Process-static cache of compiled `WKContentRuleList`s for `WebViewCookiePolicy` (iOS 11+ / macOS 10.13+).
enum RaviaCookieRuleCache {
    private static var compiled: [Int32: WKContentRuleList] = [:]

    static func cached(policy: Int32) -> WKContentRuleList? {
        compiled[policy]
    }

    static func load(policy: Int32, completion: @escaping (WKContentRuleList?) -> Void) {
        if let existing = compiled[policy] {
            completion(existing)
            return
        }

        let identifier: String
        let rulesJson: String
        switch policy {
        case 1: // BlockThirdParty
            identifier = "dev.raviaui.webview.cookies.block-third-party"
            rulesJson = "[{\"trigger\":{\"url-filter\":\".*\",\"load-type\":[\"third-party\"]},\"action\":{\"type\":\"block-cookies\"}}]"
        case 2: // BlockAll
            identifier = "dev.raviaui.webview.cookies.block-all"
            rulesJson = "[{\"trigger\":{\"url-filter\":\".*\"},\"action\":{\"type\":\"block-cookies\"}}]"
        default:
            completion(nil)
            return
        }

        guard let store = WKContentRuleListStore.default() else {
            completion(nil)
            return
        }

        store.compileContentRuleList(forIdentifier: identifier, encodedContentRuleList: rulesJson) { list, _ in
            if let list = list {
                compiled[policy] = list
            }

            completion(list)
        }
    }
}

extension RaviaWebViewHost {
    /// Captures a 1-shot occlusion snapshot using `afterScreenUpdates = false` (committed WebContent frame) capped
    /// at `maxEdgePx` (`<= 1024` px) longest edge in premultiplied RGBA8, guarded by `!destroyed`.
    func takeSnapshot(requestId: Int64, maxEdgePx: Int32) {
        guard !destroyed else { return }
        let bounds = webView.bounds
        guard bounds.width > 0, bounds.height > 0 else {
            deliverSnapshot(requestId: requestId, bytes: nil, byteLength: 0, width: 0, height: 0)
            return
        }

        let cap = max(1, min(Int(maxEdgePx), 1024))
#if os(macOS)
        let scale = Double(webView.window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 1.0)
#else
        let scale = Double(webView.window?.screen.scale ?? webView.contentScaleFactor)
#endif
        let safeScale = scale > 0 ? scale : 1.0
        let srcW = Double(bounds.width) * safeScale
        let srcH = Double(bounds.height) * safeScale
        let maxSide = max(srcW, srcH)
        let factor = maxSide > Double(cap) ? Double(cap) / maxSide : 1.0
        let targetW = max(1, min(cap, Int((srcW * factor).rounded())))

        let config = WKSnapshotConfiguration()
        config.rect = bounds
        config.afterScreenUpdates = false
        config.snapshotWidth = NSNumber(value: max(1.0, Double(targetW) / safeScale))

        webView.takeSnapshot(with: config) { [weak self] image, _ in
            guard let self = self, !self.destroyed else { return }
            guard let image = image, let cgImage = self.extractCGImage(image) else {
                self.deliverSnapshot(requestId: requestId, bytes: nil, byteLength: 0, width: 0, height: 0)
                return
            }

            let imgW = Double(cgImage.width)
            let imgH = Double(cgImage.height)
            guard imgW > 0, imgH > 0 else {
                self.deliverSnapshot(requestId: requestId, bytes: nil, byteLength: 0, width: 0, height: 0)
                return
            }

            let imgMax = max(imgW, imgH)
            let imgScale = imgMax > Double(cap) ? Double(cap) / imgMax : 1.0
            let outW = max(1, min(cap, Int((imgW * imgScale).rounded())))
            let outH = max(1, min(cap, Int((imgH * imgScale).rounded())))
            let bytesPerRow = outW * 4
            let totalBytes = bytesPerRow * outH

            var pixels = [UInt8](repeating: 0, count: totalBytes)
            let colorSpace = CGColorSpaceCreateDeviceRGB()
            let bitmapInfo = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
            let drawn = pixels.withUnsafeMutableBytes { rawBuf -> Bool in
                guard let base = rawBuf.baseAddress,
                      let ctx = CGContext(
                        data: base,
                        width: outW,
                        height: outH,
                        bitsPerComponent: 8,
                        bytesPerRow: bytesPerRow,
                        space: colorSpace,
                        bitmapInfo: bitmapInfo) else {
                    return false
                }

                ctx.interpolationQuality = .medium
                ctx.draw(cgImage, in: CGRect(x: 0, y: 0, width: outW, height: outH))
                return true
            }

            guard !self.destroyed else { return }
            if drawn {
                pixels.withUnsafeBufferPointer { buf in
                    self.deliverSnapshot(
                        requestId: requestId,
                        bytes: buf.baseAddress,
                        byteLength: Int32(totalBytes),
                        width: Int32(outW),
                        height: Int32(outH))
                }
            } else {
                self.deliverSnapshot(requestId: requestId, bytes: nil, byteLength: 0, width: 0, height: 0)
            }
        }
    }

    /// Removes website data matching `kindsMask` (`1=Cookies, 2=Cache, 4=Storage, 8=History`), guarded by `!destroyed`.
    func clearSiteData(requestId: Int64, kindsMask: Int32) {
        guard !destroyed else { return }
        var types = Set<String>()
        if (kindsMask & 1) != 0 {
            types.insert(WKWebsiteDataTypeCookies)
        }
        if (kindsMask & 2) != 0 {
            types.insert(WKWebsiteDataTypeDiskCache)
            types.insert(WKWebsiteDataTypeMemoryCache)
            types.insert(WKWebsiteDataTypeFetchCache)
        }
        if (kindsMask & 4) != 0 {
            types.insert(WKWebsiteDataTypeLocalStorage)
            types.insert(WKWebsiteDataTypeSessionStorage)
            types.insert(WKWebsiteDataTypeIndexedDBDatabases)
            types.insert(WKWebsiteDataTypeWebSQLDatabases)
            types.insert(WKWebsiteDataTypeServiceWorkerRegistrations)
        }
        if (kindsMask & 8) != 0 {
            types.insert(WKWebsiteDataTypeOfflineWebApplicationCache)
        }

        if types.isEmpty {
            deliverClearSiteData(requestId: requestId)
            return
        }

        webView.configuration.websiteDataStore.removeData(ofTypes: types, modifiedSince: .distantPast) { [weak self] in
            guard let self = self, !self.destroyed else { return }
            self.deliverClearSiteData(requestId: requestId)
        }
    }

    private func deliverSnapshot(requestId: Int64, bytes: UnsafePointer<UInt8>?, byteLength: Int32, width: Int32, height: Int32) {
        guard !destroyed, let callback = snapshotCallback else { return }
        callback(userData, requestId, bytes, byteLength, width, height)
    }

    private func deliverClearSiteData(requestId: Int64) {
        guard !destroyed, let callback = clearDataCallback else { return }
        callback(userData, requestId)
    }

#if os(macOS)
    private func extractCGImage(_ image: NSImage) -> CGImage? {
        image.cgImage(forProposedRect: nil, context: nil, hints: nil)
    }
#else
    private func extractCGImage(_ image: UIImage) -> CGImage? {
        image.cgImage
    }
#endif
}
