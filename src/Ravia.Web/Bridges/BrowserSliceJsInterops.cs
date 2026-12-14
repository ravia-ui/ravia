using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.Web.Bridges;

/// <summary>
/// Standalone trim-safe loader for the <c>ravia-bridges.js</c> ES module on browser WASM hosts.
/// Calling <see cref="EnsureLoadedAsync"/> does not root the monolithic <see cref="BrowserJsInteropBridge"/> type.
/// </summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public static partial class BrowserBridgesModule
{
    /// <summary>Logical <c>[JSImport]</c> module name for <c>ravia-bridges.js</c>.</summary>
    public const string ModuleName = "ravia-bridges";

    /// <summary>Loads the <c>ravia-bridges.js</c> ES module on browser WASM hosts.</summary>
    public static Task EnsureLoadedAsync(string moduleUrl = "../_content/Ravia.Web/ravia-bridges.js") =>
        JSHost.ImportAsync(ModuleName, moduleUrl);

    internal static void CancelPendingOp(int operationId) => CancelPendingOpJs(operationId);

    [JSImport("cancelPendingOp", ModuleName)]
    private static partial void CancelPendingOpJs(int operationId);
}

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserCoreInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserCoreJsInterop : IBrowserCoreInterop
{
    private const int MaxRetainedDownloadScratchBytes = 64 * 1024;
    private byte[] _downloadScratch = new byte[4096];

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public bool PrintDocument(string jobName, string? textContent, bool landscape) =>
        PrintDocumentJs(jobName, textContent ?? string.Empty, landscape);

    /// <inheritdoc />
    public void ClipboardWriteText(string text) => ClipboardWriteJs(text);

    /// <inheritdoc />
    public string? ClipboardReadText() => ClipboardReadJs();

    /// <inheritdoc />
    public bool OpenUrl(string url) => OpenUrlJs(url);

    /// <inheritdoc />
    public async ValueTask<string> ShareAsync(string? text, string? url) =>
        await ShareJs(text ?? string.Empty, url ?? string.Empty).ConfigureAwait(false);

    /// <inheritdoc />
    public bool DownloadBlob(string fileName, ReadOnlySpan<byte> content, string mimeType)
    {
        if (content.Length > MaxRetainedDownloadScratchBytes)
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(content.Length);
            try
            {
                Span<byte> rentedSlice = rented.AsSpan(0, content.Length);
                content.CopyTo(rentedSlice);
                return DownloadBlobJs(fileName, rentedSlice, mimeType);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        if (_downloadScratch.Length < content.Length)
        {
            int nextLen = Math.Min(MaxRetainedDownloadScratchBytes, Math.Max(content.Length, _downloadScratch.Length * 2));
            _downloadScratch = new byte[nextLen];
        }

        Span<byte> slice = _downloadScratch.AsSpan(0, content.Length);
        content.CopyTo(slice);
        return DownloadBlobJs(fileName, slice, mimeType);
    }

    /// <inheritdoc />
    public bool IsVibrationSupported() => IsVibrationSupportedJs();

    /// <inheritdoc />
    public bool Vibrate(int patternKind) => VibrateJs(patternKind);

    [JSImport("printDocument", BrowserBridgesModule.ModuleName)]
    private static partial bool PrintDocumentJs(string jobName, string textContent, bool landscape);

    [JSImport("clipboardWrite", BrowserBridgesModule.ModuleName)]
    private static partial void ClipboardWriteJs(string text);

    [JSImport("clipboardRead", BrowserBridgesModule.ModuleName)]
    private static partial string? ClipboardReadJs();

    [JSImport("openUrl", BrowserBridgesModule.ModuleName)]
    private static partial bool OpenUrlJs(string url);

    [JSImport("shareAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> ShareJs(string text, string url);

    [JSImport("downloadBlob", BrowserBridgesModule.ModuleName)]
    private static partial bool DownloadBlobJs(string fileName, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes, string mimeType);

    [JSImport("isVibrationSupported", BrowserBridgesModule.ModuleName)]
    private static partial bool IsVibrationSupportedJs();

    [JSImport("vibrate", BrowserBridgesModule.ModuleName)]
    private static partial bool VibrateJs(int patternKind);
}

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserStorageInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserStorageJsInterop : IBrowserStorageInterop
{
    private readonly List<Action> _pageSaveHandlers = new();
    private bool _pageSaveAttached;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public bool IsLocalStorageAvailable() => IsLocalStorageAvailableJs();

    /// <inheritdoc />
    public string? StorageGetItem(string key) => StorageGetJs(key);

    /// <inheritdoc />
    public void StorageSetItem(string key, string value) => _ = StorageSetJs(key, value);

    /// <inheritdoc />
    public bool TryStorageSetItem(string key, string value) => StorageSetJs(key, value);

    /// <inheritdoc />
    public void StorageRemoveItem(string key) => StorageRemoveJs(key);

    /// <inheritdoc />
    public void StorageClearPrefix(string prefix) => StorageClearPrefixJs(prefix);

    /// <inheritdoc />
    public bool IsSessionStorageAvailable() => IsSessionStorageAvailableJs();

    /// <inheritdoc />
    public string? SessionStorageGetItem(string key) => SessionStorageGetJs(key);

    /// <inheritdoc />
    public bool TrySessionStorageSetItem(string key, string value) => SessionStorageSetJs(key, value);

    /// <inheritdoc />
    public void SessionStorageRemoveItem(string key) => SessionStorageRemoveJs(key);

    /// <inheritdoc />
    public bool IsSecureCryptoAvailable() => IsSecureCryptoAvailableJs();

    /// <inheritdoc />
    public async ValueTask<string> SecureStoreGetAsync(string mode, string service, string account) =>
        await SecureStoreGetJs(mode, service, account).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> SecureStoreSetAsync(string mode, string service, string account, string secret) =>
        await SecureStoreSetJs(mode, service, account, secret).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> SecureStoreRemoveAsync(string mode, string service, string account) =>
        await SecureStoreRemoveJs(mode, service, account).ConfigureAwait(false);

    /// <inheritdoc />
    public IDisposable RegisterPageLifecycleSave(Action onPageHideOrHidden)
    {
        ArgumentNullException.ThrowIfNull(onPageHideOrHidden);
        _pageSaveHandlers.Add(onPageHideOrHidden);
        if (!_pageSaveAttached)
        {
            _pageSaveAttached = true;
            SetPageLifecycleSaveCallbackJs(OnPageLifecycleSave);
        }

        return new UnsubscribeAction(() =>
        {
            _ = _pageSaveHandlers.Remove(onPageHideOrHidden);
            if (_pageSaveHandlers.Count == 0 && _pageSaveAttached)
            {
                _pageSaveAttached = false;
                ClearPageLifecycleSaveCallbackJs();
            }
        });
    }

    /// <inheritdoc />
    public bool IsOpfsAvailable() => IsOpfsAvailableJs();

    private void OnPageLifecycleSave()
    {
        for (int i = 0; i < _pageSaveHandlers.Count; i++)
        {
            _pageSaveHandlers[i]();
        }
    }

    [JSImport("isLocalStorageAvailable", BrowserBridgesModule.ModuleName)]
    private static partial bool IsLocalStorageAvailableJs();

    [JSImport("storageGet", BrowserBridgesModule.ModuleName)]
    private static partial string? StorageGetJs(string key);

    [JSImport("storageSet", BrowserBridgesModule.ModuleName)]
    private static partial bool StorageSetJs(string key, string value);

    [JSImport("storageRemove", BrowserBridgesModule.ModuleName)]
    private static partial void StorageRemoveJs(string key);

    [JSImport("storageClearPrefix", BrowserBridgesModule.ModuleName)]
    private static partial void StorageClearPrefixJs(string prefix);

    [JSImport("isSessionStorageAvailable", BrowserBridgesModule.ModuleName)]
    private static partial bool IsSessionStorageAvailableJs();

    [JSImport("sessionStorageGet", BrowserBridgesModule.ModuleName)]
    private static partial string? SessionStorageGetJs(string key);

    [JSImport("sessionStorageSet", BrowserBridgesModule.ModuleName)]
    private static partial bool SessionStorageSetJs(string key, string value);

    [JSImport("sessionStorageRemove", BrowserBridgesModule.ModuleName)]
    private static partial void SessionStorageRemoveJs(string key);

    [JSImport("isSecureCryptoAvailable", BrowserBridgesModule.ModuleName)]
    private static partial bool IsSecureCryptoAvailableJs();

    [JSImport("secureStoreGetAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> SecureStoreGetJs(string mode, string service, string account);

    [JSImport("secureStoreSetAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> SecureStoreSetJs(string mode, string service, string account, string secret);

    [JSImport("secureStoreRemoveAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> SecureStoreRemoveJs(string mode, string service, string account);

    [JSImport("setPageLifecycleSaveCallback", BrowserBridgesModule.ModuleName)]
    private static partial void SetPageLifecycleSaveCallbackJs([JSMarshalAs<JSType.Function>] Action onSave);

    [JSImport("clearPageLifecycleSaveCallback", BrowserBridgesModule.ModuleName)]
    private static partial void ClearPageLifecycleSaveCallbackJs();

    [JSImport("isOpfsAvailable", BrowserBridgesModule.ModuleName)]
    private static partial bool IsOpfsAvailableJs();
}

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserAuthInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserAuthJsInterop : IBrowserAuthInterop
{
    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public async ValueTask<bool> IsWebAuthnAvailableAsync() => await IsWebAuthnAvailableJs().ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> AuthenticateWebAuthnAsync(string reason) =>
        await AuthenticateWebAuthnJs(reason).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> AuthenticateWebAuthnExAsync(
        int operationId,
        string reason,
        string? rpId,
        string? rpName,
        string? challengeBase64Url,
        string? allowCredentialIdsCsv,
        bool allowDeviceFallback,
        bool allowLocalEnrollment) =>
        await AuthenticateWebAuthnExJs(
            operationId,
            reason,
            rpId ?? string.Empty,
            rpName ?? string.Empty,
            challengeBase64Url ?? string.Empty,
            allowCredentialIdsCsv ?? string.Empty,
            allowDeviceFallback,
            allowLocalEnrollment).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<string> StartOAuthPopupAsync(
        int operationId,
        string authorizeUrl,
        string expectedCallbackOrigin,
        string callbackPathPrefix,
        int timeoutMs) =>
        await StartOAuthPopupJs(operationId, authorizeUrl, expectedCallbackOrigin, callbackPathPrefix, timeoutMs).ConfigureAwait(false);

    /// <inheritdoc />
    public void NavigateSameTab(string url) => NavigateSameTabJs(url);

    /// <inheritdoc />
    public string GetFullLocationHref() => GetFullLocationHrefJs();

    /// <inheritdoc />
    public void HistoryReplaceState(string url, string title, int index) => HistoryReplaceStateJs(url, title, index);

    /// <inheritdoc />
    public string? SessionStorageGetItem(string key) => SessionStorageGetJs(key);

    /// <inheritdoc />
    public bool TrySessionStorageSetItem(string key, string value) => SessionStorageSetJs(key, value);

    /// <inheritdoc />
    public void SessionStorageRemoveItem(string key) => SessionStorageRemoveJs(key);

    [JSImport("isWebAuthnAvailableAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<bool> IsWebAuthnAvailableJs();

    [JSImport("authenticateWebAuthnAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> AuthenticateWebAuthnJs(string reason);

    [JSImport("authenticateWebAuthnExAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> AuthenticateWebAuthnExJs(
        int operationId,
        string reason,
        string rpId,
        string rpName,
        string challengeBase64Url,
        string allowCredentialIdsCsv,
        bool allowDeviceFallback,
        bool allowLocalEnrollment);

    [JSImport("startOAuthPopupAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> StartOAuthPopupJs(
        int operationId,
        string authorizeUrl,
        string expectedCallbackOrigin,
        string callbackPathPrefix,
        int timeoutMs);

    [JSImport("navigateSameTab", BrowserBridgesModule.ModuleName)]
    private static partial void NavigateSameTabJs(string url);

    [JSImport("getFullLocationHref", BrowserBridgesModule.ModuleName)]
    private static partial string GetFullLocationHrefJs();

    [JSImport("historyReplaceState", BrowserBridgesModule.ModuleName)]
    private static partial void HistoryReplaceStateJs(string url, string title, int index);

    [JSImport("sessionStorageGet", BrowserBridgesModule.ModuleName)]
    private static partial string? SessionStorageGetJs(string key);

    [JSImport("sessionStorageSet", BrowserBridgesModule.ModuleName)]
    private static partial bool SessionStorageSetJs(string key, string value);

    [JSImport("sessionStorageRemove", BrowserBridgesModule.ModuleName)]
    private static partial void SessionStorageRemoveJs(string key);
}

/// <summary>Trim-isolated <c>[JSImport]</c> implementation of <see cref="IBrowserFileInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserFileJsInterop : IBrowserFileInterop
{
    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool CanSaveFile => CanSaveFileJs();

    /// <inheritdoc />
    public bool SupportsDirectoryPicker => SupportsDirectoryPickerJs();

    /// <inheritdoc />
    public void CancelPendingOperation(int operationId) => BrowserBridgesModule.CancelPendingOp(operationId);

    /// <inheritdoc />
    public async ValueTask<string[]> OpenFilePickerAsync(bool allowMultiple, string? accept)
    {
        string raw = await OpenFilePickerJs(allowMultiple, accept ?? string.Empty).ConfigureAwait(false);
        return string.IsNullOrEmpty(raw) ? Array.Empty<string>() : raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <inheritdoc />
    public async ValueTask<string[]> OpenFilePickerExAsync(
        int operationId,
        bool allowMultiple,
        bool chooseDirectories,
        bool chooseFiles,
        string? accept)
    {
        string raw = await OpenFilePickerExJs(operationId, allowMultiple, chooseDirectories, chooseFiles, accept ?? string.Empty).ConfigureAwait(false);
        return string.IsNullOrEmpty(raw) ? Array.Empty<string>() : raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <inheritdoc />
    public async ValueTask<string?> SaveFilePickerAsync(
        int operationId,
        string? defaultFileName,
        string? accept,
        bool allowBlobFallback)
    {
        string raw = await SaveFilePickerJs(operationId, defaultFileName ?? string.Empty, accept ?? string.Empty, allowBlobFallback).ConfigureAwait(false);
        return string.IsNullOrEmpty(raw) ? null : raw;
    }

    /// <inheritdoc />
    public async ValueTask<byte[]?> ReadVirtualFileAsync(string virtualPath)
    {
        string? b64 = await ReadVirtualFileJs(virtualPath).ConfigureAwait(false);
        return b64 is null ? null : (b64.Length == 0 ? Array.Empty<byte>() : Convert.FromBase64String(b64));
    }

    /// <inheritdoc />
    public async ValueTask<bool> WriteVirtualFileAsync(string virtualPath, ReadOnlyMemory<byte> content, string mimeType) =>
        await WriteVirtualFileJs(virtualPath, content.ToArray(), mimeType).ConfigureAwait(false);

    /// <inheritdoc />
    public void ReleaseVirtualFile(string virtualPath) => ReleaseVirtualFileJs(virtualPath);

    [JSImport("canSaveFile", BrowserBridgesModule.ModuleName)]
    private static partial bool CanSaveFileJs();

    [JSImport("supportsDirectoryPicker", BrowserBridgesModule.ModuleName)]
    private static partial bool SupportsDirectoryPickerJs();

    [JSImport("openFilePickerAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> OpenFilePickerJs(bool allowMultiple, string accept);

    [JSImport("openFilePickerExAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> OpenFilePickerExJs(int operationId, bool allowMultiple, bool chooseDirectories, bool chooseFiles, string accept);

    [JSImport("saveFilePickerAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string> SaveFilePickerJs(int operationId, string defaultFileName, string accept, bool allowBlobFallback);

    [JSImport("readVirtualFileAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<string?> ReadVirtualFileJs(string virtualPath);

    [JSImport("writeVirtualFileAsync", BrowserBridgesModule.ModuleName)]
    private static partial Task<bool> WriteVirtualFileJs(string virtualPath, byte[] bytes, string mimeType);

    [JSImport("releaseVirtualFile", BrowserBridgesModule.ModuleName)]
    private static partial void ReleaseVirtualFileJs(string virtualPath);
}
