using Ravia.Bridge;
using Ravia.Host.MacOS;
using Ravia.Host.MacOS.Bridge;

namespace Ravia.Host;

/// <summary>
/// Per-capability, NativeAOT trim-safe <see cref="RaviaAppBuilder"/> extensions allowing minimal macOS apps
/// to root only the specific native bridges they use (every unreferenced macOS adapter trims to 0 B).
/// </summary>
public static class MacOsBridgeBuilderExtensions
{
    /// <summary>
    /// Explicitly selects <see cref="MacOsDesktopHostProvider.Instance"/> on <paramref name="builder"/>
    /// without mutating <see cref="RaviaDesktopHostRegistry"/> (<c>M9.1D</c> <c>D1</c>).
    /// </summary>
    public static RaviaAppBuilder UseMacOsHost(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UseDesktopHostProvider(MacOsDesktopHostProvider.Instance);
    }

    /// <summary>
    /// Registers strictly lazy macOS Cocoa <see cref="IRaviaBridge"/> defaults onto <paramref name="builder"/>
    /// (trims to <c>0 B</c> when uncalled).
    /// </summary>
    public static RaviaAppBuilder UseMacOsBridge(
        this RaviaAppBuilder builder,
        MacOsBridgeOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge((services, hostContext) =>
            MacOsBridge.ConfigureDefaults(services, hostContext, options));
    }

    /// <summary>Registers only macOS <see cref="ILauncher"/> (<c>NSWorkspace</c>).</summary>
    public static RaviaAppBuilder UseMacOsLauncher(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<ILauncher>(() => new MacOsLauncher(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IPreferences"/> (<c>NSUserDefaults</c>).</summary>
    public static RaviaAppBuilder UseMacOsPreferences(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IPreferences>(static () => new MacOsPreferences());
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IConnectivity"/> (lazy <c>Network.framework</c> <c>nw_path_monitor</c>).</summary>
    public static RaviaAppBuilder UseMacOsConnectivity(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IConnectivity>(static () => new MacOsConnectivity());
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IAppInfo"/> (<c>NSBundle</c>).</summary>
    public static RaviaAppBuilder UseMacOsAppInfo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IAppInfo>(() => new MacOsAppInfo(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IDeviceInfo"/> (<c>sysctlbyname</c>).</summary>
    public static RaviaAppBuilder UseMacOsDeviceInfo(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IDeviceInfo>(static () => new MacOsDeviceInfo());
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IPermissions"/> (lazy <c>AVFoundation</c> / <c>CoreLocation</c> / <c>LocalAuthentication</c>).</summary>
    public static RaviaAppBuilder UseMacOsPermissions(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IPermissions>(() => new MacOsPermissions(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IGeolocation"/> (lazy main-thread <c>CLLocationManager</c>).</summary>
    public static RaviaAppBuilder UseMacOsGeolocation(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IGeolocation>(() => new MacOsGeolocation(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="ISensors"/> (graceful unsupported desktop fallback).</summary>
    public static RaviaAppBuilder UseMacOsSensors(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<ISensors>(static () => new MacOsSensors());
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IWakelock"/> (lazy <c>IOKit</c> display sleep assertion).</summary>
    public static RaviaAppBuilder UseMacOsWakelock(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IWakelock>(static () => new MacOsWakelock());
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IBiometrics"/> (lazy <c>LocalAuthentication.framework</c> Touch ID / passcode).</summary>
    public static RaviaAppBuilder UseMacOsBiometrics(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IBiometrics>(() => new MacOsBiometrics(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IAccessibilityAnnouncer"/> (<c>AXAnnouncementRequested</c>).</summary>
    public static RaviaAppBuilder UseMacOsAccessibilityAnnouncer(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, hostContext) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IAccessibilityAnnouncer>(() => new MacOsAccessibilityAnnouncer(hostContext));
            }
        });
    }

    /// <summary>Registers only macOS <see cref="IRestorationState"/> (file-backed under Application Support).</summary>
    public static RaviaAppBuilder UseMacOsRestoration(this RaviaAppBuilder builder, RestorationOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(builder);
        RestorationOptions normalized = options.Normalize();
        return builder
            .UseRestoration(normalized)
            .ConfigureBridge((services, hostContext) =>
            {
                if (OperatingSystem.IsMacOS())
                {
                    services.RegisterOrUpdateDefault<IRestorationState>(() =>
                    {
                        if (hostContext.TryGetHostExtension<IRestorationHostSource>(out IRestorationHostSource? hostSource))
                        {
                            return new HostRestorationState(hostSource, normalized);
                        }

                        return new HostRestorationState(new MacOsRestorationHostSource(hostContext.ApplicationTitle, normalized), normalized);
                    });
                }
            });
    }

    /// <summary>Registers only macOS <see cref="IBackgroundTasks"/> (graceful unsupported desktop adapter).</summary>
    public static RaviaAppBuilder UseMacOsBackgroundTasks(this RaviaAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ConfigureBridge(static (services, _) =>
        {
            if (OperatingSystem.IsMacOS())
            {
                services.RegisterOrUpdateDefault<IBackgroundTasks>(static () => MacOsBackgroundTasks.Instance, ownsLifetime: false);
            }
        });
    }
}
