namespace Ravia.Controls;

/// <summary>
/// Root overlay coordinator cascading <see cref="IOverlayService"/> to descendants and rendering
/// animated modal dialogs, tablet-adaptive draggable sheets, and non-modal <c>&lt;Snackbar&gt;</c>
/// toasts with zero steady-state GC allocations.
/// </summary>
[RaviaStyleTarget("OverlayHost")]
public sealed partial class OverlayHost : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.OverlayHost;

    private const uint HostBoxKey = 0x4F56_4C48u; // 'OVLH'
    private const uint CascadingOverlayCallSiteId = 1u;
    private const uint PresenceCallSiteId = 2u;
    private const uint ModalContentCallSiteId = 3u;
    private const uint SnackbarPresenterCallSiteId = 4u;
    private const uint ContextMenuCallSiteId = 5u;
    private const uint PortalKeySalt = 0x4F56_5054u; // 'OVPT'
    private const uint BackdropKeySalt = 0x4F56_4244u; // 'OVBD'
    private const uint CloseBtnKeySalt = 0x4F56_434Cu; // 'OVCL'
    private const uint SheetDragKeySalt = 0x4F56_5344u; // 'OVSD'
    private const uint PanelKeySalt = 0x4F56_504Eu; // 'OVPN'
    private const uint TitleKeySalt = 0x4F56_544Cu; // 'OVTL'

    private const ushort ModalCloseSlotId = 1;
    private const ushort BackdropClickSlotId = 2;
    private const ushort CloseButtonSlotId = 3;
    private const ushort SheetDragSlotId = 4;

    private static readonly StyleOverride FullViewportPresenceStyle = StyleOverride.Empty
        .WithWidth(Dimension.Percent(100f))
        .WithHeight(Dimension.Percent(100f))
        .WithFlexGrow(1f);

    private static readonly RenderFragmentDelegate s_renderModalBodyThunk = static (owner, ref b, ownerId, scopeKey) =>
        ((OverlayHost)owner).RenderModalPresenceBody(ref b, ownerId, scopeKey);

    private OverlayController? _observedController;
    private ModalSnapshot[] _modalScratch = new ModalSnapshot[4];
    private int _modalCount;
    private SnackbarSnapshot[] _snackbarScratch = new SnackbarSnapshot[4];
    private int _snackbarCount;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;
    private float _cachedHostWidth;
    private float _cachedHostHeight = 768f;
    private bool _hasSettledHost;

    /// <summary>Overlay controller managing active modals and snackbars.</summary>
    [Parameter]
    public OverlayController? Controller { get; set; }

    /// <summary>Application UI subtree wrapped by this overlay host.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>OverlayHost.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedController, Controller);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        Observe(ref _observedController, Controller);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        ResetSheetDragState();
        Controller?.CancelAllPending();
        Array.Clear(_modalScratch, 0, _modalCount);
        _modalCount = 0;
        Array.Clear(_snackbarScratch, 0, _snackbarCount);
        _snackbarCount = 0;
        base.OnUnmount();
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
        Style structuralRoot = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = FlexDirection.Column,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint hostIdx = b.OpenBox(in rootStyle, selfId.Value, HostBoxKey);
        ControlRootStyleHelper.ApplyChannels(ref b, hostIdx, in resolved);
        if (TryGetSettledLayoutBox(out LayoutBox settled, HostBoxKey) && settled.Height > 1f)
        {
            _cachedHostWidth = settled.Width;
            _cachedHostHeight = settled.Height;
            _hasSettledHost = true;
        }

        b.RegisterLayoutSettleWaiter(
            selfId,
            hostIdx,
            _hasSettledHost ? _cachedHostWidth : 0f,
            _hasSettledHost ? _cachedHostHeight : 0f,
            HostBoxKey);

        OverlayController? controller = Controller;
        if (controller is not null)
        {
            IOverlayService service = controller;
            using CascadingValueScope<IOverlayService> scope = b.PushCascadingValue(
                selfId,
                CascadingOverlayCallSiteId,
                0u,
                in service,
                name: null,
                isFixed: false);

            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }

            controller.CopySnapshots(
                ref _modalScratch,
                out _modalCount,
                ref _snackbarScratch,
                out _snackbarCount);

            for (int i = 0; i < _modalCount; i++)
            {
                RenderModalPortal(ref b, selfId, in _modalScratch[i]);
            }

            RenderContextMenu(ref b, selfId, controller);

            if (_snackbarCount > 0)
            {
                RenderSnackbarPresenter(ref b, selfId, controller);
            }
        }
        else if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == SheetDragSlotId)
        {
            HandleCompactSheetDragEvent(in e);
            return;
        }

        if (slotId == ModalCloseSlotId && e.Kind == UiEventKind.Close)
        {
            OverlayEntry? entry = FindModalByPortalKey(e.StableKey);
            if (entry is { IsClosing: false, Dismissible: true })
            {
                entry.Cancel();
            }

            // Even when Dismissible == false, binding ModalCloseSlotId consumes Close as a Back barrier.
            return;
        }

        if (slotId == BackdropClickSlotId && e.Kind == UiEventKind.Click)
        {
            OverlayEntry? entry = FindModalByBackdropKey(e.StableKey);
            if (entry is { IsClosing: false, Dismissible: true })
            {
                entry.Cancel();
            }

            return;
        }

        if (slotId == CloseButtonSlotId && e.Kind == UiEventKind.Click)
        {
            OverlayEntry? entry = FindModalByCloseButtonKey(e.StableKey);
            if (entry is { IsClosing: false, Dismissible: true })
            {
                entry.Cancel();
            }
        }
    }

    private void RenderModalPortal(scoped ref FrameBuilder b, ComponentId selfId, in ModalSnapshot snapshot)
    {
        OverlayEntry entry = snapshot.Entry;
        bool closing = snapshot.IsClosing;
        uint portalKey = RaviaKeys.Combine(PortalKeySalt, entry.Id);

        Style portalStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };

        // Active modals occlude, trap focus, and bind ModalCloseSlotId (even when Dismissible == false as Back barrier).
        // Closing modals immediately clear all flags & eventSlotId so background clicks, focus, and Back are never blocked.
        _ = b.OpenOverlay(
            in portalStyle,
            OverlayPlacement.ViewportCenter,
            offsetPx: 0,
            dismissOnOutsideClick: false,
            trapFocus: !closing,
            occludesPointer: !closing,
            componentId: selfId.Value,
            stableKey: portalKey,
            interaction: InteractionFlags.None,
            eventSlotId: closing ? ElementNode.NoEventSlot : ModalCloseSlotId);

        if (!b.TryGetChild(selfId, PresenceCallSiteId, entry.Id, out AnimatedPresence? presence, out ComponentId presenceId))
        {
            presence = new AnimatedPresence();
            presenceId = b.MountChild(selfId, PresenceCallSiteId, entry.Id, presence);
        }

        bool changed = false;
        if (presence.Visible != !closing)
        {
            presence.Visible = !closing;
            changed = true;
        }

        if (!presence.Style.Equals(FullViewportPresenceStyle))
        {
            presence.Style = FullViewportPresenceStyle;
            changed = true;
        }

        if (!presence.Enter.Equals(PresenceTransition.Fade))
        {
            presence.Enter = PresenceTransition.Fade;
            changed = true;
        }

        if (!presence.Exit.Equals(PresenceTransition.Fade))
        {
            presence.Exit = PresenceTransition.Fade;
            changed = true;
        }

        if (presence.OnExitComplete != entry.ExitCallback)
        {
            presence.OnExitComplete = entry.ExitCallback;
            changed = true;
        }

        var bodyFragment = new RenderFragment(this, selfId, s_renderModalBodyThunk, scopeKey: entry.Id);
        if (presence.ChildContent != bodyFragment)
        {
            presence.ChildContent = bodyFragment;
            changed = true;
        }

        b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
        b.CloseOverlay();
    }

    private void RenderModalPresenceBody(scoped ref FrameBuilder b, ComponentId selfId, uint entryId)
    {
        if (!TryFindModalSnapshotById(entryId, out ModalSnapshot snapshot))
        {
            return;
        }

        OverlayEntry entry = snapshot.Entry;
        bool isClosing = snapshot.IsClosing;
        bool presentAsCompactSheet = ShouldPresentAsCompactSheet(entry);
        Style containerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            // Centered dialogs use Row so `Width: 100%, MaxWidth: maxW` clamps main-axis width
            // BEFORE computing cross-axis height for wrapped multi-line body text.
            Direction = presentAsCompactSheet ? FlexDirection.Column : FlexDirection.Row,
            JustifyContent = presentAsCompactSheet ? JustifyContent.FlexEnd : JustifyContent.Center,
            AlignItems = presentAsCompactSheet ? AlignItems.Stretch : AlignItems.Center,
            Padding = presentAsCompactSheet ? Edges.Zero : new Edges(24f, 24f, 24f, 24f),
        };
        _ = b.OpenBox(in containerStyle);

        // Semi-transparent click-to-dismiss backdrop behind the modal panel.
        uint backdropKey = RaviaKeys.Combine(BackdropKeySalt, entry.Id);
        Style backdropStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ControlAccessibilityStyle.ResolveModalScrim(in _a11y),
        };
        _ = b.Box(
            in backdropStyle,
            selfId.Value,
            backdropKey,
            entry.Dismissible ? InteractionFlags.Clickable : InteractionFlags.None,
            entry.Dismissible ? BackdropClickSlotId : ElementNode.NoEventSlot);

        if (presentAsCompactSheet)
        {
            RenderCompactSheetPanel(ref b, selfId, entry, isClosing);
        }
        else
        {
            RenderCenteredDialogPanel(ref b, selfId, entry, isClosing);
        }

        b.CloseBox();
    }

    private void RenderCenteredDialogPanel(scoped ref FrameBuilder b, ComponentId selfId, OverlayEntry entry, bool isClosing)
    {
        float maxW = entry.IsSheet
            ? (float.IsFinite(entry.SheetOptions.MaxDialogWidth) && entry.SheetOptions.MaxDialogWidth > 200f ? entry.SheetOptions.MaxDialogWidth : 520f)
            : (float.IsFinite(entry.DialogOptions.MaxWidth) && entry.DialogOptions.MaxWidth > 200f ? entry.DialogOptions.MaxWidth : 480f);

        Style panelStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MaxWidth = Dimension.Px(maxW),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(14f),
            Padding = new Edges(20f, 20f, 20f, 20f),
            GapRow = 12f,
            ShadowBlur = 24f,
            ShadowOffsetY = 8f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref panelStyle, in _a11y);
        if (b.TryReadCascadingValue<PresenceState>(null, out PresenceState presenceState))
        {
            float p = Math.Clamp(presenceState.Progress, 0f, 1f);
            if (p < 0.9999f)
            {
                float scale = 0.94f + (0.06f * p);
                var fx = new VisualEffect(0f, 0f, scale, scale, 1f, rotationRadians: 0f, originX: 0.5f, originY: 0.5f);
                b.AttachVisualEffect(ref panelStyle, in fx);
            }
        }

        uint panelKey = RaviaKeys.Combine(PanelKeySalt, entry.Id);
        uint panelIdx = b.OpenBox(in panelStyle, selfId.Value, panelKey);
        b.SetAccessibilityRole(panelIdx, selfId.Value, panelKey, AccessibilityRole.Dialog);
        b.SetAccessibilityLabel(
            panelIdx,
            selfId.Value,
            panelKey,
            !string.IsNullOrEmpty(entry.Title) ? entry.Title : "Dialog");
        b.SetAccessibilityState(
            panelIdx,
            selfId.Value,
            panelKey,
            isClosing ? AccessibilityStates.None : AccessibilityStates.Modal);

        bool showClose = entry.Dismissible && (entry.IsSheet || entry.DialogOptions.ShowCloseButton);
        if (!string.IsNullOrEmpty(entry.Title))
        {
            RenderModalHeader(ref b, selfId, entry, entry.Title, showClose);
        }

        entry.RenderModalContent(ref b, selfId, ModalContentCallSiteId);
        b.CloseBox();
    }

    private void RenderModalHeader(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        OverlayEntry entry,
        string title,
        bool showCloseButton)
    {
        Style headerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        _ = b.OpenBox(in headerStyle);

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 17f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
        };
        uint titleKey = RaviaKeys.Combine(TitleKeySalt, entry.Id);
        uint titleIdx = b.Text(in titleStyle, $"{title}", selfId.Value, titleKey);
        b.SetAccessibilityRole(titleIdx, selfId.Value, titleKey, AccessibilityRole.Heading);
        b.SetAccessibilityState(titleIdx, selfId.Value, titleKey, AccessibilityStates.None, headingLevel: 2);
        b.SetAccessibilityLabel(titleIdx, selfId.Value, titleKey, title);

        if (showCloseButton)
        {
            uint closeKey = RaviaKeys.Combine(CloseBtnKeySalt, entry.Id);
            float btnSize = ControlMetrics.ResolveMinHeight(_viewport.InputModality, 32f, ControlMetrics.MinTouchTargetPt);
            bool hovered = b.IsHovered(selfId.Value, closeKey);
            bool focused = b.ShouldShowFocusRing(selfId.Value, closeKey);

            Style closeBtnStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(btnSize),
                Height = Dimension.Px(btnSize),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(hovered ? ThemeColorId.SurfaceHover : ThemeColorId.Transparent),
                BorderWidth = focused ? 2f : 0f,
                BorderColor = focused ? ColorToken.FromTheme(ThemeColorId.FocusRing) : ColorToken.Transparent,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                FlexShrink = 0f,
                Flags = StyleFlags.RoleButton,
            };

            const InteractionFlags BtnFlags =
                InteractionFlags.Clickable |
                InteractionFlags.Hoverable |
                InteractionFlags.Focusable |
                InteractionFlags.Ripple;

            uint btnIdx = b.OpenBox(in closeBtnStyle, selfId.Value, closeKey, BtnFlags, CloseButtonSlotId);
            b.SetAccessibilityLabel(btnIdx, selfId.Value, closeKey, "Close dialog");

            Style iconStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(16f),
                Height = Dimension.Px(16f),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Icon(in iconStyle, RaviaIcon.Close);
            b.CloseBox();
        }

        b.CloseBox();
    }

    private void RenderSnackbarPresenter(scoped ref FrameBuilder b, ComponentId selfId, OverlayController controller)
    {
        if (!b.TryGetChild(selfId, SnackbarPresenterCallSiteId, 0u, out SnackbarPresenter? presenter, out ComponentId presenterId))
        {
            presenter = new SnackbarPresenter();
            presenterId = b.MountChild(selfId, SnackbarPresenterCallSiteId, 0u, presenter);
        }

        presenter.Controller = controller;
        presenter.SetEntries(_snackbarScratch, _snackbarCount);
        b.RenderChild(presenter, presenterId, paramsChanged: true, forceRender: true);
    }

    private bool ShouldPresentAsCompactSheet(OverlayEntry entry)
    {
        if (!entry.IsSheet)
        {
            return false;
        }

        return entry.SheetOptions.Presentation switch
        {
            SheetPresentationMode.AlwaysSheet => true,
            SheetPresentationMode.AlwaysDialog => false,
            _ => _viewport.SizeClass == WindowSizeClass.Compact,
        };
    }

    private bool TryFindModalSnapshotById(uint id, out ModalSnapshot snapshot)
    {
        for (int i = 0; i < _modalCount; i++)
        {
            if (_modalScratch[i].Entry.Id == id)
            {
                snapshot = _modalScratch[i];
                return true;
            }
        }

        snapshot = default;
        return false;
    }

    private OverlayEntry? FindModalByPortalKey(uint stableKey)
    {
        for (int i = 0; i < _modalCount; i++)
        {
            if (RaviaKeys.Combine(PortalKeySalt, _modalScratch[i].Entry.Id) == stableKey)
            {
                return _modalScratch[i].Entry;
            }
        }

        return null;
    }

    private OverlayEntry? FindModalByBackdropKey(uint stableKey)
    {
        for (int i = 0; i < _modalCount; i++)
        {
            if (RaviaKeys.Combine(BackdropKeySalt, _modalScratch[i].Entry.Id) == stableKey)
            {
                return _modalScratch[i].Entry;
            }
        }

        return null;
    }

    private OverlayEntry? FindModalByCloseButtonKey(uint stableKey)
    {
        for (int i = 0; i < _modalCount; i++)
        {
            if (RaviaKeys.Combine(CloseBtnKeySalt, _modalScratch[i].Entry.Id) == stableKey)
            {
                return _modalScratch[i].Entry;
            }
        }

        return null;
    }
}
