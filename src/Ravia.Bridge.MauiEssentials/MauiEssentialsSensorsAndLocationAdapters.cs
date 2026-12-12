using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;

namespace Ravia.Bridge.MauiEssentials;

internal sealed class MauiEssentialsPermissions : IPermissions
{
    public bool IsSupported => true;

    public async ValueTask<AppPermissionStatus> CheckStatusAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return AppPermissionStatus.Denied;
        }

        if (permission == AppPermission.Biometrics)
        {
            return CheckBiometricsPermission();
        }

        try
        {
            PermissionStatus status = permission switch
            {
                AppPermission.Camera => await Permissions.CheckStatusAsync<Permissions.Camera>().ConfigureAwait(false),
                AppPermission.Microphone => await Permissions.CheckStatusAsync<Permissions.Microphone>().ConfigureAwait(false),
                AppPermission.LocationWhenInUse => await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>().ConfigureAwait(false),
                AppPermission.LocationAlways => await Permissions.CheckStatusAsync<Permissions.LocationAlways>().ConfigureAwait(false),
                AppPermission.Notifications => await Permissions.CheckStatusAsync<Permissions.PostNotifications>().ConfigureAwait(false),
                AppPermission.Photos => await Permissions.CheckStatusAsync<Permissions.Photos>().ConfigureAwait(false),
                AppPermission.Contacts => await Permissions.CheckStatusAsync<Permissions.ContactsRead>().ConfigureAwait(false),
                AppPermission.Bluetooth => await Permissions.CheckStatusAsync<Permissions.Bluetooth>().ConfigureAwait(false),
                _ => PermissionStatus.Unknown,
            };
            return MapPermissionStatus(status);
        }
        catch (FeatureNotSupportedException)
        {
            return AppPermissionStatus.Unavailable;
        }
        catch
        {
            return AppPermissionStatus.Denied;
        }
    }

    public async ValueTask<AppPermissionStatus> RequestAsync(
        AppPermission permission,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return AppPermissionStatus.Denied;
        }

        if (permission == AppPermission.Biometrics)
        {
            return CheckBiometricsPermission();
        }

        try
        {
            PermissionStatus status = permission switch
            {
                AppPermission.Camera => await Permissions.RequestAsync<Permissions.Camera>().ConfigureAwait(false),
                AppPermission.Microphone => await Permissions.RequestAsync<Permissions.Microphone>().ConfigureAwait(false),
                AppPermission.LocationWhenInUse => await Permissions.RequestAsync<Permissions.LocationWhenInUse>().ConfigureAwait(false),
                AppPermission.LocationAlways => await Permissions.RequestAsync<Permissions.LocationAlways>().ConfigureAwait(false),
                AppPermission.Notifications => await Permissions.RequestAsync<Permissions.PostNotifications>().ConfigureAwait(false),
                AppPermission.Photos => await Permissions.RequestAsync<Permissions.Photos>().ConfigureAwait(false),
                AppPermission.Contacts => await Permissions.RequestAsync<Permissions.ContactsRead>().ConfigureAwait(false),
                AppPermission.Bluetooth => await Permissions.RequestAsync<Permissions.Bluetooth>().ConfigureAwait(false),
                _ => PermissionStatus.Unknown,
            };
            return MapPermissionStatus(status);
        }
        catch (FeatureNotSupportedException)
        {
            return AppPermissionStatus.Unavailable;
        }
        catch
        {
            return AppPermissionStatus.Denied;
        }
    }

    public bool ShouldShowRationale(AppPermission permission) => permission switch
    {
        AppPermission.Camera => Permissions.ShouldShowRationale<Permissions.Camera>(),
        AppPermission.Microphone => Permissions.ShouldShowRationale<Permissions.Microphone>(),
        AppPermission.LocationWhenInUse => Permissions.ShouldShowRationale<Permissions.LocationWhenInUse>(),
        AppPermission.LocationAlways => Permissions.ShouldShowRationale<Permissions.LocationAlways>(),
        AppPermission.Notifications => Permissions.ShouldShowRationale<Permissions.PostNotifications>(),
        AppPermission.Photos => Permissions.ShouldShowRationale<Permissions.Photos>(),
        AppPermission.Contacts => Permissions.ShouldShowRationale<Permissions.ContactsRead>(),
        AppPermission.Bluetooth => Permissions.ShouldShowRationale<Permissions.Bluetooth>(),
        AppPermission.Biometrics => false,
        _ => false,
    };

    private static AppPermissionStatus CheckBiometricsPermission()
    {
#if IOS
        using var ctx = new LocalAuthentication.LAContext();
        if (ctx.CanEvaluatePolicy(LocalAuthentication.LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out Foundation.NSError? err))
        {
            return AppPermissionStatus.Granted;
        }

        if (err is null)
        {
            return AppPermissionStatus.Unavailable;
        }

        return (LocalAuthentication.LAStatus)(long)err.Code switch
        {
            LocalAuthentication.LAStatus.BiometryNotAvailable => AppPermissionStatus.Unavailable,
            LocalAuthentication.LAStatus.BiometryNotEnrolled => AppPermissionStatus.Disabled,
            LocalAuthentication.LAStatus.BiometryLockout => AppPermissionStatus.Restricted,
            _ => AppPermissionStatus.Denied,
        };
#elif ANDROID
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return AppPermissionStatus.Unavailable;
        }

        global::Android.Content.Context? ctx = global::Android.App.Application.Context;
        if (ctx is null)
        {
            return AppPermissionStatus.Unavailable;
        }

        return ctx.CheckSelfPermission("android.permission.USE_BIOMETRIC") == global::Android.Content.PM.Permission.Granted
            ? AppPermissionStatus.Granted
            : AppPermissionStatus.Denied;
#else
        return AppPermissionStatus.Unavailable;
#endif
    }

    private static AppPermissionStatus MapPermissionStatus(PermissionStatus status) => status switch
    {
        PermissionStatus.Granted => AppPermissionStatus.Granted,
        PermissionStatus.Denied => AppPermissionStatus.Denied,
        PermissionStatus.Disabled => AppPermissionStatus.Disabled,
        PermissionStatus.Restricted => AppPermissionStatus.Restricted,
        PermissionStatus.Limited => AppPermissionStatus.Limited,
        _ => AppPermissionStatus.Unknown,
    };
}

internal sealed class MauiEssentialsGeolocation : IGeolocation, IDisposable
{
    private readonly Lock _lock = new();
    private bool _listening;
    private bool _disposed;

    public bool IsSupported => true;

    public bool IsListening
    {
        get
        {
            lock (_lock)
            {
                return _listening;
            }
        }
    }

    public event Action<GeolocationReading>? LocationChanged;

    public async ValueTask<GeolocationResult> GetLastKnownLocationAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new GeolocationResult(GeolocationStatus.Cancelled);
        }

        try
        {
            Location? loc = await Geolocation.Default.GetLastKnownLocationAsync().ConfigureAwait(false);
            return loc is not null
                ? new GeolocationResult(GeolocationStatus.Ok, MapLocation(loc))
                : new GeolocationResult(GeolocationStatus.Timeout, ErrorMessage: "No cached location available.");
        }
        catch (FeatureNotSupportedException ex)
        {
            return new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: ex.Message);
        }
        catch (FeatureNotEnabledException ex)
        {
            return new GeolocationResult(GeolocationStatus.Disabled, ErrorMessage: ex.Message);
        }
        catch (PermissionException ex)
        {
            return new GeolocationResult(GeolocationStatus.PermissionDenied, ErrorMessage: ex.Message);
        }
        catch (OperationCanceledException)
        {
            return new GeolocationResult(GeolocationStatus.Cancelled);
        }
        catch (Exception ex)
        {
            return new GeolocationResult(GeolocationStatus.Error, ErrorMessage: ex.Message);
        }
    }

    public async ValueTask<GeolocationResult> GetLocationAsync(
        GeolocationRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new GeolocationResult(GeolocationStatus.Cancelled);
        }

        try
        {
            var mauiRequest = new Microsoft.Maui.Devices.Sensors.GeolocationRequest(
                MapAccuracy(request.Accuracy),
                request.EffectiveTimeout);
            Location? loc = await Geolocation.Default.GetLocationAsync(mauiRequest, cancellationToken).ConfigureAwait(false);
            return loc is not null
                ? new GeolocationResult(GeolocationStatus.Ok, MapLocation(loc))
                : new GeolocationResult(GeolocationStatus.Timeout, ErrorMessage: "Location request timed out.");
        }
        catch (FeatureNotSupportedException ex)
        {
            return new GeolocationResult(GeolocationStatus.Unavailable, ErrorMessage: ex.Message);
        }
        catch (FeatureNotEnabledException ex)
        {
            return new GeolocationResult(GeolocationStatus.Disabled, ErrorMessage: ex.Message);
        }
        catch (PermissionException ex)
        {
            return new GeolocationResult(GeolocationStatus.PermissionDenied, ErrorMessage: ex.Message);
        }
        catch (OperationCanceledException)
        {
            return new GeolocationResult(GeolocationStatus.Cancelled);
        }
        catch (Exception ex)
        {
            return new GeolocationResult(GeolocationStatus.Error, ErrorMessage: ex.Message);
        }
    }

    public async ValueTask<bool> StartListeningAsync(
        GeolocationListeningRequest request = default,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return false;
            }

            if (_listening)
            {
                return true;
            }
        }

        try
        {
            Geolocation.Default.LocationChanged += OnMauiLocationChanged;
            var mauiReq = new Microsoft.Maui.Devices.Sensors.GeolocationListeningRequest(
                MapAccuracy(request.Accuracy),
                request.EffectiveMinimumTime);
            bool started = await Geolocation.Default.StartListeningForegroundAsync(mauiReq).ConfigureAwait(false);
            lock (_lock)
            {
                if (started && !_disposed)
                {
                    _listening = true;
                }
                else
                {
                    Geolocation.Default.LocationChanged -= OnMauiLocationChanged;
                }
            }

            return started;
        }
        catch
        {
            Geolocation.Default.LocationChanged -= OnMauiLocationChanged;
            return false;
        }
    }

    public void StopListening()
    {
        lock (_lock)
        {
            if (!_listening)
            {
                return;
            }

            _listening = false;
            Geolocation.Default.LocationChanged -= OnMauiLocationChanged;
            try
            {
                Geolocation.Default.StopListeningForeground();
            }
            catch
            {
                // Ignore teardown race.
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }

        StopListening();
    }

    private void OnMauiLocationChanged(object? sender, GeolocationLocationChangedEventArgs e)
    {
        if (e.Location is not null)
        {
            LocationChanged?.Invoke(MapLocation(e.Location));
        }
    }

    private static Microsoft.Maui.Devices.Sensors.GeolocationAccuracy MapAccuracy(GeolocationAccuracy accuracy) => accuracy switch
    {
        GeolocationAccuracy.Lowest => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.Lowest,
        GeolocationAccuracy.Low => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.Low,
        GeolocationAccuracy.Medium => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.Medium,
        GeolocationAccuracy.High => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.High,
        GeolocationAccuracy.Best => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.Best,
        _ => Microsoft.Maui.Devices.Sensors.GeolocationAccuracy.Default,
    };

    private static GeolocationReading MapLocation(Location loc) => new(
        Latitude: loc.Latitude,
        Longitude: loc.Longitude,
        Altitude: loc.Altitude,
        AccuracyMeters: loc.Accuracy,
        CourseDegrees: loc.Course,
        SpeedMetersPerSecond: loc.Speed,
        TimestampUtc: loc.Timestamp,
        IsFromMockProvider: loc.IsFromMockProvider);
}

internal sealed class MauiEssentialsSensors : ISensors, IDisposable
{
    private readonly Lock _lock = new();
    private bool _disposed;

    public bool IsSupported =>
        Accelerometer.Default.IsSupported ||
        Gyroscope.Default.IsSupported ||
        Magnetometer.Default.IsSupported ||
        Barometer.Default.IsSupported ||
        Compass.Default.IsSupported ||
        OrientationSensor.Default.IsSupported;

    public event Action<SensorReading>? ReadingChanged;

    public bool IsSensorSupported(SensorKind kind) => kind switch
    {
        SensorKind.Accelerometer => Accelerometer.Default.IsSupported,
        SensorKind.Gyroscope => Gyroscope.Default.IsSupported,
        SensorKind.Magnetometer => Magnetometer.Default.IsSupported,
        SensorKind.Barometer => Barometer.Default.IsSupported,
        SensorKind.Compass => Compass.Default.IsSupported,
        SensorKind.Orientation => OrientationSensor.Default.IsSupported,
        _ => false,
    };

    public bool IsMonitoring(SensorKind kind) => kind switch
    {
        SensorKind.Accelerometer => Accelerometer.Default.IsMonitoring,
        SensorKind.Gyroscope => Gyroscope.Default.IsMonitoring,
        SensorKind.Magnetometer => Magnetometer.Default.IsMonitoring,
        SensorKind.Barometer => Barometer.Default.IsMonitoring,
        SensorKind.Compass => Compass.Default.IsMonitoring,
        SensorKind.Orientation => OrientationSensor.Default.IsMonitoring,
        _ => false,
    };

    public bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI)
    {
        Microsoft.Maui.Devices.Sensors.SensorSpeed mauiSpeed = MapSpeed(speed);
        lock (_lock)
        {
            if (_disposed || !IsSensorSupported(kind))
            {
                return false;
            }

            if (IsMonitoring(kind))
            {
                return true;
            }

            try
            {
                switch (kind)
                {
                    case SensorKind.Accelerometer:
                        Accelerometer.Default.ReadingChanged += OnAccelerometerChanged;
                        Accelerometer.Default.Start(mauiSpeed);
                        return true;
                    case SensorKind.Gyroscope:
                        Gyroscope.Default.ReadingChanged += OnGyroscopeChanged;
                        Gyroscope.Default.Start(mauiSpeed);
                        return true;
                    case SensorKind.Magnetometer:
                        Magnetometer.Default.ReadingChanged += OnMagnetometerChanged;
                        Magnetometer.Default.Start(mauiSpeed);
                        return true;
                    case SensorKind.Barometer:
                        Barometer.Default.ReadingChanged += OnBarometerChanged;
                        Barometer.Default.Start(mauiSpeed);
                        return true;
                    case SensorKind.Compass:
                        Compass.Default.ReadingChanged += OnCompassChanged;
                        Compass.Default.Start(mauiSpeed);
                        return true;
                    case SensorKind.Orientation:
                        OrientationSensor.Default.ReadingChanged += OnOrientationChanged;
                        OrientationSensor.Default.Start(mauiSpeed);
                        return true;
                    default:
                        return false;
                }
            }
            catch (FeatureNotSupportedException)
            {
                DetachSensorHandler(kind);
                return false;
            }
            catch
            {
                DetachSensorHandler(kind);
                return false;
            }
        }
    }

    public void Stop(SensorKind kind)
    {
        lock (_lock)
        {
            if (!IsMonitoring(kind))
            {
                return;
            }

            try
            {
                switch (kind)
                {
                    case SensorKind.Accelerometer:
                        Accelerometer.Default.Stop();
                        break;
                    case SensorKind.Gyroscope:
                        Gyroscope.Default.Stop();
                        break;
                    case SensorKind.Magnetometer:
                        Magnetometer.Default.Stop();
                        break;
                    case SensorKind.Barometer:
                        Barometer.Default.Stop();
                        break;
                    case SensorKind.Compass:
                        Compass.Default.Stop();
                        break;
                    case SensorKind.Orientation:
                        OrientationSensor.Default.Stop();
                        break;
                }
            }
            catch
            {
                // Ignore OS sensor shutdown races.
            }
            finally
            {
                DetachSensorHandler(kind);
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
        }

        Stop(SensorKind.Accelerometer);
        Stop(SensorKind.Gyroscope);
        Stop(SensorKind.Magnetometer);
        Stop(SensorKind.Barometer);
        Stop(SensorKind.Compass);
        Stop(SensorKind.Orientation);
    }

    private void DetachSensorHandler(SensorKind kind)
    {
        switch (kind)
        {
            case SensorKind.Accelerometer:
                Accelerometer.Default.ReadingChanged -= OnAccelerometerChanged;
                break;
            case SensorKind.Gyroscope:
                Gyroscope.Default.ReadingChanged -= OnGyroscopeChanged;
                break;
            case SensorKind.Magnetometer:
                Magnetometer.Default.ReadingChanged -= OnMagnetometerChanged;
                break;
            case SensorKind.Barometer:
                Barometer.Default.ReadingChanged -= OnBarometerChanged;
                break;
            case SensorKind.Compass:
                Compass.Default.ReadingChanged -= OnCompassChanged;
                break;
            case SensorKind.Orientation:
                OrientationSensor.Default.ReadingChanged -= OnOrientationChanged;
                break;
        }
    }

    private void OnAccelerometerChanged(object? sender, AccelerometerChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Accelerometer,
            e.Reading.Acceleration.X,
            e.Reading.Acceleration.Y,
            e.Reading.Acceleration.Z,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private void OnGyroscopeChanged(object? sender, GyroscopeChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Gyroscope,
            e.Reading.AngularVelocity.X,
            e.Reading.AngularVelocity.Y,
            e.Reading.AngularVelocity.Z,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private void OnMagnetometerChanged(object? sender, MagnetometerChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Magnetometer,
            e.Reading.MagneticField.X,
            e.Reading.MagneticField.Y,
            e.Reading.MagneticField.Z,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private void OnBarometerChanged(object? sender, BarometerChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Barometer,
            Scalar: e.Reading.PressureInHectopascals,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private void OnCompassChanged(object? sender, CompassChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Compass,
            Scalar: e.Reading.HeadingMagneticNorth,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private void OnOrientationChanged(object? sender, OrientationSensorChangedEventArgs e) =>
        ReadingChanged?.Invoke(new SensorReading(
            SensorKind.Orientation,
            e.Reading.Orientation.X,
            e.Reading.Orientation.Y,
            e.Reading.Orientation.Z,
            e.Reading.Orientation.W,
            TimestampTicks: DateTime.UtcNow.Ticks));

    private static Microsoft.Maui.Devices.Sensors.SensorSpeed MapSpeed(SensorSpeed speed) => speed switch
    {
        SensorSpeed.UI => Microsoft.Maui.Devices.Sensors.SensorSpeed.UI,
        SensorSpeed.Game => Microsoft.Maui.Devices.Sensors.SensorSpeed.Game,
        SensorSpeed.Fastest => Microsoft.Maui.Devices.Sensors.SensorSpeed.Fastest,
        _ => Microsoft.Maui.Devices.Sensors.SensorSpeed.Default,
    };
}
