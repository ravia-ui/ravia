namespace Ravia.Bridge;

/// <summary>Interruption priority for screen-reader live announcements via <see cref="IAccessibilityAnnouncer"/>.</summary>
public enum AccessibilityAnnouncementPriority : byte
{
    /// <summary>Announce after the screen reader finishes its current utterance.</summary>
    Polite = 0,

    /// <summary>Interrupt current speech immediately to announce urgent feedback.</summary>
    Assertive = 1,
}

/// <summary>
/// Live screen-reader announcement bridge (macOS <c>AXAnnouncementRequested</c>,
/// iOS <c>UIAccessibility.PostNotification</c>, Android <c>AccessibilityEvent</c> announcement).
/// </summary>
public interface IAccessibilityAnnouncer
{
    /// <summary>True when this host can forward announcements to an OS assistive technology service.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Announces <paramref name="message"/> to the active OS screen reader.
    /// Whitespace-only or empty messages are ignored without allocating or waking assistive services.
    /// </summary>
    void Announce(string message, AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite);
}
