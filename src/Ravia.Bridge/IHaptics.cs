namespace Ravia.Bridge;

/// <summary>Tactile haptic feedback impulse categories supported across mobile and Force Touch desktop hosts.</summary>
public enum HapticFeedbackKind : byte
{
    /// <summary>Subtle selection-tick impulse (picker wheel, segmented tab, list reorder).</summary>
    Selection = 0,

    /// <summary>Light physical impact impulse.</summary>
    ImpactLight = 1,

    /// <summary>Medium physical impact impulse.</summary>
    ImpactMedium = 2,

    /// <summary>Heavy physical impact impulse.</summary>
    ImpactHeavy = 3,

    /// <summary>Positive completion notification pattern.</summary>
    Success = 4,

    /// <summary>Caution / warning notification pattern.</summary>
    Warning = 5,

    /// <summary>Error / rejected action notification pattern.</summary>
    Error = 6,
}

/// <summary>
/// Zero-GC, NativeAOT-safe platform haptics service (UIKit feedback generators on iOS,
/// Android <c>HapticFeedbackConstants</c> / <c>Maui.Essentials</c> on Android, and
/// AppKit <c>NSHapticFeedbackManager</c> Force Touch trackpad impulses on macOS).
/// </summary>
public interface IHaptics
{
    /// <summary>True when the current host exposes hardware tactile feedback.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Fires a fire-and-forget tactile impulse synchronously with 0 B GC allocation.
    /// Returns <c>true</c> when the host triggered feedback; <c>false</c> when unsupported or suppressed.
    /// </summary>
    bool Trigger(HapticFeedbackKind kind);
}
