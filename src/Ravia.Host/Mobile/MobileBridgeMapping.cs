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
}
