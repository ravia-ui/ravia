using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Native iOS VoiceOver <see cref="IAccessibilityAnnouncer"/> backed by
/// <see cref="UIAccessibility.PostNotification(UIAccessibilityPostNotification, NSObject?)"/>.
/// Short-circuits in 0 B GC whenever VoiceOver is inactive or <c>message</c> is whitespace.
/// </summary>
internal sealed class IosAccessibilityAnnouncer(IBridgeHostContext hostContext) : IAccessibilityAnnouncer
{
    public bool IsSupported => true;

    public void Announce(string message, AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite)
    {
        if (string.IsNullOrWhiteSpace(message) || !UIAccessibility.IsVoiceOverRunning)
        {
            return;
        }

        _ = hostContext.TryPostMainThreadAction(() =>
        {
            if (!UIAccessibility.IsVoiceOverRunning)
            {
                return;
            }

            // Assertive interrupts current speech by setting QueueAnnouncement = false;
            // Polite queues behind current VoiceOver speech.
            using var attributes = NSDictionary.FromObjectAndKey(
                NSNumber.FromBoolean(priority != AccessibilityAnnouncementPriority.Assertive),
                UIApplication.SpeechAttributeQueueAnnouncement);
            using var attributed = new NSAttributedString(message, attributes);
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, attributed);
        });
    }
}
