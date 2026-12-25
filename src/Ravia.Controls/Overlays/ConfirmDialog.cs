namespace Ravia.Controls;

/// <summary>
/// Built-in zero-GC confirmation modal dialog presented by <see cref="IOverlayService.ShowConfirmAsync"/>
/// or directly inside <see cref="OverlayHost"/>. Destructive dialogs place Cancel first in focus order
/// and style the Confirm action with <see cref="ThemeColorId.Danger"/>.
/// </summary>
[RaviaStyleTarget("ConfirmDialog")]
public sealed class ConfirmDialog : RaviaModalComponent<bool>
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ConfirmDialog;

    private const uint BodyKey = 0x4346_4244u; // 'CFBD'
    private const uint CancelKey = 0x4346_434Eu; // 'CFCN'
    private const uint ConfirmKey = 0x4346_4F4Bu; // 'CFOK'
    private const ushort CancelSlotId = 1;
    private const ushort ConfirmSlotId = 2;

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    /// <summary>Dialog copy, button labels, and destructive styling options.</summary>
    [Parameter]
    public ConfirmDialogOptions Options { get; set; } = new("Confirm", "Proceed with this action?");

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>ConfirmDialog.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = base.ApplyCascadingParameters(ref b);
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y))
        {
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        ConfirmDialogOptions opts = Options;
        float btnMinH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 36f, ControlMetrics.MinTouchTargetPt);

        Style structuralBody = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 16f,
            Width = Dimension.Percent(100f),
        };
        StyleOverride localStyle = Style;
        Style bodyStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralBody,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);
        uint bodyIdx = b.OpenBox(in bodyStyle, selfId.Value, BodyKey);
        ControlRootStyleHelper.ApplyChannels(ref b, bodyIdx, in resolved);
        b.SetAccessibilityRole(bodyIdx, selfId.Value, BodyKey, AccessibilityRole.Group);
        string? bodyLabel = !string.IsNullOrEmpty(opts.Title) ? opts.Title : opts.Message;
        if (!string.IsNullOrEmpty(bodyLabel))
        {
            b.SetAccessibilityLabel(bodyIdx, selfId.Value, BodyKey, bodyLabel);
        }

        b.SetTestId(bodyIdx, selfId.Value, BodyKey, TestId);

        Style msgStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        ControlRootStyleHelper.ApplyTextTypography(ref msgStyle, in bodyStyle, in resolved);
        uint msgIdx = b.Text(in msgStyle, $"{opts.Message}");
        ControlRootStyleHelper.ApplyLabelNodeExt(ref b, msgIdx, in resolved);

        Style rowStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            JustifyContent = JustifyContent.FlexEnd,
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenBox(in rowStyle);

        if (opts.IsDestructive)
        {
            // Destructive actions focus Cancel first to prevent accidental Enter confirmation.
            RenderButton(ref b, selfId, CancelKey, CancelSlotId, opts.CancelLabel, isPrimary: false, isDestructive: false, btnMinH, in _a11y);
            RenderButton(ref b, selfId, ConfirmKey, ConfirmSlotId, opts.ConfirmLabel, isPrimary: true, isDestructive: true, btnMinH, in _a11y);
        }
        else
        {
            RenderButton(ref b, selfId, ConfirmKey, ConfirmSlotId, opts.ConfirmLabel, isPrimary: true, isDestructive: false, btnMinH, in _a11y);
            RenderButton(ref b, selfId, CancelKey, CancelSlotId, opts.CancelLabel, isPrimary: false, isDestructive: false, btnMinH, in _a11y);
        }

        b.CloseBox();
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (slotId == ConfirmSlotId)
        {
            Modal?.Close(true);
        }
        else if (slotId == CancelSlotId)
        {
            Modal?.Cancel();
        }
    }

    private static void RenderButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint key,
        ushort slotId,
        string label,
        bool isPrimary,
        bool isDestructive,
        float minHeight,
        in AccessibilityPreferences a11y)
    {
        bool hovered = b.IsHovered(selfId.Value, key);
        bool focused = b.ShouldShowFocusRing(selfId.Value, key);
        bool filledAction = isPrimary || isDestructive;

        ThemeColorId bg = isDestructive
            ? ThemeColorId.Danger
            : isPrimary
                ? (hovered ? ThemeColorId.AccentHover : ThemeColorId.Accent)
                : (hovered ? ThemeColorId.SurfaceHover : ThemeColorId.SurfaceElevated);

        Style btnStyle = global::Ravia.Style.Default with
        {
            MinHeight = Dimension.Px(minHeight),
            MinWidth = Dimension.Px(84f),
            Padding = new Edges(8f, 16f, 8f, 16f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(bg),
            BorderWidth = focused ? 2f : (filledAction ? 0f : 1f),
            BorderColor = focused
                ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                : ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            Flags = StyleFlags.RoleButton,
        };
        if (!focused)
        {
            ControlAccessibilityStyle.ApplyHighContrastBorder(ref btnStyle, in a11y);
        }

        const InteractionFlags Flags =
            InteractionFlags.Clickable |
            InteractionFlags.Hoverable |
            InteractionFlags.Focusable |
            InteractionFlags.Ripple;

        uint nodeIdx = b.OpenBox(in btnStyle, selfId.Value, key, Flags, slotId);
        b.SetAccessibilityLabel(nodeIdx, selfId.Value, key, label);

        Style textStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = filledAction ? (ushort)700 : (ushort)600,
            TextColor = ColorToken.FromTheme(filledAction ? ThemeColorId.Surface : ThemeColorId.TextPrimary),
            Flags = StyleFlags.TextNoWrap,
        };
        _ = b.Text(in textStyle, $"{label}");
        b.CloseBox();
    }
}
