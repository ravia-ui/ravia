using Ravia.Bridge;
using Ravia.Web.Bridges;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets for Lane D Wave 5A (<c>D5a</c> / <c>M12d.1</c>):
/// full vs. trim-safe granular browser bridge registration, OIDC PKCE + URL scrubbing,
/// File System Access API + <see cref="IBrowserFileHandleStore"/>, <see cref="IRestorationState"/> +
/// <see cref="ISecureStore"/>, and browser persistence / <c>Ravia.Sqlite</c> OPFS/WASM guidance.
/// </summary>
public static class LaneDW5aSnippets
{
    /// <summary>Full-suite browser bridge registration (compatible with CNG and M7d.Web).</summary>
    public static RaviaBridgeServices RegisterFullBrowserSuite(IBrowserInteropBridge interop)
    {
        var bridges = new RaviaBridgeServices();
        bridges.RegisterBrowserBridges(interop);
        return bridges;
    }

    /// <summary>
    /// Trim-safe minimal WASM registration: never references <see cref="BrowserJsInteropBridge"/>,
    /// allowing ILLink to trim every unused bridge and <c>[JSImport]</c> slice to 0 B.
    /// </summary>
    public static async Task<RaviaBridgeServices> RegisterMinimalTrimSafeBridgesAsync()
    {
        if (OperatingSystem.IsBrowser())
        {
            await BrowserBridgesModule.EnsureLoadedAsync().ConfigureAwait(false);
        }

        var bridges = new RaviaBridgeServices();
        bridges
            .UseBrowserPreferences()
            .UseBrowserRestorationState()
            .UseBrowserSecureStore(new BrowserSecureStoreOptions(BrowserSecureStoreMode.SessionEncrypted))
            .UseBrowserWebAuthenticator(new BrowserWebAuthenticatorOptions(BrowserAuthFlowMode.PopupWithRedirectFallback))
            .UseBrowserWakelock();
        return bridges;
    }

    /// <summary>OIDC PKCE sign-in with CSRF state validation and automatic redirect URL token scrubbing.</summary>
    public static async Task<string?> AuthenticateOidcPkceAsync(
        RaviaBridgeServices bridges,
        CancellationToken cancellationToken = default)
    {
        var callbackUri = new Uri("https://app.ravia.example/auth/callback");
        var authorizeUri = new Uri("https://idp.example/authorize?client_id=ravia&response_type=code&state=csrf-42");

        WebAuthenticatorResult result = await bridges.WebAuthenticator.AuthenticateAsync(
            new WebAuthenticatorOptions(authorizeUri, callbackUri),
            cancellationToken).ConfigureAwait(false);

        if (result.Status == WebAuthenticatorStatus.Success &&
            result.TryGetQueryParameter("code", out string? code))
        {
            _ = await bridges.SecureStore.SetAsync("ravia.auth", "pkce_code", code, cancellationToken).ConfigureAwait(false);
            return code;
        }

        return null;
    }

    /// <summary>File System Access API / fallback open + save using the shared <see cref="IBrowserFileHandleStore"/>.</summary>
    public static async Task<byte[]?> OpenAndSaveWithVirtualHandlesAsync(
        RaviaBridgeServices bridges,
        CancellationToken cancellationToken = default)
    {
        FileDialogResult picked = await bridges.FileDialog.OpenAsync(
            new OpenFileDialogOptions(Filters: [new FileFilter("Text", ["txt"])]),
            cancellationToken).ConfigureAwait(false);

        if (picked.IsCancelled || picked.FirstPath is null ||
            !bridges.TryGetService<IBrowserFileHandleStore>(out IBrowserFileHandleStore? handles))
        {
            return null;
        }

        byte[]? data = await handles.ReadBytesAsync(picked.FirstPath, cancellationToken).ConfigureAwait(false);
        if (data is not null && bridges.FileDialog.CanSave)
        {
            FileDialogResult save = await bridges.FileDialog.SaveAsync(
                new SaveFileDialogOptions(DefaultFileName: "copy.txt"),
                cancellationToken).ConfigureAwait(false);
            if (!save.IsCancelled && save.FirstPath is not null)
            {
                _ = await handles.WriteBytesAsync(save.FirstPath, data, "text/plain", cancellationToken).ConfigureAwait(false);
            }
        }

        return data;
    }

    /// <summary>
    /// Browser persistence and <c>Ravia.Sqlite</c> OPFS/WASM guidance:
    /// <list type="bullet">
    ///   <item><description>Small user settings: <see cref="IPreferences"/> (<c>localStorage</c>).</description></item>
    ///   <item><description>Tab reload / draft state: <see cref="IRestorationState"/> (<c>sessionStorage</c>, <c>bfcache</c>-safe <c>pagehide</c>).</description></item>
    ///   <item><description>Session-scoped secrets: <see cref="ISecureStore"/> (WebCrypto AES-256-GCM; use <c>HttpOnly</c>/BFF for long-lived refresh tokens).</description></item>
    ///   <item><description>Relational SQLite: <c>Ravia.Sqlite</c> currently targets NativeAOT OS SQLite (<c>libsqlite3</c>/<c>e_sqlite3</c>); browser WASM SQLite over OPFS <c>FileSystemSyncAccessHandle</c> (dedicated Web Worker + <c>COOP</c>/<c>COEP</c> headers) is planned as a dedicated future slice.</description></item>
    /// </list>
    /// </summary>
    public static string DescribeBrowserPersistence(RaviaBridgeServices bridges)
    {
        IAppDirectories dirs = bridges.AppDirectories;
        bool hasOpfs = dirs is BrowserAppDirectories browserDirs && browserDirs.IsOpfsAvailable;
        return hasOpfs
            ? $"OPFS ready at {dirs.AppDataDirectory} (shared app groups unavailable on web: {dirs.GetSharedContainerPath("group.dev.ravia") is null})"
            : "OPFS unavailable; use IPreferences / IRestorationState / ISecureStore";
    }
}
