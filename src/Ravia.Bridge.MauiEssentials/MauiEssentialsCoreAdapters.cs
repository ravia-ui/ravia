using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Networking;
using Microsoft.Maui.Storage;

namespace Ravia.Bridge.MauiEssentials;

internal sealed class MauiEssentialsLauncher : ILauncher
{
    public bool IsSupported => true;

    public async ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (uri is null || !uri.IsAbsoluteUri || cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        try
        {
            return await Launcher.Default.CanOpenAsync(uri).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new LauncherResult(LauncherStatus.Cancelled);
        }

        if (uri is null || !uri.IsAbsoluteUri)
        {
            return new LauncherResult(LauncherStatus.InvalidUri, "An absolute URI is required.");
        }

        try
        {
            bool opened = await Launcher.Default.TryOpenAsync(uri).ConfigureAwait(false);
            return opened
                ? LauncherResult.Opened
                : new LauncherResult(LauncherStatus.CannotOpen, $"No OS handler available for '{uri.Scheme}'.");
        }
        catch (OperationCanceledException)
        {
            return new LauncherResult(LauncherStatus.Cancelled);
        }
        catch (Exception ex)
        {
            return new LauncherResult(LauncherStatus.Error, ex.Message);
        }
    }

    public async ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new LauncherResult(LauncherStatus.Cancelled);
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return new LauncherResult(LauncherStatus.InvalidUri, "File path is required.");
        }

        try
        {
            bool opened = await Launcher.Default.OpenAsync(new OpenFileRequest
            {
                File = new ReadOnlyFile(filePath),
            }).ConfigureAwait(false);
            return opened
                ? LauncherResult.Opened
                : new LauncherResult(LauncherStatus.CannotOpen, "No OS handler available for file.");
        }
        catch (OperationCanceledException)
        {
            return new LauncherResult(LauncherStatus.Cancelled);
        }
        catch (Exception ex)
        {
            return new LauncherResult(LauncherStatus.Error, ex.Message);
        }
    }
}

internal sealed class MauiEssentialsPreferences : IPreferences
{
    public bool IsSupported => true;

    public bool ContainsKey(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Preferences.Default.ContainsKey(key, sharedName);
    }

    public void Remove(string key, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        Preferences.Default.Remove(key, sharedName);
    }

    public void Clear(string? sharedName = null) => Preferences.Default.Clear(sharedName);

    public string? GetString(string key, string? defaultValue = null, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Preferences.Default.Get(key, defaultValue, sharedName);
    }

    public void SetString(string key, string value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        Preferences.Default.Set(key, value, sharedName);
    }

    public bool GetBool(string key, bool defaultValue = false, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Preferences.Default.Get(key, defaultValue, sharedName);
    }

    public void SetBool(string key, bool value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        Preferences.Default.Set(key, value, sharedName);
    }

    public int GetInt(string key, int defaultValue = 0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Preferences.Default.Get(key, defaultValue, sharedName);
    }

    public void SetInt(string key, int value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        Preferences.Default.Set(key, value, sharedName);
    }

    public double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Preferences.Default.Get(key, defaultValue, sharedName);
    }

    public void SetDouble(string key, double value, string? sharedName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        Preferences.Default.Set(key, value, sharedName);
    }
}

internal sealed class MauiEssentialsConnectivity : IConnectivity, IDisposable
{
    private readonly Lock _lock = new();
    private Action<ConnectivityState>? _handlers;
    private bool _subscribed;
    private bool _disposed;
    private int _cachedStatePacked;

    public bool IsSupported => true;

    public ConnectivityState CurrentState
    {
        get
        {
            if (_subscribed)
            {
                return Unpack(Volatile.Read(ref _cachedStatePacked));
            }

            ConnectivityState snapshot = ReadLiveState();
            Volatile.Write(ref _cachedStatePacked, Pack(snapshot));
            return snapshot;
        }
    }

    public event Action<ConnectivityState>? ConnectivityChanged
    {
        add
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _handlers += value;
                if (!_subscribed)
                {
                    Volatile.Write(ref _cachedStatePacked, Pack(ReadLiveState()));
                    Connectivity.Current.ConnectivityChanged += OnMauiConnectivityChanged;
                    _subscribed = true;
                }
            }
        }
        remove
        {
            if (value is null)
            {
                return;
            }

            lock (_lock)
            {
                _handlers -= value;
                if (_handlers is null && _subscribed)
                {
                    Connectivity.Current.ConnectivityChanged -= OnMauiConnectivityChanged;
                    _subscribed = false;
                }
            }
        }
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
            _handlers = null;
            if (_subscribed)
            {
                Connectivity.Current.ConnectivityChanged -= OnMauiConnectivityChanged;
                _subscribed = false;
            }
        }
    }

    private void OnMauiConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        ConnectivityState next = MapState(e.NetworkAccess, e.ConnectionProfiles);
        Volatile.Write(ref _cachedStatePacked, Pack(next));
        Action<ConnectivityState>? snapshot;
        lock (_lock)
        {
            snapshot = _handlers;
        }

        snapshot?.Invoke(next);
    }

    private static ConnectivityState ReadLiveState() =>
        MapState(Connectivity.Current.NetworkAccess, Connectivity.Current.ConnectionProfiles);

    private static ConnectivityState MapState(
        Microsoft.Maui.Networking.NetworkAccess access,
        IEnumerable<ConnectionProfile> profiles)
    {
        NetworkAccess mappedAccess = access switch
        {
            Microsoft.Maui.Networking.NetworkAccess.None => NetworkAccess.None,
            Microsoft.Maui.Networking.NetworkAccess.Local => NetworkAccess.Local,
            Microsoft.Maui.Networking.NetworkAccess.ConstrainedInternet => NetworkAccess.ConstrainedInternet,
            Microsoft.Maui.Networking.NetworkAccess.Internet => NetworkAccess.Internet,
            _ => NetworkAccess.Unknown,
        };

        ConnectionProfiles mask = ConnectionProfiles.None;
        foreach (ConnectionProfile profile in profiles)
        {
            mask |= profile switch
            {
                ConnectionProfile.WiFi => ConnectionProfiles.WiFi,
                ConnectionProfile.Cellular => ConnectionProfiles.Cellular,
                ConnectionProfile.Ethernet => ConnectionProfiles.Ethernet,
                ConnectionProfile.Bluetooth => ConnectionProfiles.Bluetooth,
                _ => ConnectionProfiles.Unknown,
            };
        }

        return new ConnectivityState(mappedAccess, mask);
    }

    private static int Pack(ConnectivityState s) => ((int)s.Access << 16) | ((int)s.Profiles & 0xFFFF);

    private static ConnectivityState Unpack(int packed) =>
        new((NetworkAccess)((packed >> 16) & 0xFF), (ConnectionProfiles)(uint)(packed & 0xFFFF));
}

internal sealed class MauiEssentialsAppInfo : IAppInfo
{
    public bool IsSupported => true;

    public string PackageName => AppInfo.Current.PackageName ?? string.Empty;

    public string Name => AppInfo.Current.Name ?? string.Empty;

    public string VersionString => AppInfo.Current.VersionString ?? string.Empty;

    public string BuildString => AppInfo.Current.BuildString ?? string.Empty;

    public AppThemePreference RequestedTheme => AppInfo.Current.RequestedTheme switch
    {
        AppTheme.Light => AppThemePreference.Light,
        AppTheme.Dark => AppThemePreference.Dark,
        _ => AppThemePreference.Unspecified,
    };

    public AppLayoutDirection RequestedLayoutDirection =>
        AppInfo.Current.RequestedLayoutDirection == LayoutDirection.RightToLeft
            ? AppLayoutDirection.RightToLeft
            : AppLayoutDirection.LeftToRight;

    public void ShowSettingsUI() => AppInfo.Current.ShowSettingsUI();
}

internal sealed class MauiEssentialsDeviceInfo : IDeviceInfo
{
    public bool IsSupported => true;

    public string Model => DeviceInfo.Current.Model ?? string.Empty;

    public string Manufacturer => DeviceInfo.Current.Manufacturer ?? string.Empty;

    public string Name => DeviceInfo.Current.Name ?? string.Empty;

    public string VersionString => DeviceInfo.Current.VersionString ?? string.Empty;

    public DevicePlatformKind Platform
    {
        get
        {
            DevicePlatform p = DeviceInfo.Current.Platform;
            if (p == DevicePlatform.iOS)
            {
                return DevicePlatformKind.iOS;
            }

            if (p == DevicePlatform.Android)
            {
                return DevicePlatformKind.Android;
            }

            if (p == DevicePlatform.MacCatalyst || p == DevicePlatform.macOS)
            {
                return DevicePlatformKind.MacOS;
            }

            if (p == DevicePlatform.WinUI)
            {
                return DevicePlatformKind.Windows;
            }

            return DevicePlatformKind.Unknown;
        }
    }

    public DeviceIdiomKind Idiom
    {
        get
        {
            DeviceIdiom idiom = DeviceInfo.Current.Idiom;
            if (idiom == DeviceIdiom.Phone)
            {
                return DeviceIdiomKind.Phone;
            }

            if (idiom == DeviceIdiom.Tablet)
            {
                return DeviceIdiomKind.Tablet;
            }

            if (idiom == DeviceIdiom.Desktop)
            {
                return DeviceIdiomKind.Desktop;
            }

            if (idiom == DeviceIdiom.TV)
            {
                return DeviceIdiomKind.TV;
            }

            if (idiom == DeviceIdiom.Watch)
            {
                return DeviceIdiomKind.Watch;
            }

            return DeviceIdiomKind.Unknown;
        }
    }

    public DeviceTypeKind DeviceType => DeviceInfo.Current.DeviceType switch
    {
        Microsoft.Maui.Devices.DeviceType.Physical => DeviceTypeKind.Physical,
        Microsoft.Maui.Devices.DeviceType.Virtual => DeviceTypeKind.Virtual,
        _ => DeviceTypeKind.Unknown,
    };

    public bool IsLowPowerModeEnabled
    {
        get
        {
#if IOS
            return Foundation.NSProcessInfo.ProcessInfo.LowPowerModeEnabled;
#elif ANDROID
            try
            {
                global::Android.Content.Context? ctx = global::Android.App.Application.Context;
                return ctx?.GetSystemService(global::Android.Content.Context.PowerService) is global::Android.OS.PowerManager pm &&
                    pm.IsPowerSaveMode;
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }
    }
}

internal sealed class MauiEssentialsWakelock(IBridgeHostContext hostContext) : IWakelock, IDisposable
{
    private int _refCount;
    private int _disposed;

    public bool IsSupported => true;

    public bool IsActive => Volatile.Read(ref _refCount) > 0;

    public void Acquire()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (Interlocked.Increment(ref _refCount) == 1)
        {
            SetKeepScreenOn(true);
        }
    }

    public void Release()
    {
        while (true)
        {
            int current = Volatile.Read(ref _refCount);
            if (current <= 0)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _refCount, current - 1, current) == current)
            {
                if (current == 1)
                {
                    SetKeepScreenOn(false);
                }

                return;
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
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && Interlocked.Exchange(ref _refCount, 0) > 0)
        {
            SetKeepScreenOn(false);
        }
    }

    private void SetKeepScreenOn(bool keepOn)
    {
        if (hostContext.IsMainThread)
        {
            DeviceDisplay.Current.KeepScreenOn = keepOn;
        }
        else
        {
            _ = hostContext.TryPostMainThreadAction(() => DeviceDisplay.Current.KeepScreenOn = keepOn);
        }
    }
}
