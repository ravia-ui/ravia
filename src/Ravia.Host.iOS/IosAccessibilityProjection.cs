namespace Ravia.Host.iOS;

/// <summary>
/// On-demand iOS VoiceOver <see cref="UIAccessibilityElement"/> projection backed by
/// <see cref="MobileAccessibilityProjection"/>. Allocates 0 elements while VoiceOver is inactive.
/// </summary>
internal sealed class IosAccessibilityProjection : IDisposable
{
    private readonly UIView _hostView;
    private readonly IAccessibilityHostTarget _target;
    private readonly Action _requestFrame;
    private readonly MobileAccessibilityProjection _projection = new();
    private NSObject[]? _cachedElements;
    private uint _cachedVersion;

    public IosAccessibilityProjection(UIView hostView, IAccessibilityHostTarget target, Action requestFrame)
    {
        ArgumentNullException.ThrowIfNull(hostView);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(requestFrame);
        _hostView = hostView;
        _target = target;
        _requestFrame = requestFrame;
    }

    /// <summary>Returns materialized <see cref="UIAccessibilityElement"/> items strictly when VoiceOver is running.</summary>
    public NSObject[]? GetElements()
    {
        if (!UIAccessibility.IsVoiceOverRunning)
        {
            if (_cachedElements is not null)
            {
                ClearElements();
                _projection.Reset();
            }

            return null;
        }

        uint version = _target.AccessibilityVersion;
        if (_cachedElements is not null && _cachedVersion == version)
        {
            return _cachedElements;
        }

        ClearElements();
        AccessibilityTree tree = _projection.GetOrRefreshTree(_target);
        // Skip synthetic full-screen Window node at index 0.
        int count = Math.Max(0, tree.Nodes.Length - 1);
        var elements = new NSObject[count];
        for (int i = 1; i < tree.Nodes.Length; i++)
        {
            ref readonly AccessibilityNode node = ref tree.Nodes[i];
            var element = new RaviaAccessibilityElement(
                _hostView,
                _target,
                _requestFrame,
                node.ComponentId,
                node.StableKey,
                node.EventSlotId,
                (node.Actions & AccessibilityActions.Press) != 0)
            {
                AccessibilityLabel = !string.IsNullOrEmpty(node.Label) ? node.Label : (node.Placeholder ?? string.Empty),
                AccessibilityValue = node.IsPassword ? "Secure text" : node.Value,
                AccessibilityFrameInContainerSpace = new CGRect(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, node.Bounds.Height),
                AccessibilityTraits = (ulong)MapTraits(node.Role),
            };
            elements[i - 1] = element;
        }

        _cachedElements = elements;
        _cachedVersion = version;
        return _cachedElements;
    }

    private sealed class RaviaAccessibilityElement(
        UIView container,
        IAccessibilityHostTarget target,
        Action requestFrame,
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool canPress) : UIAccessibilityElement(container)
    {
        [Export("accessibilityActivate")]
        public bool AccessibilityActivate()
        {
            if (canPress && target.PerformAccessibilityPress(componentId, stableKey, eventSlotId))
            {
                requestFrame();
                return true;
            }

            return false;
        }
    }

    public void NotifyChanged(AccessibilityNotificationKind kind)
    {
        if (!UIAccessibility.IsVoiceOverRunning)
        {
            return;
        }

        UIAccessibilityPostNotification notification = kind == AccessibilityNotificationKind.LayoutChanged
            ? UIAccessibilityPostNotification.LayoutChanged
            : UIAccessibilityPostNotification.ScreenChanged;
        UIAccessibility.PostNotification(notification, null);
    }

    private static UIAccessibilityTrait MapTraits(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => UIAccessibilityTrait.Button,
        AccessibilityRole.StaticText => UIAccessibilityTrait.StaticText,
        AccessibilityRole.Image => UIAccessibilityTrait.Image,
        _ => UIAccessibilityTrait.None,
    };

    private void ClearElements()
    {
        if (_cachedElements is null)
        {
            return;
        }

        for (int i = 0; i < _cachedElements.Length; i++)
        {
            _cachedElements[i].Dispose();
        }

        _cachedElements = null;
        _cachedVersion = 0;
    }

    public void Dispose()
    {
        ClearElements();
        _projection.Reset();
    }
}
