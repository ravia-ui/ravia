using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.WebView.Apple;

/// <summary>
/// <see cref="IWebViewService"/> backed by <c>WKWebView</c> through the Swift <c>RaviaWebViewApple</c> framework.
/// Views are hosted as interactive overlays (<see cref="NativeHostLayer.InteractiveOverlay"/>); events arrive on the
/// main thread from WebKit KVO/delegates (no polling).
/// </summary>
public sealed class AppleWebViewService : IWebViewService
{
    private static int s_constructed;
    private readonly bool _available;

    /// <summary>Creates the service and registers the framework resolver.</summary>
    public AppleWebViewService()
    {
        _ = Interlocked.Increment(ref s_constructed);
        AppleWebViewNativeMethods.EnsureResolverRegistered();
        _available = AppleWebViewNativeMethods.IsNativeLibraryAvailable();
    }

    /// <summary>Number of service instances constructed in this process (tests: registration must stay lazy).</summary>
    internal static int ConstructedCount => Volatile.Read(ref s_constructed);

    /// <inheritdoc />
    public bool IsSupported => _available;

    /// <inheritdoc />
    public WebViewCapabilities Capabilities =>
        _available
            ? WebViewCapabilities.Bridge | WebViewCapabilities.BridgeFrameIsolation | WebViewCapabilities.Inspectable
            : WebViewCapabilities.None;

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public IWebViewInstance Create(in WebViewOptions options, IWebViewEventSink sink) => new AppleWebViewInstance(in options, sink);
}

/// <summary>Interactive overlay surface exposing the <c>WKWebView</c> (<c>NSView*</c>/<c>UIView*</c>) to the host backend.</summary>
public sealed class AppleWebViewSurface : WebViewSurfaceBase
{
    private nint _view;

    /// <inheritdoc />
    public override nint NativeViewHandle => _view;

    internal void SetView(nint view) => _view = view;
}

[ExcludeFromCodeCoverage]
internal sealed unsafe class AppleWebViewInstance : WebViewInstanceBase
{
    private readonly AppleWebViewSurface _surface = new();
    private GCHandle _self;
    private ulong _handle;

    public AppleWebViewInstance(in WebViewOptions options, IWebViewEventSink sink)
        : base(in options, sink)
    {
        _self = GCHandle.Alloc(this);
        string bootstrap = WebViewScript.BuildAppleBootstrapScript(BridgePolicy.Origins);
        bool inspectable = options.InspectableInDebug && IsDebugBuild();
        byte[] ua = Utf8(options.UserAgentSuffix);
        byte[] script = Utf8(bootstrap);
        fixed (byte* uaPtr = ua)
        fixed (byte* scriptPtr = script)
        {
            _handle = AppleWebViewNativeMethods.Create(
                options.JavaScriptEnabled ? 1 : 0,
                uaPtr,
                ua.Length,
                inspectable ? 1 : 0,
                scriptPtr,
                script.Length,
                (nint)(delegate* unmanaged[Cdecl]<nint, int, byte*, int, double, long, void>)&OnEvent,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int, int, int, int, int>)&OnNavigation,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, int, void>)&OnMessage,
                GCHandle.ToIntPtr(_self));
        }

        _surface.SetView(_handle == 0 ? 0 : AppleWebViewNativeMethods.GetView(_handle));
    }

    public override INativeHostSurface Surface => _surface;

    // WKWebView asks decidePolicyFor (→ OnNavigation) for load(URLRequest) too.
    protected override bool PlatformRaisesProgrammaticNavigationPolicy => true;

    protected override void NavigateCore(string absoluteUrl)
    {
        byte[] url = Utf8(absoluteUrl);
        fixed (byte* p = url)
        {
            _ = AppleWebViewNativeMethods.Navigate(_handle, p, url.Length);
        }
    }

    protected override void LoadHtmlCore(string html, string? baseUrl)
    {
        byte[] body = Utf8(html);
        byte[] baseBytes = Utf8(baseUrl);
        fixed (byte* p = body)
        fixed (byte* b = baseBytes)
        {
            _ = AppleWebViewNativeMethods.LoadHtml(_handle, p, body.Length, b, baseBytes.Length);
        }
    }

    protected override void GoBackCore() => _ = AppleWebViewNativeMethods.GoBack(_handle);

    protected override void GoForwardCore() => _ = AppleWebViewNativeMethods.GoForward(_handle);

    protected override void ReloadCore() => _ = AppleWebViewNativeMethods.Reload(_handle);

    protected override void StopCore() => _ = AppleWebViewNativeMethods.Stop(_handle);

    protected override void EvaluateCore(string script, long requestId)
    {
        byte[] bytes = Utf8(script);
        fixed (byte* p = bytes)
        {
            if (AppleWebViewNativeMethods.Evaluate(_handle, p, bytes.Length, requestId) != 0)
            {
                OnScriptCompleted(requestId, succeeded: false, "native web view unavailable");
            }
        }
    }

    protected override void RunScriptCore(string script)
    {
        byte[] bytes = Utf8(script);
        fixed (byte* p = bytes)
        {
            _ = AppleWebViewNativeMethods.PostMessage(_handle, p, bytes.Length);
        }
    }

    protected override void DisposeCore()
    {
        ulong handle = _handle;
        _handle = 0;
        _surface.SetView(0);
        if (handle != 0)
        {
            AppleWebViewNativeMethods.Destroy(handle);
        }

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    private static bool IsDebugBuild() =>
#if DEBUG
        true;
#else
        false;
#endif

    private static byte[] Utf8(string? value) => string.IsNullOrEmpty(value) ? [] : Encoding.UTF8.GetBytes(value);

    private static string Decode(byte* utf8, int length) =>
        utf8 == null || length <= 0 ? string.Empty : Encoding.UTF8.GetString(utf8, length);

    private static AppleWebViewInstance? From(nint userData)
    {
        if (userData == 0)
        {
            return null;
        }

        GCHandle handle = GCHandle.FromIntPtr(userData);
        return handle.IsAllocated ? handle.Target as AppleWebViewInstance : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(nint userData, int kind, byte* utf8, int length, double number, long requestId)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null || self.IsDisposed)
            {
                return;
            }

            switch (kind)
            {
                case 0:
                    self.OnUrlChanged(Decode(utf8, length));
                    break;
                case 1:
                    self.OnTitleChanged(Decode(utf8, length));
                    break;
                case 2:
                    self.OnProgressChanged(number);
                    break;
                case 3:
                    self.OnLoadingChanged(number != 0);
                    break;
                case 4:
                    self.OnHistoryChanged(number != 0, self.CanGoForward);
                    break;
                case 5:
                    self.OnHistoryChanged(self.CanGoBack, number != 0);
                    break;
                case 6:
                    self.OnLoadFinished(Decode(utf8, length));
                    break;
                case 7:
                    self.OnLoadFailed(Decode(utf8, length), (int)number);
                    break;
                case 8:
                    self.OnScriptCompleted(requestId, succeeded: true, Decode(utf8, length));
                    break;
                case 9:
                    self.OnScriptCompleted(requestId, succeeded: false, Decode(utf8, length));
                    break;
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary (app handlers run inside this callback).
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnNavigation(nint userData, byte* url, int length, int kind, int isMainFrame, int isNewWindow)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null || self.IsDisposed)
            {
                return 0;
            }

            WebViewNavigationType type = AppleWebViewNativeMethods.MapNavigationKind(kind, isNewWindow != 0);
            return self.OnNavigationRequested(Decode(url, length), type, isMainFrame != 0) ? 1 : 0;
        }
        catch
        {
            // A throwing OnNavigating handler must not abort the process; fail closed (cancel the navigation).
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMessage(nint userData, byte* origin, int originLength, byte* body, int bodyLength, int isMainFrame)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null || self.IsDisposed)
            {
                return;
            }

            _ = self.OnBridgeMessage(Decode(origin, originLength), Decode(body, bodyLength), isMainFrame != 0);
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary (app handlers run inside this callback).
        }
    }
}

/// <summary>Registration helpers for the Apple <c>WKWebView</c> adapter.</summary>
public static class AppleWebViewPluginExtensions
{
    /// <summary>Registers <see cref="AppleWebViewService"/> as the default <see cref="IWebViewService"/>.</summary>
    public static RaviaAppBuilder UseAppleWebView(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AppleWebViewPlugin());
    }

    /// <summary>
    /// Registers <see cref="AppleWebViewService"/> directly on a host-composed bridge (desktop heads), as a lazy factory so
    /// WebKit and the framework load on the first <c>&lt;WebView&gt;</c>, not at startup.
    /// </summary>
    public static RaviaBridgeServices RegisterAppleWebView(this RaviaBridgeServices bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        bridge.RegisterOrUpdateDefault<IWebViewService>(static () => new AppleWebViewService(), ownsLifetime: false);
        return bridge;
    }

    private sealed class AppleWebViewPlugin : IRaviaPlugin
    {
        public void Register(RaviaPluginContext context) =>
            context.Bridge.RegisterOrUpdateDefault<IWebViewService>(static () => new AppleWebViewService(), ownsLifetime: false);
    }
}
