using Android.Graphics;
using Android.Views;
using Android.Views.Accessibility;

namespace Ravia.Host.Android;

/// <summary>
/// On-demand Android TalkBack <see cref="AccessibilityNodeProvider"/> backed by
/// <see cref="MobileAccessibilityProjection"/>. Materializes 0 accessibility nodes while
/// <see cref="AccessibilityManager.IsTouchExplorationEnabled"/> is false.
/// </summary>
internal sealed class AndroidAccessibilityProvider : AccessibilityNodeProvider
{
    private readonly View _hostView;
    private readonly IAccessibilityHostTarget _target;
    private readonly Func<float> _getDpiScale;
    private readonly System.Action _requestFrame;
    private readonly MobileAccessibilityProjection _projection = new();

    public AndroidAccessibilityProvider(
        View hostView,
        IAccessibilityHostTarget target,
        Func<float> getDpiScale,
        System.Action requestFrame)
    {
        ArgumentNullException.ThrowIfNull(hostView);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(getDpiScale);
        ArgumentNullException.ThrowIfNull(requestFrame);
        _hostView = hostView;
        _target = target;
        _getDpiScale = getDpiScale;
        _requestFrame = requestFrame;
    }

    public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
    {
        AccessibilityTree tree = _projection.GetOrRefreshTree(_target);
        if (virtualViewId == HostViewId)
        {
            AccessibilityNodeInfo? root = CreateNodeInfo(HostViewId);
            if (root is null)
            {
                return null;
            }

            _hostView.OnInitializeAccessibilityNodeInfo(root);
            for (int i = 1; i < tree.Nodes.Length; i++)
            {
                root.AddChild(_hostView, _projection.GetOrAssignVirtualId(tree.Nodes[i].StableId));
            }

            return root;
        }

        if (!_projection.TryFindNodeByVirtualId(tree, virtualViewId, out int nodeIdx))
        {
            return null;
        }

        ref readonly AccessibilityNode node = ref tree.Nodes[nodeIdx];
        AccessibilityNodeInfo? info = CreateNodeInfo(virtualViewId);
        if (info is null)
        {
            return null;
        }

        info.SetParent(_hostView);
        info.PackageName = _hostView.Context?.PackageName;

        int[] loc = new int[2];
        _hostView.GetLocationOnScreen(loc);
        MobileAccessibilityPixelRect rect = MobileAccessibilityProjection.ToPhysicalScreenRect(
            in node,
            _getDpiScale(),
            loc[0],
            loc[1]);
        info.SetBoundsInScreen(new Rect(rect.Left, rect.Top, rect.Right, rect.Bottom));
        info.ContentDescription = !string.IsNullOrEmpty(node.Label) ? node.Label : node.Placeholder;
        info.Text = node.IsPassword ? null : node.Value;
        info.Password = node.IsPassword;
        info.Clickable = (node.Actions & AccessibilityActions.Press) != 0;
        info.Focusable = (node.Actions & AccessibilityActions.Focus) != 0;
        info.Focused = node.IsFocused;
        info.Enabled = true;
        info.VisibleToUser = true;
        info.ClassName = MapClassName(node.Role);
        if (node.Role is AccessibilityRole.CheckBox or AccessibilityRole.Switch)
        {
            info.Checkable = true;
            bool isChecked = string.Equals(node.Value, "Checked", StringComparison.Ordinal) ||
                string.Equals(node.Value, "On", StringComparison.Ordinal);
#pragma warning disable CA1422 // AccessibilityNodeInfo.Checked is required for Android API 28-35 compatibility.
            info.Checked = isChecked;
#pragma warning restore CA1422
        }
        else if (node.Role == AccessibilityRole.Tab)
        {
            info.Selected = string.Equals(node.Value, "Selected", StringComparison.Ordinal);
        }

        if (info.Clickable)
        {
            info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionClick);
        }

        if ((node.Actions & AccessibilityActions.Increment) != 0)
        {
            info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionScrollForward);
        }

        if ((node.Actions & AccessibilityActions.Decrement) != 0)
        {
            info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionScrollBackward);
        }

        return info;
    }

    public override bool PerformAction(int virtualViewId, global::Android.Views.Accessibility.Action action, Bundle? arguments)
    {
        AccessibilityTree tree = _projection.GetOrRefreshTree(_target);
        if (!_projection.TryFindNodeByVirtualId(tree, virtualViewId, out int nodeIdx))
        {
            return false;
        }

        ref readonly AccessibilityNode node = ref tree.Nodes[nodeIdx];
        if (action == global::Android.Views.Accessibility.Action.Click)
        {
            bool handled = _target.PerformAccessibilityPress(node.ComponentId, node.StableKey, node.EventSlotId);
            if (handled)
            {
                _requestFrame();
            }

            return handled;
        }

        if (action == global::Android.Views.Accessibility.Action.Focus)
        {
            bool handled = _target.PerformAccessibilityFocus(node.ComponentId, node.StableKey);
            if (handled)
            {
                _requestFrame();
            }

            return handled;
        }

        if (action == global::Android.Views.Accessibility.Action.ScrollForward &&
            (node.Actions & AccessibilityActions.Increment) != 0)
        {
            bool handled = _target.PerformAccessibilityAdjust(node.ComponentId, node.StableKey, node.EventSlotId, increment: true);
            if (handled)
            {
                _requestFrame();
            }

            return handled;
        }

        if (action == global::Android.Views.Accessibility.Action.ScrollBackward &&
            (node.Actions & AccessibilityActions.Decrement) != 0)
        {
            bool handled = _target.PerformAccessibilityAdjust(node.ComponentId, node.StableKey, node.EventSlotId, increment: false);
            if (handled)
            {
                _requestFrame();
            }

            return handled;
        }

        return false;
    }

    private AccessibilityNodeInfo? CreateNodeInfo(int virtualViewId)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return virtualViewId == HostViewId
                ? new AccessibilityNodeInfo(_hostView)
                : new AccessibilityNodeInfo(_hostView, virtualViewId);
        }

#pragma warning disable CA1422 // Required fallback on Android API 28-29 before constructor overload existed.
        return virtualViewId == HostViewId
            ? AccessibilityNodeInfo.Obtain(_hostView)
            : AccessibilityNodeInfo.Obtain(_hostView, virtualViewId);
#pragma warning restore CA1422
    }

    private static string MapClassName(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button or AccessibilityRole.Tab => "android.widget.Button",
        AccessibilityRole.CheckBox => "android.widget.CheckBox",
        AccessibilityRole.Switch => "android.widget.Switch",
        AccessibilityRole.Slider => "android.widget.SeekBar",
        AccessibilityRole.ProgressBar => "android.widget.ProgressBar",
        AccessibilityRole.ComboBox => "android.widget.Spinner",
        AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput or AccessibilityRole.SpinButton => "android.widget.EditText",
        AccessibilityRole.Image => "android.widget.ImageView",
        AccessibilityRole.ScrollArea => "android.widget.ScrollView",
        _ => "android.widget.TextView",
    };
}
