using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Host.MacOS;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host;

/// <summary>
/// Configuration options for <see cref="MacOsBridge.Create(IBridgeHostContext, MacOsBridgeOptions)"/>.
/// </summary>
/// <param name="SecureStoreServiceName">
/// Optional default macOS Keychain <c>kSecAttrService</c> fallback when callers pass an empty service name
/// or when running unbundled (defaults to <c>CFBundleIdentifier</c> or process name).
/// </param>
public readonly record struct MacOsBridgeOptions(string? SecureStoreServiceName = null);

/// <summary>
/// Opt-in factory creating NativeAOT-safe macOS Cocoa <see cref="IRaviaBridge"/> implementations
/// with strictly lazy optional framework loading (<c>Security</c>, <c>UserNotifications</c>,
/// <c>UniformTypeIdentifiers</c>, <c>NSStatusItem</c>) so unused capabilities add zero RAM overhead.
/// </summary>
public static class MacOsBridge
{
    /// <summary>
    /// Creates a lazy macOS <see cref="IRaviaBridge"/> configured with default options,
    /// suitable for passing directly to <see cref="WindowOptions.BridgeFactory"/>.
    /// </summary>
    public static IRaviaBridge CreateDefault(IBridgeHostContext context) =>
        Create(context, default);

    /// <summary>
    /// Creates a lazy macOS <see cref="IRaviaBridge"/> configured with explicit <paramref name="options"/>.
    /// Returns an empty unsupported bridge when called on non-macOS platforms.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public static IRaviaBridge Create(IBridgeHostContext context, MacOsBridgeOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!OperatingSystem.IsMacOS())
        {
            return new RaviaBridgeServices(clipboard: new InMemoryClipboard());
        }

        return new RaviaBridgeServices(
            clipboardFactory: static () => new MacOsClipboard(),
            fileDialogFactory: () => new MacOsFileDialog(context),
            secureStoreFactory: () => new MacOsSecureStore(options.SecureStoreServiceName),
            shareFactory: () => new MacOsShare(context),
            notificationsFactory: static () => new MacOsNotifications(),
            menuBarFactory: () => new MacOsMenuBar(context),
            trayIconFactory: () => new MacOsTrayIcon(context));
    }
}
