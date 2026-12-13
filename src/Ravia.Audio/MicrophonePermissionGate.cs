using Ravia.Bridge;

namespace Ravia.Audio;

/// <summary>
/// Pure microphone-permission decision shared by the capture adapters: the bridge <see cref="IPermissions"/> service is
/// authoritative when it is supported (a denial never falls through to the native prompt); the native fallback
/// (<c>AVCaptureDevice.requestAccess(.audio)</c> / <c>IAndroidHostHooks.RequestPermissionsAsync(RECORD_AUDIO)</c>) is used
/// only when no permission service is registered or it reports the microphone as <see cref="AppPermissionStatus.Unavailable"/>.
/// </summary>
public static class MicrophonePermissionGate
{
    /// <summary>Returns <c>true</c> when microphone access is granted.</summary>
    /// <param name="permissions">The bridge permission service (may be unsupported or <c>null</c>).</param>
    /// <param name="nativeFallback">Platform prompt used when <paramref name="permissions"/> cannot decide.</param>
    /// <param name="ct">Cancellation.</param>
    public static async ValueTask<bool> EnsureAsync(
        IPermissions? permissions,
        Func<CancellationToken, ValueTask<bool>> nativeFallback,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nativeFallback);
        if (permissions is null || !permissions.IsSupported)
        {
            return await nativeFallback(ct).ConfigureAwait(true);
        }

        AppPermissionStatus status = await permissions.CheckStatusAsync(AppPermission.Microphone, ct).ConfigureAwait(true);
        if (IsGranted(status))
        {
            return true;
        }

        if (status == AppPermissionStatus.Unavailable)
        {
            return await nativeFallback(ct).ConfigureAwait(true);
        }

        if (status is AppPermissionStatus.Restricted or AppPermissionStatus.Disabled)
        {
            // Policy-controlled: prompting cannot change it.
            return false;
        }

        status = await permissions.RequestAsync(AppPermission.Microphone, ct).ConfigureAwait(true);
        return status == AppPermissionStatus.Unavailable
            ? await nativeFallback(ct).ConfigureAwait(true)
            : IsGranted(status);
    }

    /// <summary><c>true</c> for <see cref="AppPermissionStatus.Granted"/> and <see cref="AppPermissionStatus.Limited"/>.</summary>
    public static bool IsGranted(AppPermissionStatus status) =>
        status is AppPermissionStatus.Granted or AppPermissionStatus.Limited;
}
