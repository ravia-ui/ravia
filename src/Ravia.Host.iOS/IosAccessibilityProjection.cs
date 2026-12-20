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
        if (_target is FrameLoopController { IsSurfaceIsolated: true })
        {
            _cachedVersion = version;
            _cachedElements = [new RaviaAccessibilityElement(_hostView, _target, _requestFrame, 0, 0, 0, false, false, recoveryRoot: true)
            {
                AccessibilityLabel = "Retry display",
                AccessibilityFrameInContainerSpace = _hostView.Bounds,
                AccessibilityTraits = (ulong)UIAccessibilityTrait.Button,
            }];
            return _cachedElements;
        }

        // Skip synthetic full-screen Window node at index 0.
        int count = Math.Max(0, tree.Nodes.Length - 1);
        var elements = new NSObject[count];
        for (int i = 1; i < tree.Nodes.Length; i++)
        {
            ref readonly AccessibilityNode node = ref tree.Nodes[i];
            bool canAdjust = (node.Actions & (AccessibilityActions.Increment | AccessibilityActions.Decrement)) != 0;
            var element = new RaviaAccessibilityElement(
                _hostView,
                _target,
                _requestFrame,
                node.ComponentId,
                node.StableKey,
                node.EventSlotId,
                (node.Actions & AccessibilityActions.Press) != 0,
                canAdjust)
            {
                AccessibilityLabel = !string.IsNullOrEmpty(node.Label) ? node.Label : (node.Placeholder ?? string.Empty),
                AccessibilityValue = node.IsPassword ? "Secure text" : node.Value,
                AccessibilityFrameInContainerSpace = new CGRect(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, node.Bounds.Height),
                AccessibilityTraits = (ulong)MapTraits(node.Role, node.Actions, node.Value, node.States),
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
        bool canPress,
        bool canAdjust,
        bool recoveryRoot = false) : UIAccessibilityElement(container)
    {
        public uint ComponentId => componentId;
        public uint StableKey => stableKey;

        private readonly uint _generation = (target as FrameLoopController)?.IsolationGeneration ?? 0;
        private bool Current => target is not FrameLoopController loop || _generation == loop.IsolationGeneration;

        [Export("accessibilityActivate")]
        public bool AccessibilityActivate()
        {
            if (recoveryRoot && !Current) return false;
            if (target is FrameLoopController controller && controller.RequestSurfaceProbe()) return true;
            if (Current && canPress && target.PerformAccessibilityPress(componentId, stableKey, eventSlotId))
            {
                requestFrame();
                return true;
            }

            return false;
        }

        public override void AccessibilityIncrement()
        {
            if (Current && canAdjust && target.PerformAccessibilityAdjust(componentId, stableKey, eventSlotId, increment: true))
            {
                requestFrame();
                RefreshValueFromTarget();
            }
        }

        public override void AccessibilityDecrement()
        {
            if (Current && canAdjust && target.PerformAccessibilityAdjust(componentId, stableKey, eventSlotId, increment: false))
            {
                requestFrame();
                RefreshValueFromTarget();
            }
        }

        private void RefreshValueFromTarget()
        {
            AccessibilityTree tree = target.BuildAccessibilityTree();
            ReadOnlySpan<AccessibilityNode> nodes = tree.Nodes;
            for (int i = 1; i < nodes.Length; i++)
            {
                if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
                {
                    AccessibilityValue = nodes[i].IsPassword ? "Secure text" : nodes[i].Value;
                    break;
                }
            }
        }
    }

    public void NotifyChanged(AccessibilityNotificationKind kind)
    {
        if (!UIAccessibility.IsVoiceOverRunning)
        {
            return;
        }

        if (kind == AccessibilityNotificationKind.ValueChanged)
        {
            // Do not post ScreenChanged(null) on value updates (e.g., Slider adjust):
            // VoiceOver preserves focus on the adjusted element and announces its updated AccessibilityValue.
            return;
        }

        if (kind == AccessibilityNotificationKind.FocusChanged)
        {
            NSObject? focusedElement = FindFocusedElement();
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, focusedElement);
            return;
        }

        UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
    }

    private NSObject? FindFocusedElement()
    {
        if (_cachedElements is null)
        {
            return null;
        }

        AccessibilityTree tree = _projection.GetOrRefreshTree(_target);
        int focusedIdx = tree.FocusedNodeIndex;
        if (focusedIdx <= 0 || focusedIdx >= tree.Nodes.Length)
        {
            return null;
        }

        ref readonly AccessibilityNode focused = ref tree.Nodes[focusedIdx];
        for (int i = 0; i < _cachedElements.Length; i++)
        {
            if (_cachedElements[i] is RaviaAccessibilityElement el &&
                el.ComponentId == focused.ComponentId &&
                el.StableKey == focused.StableKey)
            {
                return el;
            }
        }

        return null;
    }

    private static UIAccessibilityTrait MapTraits(
        AccessibilityRole role,
        AccessibilityActions actions,
        string? value,
        AccessibilityStates states = AccessibilityStates.None)
    {
        UIAccessibilityTrait trait = role switch
        {
            AccessibilityRole.Button or AccessibilityRole.CheckBox or AccessibilityRole.Switch or AccessibilityRole.ComboBox or AccessibilityRole.Tab => UIAccessibilityTrait.Button,
            AccessibilityRole.Heading => UIAccessibilityTrait.Header,
            AccessibilityRole.Link => UIAccessibilityTrait.Link,
            AccessibilityRole.Slider when (actions & (AccessibilityActions.Increment | AccessibilityActions.Decrement)) != 0 => UIAccessibilityTrait.Adjustable,
            AccessibilityRole.ProgressBar or AccessibilityRole.Status => UIAccessibilityTrait.UpdatesFrequently,
            AccessibilityRole.StaticText => UIAccessibilityTrait.StaticText,
            AccessibilityRole.Image => UIAccessibilityTrait.Image,
            _ => UIAccessibilityTrait.None,
        };

        if ((states & AccessibilityStates.Selected) != 0 ||
            (role == AccessibilityRole.Tab && string.Equals(value, "Selected", StringComparison.Ordinal)) ||
            (role is AccessibilityRole.CheckBox or AccessibilityRole.Switch &&
             (string.Equals(value, "Checked", StringComparison.Ordinal) || string.Equals(value, "On", StringComparison.Ordinal))))
        {
            trait |= UIAccessibilityTrait.Selected;
        }

        if ((states & AccessibilityStates.Disabled) != 0)
        {
            trait |= UIAccessibilityTrait.NotEnabled;
        }

        return trait;
    }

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
