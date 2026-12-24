using System.Buffers;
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
    private readonly Dictionary<long, (TaskCompletionSource<WebViewSnapshotResult?> Tcs, CancellationTokenRegistration Reg)> _pendingSnapshots = [];
    private readonly Dictionary<long, (TaskCompletionSource Tcs, CancellationTokenRegistration Reg)> _pendingClears = [];
    private GCHandle _self;
    private ulong _handle;
    private long _nextAsyncId;

    public AppleWebViewInstance(in WebViewOptions options, IWebViewEventSink sink)
        : base(in options, sink)
    {
        _self = GCHandle.Alloc(this);
        string bootstrap = WebViewScript.BuildAppleBootstrapScript(BridgePolicy.Origins);
        bool inspectable = options.InspectableInDebug && IsDebugBuild();
        bool hasAssetBundles = AssetBundles.Count > 0;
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
                options.Ephemeral ? 1 : 0,
                (int)options.CookiePolicy,
                hasAssetBundles ? 1 : 0,
                scriptPtr,
                script.Length,
                (nint)(delegate* unmanaged[Cdecl]<nint, int, byte*, int, double, long, void>)&OnEvent,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int, int, int, int, int>)&OnNavigation,
                (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, int, void>)&OnMessage,
                hasAssetBundles
                    ? (nint)(delegate* unmanaged[Cdecl]<nint, ulong, byte*, int, byte*, int, byte*, int, void>)&OnAssetRequest
                    : 0,
                (nint)(delegate* unmanaged[Cdecl]<nint, long, byte*, int, int, int, void>)&OnSnapshotCompleted,
                (nint)(delegate* unmanaged[Cdecl]<nint, long, void>)&OnClearSiteDataCompleted,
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

    protected override ValueTask ClearSiteDataCoreAsync(WebViewSiteDataKinds kinds, CancellationToken cancellationToken)
    {
        if (_handle == 0 || IsDisposed || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.CompletedTask;
        }

        long id = ++_nextAsyncId;
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => _ = ((TaskCompletionSource)state!).TrySetResult(), tcs)
            : default;
        _pendingClears[id] = (tcs, reg);

        if (AppleWebViewNativeMethods.ClearSiteData(_handle, id, (int)kinds) != 0)
        {
            if (_pendingClears.Remove(id, out (TaskCompletionSource Tcs, CancellationTokenRegistration Reg) entry))
            {
                entry.Reg.Dispose();
                _ = entry.Tcs.TrySetResult();
            }
        }

        return new ValueTask(tcs.Task);
    }

    protected override ValueTask<WebViewSnapshotResult?> CaptureOcclusionSnapshotCoreAsync(
        int maxEdgePx,
        CancellationToken cancellationToken)
    {
        if (_handle == 0 || IsDisposed || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<WebViewSnapshotResult?>(null);
        }

        long id = ++_nextAsyncId;
        var tcs = new TaskCompletionSource<WebViewSnapshotResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(static state => _ = ((TaskCompletionSource<WebViewSnapshotResult?>)state!).TrySetResult(null), tcs)
            : default;
        _pendingSnapshots[id] = (tcs, reg);

        if (AppleWebViewNativeMethods.TakeSnapshot(_handle, id, maxEdgePx) != 0)
        {
            if (_pendingSnapshots.Remove(id, out (TaskCompletionSource<WebViewSnapshotResult?> Tcs, CancellationTokenRegistration Reg) entry))
            {
                entry.Reg.Dispose();
                _ = entry.Tcs.TrySetResult(null);
            }
        }

        return new ValueTask<WebViewSnapshotResult?>(tcs.Task);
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

        foreach ((TaskCompletionSource<WebViewSnapshotResult?> Tcs, CancellationTokenRegistration Reg) pending in _pendingSnapshots.Values)
        {
            pending.Reg.Dispose();
            _ = pending.Tcs.TrySetResult(null);
        }

        _pendingSnapshots.Clear();

        foreach ((TaskCompletionSource Tcs, CancellationTokenRegistration Reg) pending in _pendingClears.Values)
        {
            pending.Reg.Dispose();
            _ = pending.Tcs.TrySetResult();
        }

        _pendingClears.Clear();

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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAssetRequest(
        nint userData,
        ulong taskId,
        byte* urlUtf8,
        int urlLength,
        byte* methodUtf8,
        int methodLength,
        byte* secFetchSiteUtf8,
        int secFetchSiteLength)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null || self.IsDisposed || self._handle == 0)
            {
                return;
            }

            string rawUrl = Decode(urlUtf8, urlLength);
            string method = Decode(methodUtf8, methodLength);
            string secFetchSite = Decode(secFetchSiteUtf8, secFetchSiteLength);

            if (!WebViewAssetOrigin.TryParseLogicalUrl(rawUrl, out string pkg, out string rawPath))
            {
                SendAssetResponse(self._handle, taskId, 403, "text/plain; charset=utf-8", string.Empty, null, 0, 0);
                return;
            }

            string corsOrigin = WebViewAssetOrigin.FormatLogicalOrigin(pkg);
            WebViewAssetLookupStatus status = self.ResolveAsset(pkg, rawPath, method, secFetchSite, out WebViewAssetResource? resource);
            if (status != WebViewAssetLookupStatus.Ok || resource is null)
            {
                SendAssetResponse(self._handle, taskId, (int)status, "text/plain; charset=utf-8", corsOrigin, null, 0, 0);
                return;
            }

            using (resource)
            {
                if (string.Equals(method, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    SendAssetResponse(self._handle, taskId, 200, resource.ContentType, corsOrigin, null, 0, resource.ContentLength);
                    return;
                }

                // Zero-copy fast path for assembly embedded resources (UnmanagedMemoryStream) and in-memory streams.
                if (resource.Content is UnmanagedMemoryStream ums)
                {
                    long remaining = ums.Length - ums.Position;
                    int len = remaining is > 0 and <= int.MaxValue ? (int)remaining : 0;
                    SendAssetResponse(self._handle, taskId, 200, resource.ContentType, corsOrigin, ums.PositionPointer, len, len);
                    return;
                }

                if (resource.Content is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg))
                {
                    int offset = seg.Offset + (int)ms.Position;
                    int len = seg.Count - (int)ms.Position;
                    fixed (byte* basePtr = seg.Array)
                    {
                        SendAssetResponse(self._handle, taskId, 200, resource.ContentType, corsOrigin, basePtr + offset, len, len);
                    }

                    return;
                }

                // Fallback: stream into zero-LOH UnmanagedByteBuffer (never allocates LOH byte[]).
                int initialCap = resource.ContentLength is > 0 and <= 16 * 1024 * 1024 ? (int)resource.ContentLength : 16 * 1024;
                using var unmanaged = new UnmanagedByteBuffer(initialCap);
                byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
                try
                {
                    int read;
                    while ((read = resource.Content.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        if (!unmanaged.TryAppend(chunk.AsSpan(0, read), 64 * 1024 * 1024))
                        {
                            SendAssetResponse(self._handle, taskId, 413, "text/plain; charset=utf-8", corsOrigin, null, 0, 0);
                            return;
                        }
                    }

                    SendAssetResponse(self._handle, taskId, 200, resource.ContentType, corsOrigin, unmanaged.Pointer, unmanaged.Length, unmanaged.Length);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(chunk);
                }
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary; Swift finishes leftover tasks with 500.
        }
    }

    private static void SendAssetResponse(
        ulong handle,
        ulong taskId,
        int statusCode,
        string contentType,
        string corsOrigin,
        byte* dataPtr,
        int dataLength,
        long declaredLength)
    {
        byte[] ctBytes = Utf8(contentType);
        byte[] corsBytes = Utf8(corsOrigin);
        fixed (byte* ctPtr = ctBytes)
        fixed (byte* corsPtr = corsBytes)
        {
            _ = AppleWebViewNativeMethods.RespondAsset(
                handle,
                taskId,
                statusCode,
                ctPtr,
                ctBytes.Length,
                corsPtr,
                corsBytes.Length,
                dataPtr,
                dataLength,
                declaredLength);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSnapshotCompleted(nint userData, long requestId, byte* rgbaPtr, int byteLength, int width, int height)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null)
            {
                return;
            }

            if (!self._pendingSnapshots.Remove(requestId, out (TaskCompletionSource<WebViewSnapshotResult?> Tcs, CancellationTokenRegistration Reg) entry))
            {
                return;
            }

            entry.Reg.Dispose();
            TaskCompletionSource<WebViewSnapshotResult?> tcs = entry.Tcs;

            if (self.IsDisposed || rgbaPtr == null || byteLength <= 0 || width <= 0 || height <= 0)
            {
                _ = tcs.TrySetResult(null);
                return;
            }

            WebViewSnapshotResult? result = WebViewSnapshotHelper.CopyFromNativeRgba8(
                rgbaPtr,
                byteLength,
                (uint)width,
                (uint)height,
                isPremultiplied: true);
            if (!tcs.TrySetResult(result))
            {
                result?.Dispose();
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnClearSiteDataCompleted(nint userData, long requestId)
    {
        try
        {
            AppleWebViewInstance? self = From(userData);
            if (self is null)
            {
                return;
            }

            if (self._pendingClears.Remove(requestId, out (TaskCompletionSource Tcs, CancellationTokenRegistration Reg) entry))
            {
                entry.Reg.Dispose();
                _ = entry.Tcs.TrySetResult();
            }
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary.
        }
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for the
/// <c>Ravia.WebView.Apple</c> adapter (matching <c>ravia/ravia.plugin.json</c> <c>entryPoint</c>).
/// </summary>
public sealed class AppleWebViewPlugin : IRaviaPlugin
{
    /// <summary>Initializes a new <see cref="AppleWebViewPlugin"/> instance.</summary>
    public AppleWebViewPlugin()
    {
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Bridge.RegisterOrUpdateDefault<IWebViewService>(static () => new AppleWebViewService(), ownsLifetime: false);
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
}
