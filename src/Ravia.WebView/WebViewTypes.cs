using Ravia.Bridge;

namespace Ravia.WebView;

/// <summary>Capabilities reported by an <see cref="IWebViewService"/>.</summary>
[Flags]
public enum WebViewCapabilities : byte
{
    /// <summary>No optional capability.</summary>
    None = 0,

    /// <summary>The page → native string bridge (<c>window.ravia.postMessage</c>) is available.</summary>
    Bridge = 1,

    /// <summary>Bridge messages carry a trustworthy frame/origin (main-frame, exact-origin delivery).</summary>
    BridgeFrameIsolation = 2,

    /// <summary>The web view can be attached to the platform web inspector in Debug builds.</summary>
    Inspectable = 4,
}

/// <summary>Kind of navigation reported to <see cref="WebView.OnNavigating"/>.</summary>
public enum WebViewNavigationType : byte
{
    /// <summary>Programmatic, redirect, or otherwise unclassified navigation.</summary>
    Other = 0,

    /// <summary>The user activated a link.</summary>
    LinkActivated = 1,

    /// <summary>A form was submitted.</summary>
    FormSubmitted = 2,

    /// <summary>Back/forward history navigation.</summary>
    BackForward = 3,

    /// <summary>Reload.</summary>
    Reload = 4,

    /// <summary>A form was resubmitted.</summary>
    FormResubmitted = 5,

    /// <summary><c>window.open</c> / <c>target=_blank</c>; loads in the same view unless cancelled.</summary>
    NewWindow = 6,
}

/// <summary>Outcome of <see cref="WebViewNavigationPolicy.Evaluate(Uri, bool)"/>.</summary>
public enum WebViewNavigationDecision : byte
{
    /// <summary>Allowed by policy (unless the app cancels).</summary>
    Allow = 0,

    /// <summary>Always cancelled (<c>file:</c>, top-level <c>javascript:</c>, <c>intent:</c>, malformed URLs).</summary>
    Cancel = 1,

    /// <summary>Custom scheme: cancelled unless the app calls <see cref="WebViewNavigatingArgs.AllowCustomScheme"/>.</summary>
    AskApp = 2,
}

/// <summary>Cookie storage and transmission policy for a native web view.</summary>
public enum WebViewCookiePolicy : byte
{
    /// <summary>Platform default cookie policy.</summary>
    Default = 0,

    /// <summary>Allow first-party cookies while blocking third-party cookies.</summary>
    BlockThirdParty = 1,

    /// <summary>Block all cookies.</summary>
    BlockAll = 2,
}

/// <summary>Controls whether a 1-shot frozen snapshot backdrop is rendered while an <c>OverlayPortal</c> occludes <see cref="WebView"/>.</summary>
public enum WebViewOcclusionSnapshotMode : byte
{
    /// <summary>No snapshot capture; render the flat surface fill while occluded.</summary>
    Disabled = 0,

    /// <summary>Capture a single capped (<c>≤ 1024</c> px) frozen frame on occlusion entry and release it immediately on un-occlude/resize/background/memory-pressure/unmount.</summary>
    OneShot = 1,
}

/// <summary>Site data categories cleared by <see cref="IWebViewInstance.ClearSiteDataAsync"/>.</summary>
[Flags]
public enum WebViewSiteDataKinds : byte
{
    /// <summary>Clear nothing.</summary>
    None = 0,

    /// <summary>HTTP cookies.</summary>
    Cookies = 1,

    /// <summary>HTTP/memory/disk caches.</summary>
    Cache = 2,

    /// <summary>Web storage (<c>localStorage</c>, <c>sessionStorage</c>, IndexedDB, WebSQL, service worker registrations).</summary>
    Storage = 4,

    /// <summary>Navigation back/forward history where supported.</summary>
    History = 8,

    /// <summary>All site data categories.</summary>
    All = Cookies | Cache | Storage | History,
}

/// <summary>Creation options for a native web view instance.</summary>
/// <param name="JavaScriptEnabled">Enables page JavaScript (the bridge requires it).</param>
/// <param name="UserAgentSuffix">Optional application name appended to the platform user agent.</param>
/// <param name="InspectableInDebug">Allows the platform inspector in Debug builds only.</param>
/// <param name="AllowedBridgeOrigins">Exact <c>scheme://host[:port]</c> origins allowed to use the bridge; empty disables it.</param>
/// <param name="Ephemeral">When <c>true</c>, uses a non-persistent data store where supported (Apple <c>WKWebsiteDataStore.nonPersistent()</c>).</param>
/// <param name="CookiePolicy">Cookie policy applied to the web view.</param>
/// <param name="OcclusionSnapshot">Whether to capture a 1-shot frozen snapshot backdrop on occlusion.</param>
/// <param name="AssetBundles">Optional local <c>ravia-asset://{packageId}</c> bundles hosted zero-reflection for this view.</param>
public readonly record struct WebViewOptions(
    bool JavaScriptEnabled = true,
    string? UserAgentSuffix = null,
    bool InspectableInDebug = true,
    IReadOnlyList<string>? AllowedBridgeOrigins = null,
    bool Ephemeral = false,
    WebViewCookiePolicy CookiePolicy = WebViewCookiePolicy.Default,
    WebViewOcclusionSnapshotMode OcclusionSnapshot = WebViewOcclusionSnapshotMode.Disabled,
    IReadOnlyList<IWebViewAssetBundle>? AssetBundles = null)
{
    /// <summary>Creates options with JavaScript enabled, no user-agent suffix, Debug inspection and no bridge.</summary>
    public WebViewOptions()
        : this(JavaScriptEnabled: true)
    {
    }
}

/// <summary>Result of a completed or failed main-frame navigation.</summary>
/// <param name="Url">Final URL, when known.</param>
/// <param name="Succeeded">True when the load finished.</param>
/// <param name="Error">Platform error description for failures.</param>
/// <param name="ErrorCode">Platform error code for failures (<c>0</c> on success).</param>
public readonly record struct WebViewNavigationResult(Uri? Url, bool Succeeded, string? Error = null, int ErrorCode = 0);

/// <summary>A string message posted by an allowlisted main-frame page through <c>window.ravia.postMessage</c>.</summary>
/// <param name="Origin">Normalized <c>scheme://host[:port]</c> origin of the sender.</param>
/// <param name="Body">Message body (UX hints only; never an authoritative completion signal).</param>
public readonly record struct WebViewMessage(string Origin, string Body);

/// <summary>Result of <see cref="IWebViewInstance.EvaluateJavaScriptAsync"/>.</summary>
/// <param name="Succeeded">True when the script ran without throwing.</param>
/// <param name="Json">JSON-encoded result value (<c>null</c> literal for <c>undefined</c>).</param>
/// <param name="Error">Error description when the script threw or the view was disposed.</param>
public readonly record struct WebViewScriptResult(bool Succeeded, string? Json, string? Error = null);

/// <summary>
/// Synchronous navigation request passed to <see cref="IWebViewEventSink.OnNavigating"/> and
/// <see cref="WebView.OnNavigating"/>. One instance is reused per web view (0 B per navigation for the args object); a request raised re-entrantly from
/// inside <c>OnNavigating</c> gets its own instance.
/// </summary>
public sealed class WebViewNavigatingArgs
{
    /// <summary>Parsed target URL (<c>about:blank</c> when the raw URL could not be parsed; such requests are cancelled).</summary>
    public Uri Url { get; private set; } = WebViewNavigationPolicy.AboutBlank;

    /// <summary>Raw URL string reported by the platform.</summary>
    public string RawUrl { get; private set; } = "about:blank";

    /// <summary>Navigation kind.</summary>
    public WebViewNavigationType Type { get; private set; }

    /// <summary>True when the navigation targets the main frame.</summary>
    public bool IsMainFrame { get; private set; } = true;

    /// <summary>True when the raw URL parsed as an absolute URI.</summary>
    public bool IsWellFormed { get; private set; }

    /// <summary>Set to <c>true</c> to cancel the navigation (e.g. after capturing a <c>myapp://3ds-complete</c> return URL).</summary>
    public bool Cancel { get; set; }

    /// <summary>True after <see cref="AllowCustomScheme"/> was called for this request.</summary>
    public bool CustomSchemeAllowed { get; private set; }

    /// <summary>Allows this request even though its scheme is not <c>http</c>/<c>https</c>/<c>about</c>.</summary>
    public void AllowCustomScheme() => CustomSchemeAllowed = true;

    /// <summary>Resets the reused args for a new request (called by platform adapters on the UI thread).</summary>
    public void Prepare(string rawUrl, WebViewNavigationType type, bool isMainFrame)
    {
        RawUrl = rawUrl ?? string.Empty;
        IsWellFormed = Uri.TryCreate(RawUrl, UriKind.Absolute, out Uri? parsed);
        Url = parsed ?? WebViewNavigationPolicy.AboutBlank;
        Type = type;
        IsMainFrame = isMainFrame;
        Cancel = false;
        CustomSchemeAllowed = false;
    }
}

/// <summary>
/// Base class for platform web view surfaces: an interactive <see cref="NativeHostLayer.InteractiveOverlay"/>
/// <see cref="INativeHostSurface"/> whose <see cref="NodeKey"/> is stamped by <see cref="WebView"/> before rendering
/// and whose occlusion transitions forward zero-GC to <see cref="IWebViewOcclusionSink"/>.
/// </summary>
public abstract class WebViewSurfaceBase : INativeHostSurface, INativeHostLayerSurface, INativeOverlayOcclusionListener
{
    private IWebViewOcclusionSink? _occlusionSink;

    /// <inheritdoc />
    public NativeHostLayer Layer => NativeHostLayer.InteractiveOverlay;

    /// <inheritdoc />
    public virtual nint NativeViewHandle => 0;

    /// <inheritdoc />
    public ulong NodeKey { get; set; }

    /// <summary>Last placement reported by the native host manager.</summary>
    public NativeHostPlacement LastPlacement { get; private set; }

    /// <summary>True while an <c>OverlayPortal</c> is currently occluding this surface.</summary>
    public bool IsOccluded { get; private set; }

    /// <inheritdoc />
    public bool IsOcclusionSnapshotPending => IsOccluded && (_occlusionSink?.IsOcclusionSnapshotPending ?? false);

    /// <summary>Number of <see cref="OnAttached"/> calls (diagnostics/tests).</summary>
    public int AttachCount { get; private set; }

    /// <summary>Number of <see cref="OnDetached"/> calls (diagnostics/tests).</summary>
    public int DetachCount { get; private set; }

    /// <summary>Wires the owning <see cref="WebView"/> occlusion sink without delegate allocations (0 B GC).</summary>
    internal void SetOcclusionSink(IWebViewOcclusionSink? sink) => _occlusionSink = sink;

    /// <inheritdoc />
    public virtual void OnAttached(nint parentContainerHandle) => AttachCount++;

    /// <inheritdoc />
    public virtual void OnPlacementUpdated(in NativeHostPlacement placement)
    {
        NativeHostPlacement previous = LastPlacement;
        LastPlacement = placement;
        if (IsOccluded &&
            (previous.Width != placement.Width ||
             previous.Height != placement.Height ||
             previous.DpiScale != placement.DpiScale))
        {
            _occlusionSink?.OnSurfaceResizedWhileOccluded(in placement);
        }
    }

    /// <inheritdoc />
    public virtual void OnDetached()
    {
        DetachCount++;
        if (IsOccluded)
        {
            IsOccluded = false;
            _occlusionSink?.OnSurfaceOcclusionChanged(false);
        }
    }

    /// <inheritdoc />
    public virtual void OnOcclusionChanged(bool occluded)
    {
        if (IsOccluded == occluded)
        {
            return;
        }

        IsOccluded = occluded;
        _occlusionSink?.OnSurfaceOcclusionChanged(occluded);
    }
}
