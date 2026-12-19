using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const ulong NsBookmarkCreationWithSecurityScope = 1UL << 11;
    private const ulong NsBookmarkCreationReadOnly = 1UL << 12;
    private const ulong NsBookmarkResolutionWithSecurityScope = 1UL << 10;
    private const string LibObjcHooks = "/usr/lib/libobjc.A.dylib";

    private static bool s_appDelegateClassRegistered;
    private static AppleHostHooksCoordinator? s_activeAppDelegateCoordinator;
    private static int s_hasFinishedLaunching;
    private static int s_processAppFinishedLaunching;

    private readonly AppleHostHooksCoordinator _appleCoordinator = new();
    private readonly MacOsAppleHostHooks _appleHostHooks;
    private nint _appDelegate;
    private IExternalTextureHost? _externalTextureHost;

    internal IAppleHostHooks AppleHostHooks => _appleHostHooks;
    internal IDeepLinkHostSource DeepLinkHostSource => _appleCoordinator;

    internal void AttachExternalTextureHost(IExternalTextureHost? host) => _externalTextureHost = host;

    [LibraryImport(LibObjcHooks, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool MsgSend_Bool_IntPtr_IntPtr_IntPtr(
        nint receiver,
        nint selector,
        nint arg0,
        nint arg1,
        nint arg2);

    [LibraryImport(LibObjcHooks, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_Ulong_IntPtr_IntPtr_IntPtr(
        nint receiver,
        nint selector,
        ulong arg0,
        nint arg1,
        nint arg2,
        nint arg3);

    [LibraryImport(LibObjcHooks, EntryPoint = "objc_msgSend")]
    private static partial nint MsgSend_IntPtr_IntPtr_Ulong_IntPtr_IntPtr_IntPtr(
        nint receiver,
        nint selector,
        nint arg0,
        ulong arg1,
        nint arg2,
        nint arg3,
        nint arg4);

    [ExcludeFromCodeCoverage]
    private void AttachAppDelegateBeforeFinishLaunching()
    {
        EnsureAppDelegateClassRegistered();
        Volatile.Write(ref s_hasFinishedLaunching, 0);
        s_activeAppDelegateCoordinator = _appleCoordinator;
        nint cls = ObjCRuntime.GetClass("RaviaMacOsAppDelegate");
        if (cls == 0 || _nsApp == 0)
        {
            return;
        }

        _appDelegate = ObjCRuntime.MsgSend_IntPtr(
            ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc")),
            ObjCRuntime.RegisterSelector("init"));
        if (_appDelegate != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("setDelegate:"), _appDelegate);
        }
    }

    [ExcludeFromCodeCoverage]
    private static void MarkAppFinishedLaunching() =>
        Volatile.Write(ref s_hasFinishedLaunching, 1);

    internal static bool TryMarkFinishLaunching() =>
        TryClaimSingleLaunch(ref s_processAppFinishedLaunching);

    internal static bool TryClaimSingleLaunch(ref int latch) =>
        Interlocked.Exchange(ref latch, 1) == 0;

    [ExcludeFromCodeCoverage]
    internal static void EnsureAppFinishedLaunching(nint nsApp)
    {
        if (nsApp == 0)
        {
            return;
        }

        if (ObjCRuntime.MsgSend_Bool(nsApp, ObjCRuntime.RegisterSelector("isRunning")))
        {
            Volatile.Write(ref s_processAppFinishedLaunching, 1);
            return;
        }

        if (TryMarkFinishLaunching())
        {
            ObjCRuntime.MsgSend_Void(nsApp, ObjCRuntime.RegisterSelector("finishLaunching"));
        }
    }

    [ExcludeFromCodeCoverage]
    private void DetachAndReleaseAppDelegate()
    {
        if (ReferenceEquals(s_activeAppDelegateCoordinator, _appleCoordinator))
        {
            s_activeAppDelegateCoordinator = null;
            Volatile.Write(ref s_hasFinishedLaunching, 0);
        }

        _appleHostHooks?.Dispose();

        if (_nsApp != 0 && _appDelegate != 0)
        {
            nint current = ObjCRuntime.MsgSend_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("delegate"));
            if (current == _appDelegate)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("setDelegate:"), 0);
            }
        }

        if (_appDelegate != 0)
        {
            ObjCRuntime.MsgSend_Void(_appDelegate, ObjCRuntime.RegisterSelector("release"));
            _appDelegate = 0;
        }

        _appleCoordinator.Dispose();
    }

    [ExcludeFromCodeCoverage]
    private static void EnsureAppDelegateClassRegistered()
    {
        if (s_appDelegateClassRegistered)
        {
            return;
        }

        nint nsObject = ObjCRuntime.GetClass("NSObject");
        nint cls = ObjCRuntime.AllocateClassPair(nsObject, "RaviaMacOsAppDelegate", 0);
        if (cls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> openUrlsImp = &ApplicationOpenUrlsImp;
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, byte> continueActImp = &ApplicationContinueUserActivityImp;
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> didRegRemoteImp = &ApplicationDidRegisterRemoteImp;
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> didFailRemoteImp = &ApplicationDidFailRemoteImp;

            _ = ObjCRuntime.AddMethod(cls, ObjCRuntime.RegisterSelector("application:openURLs:"), (nint)openUrlsImp, "v@:@@");
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("application:continueUserActivity:restorationHandler:"),
                (nint)continueActImp,
                "B@:@@@");
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("application:didRegisterForRemoteNotificationsWithDeviceToken:"),
                (nint)didRegRemoteImp,
                "v@:@@");
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("application:didFailToRegisterForRemoteNotificationsWithError:"),
                (nint)didFailRemoteImp,
                "v@:@@");
            ObjCRuntime.RegisterClassPair(cls);
        }

        s_appDelegateClassRegistered = true;
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ApplicationOpenUrlsImp(nint self, nint cmd, nint application, nint nsUrlArray)
    {
        _ = self;
        _ = cmd;
        _ = application;
        try
        {
            AppleHostHooksCoordinator? coordinator = s_activeAppDelegateCoordinator;
            if (coordinator is null || nsUrlArray == 0)
            {
                return;
            }

            nuint count = ObjCRuntime.MsgSend_Nuint(nsUrlArray, ObjCRuntime.RegisterSelector("count"));
            nint selObjAt = ObjCRuntime.RegisterSelector("objectAtIndex:");
            nint selAbsStr = ObjCRuntime.RegisterSelector("absoluteString");
            for (ulong i = 0; i < count; i++)
            {
                nint nsUrl = ObjCRuntime.MsgSend_IntPtr_Ulong(nsUrlArray, selObjAt, i);
                if (nsUrl == 0)
                {
                    continue;
                }

                string? raw = ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(nsUrl, selAbsStr));
                if (!string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri))
                {
                    bool isInitial = Volatile.Read(ref s_hasFinishedLaunching) == 0;
                    _ = coordinator.DispatchOpenUrl(uri, sourceApplication: null, isInitialLaunch: isInitial);
                }
            }
        }
        catch
        {
            // Never unwind managed exceptions across Objective-C ABI boundaries.
        }
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ApplicationContinueUserActivityImp(
        nint self,
        nint cmd,
        nint application,
        nint nsUserActivity,
        nint restorationHandler)
    {
        _ = self;
        _ = cmd;
        _ = application;
        _ = restorationHandler;
        try
        {
            AppleHostHooksCoordinator? coordinator = s_activeAppDelegateCoordinator;
            if (coordinator is null || nsUserActivity == 0)
            {
                return 0;
            }

            string activityType = ObjCRuntime.ReadNSString(
                ObjCRuntime.MsgSend_IntPtr(nsUserActivity, ObjCRuntime.RegisterSelector("activityType"))) ?? string.Empty;
            string? title = ObjCRuntime.ReadNSString(
                ObjCRuntime.MsgSend_IntPtr(nsUserActivity, ObjCRuntime.RegisterSelector("title")));
            nint webUrl = ObjCRuntime.MsgSend_IntPtr(nsUserActivity, ObjCRuntime.RegisterSelector("webpageURL"));
            Uri? parsedWebUrl = null;
            if (webUrl != 0)
            {
                string? raw = ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(webUrl, ObjCRuntime.RegisterSelector("absoluteString")));
                if (!string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri))
                {
                    parsedWebUrl = uri;
                }
            }

            bool isInitial = Volatile.Read(ref s_hasFinishedLaunching) == 0;
            bool handled = coordinator.DispatchContinueUserActivity(
                new AppleUserActivity(activityType, parsedWebUrl, title),
                isInitialLaunch: isInitial);
            return handled ? (byte)1 : (byte)0;
        }
        catch
        {
            return 0;
        }
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ApplicationDidRegisterRemoteImp(nint self, nint cmd, nint application, nint nsData)
    {
        _ = self;
        _ = cmd;
        _ = application;
        try
        {
            AppleHostHooksCoordinator? coordinator = s_activeAppDelegateCoordinator;
            if (coordinator is null || nsData == 0)
            {
                return;
            }

            nint len = ObjCRuntime.CFDataGetLength(nsData);
            byte* ptr = ObjCRuntime.CFDataGetBytePtr(nsData);
            if (ptr != null && len > 0 && len <= 4096)
            {
                coordinator.DispatchRemoteNotificationRegistration(new ReadOnlySpan<byte>(ptr, (int)len));
            }
        }
        catch
        {
            // Never unwind managed exceptions across Objective-C ABI boundaries.
        }
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ApplicationDidFailRemoteImp(nint self, nint cmd, nint application, nint nsError)
    {
        _ = self;
        _ = cmd;
        _ = application;
        try
        {
            AppleHostHooksCoordinator? coordinator = s_activeAppDelegateCoordinator;
            if (coordinator is null)
            {
                return;
            }

            string msg = nsError != 0
                ? ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(nsError, ObjCRuntime.RegisterSelector("localizedDescription"))) ?? "APNs registration failed."
                : "APNs registration failed.";
            coordinator.DispatchRemoteNotificationRegistrationFailed(msg);
        }
        catch
        {
            // Never unwind managed exceptions across Objective-C ABI boundaries.
        }
    }

    [ExcludeFromCodeCoverage]
    internal static bool TrySetExcludeFromBackupCore(string path, bool exclude)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint url = CreateFileUrl(path);
            if (url == 0)
            {
                return false;
            }

            nint nsNumberCls = ObjCRuntime.GetClass("NSNumber");
            nint value = ObjCRuntime.MsgSend_IntPtr_Nint(nsNumberCls, ObjCRuntime.RegisterSelector("numberWithBool:"), exclude ? 1 : 0);
            nint key = ObjCRuntime.CreateNSString("NSURLIsExcludedFromBackupKey");
            nint error = 0;
            return MsgSend_Bool_IntPtr_IntPtr_IntPtr(
                url,
                ObjCRuntime.RegisterSelector("setResourceValue:forKey:error:"),
                value,
                key,
                (nint)(&error));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    internal static string? TryGetSharedContainerPathCore(string groupId)
    {
        if (!OperatingSystem.IsMacOS() || !AppDirectoryGroupId.TryValidate(groupId, out string normalized))
        {
            return null;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint fmCls = ObjCRuntime.GetClass("NSFileManager");
            nint fm = ObjCRuntime.MsgSend_IntPtr(fmCls, ObjCRuntime.RegisterSelector("defaultManager"));
            if (fm == 0)
            {
                return null;
            }

            nint nsGroup = ObjCRuntime.CreateNSString(normalized);
            nint url = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                fm,
                ObjCRuntime.RegisterSelector("containerURLForSecurityApplicationGroupIdentifier:"),
                nsGroup);
            if (url == 0)
            {
                return null;
            }

            nint nsPath = ObjCRuntime.MsgSend_IntPtr(url, ObjCRuntime.RegisterSelector("path"));
            string? path = ObjCRuntime.ReadNSString(nsPath);
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            // macOS 15+ returns ~/Library/Group Containers/<groupId> even for unsigned/unentitled processes,
            // where TCC denies directory creation and enumeration with EPERM. Verify actual accessibility
            // so unentitled hosts honestly return null per IAppDirectories.GetSharedContainerPath contract.
            try
            {
                if (!Directory.Exists(path))
                {
                    Directory.CreateDirectory(path);
                }

                using IEnumerator<string> probe = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
                _ = probe.MoveNext();
                return path;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return null;
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint CreateFileUrl(string path)
    {
        nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
        return ObjCRuntime.MsgSend_IntPtr_IntPtr(
            nsUrlCls,
            ObjCRuntime.RegisterSelector("fileURLWithPath:"),
            ObjCRuntime.CreateNSString(path));
    }

    [ExcludeFromCodeCoverage]
    internal static AppleBookmarkResult TryCreateSecurityScopedBookmarkCore(string path, bool readOnly)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(path))
        {
            return AppleBookmarkResult.Failure("Invalid path or non-macOS host.");
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint url = CreateFileUrl(path);
            if (url == 0)
            {
                return AppleBookmarkResult.Failure("Could not construct NSURL.");
            }

            ulong options = NsBookmarkCreationWithSecurityScope | (readOnly ? NsBookmarkCreationReadOnly : 0UL);
            nint error = 0;
            nint data = MsgSend_IntPtr_Ulong_IntPtr_IntPtr_IntPtr(
                url,
                ObjCRuntime.RegisterSelector("bookmarkDataWithOptions:includingResourceValuesForKeys:relativeToURL:error:"),
                options,
                0,
                0,
                (nint)(&error));
            if (data == 0)
            {
                string? errMsg = error != 0
                    ? ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(error, ObjCRuntime.RegisterSelector("localizedDescription")))
                    : "Bookmark creation failed.";
                return AppleBookmarkResult.Failure(errMsg);
            }

            nint len = ObjCRuntime.CFDataGetLength(data);
            byte* ptr = ObjCRuntime.CFDataGetBytePtr(data);
            if (ptr == null || len <= 0 || len > int.MaxValue)
            {
                return AppleBookmarkResult.Failure("Empty bookmark data.");
            }

            byte[] bytes = new byte[(int)len];
            new ReadOnlySpan<byte>(ptr, (int)len).CopyTo(bytes);
            return new AppleBookmarkResult(true, bytes);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    internal static AppleResolvedBookmarkResult TryResolveSecurityScopedBookmarkCore(
        ReadOnlySpan<byte> bookmarkData,
        out nint retainedResolvedUrl)
    {
        retainedResolvedUrl = 0;
        if (!OperatingSystem.IsMacOS() || bookmarkData.IsEmpty)
        {
            return AppleResolvedBookmarkResult.Failure("Invalid bookmark data or non-macOS host.");
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint cfData;
            fixed (byte* ptr = bookmarkData)
            {
                cfData = ObjCRuntime.CFDataCreate(0, ptr, bookmarkData.Length);
            }

            if (cfData == 0)
            {
                return AppleResolvedBookmarkResult.Failure("Could not allocate CFData.");
            }

            try
            {
                byte isStale = 0;
                nint error = 0;
                nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
                nint resolvedUrl = MsgSend_IntPtr_IntPtr_Ulong_IntPtr_IntPtr_IntPtr(
                    nsUrlCls,
                    ObjCRuntime.RegisterSelector("URLByResolvingBookmarkData:options:relativeToURL:bookmarkDataIsStale:error:"),
                    cfData,
                    NsBookmarkResolutionWithSecurityScope,
                    0,
                    (nint)(&isStale),
                    (nint)(&error));
                if (resolvedUrl == 0)
                {
                    string? errMsg = error != 0
                        ? ObjCRuntime.ReadNSString(ObjCRuntime.MsgSend_IntPtr(error, ObjCRuntime.RegisterSelector("localizedDescription")))
                        : "Bookmark resolution failed.";
                    return AppleResolvedBookmarkResult.Failure(errMsg);
                }

                string? path = ObjCRuntime.ReadNSString(
                    ObjCRuntime.MsgSend_IntPtr(resolvedUrl, ObjCRuntime.RegisterSelector("path")));
                if (string.IsNullOrEmpty(path))
                {
                    return AppleResolvedBookmarkResult.Failure("Resolved bookmark had no filesystem path.");
                }

                retainedResolvedUrl = ObjCRuntime.MsgSend_IntPtr(resolvedUrl, ObjCRuntime.RegisterSelector("retain"));
                return new AppleResolvedBookmarkResult(true, path, isStale != 0);
            }
            finally
            {
                ObjCRuntime.CFRelease(cfData);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    internal static bool TryStartAccessingSecurityScopedResourceCore(
        string path,
        nint cachedRetainedUrl,
        [MaybeNullWhen(false)] out IDisposable accessScope)
    {
        accessScope = null;
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(path))
        {
            if (cachedRetainedUrl != 0)
            {
                ObjCRuntime.MsgSend_Void(cachedRetainedUrl, ObjCRuntime.RegisterSelector("release"));
            }

            return false;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint url = cachedRetainedUrl != 0 ? cachedRetainedUrl : CreateFileUrl(path);
            if (url == 0)
            {
                return false;
            }

            bool started = ObjCRuntime.MsgSend_Bool(url, ObjCRuntime.RegisterSelector("startAccessingSecurityScopedResource"));
            if (!started)
            {
                if (cachedRetainedUrl != 0)
                {
                    ObjCRuntime.MsgSend_Void(cachedRetainedUrl, ObjCRuntime.RegisterSelector("release"));
                }

                return false;
            }

            nint ownedRetained = cachedRetainedUrl != 0
                ? cachedRetainedUrl
                : ObjCRuntime.MsgSend_IntPtr(url, ObjCRuntime.RegisterSelector("retain"));
            accessScope = new SecurityScopedAccessHandle(ownedRetained);
            return true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class SecurityScopedAccessHandle(nint retainedUrl) : IDisposable
    {
        private nint _url = retainedUrl;

        public void Dispose()
        {
            nint url = Interlocked.Exchange(ref _url, 0);
            if (url == 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                ObjCRuntime.MsgSend_Void(url, ObjCRuntime.RegisterSelector("stopAccessingSecurityScopedResource"));
                ObjCRuntime.MsgSend_Void(url, ObjCRuntime.RegisterSelector("release"));
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class MacOsAppleHostHooks(MacOsWindowBackend owner) : IAppleHostHooks, IDisposable
    {
        private const int MaxCachedBookmarkUrls = 128;
        private readonly Lock _bookmarkLock = new();
        private readonly Dictionary<string, nint> _securityScopedUrls = new(StringComparer.Ordinal);
        private readonly Queue<string> _bookmarkOrder = new();
        private bool _disposed;

        public AppleHostPlatform Platform => AppleHostPlatform.MacOS;
        public nint PresentationWindowHandle => Volatile.Read(ref owner._disposedFlag) != 0 ? 0 : owner._window;
        public nint PresentationViewControllerHandle => 0;
        public Uri? InitialOpenUrl => owner._appleCoordinator.InitialUri;

        public IDisposable RegisterOpenUrlHandler(Func<Uri, bool> handler) =>
            owner._appleCoordinator.RegisterOpenUrlHandler(handler);

        public IDisposable RegisterContinueUserActivityHandler(Func<AppleUserActivity, bool> handler) =>
            owner._appleCoordinator.RegisterContinueUserActivityHandler(handler);

        public IDisposable RegisterRemoteNotificationHandler(IAppleRemoteNotificationHandler handler) =>
            owner._appleCoordinator.RegisterRemoteNotificationHandler(handler);

        public IDisposable RegisterBackgroundUrlSessionHandler(Func<string, Action, bool> handler) =>
            owner._appleCoordinator.RegisterBackgroundUrlSessionHandler(handler);

        public AppleBookmarkResult TryCreateSecurityScopedBookmark(string path, bool readOnly = true) =>
            TryCreateSecurityScopedBookmarkCore(path, readOnly);

        public AppleResolvedBookmarkResult TryResolveSecurityScopedBookmark(ReadOnlySpan<byte> bookmarkData, bool readOnly = true)
        {
            _ = readOnly;
            AppleResolvedBookmarkResult result = TryResolveSecurityScopedBookmarkCore(bookmarkData, out nint retainedUrl);
            if (result.Succeeded && !string.IsNullOrEmpty(result.Path) && retainedUrl != 0)
            {
                CacheSecurityScopedUrl(result.Path, retainedUrl);
            }
            else if (retainedUrl != 0)
            {
                ObjCRuntime.MsgSend_Void(retainedUrl, ObjCRuntime.RegisterSelector("release"));
            }

            return result;
        }

        public bool TryStartAccessingSecurityScopedResource(string path, [MaybeNullWhen(false)] out IDisposable accessScope)
        {
            nint cachedRetained = TryRetainCachedSecurityScopedUrl(path);
            return TryStartAccessingSecurityScopedResourceCore(path, cachedRetained, out accessScope);
        }

        public bool TrySetExcludeFromBackup(string path, bool exclude) =>
            TrySetExcludeFromBackupCore(path, exclude);

        public void Dispose()
        {
            nint[] toRelease;
            lock (_bookmarkLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                toRelease = _securityScopedUrls.Count > 0
                    ? new List<nint>(_securityScopedUrls.Values).ToArray()
                    : Array.Empty<nint>();
                _securityScopedUrls.Clear();
                _bookmarkOrder.Clear();
            }

            if (toRelease.Length == 0 || !OperatingSystem.IsMacOS())
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint selRelease = ObjCRuntime.RegisterSelector("release");
                for (int i = 0; i < toRelease.Length; i++)
                {
                    if (toRelease[i] != 0)
                    {
                        ObjCRuntime.MsgSend_Void(toRelease[i], selRelease);
                    }
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }

        private void CacheSecurityScopedUrl(string path, nint retainedUrl)
        {
            string normalizedPath = MobileBridgeMapping.NormalizeSecurityScopedPathKey(path);
            if (normalizedPath.Length == 0)
            {
                if (retainedUrl != 0)
                {
                    ObjCRuntime.MsgSend_Void(retainedUrl, ObjCRuntime.RegisterSelector("release"));
                }

                return;
            }

            nint evicted = 0;
            nint replaced = 0;
            lock (_bookmarkLock)
            {
                if (_disposed)
                {
                    evicted = retainedUrl;
                }
                else
                {
                    if (_securityScopedUrls.TryGetValue(normalizedPath, out nint existing))
                    {
                        replaced = existing;
                        _securityScopedUrls[normalizedPath] = retainedUrl;
                    }
                    else
                    {
                        while (_securityScopedUrls.Count >= MaxCachedBookmarkUrls && _bookmarkOrder.Count > 0)
                        {
                            string oldest = _bookmarkOrder.Dequeue();
                            if (_securityScopedUrls.Remove(oldest, out nint oldPtr))
                            {
                                evicted = oldPtr;
                                break;
                            }
                        }

                        _securityScopedUrls[normalizedPath] = retainedUrl;
                        _bookmarkOrder.Enqueue(normalizedPath);
                    }
                }
            }

            nint selRelease = ObjCRuntime.RegisterSelector("release");
            if (replaced != 0)
            {
                ObjCRuntime.MsgSend_Void(replaced, selRelease);
            }

            if (evicted != 0)
            {
                ObjCRuntime.MsgSend_Void(evicted, selRelease);
            }
        }

        private nint TryRetainCachedSecurityScopedUrl(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return 0;
            }

            lock (_bookmarkLock)
            {
                if (!_disposed &&
                    MobileBridgeMapping.TryResolveSecurityScopedCacheKey(_securityScopedUrls, path, out nint cached) &&
                    cached != 0)
                {
                    return ObjCRuntime.MsgSend_IntPtr(cached, ObjCRuntime.RegisterSelector("retain"));
                }
            }

            return 0;
        }
    }
}
