using System.Diagnostics.CodeAnalysis;
using Android.Views;
using Ravia.Bridge;
using Ravia.Host.Android;

namespace Ravia.WebView.Android;

/// <summary>
/// <see cref="IWebViewService"/> backed by the framework <c>android.webkit.WebView</c> (bare <c>Activity</c>, zero
/// <c>Microsoft.Maui.Controls</c>). The page → native bridge uses AndroidX WebKit
/// <c>WebViewCompat.addWebMessageListener</c> with exact-origin rules; when the installed WebView lacks
/// <c>WEB_MESSAGE_LISTENER</c> the bridge is simply unavailable (no <c>addJavascriptInterface</c> fallback).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidWebViewService : IWebViewService
{
    private readonly IAndroidHostHooks? _hooks;

    /// <summary>Creates the service bound to the host activity hooks.</summary>
    public AndroidWebViewService(IAndroidHostHooks? hooks)
    {
        _hooks = hooks;
    }

    /// <inheritdoc />
    public bool IsSupported => _hooks?.CurrentActivity is not null;

    /// <inheritdoc />
    public WebViewCapabilities Capabilities =>
        !IsSupported
            ? WebViewCapabilities.None
            : AndroidX.WebKit.WebViewFeature.IsFeatureSupported(AndroidX.WebKit.WebViewFeature.WebMessageListener)
                ? WebViewCapabilities.Bridge | WebViewCapabilities.BridgeFrameIsolation | WebViewCapabilities.Inspectable
                : WebViewCapabilities.Inspectable;

    /// <inheritdoc />
    public IWebViewInstance Create(in WebViewOptions options, IWebViewEventSink sink)
    {
        Activity activity = _hooks?.CurrentActivity
            ?? throw new InvalidOperationException("AndroidWebViewService requires a running AndroidRaviaActivity.");
        return new AndroidWebViewInstance(in options, sink, activity, _hooks);
    }
}

/// <summary>Interactive overlay surface exposing the managed <c>android.webkit.WebView</c> to the host backend.</summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidWebViewSurface : WebViewSurfaceBase, IAndroidNativeHostSurface
{
    internal AndroidWebViewSurface(View view)
    {
        NativeView = view;
    }

    /// <inheritdoc />
    public View? NativeView { get; internal set; }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.WebView.Android</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
[ExcludeFromCodeCoverage]
public sealed class AndroidWebViewPlugin : IRaviaPlugin
{
    /// <summary>Initializes a new <see cref="AndroidWebViewPlugin"/> instance.</summary>
    public AndroidWebViewPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.HostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
        context.Bridge.RegisterOrUpdateDefault<IWebViewService>(() => new AndroidWebViewService(hooks), ownsLifetime: false);
    }
}

/// <summary>Registration helpers for the Android WebView adapter.</summary>
[ExcludeFromCodeCoverage]
public static class AndroidWebViewPluginExtensions
{
    /// <summary>Registers <see cref="AndroidWebViewService"/> as the default <see cref="IWebViewService"/>.</summary>
    public static RaviaAppBuilder UseAndroidWebView(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new AndroidWebViewPlugin());
    }

    /// <summary>Registers <see cref="AndroidWebViewService"/> directly on a host-composed bridge (<c>BridgeFactory</c> heads).</summary>
    public static RaviaBridgeServices RegisterAndroidWebView(this RaviaBridgeServices bridge, IBridgeHostContext hostContext)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(hostContext);
        _ = hostContext.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
        bridge.RegisterOrUpdateDefault<IWebViewService>(() => new AndroidWebViewService(hooks), ownsLifetime: false);
        return bridge;
    }
}
