using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>NativeAOT-safe macOS <see cref="ILauncher"/> backed by <c>NSWorkspace</c>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsLauncher(IBridgeHostContext hostContext) : ILauncher
{
    public bool IsSupported => OperatingSystem.IsMacOS();

    public ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (!IsSupported || uri is null || !uri.IsAbsoluteUri || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();
        nint ws = GetSharedWorkspace();
        nint nsUrl = CreateNsUrl(uri.AbsoluteUri);
        if (ws == 0 || nsUrl == 0)
        {
            return ValueTask.FromResult(false);
        }

        nint appUrl = ObjCRuntime.MsgSend_IntPtr_IntPtr(ws, ObjCRuntime.RegisterSelector("URLForApplicationToOpenURL:"), nsUrl);
        return ValueTask.FromResult(appUrl != 0);
    }

    public ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        if (uri is null || !uri.IsAbsoluteUri)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.InvalidUri, "Absolute URI required."));
        }

        return OpenUrlInternalAsync(uri.AbsoluteUri, isFilePath: false, cancellationToken);
    }

    public ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.InvalidUri, "File path is required."));
        }

        return OpenUrlInternalAsync(filePath, isFilePath: true, cancellationToken);
    }

    private ValueTask<LauncherResult> OpenUrlInternalAsync(string target, bool isFilePath, CancellationToken cancellationToken)
    {
        if (hostContext.IsMainThread)
        {
            return ValueTask.FromResult(OpenOnCurrentThread(target, isFilePath));
        }

        var tcs = new TaskCompletionSource<LauncherResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
            {
                _ = tcs.TrySetResult(new LauncherResult(LauncherStatus.Cancelled));
                return;
            }

            _ = tcs.TrySetResult(OpenOnCurrentThread(target, isFilePath));
        });

        if (!posted)
        {
            return ValueTask.FromResult(new LauncherResult(LauncherStatus.Cancelled));
        }

        return new ValueTask<LauncherResult>(tcs.Task);
    }

    private static LauncherResult OpenOnCurrentThread(string target, bool isFilePath)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();
        nint ws = GetSharedWorkspace();
        nint nsUrl = isFilePath ? CreateFileNsUrl(target) : CreateNsUrl(target);
        if (ws == 0 || nsUrl == 0)
        {
            return new LauncherResult(LauncherStatus.InvalidUri, "Could not create NSURL.");
        }

        bool ok = ObjCRuntime.MsgSend_Bool_IntPtr(ws, ObjCRuntime.RegisterSelector("openURL:"), nsUrl);
        return ok
            ? LauncherResult.Opened
            : new LauncherResult(LauncherStatus.CannotOpen, "NSWorkspace refused to open target.");
    }

    private static nint GetSharedWorkspace()
    {
        nint cls = ObjCRuntime.GetClass("NSWorkspace");
        return cls != 0 ? ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("sharedWorkspace")) : 0;
    }

    private static nint CreateNsUrl(string uriString)
    {
        nint cls = ObjCRuntime.GetClass("NSURL");
        nint nsStr = ObjCRuntime.CreateNSString(uriString);
        return cls != 0 && nsStr != 0
            ? ObjCRuntime.MsgSend_IntPtr_IntPtr(cls, ObjCRuntime.RegisterSelector("URLWithString:"), nsStr)
            : 0;
    }

    private static nint CreateFileNsUrl(string path)
    {
        nint cls = ObjCRuntime.GetClass("NSURL");
        nint nsStr = ObjCRuntime.CreateNSString(path);
        return cls != 0 && nsStr != 0
            ? ObjCRuntime.MsgSend_IntPtr_IntPtr(cls, ObjCRuntime.RegisterSelector("fileURLWithPath:"), nsStr)
            : 0;
    }
}

/// <summary>NativeAOT-safe macOS <see cref="IPreferences"/> backed by <c>NSUserDefaults</c>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsPreferences : IPreferences
{
    public bool IsSupported => OperatingSystem.IsMacOS();

    public bool ContainsKey(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return false;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            return ObjCRuntime.MsgSend_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("objectForKey:"), nsKey) != 0;
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void Remove(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            ObjCRuntime.MsgSend_Void_IntPtr(defaults, ObjCRuntime.RegisterSelector("removeObjectForKey:"), nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void Clear(string? sharedName = null)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            string? domain = sharedName;
            if (string.IsNullOrWhiteSpace(domain))
            {
                nint bundleCls = ObjCRuntime.GetClass("NSBundle");
                nint mainBundle = bundleCls != 0 ? ObjCRuntime.MsgSend_IntPtr(bundleCls, ObjCRuntime.RegisterSelector("mainBundle")) : 0;
                nint idStr = mainBundle != 0 ? ObjCRuntime.MsgSend_IntPtr(mainBundle, ObjCRuntime.RegisterSelector("bundleIdentifier")) : 0;
                domain = ObjCRuntime.ReadNSString(idStr);
            }

            if (!string.IsNullOrWhiteSpace(domain))
            {
                nint nsDomain = ObjCRuntime.CreateNSString(domain);
                ObjCRuntime.MsgSend_Void_IntPtr(defaults, ObjCRuntime.RegisterSelector("removePersistentDomainForName:"), nsDomain);
            }
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public string? GetString(string key, string? defaultValue = null, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return defaultValue;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            nint nsVal = ObjCRuntime.MsgSend_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("stringForKey:"), nsKey);
            return nsVal != 0 ? ObjCRuntime.ReadNSString(nsVal) ?? defaultValue : defaultValue;
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void SetString(string key, string value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            nint nsVal = ObjCRuntime.CreateNSString(value);
            ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("setObject:forKey:"), nsVal, nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return defaultValue;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            if (ObjCRuntime.MsgSend_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("objectForKey:"), nsKey) == 0)
            {
                return defaultValue;
            }

            return ObjCRuntime.MsgSend_Bool_IntPtr(defaults, ObjCRuntime.RegisterSelector("boolForKey:"), nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void SetBool(string key, bool value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            ObjCRuntime.MsgSend_Void_Bool_IntPtr(defaults, ObjCRuntime.RegisterSelector("setBool:forKey:"), value, nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public int GetInt(string key, int defaultValue = 0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return defaultValue;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            if (ObjCRuntime.MsgSend_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("objectForKey:"), nsKey) == 0)
            {
                return defaultValue;
            }

            return (int)ObjCRuntime.MsgSend_Nint_IntPtr(defaults, ObjCRuntime.RegisterSelector("integerForKey:"), nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void SetInt(string key, int value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            ObjCRuntime.MsgSend_Void_Nint_IntPtr(defaults, ObjCRuntime.RegisterSelector("setInteger:forKey:"), value, nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return defaultValue;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            if (ObjCRuntime.MsgSend_IntPtr_IntPtr(defaults, ObjCRuntime.RegisterSelector("objectForKey:"), nsKey) == 0)
            {
                return defaultValue;
            }

            return ObjCRuntime.MsgSend_Double_IntPtr(defaults, ObjCRuntime.RegisterSelector("doubleForKey:"), nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    public void SetDouble(string key, double value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint defaults = ResolveDefaults(sharedName, out bool release);
        try
        {
            if (defaults == 0)
            {
                return;
            }

            nint nsKey = ObjCRuntime.CreateNSString(key);
            ObjCRuntime.MsgSend_Void_Double_IntPtr(defaults, ObjCRuntime.RegisterSelector("setDouble:forKey:"), value, nsKey);
        }
        finally
        {
            if (release && defaults != 0)
            {
                ObjCRuntime.MsgSend_Void(defaults, ObjCRuntime.RegisterSelector("release"));
            }
        }
    }

    private static nint ResolveDefaults(string? sharedName, out bool mustRelease)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        nint cls = ObjCRuntime.GetClass("NSUserDefaults");
        if (cls == 0)
        {
            mustRelease = false;
            return 0;
        }

        if (string.IsNullOrWhiteSpace(sharedName))
        {
            mustRelease = false;
            return ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("standardUserDefaults"));
        }

        nint alloc = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc"));
        nint nsSuite = ObjCRuntime.CreateNSString(sharedName);
        nint suite = ObjCRuntime.MsgSend_IntPtr_IntPtr(alloc, ObjCRuntime.RegisterSelector("initWithSuiteName:"), nsSuite);
        mustRelease = suite != 0;
        return suite;
    }
}

/// <summary>NativeAOT-safe macOS <see cref="IAppInfo"/> backed by <c>NSBundle</c> with unbundled fallbacks.</summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsAppInfo(IBridgeHostContext hostContext) : IAppInfo
{
    private string? _packageName;
    private string? _name;
    private string? _version;
    private string? _build;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public string PackageName => _packageName ??= ReadBundleIdentifier();

    public string Name => _name ??= ReadInfoString("CFBundleDisplayName")
        ?? ReadInfoString("CFBundleName")
        ?? (string.IsNullOrWhiteSpace(hostContext.ApplicationTitle) ? Process.GetCurrentProcess().ProcessName : hostContext.ApplicationTitle);

    public string VersionString => _version ??= ReadInfoString("CFBundleShortVersionString") ?? "1.0.0";

    public string BuildString => _build ??= ReadInfoString("CFBundleVersion") ?? "1";

    public AppThemePreference RequestedTheme
    {
        get
        {
            using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
            ObjCRuntime.EnsureFrameworksLoaded();
            nint cls = ObjCRuntime.GetClass("NSUserDefaults");
            nint std = cls != 0 ? ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("standardUserDefaults")) : 0;
            if (std == 0)
            {
                return AppThemePreference.Unspecified;
            }

            nint key = ObjCRuntime.CreateNSString("AppleInterfaceStyle");
            nint style = ObjCRuntime.MsgSend_IntPtr_IntPtr(std, ObjCRuntime.RegisterSelector("stringForKey:"), key);
            string? str = ObjCRuntime.ReadNSString(style);
            return string.Equals(str, "Dark", StringComparison.OrdinalIgnoreCase)
                ? AppThemePreference.Dark
                : AppThemePreference.Light;
        }
    }

    public AppLayoutDirection RequestedLayoutDirection
    {
        get
        {
            if (hostContext.ApplicationHandle == 0)
            {
                return AppLayoutDirection.LeftToRight;
            }

            nint dir = ObjCRuntime.MsgSend_Nint(hostContext.ApplicationHandle, ObjCRuntime.RegisterSelector("userInterfaceLayoutDirection"));
            return dir == 1 ? AppLayoutDirection.RightToLeft : AppLayoutDirection.LeftToRight;
        }
    }

    public void ShowSettingsUI()
    {
        if (!IsSupported)
        {
            return;
        }

        _ = hostContext.TryPostMainThreadAction(static () =>
        {
            using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
            ObjCRuntime.EnsureFrameworksLoaded();
            nint wsCls = ObjCRuntime.GetClass("NSWorkspace");
            nint ws = wsCls != 0 ? ObjCRuntime.MsgSend_IntPtr(wsCls, ObjCRuntime.RegisterSelector("sharedWorkspace")) : 0;
            nint urlCls = ObjCRuntime.GetClass("NSURL");
            nint nsStr = ObjCRuntime.CreateNSString("x-apple.systempreferences:com.apple.preference.security");
            nint url = urlCls != 0 ? ObjCRuntime.MsgSend_IntPtr_IntPtr(urlCls, ObjCRuntime.RegisterSelector("URLWithString:"), nsStr) : 0;
            if (ws != 0 && url != 0)
            {
                _ = ObjCRuntime.MsgSend_Bool_IntPtr(ws, ObjCRuntime.RegisterSelector("openURL:"), url);
            }
        });
    }

    private static string ReadBundleIdentifier()
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();
        nint cls = ObjCRuntime.GetClass("NSBundle");
        nint main = cls != 0 ? ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("mainBundle")) : 0;
        nint id = main != 0 ? ObjCRuntime.MsgSend_IntPtr(main, ObjCRuntime.RegisterSelector("bundleIdentifier")) : 0;
        return ObjCRuntime.ReadNSString(id) ?? Process.GetCurrentProcess().ProcessName;
    }

    private static string? ReadInfoString(string key)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();
        nint cls = ObjCRuntime.GetClass("NSBundle");
        nint main = cls != 0 ? ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("mainBundle")) : 0;
        if (main == 0)
        {
            return null;
        }

        nint nsKey = ObjCRuntime.CreateNSString(key);
        nint val = ObjCRuntime.MsgSend_IntPtr_IntPtr(main, ObjCRuntime.RegisterSelector("objectForInfoDictionaryKey:"), nsKey);
        return ObjCRuntime.ReadNSString(val);
    }
}

/// <summary>NativeAOT-safe macOS <see cref="IDeviceInfo"/> backed by <c>sysctlbyname</c>.</summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe partial class MacOsDeviceInfo : IDeviceInfo
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    private string? _model;
    private string? _version;
    private DeviceTypeKind? _deviceType;
    private nint _clsNSProcessInfo;
    private nint _selProcessInfo;
    private nint _selIsLowPowerModeEnabled;
    private nint _selRespondsToSelector;
    private bool _powerSelectorsInitialized;

    [LibraryImport(LibSystem, EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SysctlByName(string name, byte* oldp, nuint* oldlenp, nint newp, nuint newlen);

    public bool IsSupported => OperatingSystem.IsMacOS();

    public string Model => _model ??= ReadSysctlString("hw.model") ?? "Mac";

    public string Manufacturer => "Apple";

    public string Name => Environment.MachineName;

    public string VersionString => _version ??= ReadSysctlString("kern.osproductversion") ?? Environment.OSVersion.Version.ToString();

    public DevicePlatformKind Platform => DevicePlatformKind.MacOS;

    public DeviceIdiomKind Idiom => DeviceIdiomKind.Desktop;

    public DeviceTypeKind DeviceType => _deviceType ??= DetectDeviceType();

    public bool IsLowPowerModeEnabled
    {
        get
        {
            if (!OperatingSystem.IsMacOS())
            {
                return false;
            }

            if (!Volatile.Read(ref _powerSelectorsInitialized))
            {
                ObjCRuntime.EnsureFrameworksLoaded();
                _clsNSProcessInfo = ObjCRuntime.GetClass("NSProcessInfo");
                _selProcessInfo = ObjCRuntime.RegisterSelector("processInfo");
                _selIsLowPowerModeEnabled = ObjCRuntime.RegisterSelector("isLowPowerModeEnabled");
                _selRespondsToSelector = ObjCRuntime.RegisterSelector("respondsToSelector:");
                Volatile.Write(ref _powerSelectorsInitialized, true);
            }

            if (_clsNSProcessInfo == 0 ||
                _selProcessInfo == 0 ||
                _selIsLowPowerModeEnabled == 0 ||
                _selRespondsToSelector == 0)
            {
                return false;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint procInfo = ObjCRuntime.MsgSend_IntPtr(_clsNSProcessInfo, _selProcessInfo);
                return procInfo != 0 &&
                    ObjCRuntime.MsgSend_Bool_IntPtr(procInfo, _selRespondsToSelector, _selIsLowPowerModeEnabled) &&
                    ObjCRuntime.MsgSend_Bool(procInfo, _selIsLowPowerModeEnabled);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }

    private static DeviceTypeKind DetectDeviceType()
    {
        int vmm = 0;
        nuint len = sizeof(int);
        int rc = SysctlByName("kern.hv_vmm_present", (byte*)&vmm, &len, 0, 0);
        return rc == 0 && vmm != 0 ? DeviceTypeKind.Virtual : DeviceTypeKind.Physical;
    }

    private static string? ReadSysctlString(string name)
    {
        nuint len = 0;
        if (SysctlByName(name, null, &len, 0, 0) != 0 || len == 0 || len > 1024)
        {
            return null;
        }

        byte* buf = stackalloc byte[(int)len];
        if (SysctlByName(name, buf, &len, 0, 0) != 0 || len == 0)
        {
            return null;
        }

        int actualLen = (int)len;
        while (actualLen > 0 && buf[actualLen - 1] == 0)
        {
            actualLen--;
        }

        return actualLen > 0 ? Encoding.UTF8.GetString(buf, actualLen) : null;
    }
}

/// <summary>
/// Ref-counted NativeAOT-safe macOS <see cref="IWakelock"/> backed by lazily loaded <c>IOKit</c>
/// <c>kIOPMAssertionTypePreventUserIdleDisplaySleep</c> (level 255) with deterministic <see cref="Dispose"/> release.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class MacOsWakelock : IWakelock, IDisposable
{
    private const string IoKitPath = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const uint IoPmAssertionLevelOn = 255u;

    private readonly Lock _lock = new();
    private int _refCount;
    private uint _assertionId;
    private bool _hasAssertion;
    private bool _disposed;

    private delegate* unmanaged[Cdecl]<nint, uint, nint, uint*, int> _createFn;
    private delegate* unmanaged[Cdecl]<uint, int> _releaseFn;
    private bool _ioKitProbed;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public bool IsActive => Volatile.Read(ref _refCount) > 0;

    public void Acquire()
    {
        lock (_lock)
        {
            if (_disposed || !IsSupported)
            {
                return;
            }

            _refCount++;
            if (_refCount == 1 && !_hasAssertion)
            {
                EnsureIoKitLoadedLocked();
                if (_createFn != null)
                {
                    nint typeCf = CreateCfString("PreventUserIdleDisplaySleep");
                    nint reasonCf = CreateCfString("Ravia UI wakelock active");
                    try
                    {
                        uint id = 0;
                        if (typeCf != 0 && reasonCf != 0 &&
                            _createFn(typeCf, IoPmAssertionLevelOn, reasonCf, &id) == 0)
                        {
                            _assertionId = id;
                            _hasAssertion = true;
                        }
                    }
                    finally
                    {
                        if (reasonCf != 0)
                        {
                            ObjCRuntime.CFRelease(reasonCf);
                        }

                        if (typeCf != 0)
                        {
                            ObjCRuntime.CFRelease(typeCf);
                        }
                    }
                }
            }
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            if (_refCount <= 0)
            {
                return;
            }

            _refCount--;
            if (_refCount == 0)
            {
                ReleaseAssertionLocked();
            }
        }
    }

    public IDisposable AcquireScope()
    {
        Acquire();
        return new WakelockScope(this);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _refCount = 0;
            ReleaseAssertionLocked();
        }
    }

    private void ReleaseAssertionLocked()
    {
        if (!_hasAssertion)
        {
            return;
        }

        _hasAssertion = false;
        uint id = _assertionId;
        _assertionId = 0;
        if (_releaseFn != null)
        {
            _ = _releaseFn(id);
        }
    }

    private void EnsureIoKitLoadedLocked()
    {
        if (_ioKitProbed)
        {
            return;
        }

        _ioKitProbed = true;
        if (NativeLibrary.TryLoad(IoKitPath, out nint handle))
        {
            if (NativeLibrary.TryGetExport(handle, "IOPMAssertionCreateWithName", out nint createSym))
            {
                _createFn = (delegate* unmanaged[Cdecl]<nint, uint, nint, uint*, int>)createSym;
            }

            if (NativeLibrary.TryGetExport(handle, "IOPMAssertionRelease", out nint releaseSym))
            {
                _releaseFn = (delegate* unmanaged[Cdecl]<uint, int>)releaseSym;
            }
        }
    }

    private static nint CreateCfString(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* ptr = bytes)
        {
            return ObjCRuntime.CFStringCreateWithBytes(0, ptr, bytes.Length, 0x08000100u, isExternalRepresentation: false);
        }
    }
}

/// <summary>Graceful unsupported desktop <see cref="ISensors"/> implementation for macOS.</summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsSensors : ISensors
{
    public bool IsSupported => false;

    public bool IsSensorSupported(SensorKind kind) => false;

    public bool IsMonitoring(SensorKind kind) => false;

    public bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI) => false;

    public void Stop(SensorKind kind) { }

    public event Action<SensorReading>? ReadingChanged
    {
        add { }
        remove { }
    }
}
