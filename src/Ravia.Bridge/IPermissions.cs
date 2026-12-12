namespace Ravia.Bridge;

/// <summary>Portable runtime OS permissions checked or requested through <see cref="IPermissions"/>.</summary>
public enum AppPermission : byte
{
    /// <summary>Camera capture access.</summary>
    Camera = 0,

    /// <summary>Microphone audio capture access.</summary>
    Microphone = 1,

    /// <summary>Location access while the app is in the foreground.</summary>
    LocationWhenInUse = 2,

    /// <summary>Background and foreground location access.</summary>
    LocationAlways = 3,

    /// <summary>Local/remote user notification delivery.</summary>
    Notifications = 4,

    /// <summary>Photo library read/write access.</summary>
    Photos = 5,

    /// <summary>Address book / contacts read access.</summary>
    Contacts = 6,

    /// <summary>Bluetooth discovery and peripheral access.</summary>
    Bluetooth = 7,

    /// <summary>Biometric authentication capability (Face ID / Touch ID / Android BiometricPrompt).</summary>
    Biometrics = 8,
}

/// <summary>Authorization state returned by <see cref="IPermissions"/>.</summary>
public enum AppPermissionStatus : byte
{
    /// <summary>Permission has not yet been requested or state is indeterminate.</summary>
    Unknown = 0,

    /// <summary>User or system denied permission.</summary>
    Denied = 1,

    /// <summary>Underlying OS feature is disabled globally (e.g., Location Services off).</summary>
    Disabled = 2,

    /// <summary>Permission is granted.</summary>
    Granted = 3,

    /// <summary>Permission is restricted by enterprise policy or parental controls.</summary>
    Restricted = 4,

    /// <summary>Permission is granted with limited scope (e.g., iOS Selected Photos).</summary>
    Limited = 5,

    /// <summary>Permission model is unavailable on this host.</summary>
    Unavailable = 6,
}

/// <summary>
/// Zero-reflection, NativeAOT-safe runtime OS permission checker and requester.
/// </summary>
public interface IPermissions
{
    /// <summary>True when this host supports checking or requesting runtime OS permissions.</summary>
    bool IsSupported { get; }

    /// <summary>Queries the current authorization status for <paramref name="permission"/> without prompting.</summary>
    ValueTask<AppPermissionStatus> CheckStatusAsync(AppPermission permission, CancellationToken cancellationToken = default);

    /// <summary>Requests runtime authorization for <paramref name="permission"/> if not already granted.</summary>
    ValueTask<AppPermissionStatus> RequestAsync(AppPermission permission, CancellationToken cancellationToken = default);

    /// <summary>Returns <c>true</c> if the OS recommends displaying an explanatory UI rationale before requesting <paramref name="permission"/>.</summary>
    bool ShouldShowRationale(AppPermission permission);
}
