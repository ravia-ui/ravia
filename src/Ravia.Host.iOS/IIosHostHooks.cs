using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Strongly-typed UIKit extension of <see cref="IAppleHostHooks"/> exposed by <c>Ravia.Host.iOS</c>
/// via <see cref="IBridgeHostContext.TryGetHostExtension{TExtension}"/> so iOS plugins access
/// <see cref="UIWindow"/>, <see cref="UIViewController"/>, and <see cref="UIApplication"/> cleanly
/// without forking <see cref="IosRaviaAppDelegate"/>.
/// </summary>
public interface IIosHostHooks : IAppleHostHooks
{
    /// <summary>Owning <see cref="UIApplication"/> instance.</summary>
    UIApplication Application { get; }

    /// <summary>Active root <see cref="UIWindow"/>, or <c>null</c> before scene connection.</summary>
    UIWindow? Window { get; }

    /// <summary>Topmost presented <see cref="UIViewController"/> suitable for modal sheets and pickers.</summary>
    UIViewController? TopViewController { get; }
}

internal sealed class IosAppleHostHooks : IIosHostHooks, IDisposable
{
    private const int MaxCachedBookmarkUrls = 128;
    private readonly AppleHostHooksCoordinator _coordinator = new();
    private readonly Lock _bookmarkLock = new();
    private readonly Dictionary<string, NSUrl> _securityScopedUrls = new(StringComparer.Ordinal);
    private readonly Queue<string> _bookmarkOrder = new();
    private UIWindow? _window;
    private bool _disposed;
    private UIApplication? _application;

    internal AppleHostHooksCoordinator Coordinator => _coordinator;

    internal void AttachUiKit(UIApplication application, UIWindow? window)
    {
        _application = application;
        _window = window;
    }

    public AppleHostPlatform Platform => AppleHostPlatform.iOS;

    public UIApplication Application => _application ?? UIApplication.SharedApplication;

    public UIWindow? Window => _window;

    public UIViewController? TopViewController => ResolveTopViewController(_window?.RootViewController);

    public nint PresentationWindowHandle => _window?.Handle.Handle ?? 0;

    public nint PresentationViewControllerHandle => TopViewController?.Handle.Handle ?? 0;

    public Uri? InitialOpenUrl => _coordinator.InitialUri;

    public string? TakeInitialRemoteNotificationPayload() => _coordinator.TakeInitialRemoteNotificationPayload();

    public byte[]? LastRemoteNotificationToken => _coordinator.LastRemoteNotificationToken;

    public IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler) =>
        _coordinator.RegisterOpenUrlHandler(handler);

    public IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler) =>
        _coordinator.RegisterContinueUserActivityHandler(handler);

    public IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler) =>
        _coordinator.RegisterRemoteNotificationHandler(handler);

    public IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler) =>
        _coordinator.RegisterBackgroundUrlSessionHandler(handler);

    public AppleBookmarkResult TryCreateSecurityScopedBookmark(string path, bool readOnly = true)
    {
        _ = readOnly;
        if (string.IsNullOrWhiteSpace(path))
        {
            return AppleBookmarkResult.Failure("Path is empty.");
        }

        using NSUrl? url = TryCopyCachedSecurityScopedUrl(path) ?? NSUrl.CreateFileUrl(path, null);
        if (url is null)
        {
            return AppleBookmarkResult.Failure("Could not construct NSUrl.");
        }

        bool started = url.StartAccessingSecurityScopedResource();
        try
        {
            // iOS does not define NSURLBookmarkCreationWithSecurityScope; standard options (0) create security-scoped bookmarks on iOS.
            using NSData? data = url.CreateBookmarkData(
                0,
                Array.Empty<string>(),
                null,
                out NSError? error);
            if (data is null || data.Length == 0)
            {
                return AppleBookmarkResult.Failure(error?.LocalizedDescription ?? "iOS bookmark creation failed.");
            }

            return new AppleBookmarkResult(true, data.ToArray());
        }
        finally
        {
            if (started)
            {
                url.StopAccessingSecurityScopedResource();
            }
        }
    }

    public AppleResolvedBookmarkResult TryResolveSecurityScopedBookmark(ReadOnlySpan<byte> bookmarkData, bool readOnly = true)
    {
        _ = readOnly;
        if (bookmarkData.IsEmpty)
        {
            return AppleResolvedBookmarkResult.Failure("Bookmark data is empty.");
        }

        using var nsData = NSData.FromArray(bookmarkData.ToArray());
        NSUrl? url = NSUrl.FromBookmarkData(
            nsData,
            NSUrlBookmarkResolutionOptions.WithoutUI,
            relativeToUrl: null,
            isStale: out bool isStale,
            error: out NSError? error);
        string? path = url?.Path;
        if (url is null || string.IsNullOrEmpty(path))
        {
            url?.Dispose();
            return AppleResolvedBookmarkResult.Failure(error?.LocalizedDescription ?? "iOS bookmark resolution failed.");
        }

        CacheSecurityScopedUrl(path, url);
        return new AppleResolvedBookmarkResult(true, path, isStale);
    }

    internal void CacheSecurityScopedUrl(NSUrl url)
    {
        string? path = url.Path;
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        // Copy handle ownership into cache so caller disposal never invalidates the cached NSUrl.
        NSUrl? copy = url.Copy() as NSUrl;
        if (copy is not null)
        {
            CacheSecurityScopedUrl(path, copy);
        }
    }

    public bool TryStartAccessingSecurityScopedResource(
        string path,
        [MaybeNullWhen(false)] out IDisposable accessScope)
    {
        accessScope = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        NSUrl? url = TryCopyCachedSecurityScopedUrl(path) ?? NSUrl.CreateFileUrl(path, null);
        if (url is null || !url.StartAccessingSecurityScopedResource())
        {
            url?.Dispose();
            return false;
        }

        accessScope = new IosSecurityScope(url);
        return true;
    }

    public bool TrySetExcludeFromBackup(string path, bool exclude)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        using var url = NSUrl.CreateFileUrl(path, null);
        if (url is null)
        {
            return false;
        }

        return url.SetResource(NSUrl.IsExcludedFromBackupKey, NSNumber.FromBoolean(exclude));
    }

    public void Dispose()
    {
        NSUrl[] toDispose;
        lock (_bookmarkLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toDispose = _securityScopedUrls.Count > 0
                ? new List<NSUrl>(_securityScopedUrls.Values).ToArray()
                : Array.Empty<NSUrl>();
            _securityScopedUrls.Clear();
            _bookmarkOrder.Clear();
        }

        for (int i = 0; i < toDispose.Length; i++)
        {
            toDispose[i].Dispose();
        }

        _coordinator.Dispose();
    }

    private void CacheSecurityScopedUrl(string path, NSUrl ownedUrl)
    {
        string normalizedPath = MobileBridgeMapping.NormalizeSecurityScopedPathKey(path);
        if (normalizedPath.Length == 0)
        {
            ownedUrl.Dispose();
            return;
        }

        NSUrl? replaced = null;
        NSUrl? evicted = null;
        lock (_bookmarkLock)
        {
            if (_disposed)
            {
                evicted = ownedUrl;
            }
            else if (_securityScopedUrls.TryGetValue(normalizedPath, out NSUrl? existing))
            {
                replaced = existing;
                _securityScopedUrls[normalizedPath] = ownedUrl;
            }
            else
            {
                while (_securityScopedUrls.Count >= MaxCachedBookmarkUrls && _bookmarkOrder.Count > 0)
                {
                    string oldest = _bookmarkOrder.Dequeue();
                    if (_securityScopedUrls.Remove(oldest, out NSUrl? oldUrl))
                    {
                        evicted = oldUrl;
                        break;
                    }
                }

                _securityScopedUrls[normalizedPath] = ownedUrl;
                _bookmarkOrder.Enqueue(normalizedPath);
            }
        }

        replaced?.Dispose();
        evicted?.Dispose();
    }

    private NSUrl? TryCopyCachedSecurityScopedUrl(string path)
    {
        lock (_bookmarkLock)
        {
            if (!_disposed &&
                MobileBridgeMapping.TryResolveSecurityScopedCacheKey(_securityScopedUrls, path, out NSUrl? cached))
            {
                return cached.Copy() as NSUrl;
            }
        }

        return null;
    }

    internal static UIViewController? ResolveTopViewController(UIViewController? root)
    {
        UIViewController? current = root;
        while (current?.PresentedViewController is not null)
        {
            current = current.PresentedViewController;
        }

        return current;
    }

    private sealed class IosSecurityScope(NSUrl url) : IDisposable
    {
        private NSUrl? _url = url;

        public void Dispose()
        {
            NSUrl? owned = Interlocked.Exchange(ref _url, null);
            if (owned is null)
            {
                return;
            }

            owned.StopAccessingSecurityScopedResource();
            owned.Dispose();
        }
    }
}
