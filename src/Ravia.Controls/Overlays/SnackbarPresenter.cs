namespace Ravia.Controls;

/// <summary>
/// Non-modal <see cref="OverlayPlacement.ViewportBottom"/> toast presenter rendered by
/// <see cref="OverlayHost"/> with <see cref="AnimatedPresence"/> slide/fade motion and
/// 0.0% idle CPU while static.
/// </summary>
internal sealed class SnackbarPresenter : RaviaComponent
{
    private const uint PortalKey = 0x534E_4B50u; // 'SNKP'
    private const uint PresenceCallSiteId = 1u;
    private const uint ActionKeySalt = 0x534E_4143u; // 'SNAC'
    private const uint DismissKeySalt = 0x534E_4453u; // 'SNDS'
    private const uint ToastCardKeySalt = 0x534E_4344u; // 'SNCD'
    private const uint ToastMsgKeySalt = 0x534E_4D47u; // 'SNMG'
    private const ushort ActionSlotId = 1;
    private const ushort DismissSlotId = 2;

    private static readonly RenderFragmentDelegate s_renderToastThunk = static (owner, ref b, ownerId, scopeKey) =>
        ((SnackbarPresenter)owner).RenderToastCard(ref b, ownerId, scopeKey);

    private SnackbarSnapshot[] _entries = [];
    private int _entryCount;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    public OverlayController? Controller { get; set; }

    public void SetEntries(SnackbarSnapshot[] scratch, int count)
    {
        _entries = scratch;
        _entryCount = count;
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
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
        if (_entryCount == 0)
        {
            return;
        }

        short bottomOffset = (short)Math.Clamp((int)MathF.Round(16f + _viewport.SafeArea.Bottom), 0, 1024);
        Style stackStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            GapRow = 8f,
            MaxWidth = Dimension.Px(460f),
            Padding = new Edges(0f, 12f, 0f, 12f),
        };

        // Non-occluding, non-focus-trapping, NoEventSlot so clicks/Back pass cleanly to app & modals.
        _ = b.OpenOverlay(
            in stackStyle,
            OverlayPlacement.ViewportBottom,
            offsetPx: bottomOffset,
            dismissOnOutsideClick: false,
            trapFocus: false,
            occludesPointer: false,
            componentId: selfId.Value,
            stableKey: PortalKey,
            interaction: InteractionFlags.None,
            eventSlotId: ElementNode.NoEventSlot);

        for (int i = 0; i < _entryCount; i++)
        {
            ref readonly SnackbarSnapshot snapshot = ref _entries[i];
            SnackbarEntry entry = snapshot.Entry;
            bool isClosing = snapshot.IsClosing;
            if (!b.TryGetChild(selfId, PresenceCallSiteId, entry.Id, out AnimatedPresence? presence, out ComponentId presenceId))
            {
                presence = new AnimatedPresence();
                presenceId = b.MountChild(selfId, PresenceCallSiteId, entry.Id, presence);
            }

            bool changed = false;
            if (presence.Visible != !isClosing)
            {
                presence.Visible = !isClosing;
                changed = true;
            }

            if (!presence.Enter.Equals(PresenceTransition.SlideUpFade))
            {
                presence.Enter = PresenceTransition.SlideUpFade;
                changed = true;
            }

            if (!presence.Exit.Equals(PresenceTransition.SlideUpFade))
            {
                presence.Exit = PresenceTransition.SlideUpFade;
                changed = true;
            }

            if (presence.OnExitComplete != entry.ExitCallback)
            {
                presence.OnExitComplete = entry.ExitCallback;
                changed = true;
            }

            var fragment = new RenderFragment(this, selfId, s_renderToastThunk, scopeKey: entry.Id);
            if (presence.ChildContent != fragment)
            {
                presence.ChildContent = fragment;
                changed = true;
            }

            b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
        }

        b.CloseOverlay();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (slotId == ActionSlotId)
        {
            SnackbarEntry? entry = FindByActionKey(e.StableKey);
            if (entry is not null)
            {
                entry.Options.OnAction.Invoke();
                Controller?.DismissSnackbar(entry.Id);
            }
        }
        else if (slotId == DismissSlotId)
        {
            SnackbarEntry? entry = FindByDismissKey(e.StableKey);
            if (entry is not null)
            {
                Controller?.DismissSnackbar(entry.Id);
            }
        }
    }

    private void RenderToastCard(scoped ref FrameBuilder b, ComponentId selfId, uint entryId)
    {
        SnackbarEntry? entry = FindById(entryId);
        if (entry is null)
        {
            return;
        }

        SnackbarOptions opts = entry.Options;
        (RaviaIcon icon, ThemeColorId accent) = opts.Severity switch
        {
            SnackbarSeverity.Success => (RaviaIcon.CheckCircle, ThemeColorId.StatusSuccess),
            SnackbarSeverity.Warning => (RaviaIcon.Warning, ThemeColorId.Warning),
            SnackbarSeverity.Error => (RaviaIcon.Error, ThemeColorId.Danger),
            _ => (RaviaIcon.Info, ThemeColorId.Accent),
        };

        float minH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 44f, ControlMetrics.ComfortableTouchTargetPt);
        Style cardStyle = global::Ravia.Style.Default with
        {
            MinWidth = Dimension.Px(260f),
            MaxWidth = Dimension.Px(440f),
            MinHeight = Dimension.Px(minH),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = new Edges(10f, 14f, 10f, 14f),
            GapColumn = 10f,
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            ShadowBlur = 16f,
            ShadowOffsetY = 4f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref cardStyle, in _a11y);
        uint cardKey = RaviaKeys.Combine(ToastCardKeySalt, entry.Id);
        uint cardIdx = b.OpenBox(in cardStyle, selfId.Value, cardKey);
        b.SetAccessibilityRole(cardIdx, selfId.Value, cardKey, AccessibilityRole.Group);

        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(18f),
            Height = Dimension.Px(18f),
            TextColor = ColorToken.FromTheme(accent),
            FlexShrink = 0f,
        };
        _ = b.Icon(in iconStyle, icon);

        Style msgStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 500,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
        };
        uint msgKey = RaviaKeys.Combine(ToastMsgKeySalt, entry.Id);
        uint msgIdx = b.Text(in msgStyle, $"{opts.Message}", selfId.Value, msgKey);
        b.SetAccessibilityRole(msgIdx, selfId.Value, msgKey, AccessibilityRole.Status);
        b.SetAccessibilityState(
            msgIdx,
            selfId.Value,
            msgKey,
            opts.Severity == SnackbarSeverity.Error ? AccessibilityStates.LiveAssertive : AccessibilityStates.LivePolite);
        if (!string.IsNullOrEmpty(opts.Message))
        {
            b.SetAccessibilityLabel(msgIdx, selfId.Value, msgKey, opts.Message);
        }

        if (!string.IsNullOrEmpty(opts.ActionLabel))
        {
            uint actionKey = RaviaKeys.Combine(ActionKeySalt, entry.Id);
            float btnH = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 30f, ControlMetrics.MinTouchTargetPt);
            bool actionHovered = b.IsHovered(selfId.Value, actionKey);
            bool actionFocused = b.ShouldShowFocusRing(selfId.Value, actionKey);
            Style actionStyle = global::Ravia.Style.Default with
            {
                MinWidth = _viewport.InputModality == InputModality.Touch
                    ? Dimension.Px(ControlMetrics.MinTouchTargetPt)
                    : Dimension.Auto,
                MinHeight = Dimension.Px(btnH),
                Padding = new Edges(4f, 10f, 4f, 10f),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(actionHovered ? ThemeColorId.BadgeBackground : ThemeColorId.Transparent),
                BorderWidth = actionFocused ? 2f : 0f,
                BorderColor = actionFocused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };
            uint actIdx = b.OpenBox(
                in actionStyle,
                selfId.Value,
                actionKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                ActionSlotId);
            b.SetAccessibilityLabel(actIdx, selfId.Value, actionKey, opts.ActionLabel);

            Style actText = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in actText, $"{opts.ActionLabel}");
            b.CloseBox();
        }

        uint dismissKey = RaviaKeys.Combine(DismissKeySalt, entry.Id);
        float closeSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 28f, ControlMetrics.MinTouchTargetPt);
        bool dismissFocused = b.ShouldShowFocusRing(selfId.Value, dismissKey);
        Style dismissStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(closeSize),
            Height = Dimension.Px(closeSize),
            BorderRadius = Corners.All(6f),
            Background = ColorToken.FromTheme(b.IsHovered(selfId.Value, dismissKey) ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
            BorderWidth = dismissFocused ? 2f : 0f,
            BorderColor = dismissFocused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
            Flags = StyleFlags.RoleButton,
        };
        uint closeIdx = b.OpenBox(
            in dismissStyle,
            selfId.Value,
            dismissKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            DismissSlotId);
        b.SetAccessibilityLabel(closeIdx, selfId.Value, dismissKey, "Dismiss notification");

        Style closeIcon = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(14f),
            Height = Dimension.Px(14f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Icon(in closeIcon, RaviaIcon.Close);
        b.CloseBox();

        b.CloseBox();
    }

    private SnackbarEntry? FindById(uint id)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (_entries[i].Entry.Id == id)
            {
                return _entries[i].Entry;
            }
        }

        return null;
    }

    private SnackbarEntry? FindByActionKey(uint stableKey)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (RaviaKeys.Combine(ActionKeySalt, _entries[i].Entry.Id) == stableKey)
            {
                return _entries[i].Entry;
            }
        }

        return null;
    }

    private SnackbarEntry? FindByDismissKey(uint stableKey)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (RaviaKeys.Combine(DismissKeySalt, _entries[i].Entry.Id) == stableKey)
            {
                return _entries[i].Entry;
            }
        }

        return null;
    }
}
