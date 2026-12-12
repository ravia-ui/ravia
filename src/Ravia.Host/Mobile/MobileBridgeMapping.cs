using System.Diagnostics.CodeAnalysis;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>Native mobile haptic generator family selected for a <see cref="HapticFeedbackKind"/>.</summary>
public enum MobileHapticChannel : byte
{
    /// <summary>Selection tick (<c>UISelectionFeedbackGenerator</c> / Android <c>CLOCK_TICK</c>).</summary>
    Selection = 0,

    /// <summary>Physical impact (<c>UIImpactFeedbackGenerator</c> / Android <c>KEYBOARD_TAP</c> or <c>LONG_PRESS</c>).</summary>
    Impact = 1,

    /// <summary>Notification outcome (<c>UINotificationFeedbackGenerator</c> / Android <c>CONFIRM</c> or <c>REJECT</c>).</summary>
    Notification = 2,
}

/// <summary>
/// Deterministic cross-platform haptic descriptor mapped from <see cref="HapticFeedbackKind"/> for
/// native iOS UIKit generators, Android <c>HapticFeedbackConstants</c>, and <c>Maui.Essentials</c> fallback.
/// </summary>
public readonly record struct MobileHapticDescriptor(
    MobileHapticChannel Channel,
    byte VariantIndex,
    bool FallbackUseLongPress);

/// <summary>
/// Pure, offline-testable mapping and validation helpers shared by <c>Ravia.Bridge.MauiEssentials</c>
/// (compiled and verified on <c>net11.0</c> even when mobile workloads are not installed).
/// </summary>
public static class MobileBridgeMapping
{
    /// <summary>
    /// Maps <see cref="HapticFeedbackKind"/> to its native mobile generator channel, variant index
    /// (iOS <c>UIImpactFeedbackStyle</c>/<c>UINotificationFeedbackType</c>), and <c>Maui.Essentials</c> fallback.
    /// </summary>
    public static MobileHapticDescriptor MapHaptic(HapticFeedbackKind kind) => kind switch
    {
        HapticFeedbackKind.Selection => new MobileHapticDescriptor(MobileHapticChannel.Selection, 0, FallbackUseLongPress: false),
        HapticFeedbackKind.ImpactLight => new MobileHapticDescriptor(MobileHapticChannel.Impact, 0, FallbackUseLongPress: false),
        HapticFeedbackKind.ImpactMedium => new MobileHapticDescriptor(MobileHapticChannel.Impact, 1, FallbackUseLongPress: false),
        HapticFeedbackKind.ImpactHeavy => new MobileHapticDescriptor(MobileHapticChannel.Impact, 2, FallbackUseLongPress: true),
        HapticFeedbackKind.Success => new MobileHapticDescriptor(MobileHapticChannel.Notification, 0, FallbackUseLongPress: false),
        HapticFeedbackKind.Warning => new MobileHapticDescriptor(MobileHapticChannel.Notification, 1, FallbackUseLongPress: true),
        HapticFeedbackKind.Error => new MobileHapticDescriptor(MobileHapticChannel.Notification, 2, FallbackUseLongPress: true),
        _ => new MobileHapticDescriptor(MobileHapticChannel.Impact, 0, FallbackUseLongPress: false),
    };

    /// <summary>
    /// Builds a collision-free composite key for <c>Maui.Essentials.SecureStorage</c> from
    /// (<paramref name="service"/>, <paramref name="account"/>) using length-prefixed encoding so
    /// embedded colons never alias distinct keys.
    /// </summary>
    public static string BuildSecureStoreKey(string service, string account)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        string s = service.Trim();
        string a = account.Trim();
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"ravia:{s.Length}:{s}:{a}");
    }

    /// <summary>
    /// Normalizes <see cref="FileFilter"/> extensions into deduplicated lowercase dot-prefixed extensions
    /// (e.g., <c>".png"</c>, <c>".txt"</c>) for mobile file pickers.
    /// </summary>
    public static string[] NormalizeFileExtensions(IReadOnlyList<FileFilter>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return Array.Empty<string>();
        }

        var unique = new List<string>(filters.Count * 2);
        for (int i = 0; i < filters.Count; i++)
        {
            IReadOnlyList<string>? exts = filters[i].Extensions;
            if (exts is null)
            {
                continue;
            }

            for (int j = 0; j < exts.Count; j++)
            {
                string raw = exts[j]?.Trim() ?? string.Empty;
                if (raw.Length == 0 || raw == "*" || raw == ".*")
                {
                    continue;
                }

                string normalized = raw.StartsWith('.')
                    ? raw.ToLowerInvariant()
                    : "." + raw.ToLowerInvariant();
                if (!unique.Contains(normalized, StringComparer.Ordinal))
                {
                    unique.Add(normalized);
                }
            }
        }

        return unique.ToArray();
    }

    /// <summary>Validates a <see cref="ShareRequest"/> prior to invoking the mobile OS share sheet.</summary>
    public static bool ValidateShareRequest(in ShareRequest request, out string? errorMessage)
    {
        if (!request.HasContent)
        {
            errorMessage = "Share request contains no text, URL, or file paths.";
            return false;
        }

        if (request.Url is not null && !request.Url.IsAbsoluteUri)
        {
            errorMessage = "Share URI must be absolute.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    /// <summary>Encodes a managed clipboard string into <paramref name="destination"/> as UTF-8 bytes without truncation corruption.</summary>
    public static bool TryWriteClipboardUtf8(string? text, Span<byte> destination, out int bytesWritten)
    {
        if (string.IsNullOrEmpty(text))
        {
            bytesWritten = 0;
            return false;
        }

        int needed = Encoding.UTF8.GetByteCount(text);
        if (needed > destination.Length)
        {
            bytesWritten = 0;
            return false;
        }

        bytesWritten = Encoding.UTF8.GetBytes(text, destination);
        return bytesWritten > 0;
    }

    /// <summary>
    /// Extracts a single safe direct-child filename from <paramref name="defaultFileName"/> for composing
    /// a destination file inside a user-picked writable directory (preventing absolute-path overrides,
    /// parent traversal segments, and embedded directory separators).
    /// </summary>
    public static string SanitizeSaveFileName(string? defaultFileName, string fallback = "export")
    {
        if (string.IsNullOrWhiteSpace(defaultFileName))
        {
            return fallback;
        }

        ReadOnlySpan<char> trimmed = defaultFileName.AsSpan().Trim();
        int lastSep = trimmed.LastIndexOfAny('/', '\\');
        ReadOnlySpan<char> candidate = lastSep >= 0 ? trimmed[(lastSep + 1)..] : trimmed;
        if (candidate.IsEmpty ||
            candidate.SequenceEqual(".") ||
            candidate.SequenceEqual("..") ||
            candidate.IndexOf('\0') >= 0)
        {
            return fallback;
        }

        return candidate.ToString();
    }

    /// <summary>
    /// Normalizes a filesystem path key for security-scoped URL caches by stripping redundant trailing
    /// directory separators while preserving root paths such as <c>"/"</c>.
    /// </summary>
    public static string NormalizeSecurityScopedPathKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string trimmed = path.TrimEnd('/', '\\');
        return trimmed.Length == 0 ? "/" : trimmed;
    }

    /// <summary>
    /// Looks up a cached security-scoped URL entry for <paramref name="path"/> by exact match first,
    /// then walking parent directories so child paths inside a user-picked folder (such as iOS
    /// <see cref="IFileDialog.SaveAsync"/> destinations) automatically resolve the folder's security scope.
    /// </summary>
    public static bool TryResolveSecurityScopedCacheKey<TValue>(
        IReadOnlyDictionary<string, TValue> cache,
        string path,
        [MaybeNullWhen(false)] out TValue value)
    {
        ArgumentNullException.ThrowIfNull(cache);
        string current = NormalizeSecurityScopedPathKey(path);
        while (current.Length > 0)
        {
            if (cache.TryGetValue(current, out TValue? found))
            {
                value = found;
                return true;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent))
            {
                break;
            }

            string normalizedParent = NormalizeSecurityScopedPathKey(parent);
            if (string.Equals(normalizedParent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = normalizedParent;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Maps <see cref="MediaKind"/> to standalone <c>Microsoft.Maui.Media.MediaPicker</c>'s discrete
    /// photo vs. video operations, explicitly rejecting <see cref="MediaKind.Any"/> (and unknown enum values)
    /// because <c>Maui.Essentials</c> provides no combined photo+video picker or camera capture API.
    /// </summary>
    public static bool TryMapMauiMediaKind(
        MediaKind kind,
        bool isCapture,
        out bool isVideo,
        out string? unavailableReason)
    {
        switch (kind)
        {
            case MediaKind.Photo:
                isVideo = false;
                unavailableReason = null;
                return true;
            case MediaKind.Video:
                isVideo = true;
                unavailableReason = null;
                return true;
            default:
                isVideo = false;
                unavailableReason = isCapture
                    ? "Combined photo/video camera capture (MediaKind.Any) is not supported by Maui.Essentials; specify MediaKind.Photo or MediaKind.Video."
                    : "Combined photo/video library picking (MediaKind.Any) is not supported by Maui.Essentials; specify MediaKind.Photo or MediaKind.Video.";
                return false;
        }
    }

    /// <summary>Android 13+ (API 33 / Tiramisu) runtime notification permission name.</summary>
    public const string AndroidPostNotificationsPermission = "android.permission.POST_NOTIFICATIONS";

    /// <summary>Default audible Android <c>NotificationChannel</c> identifier (<c>"ravia_default"</c>).</summary>
    public const string AndroidDefaultNotificationChannelId = "ravia_default";

    /// <summary>Silent Android <c>NotificationChannel</c> identifier (<c>"ravia_silent"</c>) used when <see cref="NotificationRequest.PlaySound"/> is <c>false</c>.</summary>
    public const string AndroidSilentNotificationChannelId = "ravia_silent";

    /// <summary>Selects the appropriate Android <c>NotificationChannel</c> identifier for <paramref name="playSound"/>.</summary>
    public static string SelectAndroidNotificationChannelId(bool playSound) =>
        playSound ? AndroidDefaultNotificationChannelId : AndroidSilentNotificationChannelId;

    /// <summary>
    /// Computes a deterministic non-negative 32-bit FNV-1a numeric notification ID paired with the exact
    /// string <c>tag</c> passed to <c>NotificationManager.Notify(tag, id, notification)</c>.
    /// </summary>
    public static int ComputeAndroidNotificationNumericId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        uint hash = 2166136261u;
        for (int i = 0; i < id.Length; i++)
        {
            hash ^= id[i];
            hash *= 16777619u;
        }

        return (int)(hash & 0x7FFF_FFFFu);
    }

    /// <summary>
    /// Evaluates Android <see cref="NotificationPermissionStatus"/> across pre-API-33 (install-time / system toggle)
    /// and API 33+ (<c>POST_NOTIFICATIONS</c> runtime grant + system toggle) devices.
    /// </summary>
    public static NotificationPermissionStatus EvaluateAndroidNotificationPermission(
        int sdkInt,
        bool notificationsEnabledInSettings,
        bool postNotificationsRuntimeGranted,
        bool hasActivityForPrompt = true)
    {
        if (sdkInt < 33)
        {
            return notificationsEnabledInSettings
                ? NotificationPermissionStatus.Granted
                : NotificationPermissionStatus.Denied;
        }

        if (postNotificationsRuntimeGranted)
        {
            return notificationsEnabledInSettings
                ? NotificationPermissionStatus.Granted
                : NotificationPermissionStatus.Denied;
        }

        return hasActivityForPrompt
            ? NotificationPermissionStatus.Denied
            : NotificationPermissionStatus.NotDetermined;
    }

    /// <summary>Android <c>BiometricManager.Authenticators.BIOMETRIC_STRONG</c> bitmask (<c>0x000F</c>).</summary>
    public const int AndroidAuthenticatorBiometricStrong = 0x0000_000F;

    /// <summary>Android <c>BiometricManager.Authenticators.BIOMETRIC_WEAK</c> bitmask (<c>0x00FF</c>).</summary>
    public const int AndroidAuthenticatorBiometricWeak = 0x0000_00FF;

    /// <summary>Android <c>BiometricManager.Authenticators.DEVICE_CREDENTIAL</c> bitmask (<c>0x8000</c>).</summary>
    public const int AndroidAuthenticatorDeviceCredential = 0x0000_8000;

    /// <summary>
    /// Selects the exact API-level-safe Android <c>BiometricPrompt</c> authenticator/negative-button configuration
    /// across the 4 framework tiers (API 28, API 29, API 30, and API 31+) with zero AndroidX.
    /// </summary>
    public static AndroidBiometricPromptConfig SelectAndroidBiometricPromptConfig(
        int sdkInt,
        bool allowDeviceCredentialFallback)
    {
        if (sdkInt < 28)
        {
            return new AndroidBiometricPromptConfig(
                Supported: false,
                UseBiometricManager: false,
                UseAllowedAuthenticators: false,
                UseDeviceCredentialAllowedFlag: false,
                RequiresNegativeButton: false,
                AllowedAuthenticatorsMask: 0);
        }

        if (sdkInt == 28)
        {
            // API 28 lacks BiometricManager and SetDeviceCredentialAllowed; SetNegativeButton is mandatory.
            return new AndroidBiometricPromptConfig(
                Supported: true,
                UseBiometricManager: false,
                UseAllowedAuthenticators: false,
                UseDeviceCredentialAllowedFlag: false,
                RequiresNegativeButton: true,
                AllowedAuthenticatorsMask: 0);
        }

        if (sdkInt == 29)
        {
            // API 29 introduces BiometricManager and SetDeviceCredentialAllowed (mutually exclusive with SetNegativeButton).
            return new AndroidBiometricPromptConfig(
                Supported: true,
                UseBiometricManager: true,
                UseAllowedAuthenticators: false,
                UseDeviceCredentialAllowedFlag: allowDeviceCredentialFallback,
                RequiresNegativeButton: !allowDeviceCredentialFallback,
                AllowedAuthenticatorsMask: 0);
        }

        if (sdkInt == 30)
        {
            // API 30 rejects BIOMETRIC_WEAK | DEVICE_CREDENTIAL with IllegalArgumentException; use BIOMETRIC_STRONG.
            int mask = allowDeviceCredentialFallback
                ? AndroidAuthenticatorBiometricStrong | AndroidAuthenticatorDeviceCredential
                : AndroidAuthenticatorBiometricStrong;
            return new AndroidBiometricPromptConfig(
                Supported: true,
                UseBiometricManager: true,
                UseAllowedAuthenticators: true,
                UseDeviceCredentialAllowedFlag: false,
                RequiresNegativeButton: !allowDeviceCredentialFallback,
                AllowedAuthenticatorsMask: mask);
        }

        // API 31+ safely allows BIOMETRIC_STRONG | BIOMETRIC_WEAK combined with DEVICE_CREDENTIAL.
        int api31Mask = allowDeviceCredentialFallback
            ? AndroidAuthenticatorBiometricStrong | AndroidAuthenticatorBiometricWeak | AndroidAuthenticatorDeviceCredential
            : AndroidAuthenticatorBiometricStrong | AndroidAuthenticatorBiometricWeak;
        return new AndroidBiometricPromptConfig(
            Supported: true,
            UseBiometricManager: true,
            UseAllowedAuthenticators: true,
            UseDeviceCredentialAllowedFlag: false,
            RequiresNegativeButton: !allowDeviceCredentialFallback,
            AllowedAuthenticatorsMask: api31Mask);
    }
}

/// <summary>
/// Pure 4-tier Android <c>BiometricPrompt</c> configuration computed by
/// <see cref="MobileBridgeMapping.SelectAndroidBiometricPromptConfig"/>.
/// </summary>
public readonly record struct AndroidBiometricPromptConfig(
    bool Supported,
    bool UseBiometricManager,
    bool UseAllowedAuthenticators,
    bool UseDeviceCredentialAllowedFlag,
    bool RequiresNegativeButton,
    int AllowedAuthenticatorsMask);
