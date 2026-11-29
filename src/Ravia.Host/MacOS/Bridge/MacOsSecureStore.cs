using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS Keychain Services (<c>SecItem*</c>) implementation of <see cref="ISecureStore"/>.
/// Loads <c>Security.framework</c> lazily on first invocation via <see cref="NativeLibrary.TryLoad(string, out nint)"/>,
/// executes off the UI thread, upserts via <c>SecItemAdd</c> -> <c>errSecDuplicateItem</c> -> <c>SecItemUpdate</c>,
/// and zeroes temporary unmanaged UTF-8 secret staging buffers.
/// </summary>
internal sealed unsafe class MacOsSecureStore : ISecureStore
{
    internal const int ErrSecSuccess = 0;
    internal const int ErrSecUserCanceled = -128;
    internal const int ErrSecDuplicateItem = -25299;
    internal const int ErrSecItemNotFound = -25300;
    internal const int ErrSecAuthFailed = -25293;
    internal const int ErrSecInteractionNotAllowed = -25308;

    private const uint CfStringEncodingUtf8 = 0x08000100;
    private const string SecurityFrameworkPath = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationPath = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [ExcludeFromCodeCoverage]
    private sealed class SecuritySymbols
    {
        public readonly delegate* unmanaged[Cdecl]<nint, nint*, int> SecItemCopyMatching;
        public readonly delegate* unmanaged[Cdecl]<nint, nint*, int> SecItemAdd;
        public readonly delegate* unmanaged[Cdecl]<nint, nint, int> SecItemUpdate;
        public readonly delegate* unmanaged[Cdecl]<nint, int> SecItemDelete;

        public readonly nint KSecClass;
        public readonly nint KSecClassGenericPassword;
        public readonly nint KSecAttrService;
        public readonly nint KSecAttrAccount;
        public readonly nint KSecValueData;
        public readonly nint KSecReturnData;
        public readonly nint KSecMatchLimit;
        public readonly nint KSecMatchLimitOne;
        public readonly nint KCfBooleanTrue;
        public readonly nint KCfTypeDictionaryKeyCallBacks;
        public readonly nint KCfTypeDictionaryValueCallBacks;

        private SecuritySymbols(
            delegate* unmanaged[Cdecl]<nint, nint*, int> copyMatching,
            delegate* unmanaged[Cdecl]<nint, nint*, int> add,
            delegate* unmanaged[Cdecl]<nint, nint, int> update,
            delegate* unmanaged[Cdecl]<nint, int> delete,
            nint kSecClass,
            nint kSecClassGenericPassword,
            nint kSecAttrService,
            nint kSecAttrAccount,
            nint kSecValueData,
            nint kSecReturnData,
            nint kSecMatchLimit,
            nint kSecMatchLimitOne,
            nint kCfBooleanTrue,
            nint kCfKeyCallBacks,
            nint kCfValCallBacks)
        {
            SecItemCopyMatching = copyMatching;
            SecItemAdd = add;
            SecItemUpdate = update;
            SecItemDelete = delete;
            KSecClass = kSecClass;
            KSecClassGenericPassword = kSecClassGenericPassword;
            KSecAttrService = kSecAttrService;
            KSecAttrAccount = kSecAttrAccount;
            KSecValueData = kSecValueData;
            KSecReturnData = kSecReturnData;
            KSecMatchLimit = kSecMatchLimit;
            KSecMatchLimitOne = kSecMatchLimitOne;
            KCfBooleanTrue = kCfBooleanTrue;
            KCfTypeDictionaryKeyCallBacks = kCfKeyCallBacks;
            KCfTypeDictionaryValueCallBacks = kCfValCallBacks;
        }

        [ExcludeFromCodeCoverage]
        public static SecuritySymbols? TryLoad()
        {
            if (!OperatingSystem.IsMacOS() ||
                !NativeLibrary.TryLoad(SecurityFrameworkPath, out nint secLib) ||
                !NativeLibrary.TryLoad(CoreFoundationPath, out nint cfLib))
            {
                return null;
            }

            if (!NativeLibrary.TryGetExport(secLib, "SecItemCopyMatching", out nint pCopy) ||
                !NativeLibrary.TryGetExport(secLib, "SecItemAdd", out nint pAdd) ||
                !NativeLibrary.TryGetExport(secLib, "SecItemUpdate", out nint pUpdate) ||
                !NativeLibrary.TryGetExport(secLib, "SecItemDelete", out nint pDelete))
            {
                return null;
            }

            if (!TryReadCfConst(secLib, "kSecClass", out nint kClass) ||
                !TryReadCfConst(secLib, "kSecClassGenericPassword", out nint kGeneric) ||
                !TryReadCfConst(secLib, "kSecAttrService", out nint kService) ||
                !TryReadCfConst(secLib, "kSecAttrAccount", out nint kAccount) ||
                !TryReadCfConst(secLib, "kSecValueData", out nint kValData) ||
                !TryReadCfConst(secLib, "kSecReturnData", out nint kRetData) ||
                !TryReadCfConst(secLib, "kSecMatchLimit", out nint kLimit) ||
                !TryReadCfConst(secLib, "kSecMatchLimitOne", out nint kLimitOne) ||
                !TryReadCfConst(cfLib, "kCFBooleanTrue", out nint kTrue) ||
                !NativeLibrary.TryGetExport(cfLib, "kCFTypeDictionaryKeyCallBacks", out nint kKeyCb) ||
                !NativeLibrary.TryGetExport(cfLib, "kCFTypeDictionaryValueCallBacks", out nint kValCb))
            {
                return null;
            }

            return new SecuritySymbols(
                (delegate* unmanaged[Cdecl]<nint, nint*, int>)pCopy,
                (delegate* unmanaged[Cdecl]<nint, nint*, int>)pAdd,
                (delegate* unmanaged[Cdecl]<nint, nint, int>)pUpdate,
                (delegate* unmanaged[Cdecl]<nint, int>)pDelete,
                kClass,
                kGeneric,
                kService,
                kAccount,
                kValData,
                kRetData,
                kLimit,
                kLimitOne,
                kTrue,
                kKeyCb,
                kValCb);
        }

        [ExcludeFromCodeCoverage]
        private static bool TryReadCfConst(nint lib, string symbol, out nint value)
        {
            if (NativeLibrary.TryGetExport(lib, symbol, out nint addr) && addr != 0)
            {
                value = *(nint*)addr;
                return value != 0;
            }

            value = 0;
            return false;
        }
    }

    private static readonly Lock s_loadLock = new();
    private static bool s_attemptedLoad;
    private static SecuritySymbols? s_symbols;

    private readonly string? _configuredServiceName;

    public MacOsSecureStore(string? defaultServiceName = null)
    {
        _configuredServiceName = string.IsNullOrWhiteSpace(defaultServiceName) ? null : defaultServiceName.Trim();
    }

    public bool IsSupported => OperatingSystem.IsMacOS();

    /// <summary>Maps macOS Keychain <c>OSStatus</c> codes to <see cref="SecureStoreStatus"/>.</summary>
    internal static SecureStoreStatus MapOsStatus(int osStatus) => osStatus switch
    {
        ErrSecSuccess => SecureStoreStatus.Ok,
        ErrSecItemNotFound => SecureStoreStatus.NotFound,
        ErrSecAuthFailed or ErrSecUserCanceled or ErrSecInteractionNotAllowed => SecureStoreStatus.AccessDenied,
        _ => SecureStoreStatus.Error,
    };

    /// <summary>Resolves the effective Keychain <c>kSecAttrService</c> using caller override -> configured -> bundle ID -> process name.</summary>
    internal static string ResolveEffectiveService(
        string? callerService,
        string? configuredService,
        string? bundleIdentifier,
        string? processName)
    {
        if (!string.IsNullOrWhiteSpace(callerService))
        {
            return callerService.Trim();
        }

        if (!string.IsNullOrWhiteSpace(configuredService))
        {
            return configuredService.Trim();
        }

        if (!string.IsNullOrWhiteSpace(bundleIdentifier))
        {
            return bundleIdentifier.Trim();
        }

        return !string.IsNullOrWhiteSpace(processName) ? processName.Trim() : "ravia-app";
    }

    /// <summary>
    /// Executes the Keychain upsert state machine (<c>add</c> -> on <see cref="ErrSecDuplicateItem"/> -> <c>update</c>)
    /// using injectable operations so upsert behavior is 100% unit-testable offline without touching the login Keychain.
    /// </summary>
    internal static SecureStoreStatus ExecuteUpsertCore(Func<int> tryAdd, Func<int> tryUpdate)
    {
        int addStatus = tryAdd();
        if (addStatus == ErrSecDuplicateItem)
        {
            return MapOsStatus(tryUpdate());
        }

        return MapOsStatus(addStatus);
    }

    public ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (!IsSupported)
        {
            return ValueTask.FromResult(new SecureStoreResult(SecureStoreStatus.Unavailable, ErrorMessage: "Keychain is only available on macOS."));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new SecureStoreResult(SecureStoreStatus.AccessDenied, ErrorMessage: "Cancelled."));
        }

        string resolvedService = ResolveEffectiveService(service, _configuredServiceName, MacOsNotifications.TryGetMainBundleIdentifier(), Environment.ProcessPath is { Length: > 0 } p ? Path.GetFileNameWithoutExtension(p) : null);
        return new ValueTask<SecureStoreResult>(Task.Run(() => GetCore(resolvedService, account), cancellationToken));
    }

    public ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentNullException.ThrowIfNull(secret);
        if (!IsSupported)
        {
            return ValueTask.FromResult(SecureStoreStatus.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(SecureStoreStatus.AccessDenied);
        }

        string resolvedService = ResolveEffectiveService(service, _configuredServiceName, MacOsNotifications.TryGetMainBundleIdentifier(), Environment.ProcessPath is { Length: > 0 } p ? Path.GetFileNameWithoutExtension(p) : null);
        return new ValueTask<SecureStoreStatus>(Task.Run(() => SetCore(resolvedService, account, secret), cancellationToken));
    }

    public ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (!IsSupported)
        {
            return ValueTask.FromResult(SecureStoreStatus.Unavailable);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(SecureStoreStatus.AccessDenied);
        }

        string resolvedService = ResolveEffectiveService(service, _configuredServiceName, MacOsNotifications.TryGetMainBundleIdentifier(), Environment.ProcessPath is { Length: > 0 } p ? Path.GetFileNameWithoutExtension(p) : null);
        return new ValueTask<SecureStoreStatus>(Task.Run(() => RemoveCore(resolvedService, account), cancellationToken));
    }

    [ExcludeFromCodeCoverage]
    private static SecuritySymbols? GetSymbolsLazy()
    {
        if (Volatile.Read(ref s_attemptedLoad))
        {
            return s_symbols;
        }

        lock (s_loadLock)
        {
            if (!s_attemptedLoad)
            {
                s_symbols = SecuritySymbols.TryLoad();
                Volatile.Write(ref s_attemptedLoad, true);
            }

            return s_symbols;
        }
    }

    [ExcludeFromCodeCoverage]
    private static SecureStoreResult GetCore(string service, string account)
    {
        SecuritySymbols? sym = GetSymbolsLazy();
        if (sym is null)
        {
            return new SecureStoreResult(SecureStoreStatus.Unavailable, ErrorMessage: "Security.framework unavailable.");
        }

        nint query = CreateBaseQuery(sym, service, account, out nint cfService, out nint cfAccount);
        nint resultData = 0;
        try
        {
            if (query == 0)
            {
                return new SecureStoreResult(SecureStoreStatus.Error, ErrorMessage: "Failed to allocate Keychain query.");
            }

            ObjCRuntime.CFDictionarySetValue(query, sym.KSecReturnData, sym.KCfBooleanTrue);
            ObjCRuntime.CFDictionarySetValue(query, sym.KSecMatchLimit, sym.KSecMatchLimitOne);

            int status = sym.SecItemCopyMatching(query, &resultData);
            if (status != ErrSecSuccess)
            {
                SecureStoreStatus mapped = MapOsStatus(status);
                return new SecureStoreResult(
                    mapped,
                    ErrorMessage: mapped == SecureStoreStatus.NotFound ? null : $"Keychain SecItemCopyMatching failed (OSStatus {status}).");
            }

            if (resultData == 0)
            {
                return SecureStoreResult.Found(string.Empty);
            }

            nint len = ObjCRuntime.CFDataGetLength(resultData);
            byte* ptr = ObjCRuntime.CFDataGetBytePtr(resultData);
            if (len <= 0 || ptr == null)
            {
                return SecureStoreResult.Found(string.Empty);
            }

            string decoded = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(ptr, (int)Math.Min(len, int.MaxValue)));
            return SecureStoreResult.Found(decoded);
        }
        finally
        {
            ReleaseIfNonZero(resultData);
            ReleaseIfNonZero(query);
            ReleaseIfNonZero(cfAccount);
            ReleaseIfNonZero(cfService);
        }
    }

    [ExcludeFromCodeCoverage]
    private static SecureStoreStatus SetCore(string service, string account, string secret)
    {
        SecuritySymbols? sym = GetSymbolsLazy();
        if (sym is null)
        {
            return SecureStoreStatus.Unavailable;
        }

        int byteCount = Encoding.UTF8.GetByteCount(secret);
        byte* secretBuf = byteCount > 0 ? (byte*)NativeMemory.Alloc((nuint)byteCount) : null;
        nint cfData = 0;
        nint query = 0;
        nint cfService = 0;
        nint cfAccount = 0;
        nint attrs = 0;
        try
        {
            int written = byteCount > 0
                ? Encoding.UTF8.GetBytes(secret, new Span<byte>(secretBuf, byteCount))
                : 0;
            cfData = ObjCRuntime.CFDataCreate(0, secretBuf, written);
            if (cfData == 0)
            {
                return SecureStoreStatus.Error;
            }

            query = CreateBaseQuery(sym, service, account, out cfService, out cfAccount);
            if (query == 0)
            {
                return SecureStoreStatus.Error;
            }

            return ExecuteUpsertCore(
                tryAdd: () =>
                {
                    nint addQuery = CreateBaseQuery(sym, service, account, out nint addSvc, out nint addAcct);
                    try
                    {
                        if (addQuery == 0)
                        {
                            return -1;
                        }

                        ObjCRuntime.CFDictionarySetValue(addQuery, sym.KSecValueData, cfData);
                        return sym.SecItemAdd(addQuery, null);
                    }
                    finally
                    {
                        ReleaseIfNonZero(addQuery);
                        ReleaseIfNonZero(addAcct);
                        ReleaseIfNonZero(addSvc);
                    }
                },
                tryUpdate: () =>
                {
                    attrs = ObjCRuntime.CFDictionaryCreateMutable(
                        0,
                        1,
                        sym.KCfTypeDictionaryKeyCallBacks,
                        sym.KCfTypeDictionaryValueCallBacks);
                    if (attrs == 0)
                    {
                        return -1;
                    }

                    ObjCRuntime.CFDictionarySetValue(attrs, sym.KSecValueData, cfData);
                    return sym.SecItemUpdate(query, attrs);
                });
        }
        finally
        {
            if (secretBuf != null)
            {
                ZeroSensitiveBuffer(new Span<byte>(secretBuf, byteCount));
                NativeMemory.Free(secretBuf);
            }

            ReleaseIfNonZero(attrs);
            ReleaseIfNonZero(query);
            ReleaseIfNonZero(cfAccount);
            ReleaseIfNonZero(cfService);
            ReleaseIfNonZero(cfData);
        }
    }

    [ExcludeFromCodeCoverage]
    private static SecureStoreStatus RemoveCore(string service, string account)
    {
        SecuritySymbols? sym = GetSymbolsLazy();
        if (sym is null)
        {
            return SecureStoreStatus.Unavailable;
        }

        nint query = CreateBaseQuery(sym, service, account, out nint cfService, out nint cfAccount);
        try
        {
            if (query == 0)
            {
                return SecureStoreStatus.Error;
            }

            return MapOsStatus(sym.SecItemDelete(query));
        }
        finally
        {
            ReleaseIfNonZero(query);
            ReleaseIfNonZero(cfAccount);
            ReleaseIfNonZero(cfService);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint CreateBaseQuery(
        SecuritySymbols sym,
        string service,
        string account,
        out nint cfService,
        out nint cfAccount)
    {
        cfService = CreateCfString(service);
        cfAccount = CreateCfString(account);
        if (cfService == 0 || cfAccount == 0)
        {
            return 0;
        }

        nint dict = ObjCRuntime.CFDictionaryCreateMutable(
            0,
            6,
            sym.KCfTypeDictionaryKeyCallBacks,
            sym.KCfTypeDictionaryValueCallBacks);
        if (dict == 0)
        {
            return 0;
        }

        ObjCRuntime.CFDictionarySetValue(dict, sym.KSecClass, sym.KSecClassGenericPassword);
        ObjCRuntime.CFDictionarySetValue(dict, sym.KSecAttrService, cfService);
        ObjCRuntime.CFDictionarySetValue(dict, sym.KSecAttrAccount, cfAccount);
        return dict;
    }

    [ExcludeFromCodeCoverage]
    private static nint CreateCfString(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        fixed (byte* ptr = bytes)
        {
            return ObjCRuntime.CFStringCreateWithBytes(0, ptr, bytes.Length, CfStringEncodingUtf8, false);
        }
    }

    [ExcludeFromCodeCoverage]
    private static void ReleaseIfNonZero(nint cfHandle)
    {
        if (cfHandle != 0)
        {
            ObjCRuntime.CFRelease(cfHandle);
        }
    }

    [ExcludeFromCodeCoverage]
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static void ZeroSensitiveBuffer(Span<byte> buffer) => buffer.Clear();
}
