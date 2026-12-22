namespace Ravia.Samples.M15.LaneD;

/// <summary>
/// Interactive Wave 8C (<c>M15e / D8a</c>) showcase owned by Lane D using strictly public non-friend
/// <c>M15</c> APIs in a compact 2-column layout fitting <c>960 × 620</c>: a fragment-nested adapter
/// child with live <see cref="FrameBuilder.OwnerId"/> tracing, a lazily allocated &amp; reused secondary
/// <see cref="ComponentHost"/> + <see cref="FrameArena"/> probe (disposed deterministically in
/// <see cref="OnUnmount"/>), and an interactive <see cref="InteractionMode.Click"/> <see cref="CanvasScope"/>
/// tile (<c>0 B</c> steady-state GC).
/// </summary>
public sealed class LaneDShowcasePage : RaviaComponent
{
    private const uint CardScopeKey = 40u;
    private const uint FragBeforeLocalKey = 1u;
    private const uint FragAfterLocalKey = 2u;
    private const uint AdapterChildSlotKey = 3u;

    /// <summary>Resolved stable key for the parent-owned button emitted before the adapter child inside <c>AdapterHostCard</c>.</summary>
    public static readonly uint FragBeforeResolvedKey = RaviaKeys.Combine(CardScopeKey, FragBeforeLocalKey);

    /// <summary>Resolved stable key for the parent-owned button emitted after the adapter child inside <c>AdapterHostCard</c>.</summary>
    public static readonly uint FragAfterResolvedKey = RaviaKeys.Combine(CardScopeKey, FragAfterLocalKey);

    /// <summary>Component-local key for the button that runs the isolated secondary-host probe.</summary>
    public const uint ProbeButtonKey = 20u;

    /// <summary>Component-local key for the interactive <see cref="InteractionMode.Click"/> canvas tile.</summary>
    public const uint CanvasTileKey = 21u;

    private static readonly RenderFragmentDelegate s_cardFragmentThunk = RenderCardFragment;

    private ComponentHost? _probeHost;
    private FrameArena? _probeArena;
    private IsolatedProbeRoot? _probeRoot;
    private ComponentId _probeRootId;

    private int _fragBeforeClicks;
    private int _fragAfterClicks;
    private int _probeRunCount;
    private int _canvasClicks;
    private bool _canvasActive;

    /// <summary>Total clicks routed to this page from the button before the adapter child inside the fragment.</summary>
    public int FragBeforeClicks => _fragBeforeClicks;

    /// <summary>Total clicks routed to this page from the button after the adapter child inside the fragment.</summary>
    public int FragAfterClicks => _fragAfterClicks;

    /// <summary>Total times the isolated secondary-host probe has been executed.</summary>
    public int ProbeRunCount => _probeRunCount;

    /// <summary>True once the secondary-host <see cref="FrameArena"/> has been lazily allocated and not yet disposed.</summary>
    public bool HasAllocatedProbe => _probeArena is not null;

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed inside the isolated secondary host.</summary>
    public ComponentId LastProbeRootOwner { get; private set; }

    /// <summary>Last node count emitted inside the isolated secondary host's <see cref="FrameArena"/>.</summary>
    public uint LastProbeNodeCount { get; private set; }

    /// <summary>Total synthetic local-key clicks handled inside the isolated secondary host.</summary>
    public int LastProbeClicks => _probeRoot?.LocalClicks ?? 0;

    /// <summary>Total clicks routed to the interactive <see cref="InteractionMode.Click"/> canvas tile.</summary>
    public int CanvasClicks => _canvasClicks;

    /// <summary>Current toggle state of the interactive canvas tile.</summary>
    public bool IsCanvasActive => _canvasActive;

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed on the page root.</summary>
    public ComponentId LastPageOwner { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed on <c>AdapterHostCard</c> before invoking its fragment.</summary>
    public ComponentId LastCardOwnerBeforeFragment { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed inside the parent fragment.</summary>
    public ComponentId LastFragmentOwner { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> observed inside the nested adapter child's reconciliation fragment.</summary>
    public ComponentId LastAdapterOwner { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> restored to the parent fragment immediately after the adapter child.</summary>
    public ComponentId LastFragmentOwnerAfterAdapter { get; private set; }

    /// <summary>Last <see cref="FrameBuilder.OwnerId"/> restored to <c>AdapterHostCard</c> after invoking its fragment.</summary>
    public ComponentId LastCardOwnerAfterFragment { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        LastPageOwner = b.OwnerId;

        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 8f,
            BorderRadius = Corners.All(12f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };

        _ = b.OpenCol(in rootStyle, b.OwnerId.Value, 100u);
        try
        {
            _ = b.Text(HeadingStyle(), "Lane D (D8a) — Adapter Ownership, Secondary Host Probe & Scoped Canvas"u8);

            Style columnsStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                GapColumn = 12f,
                AlignItems = AlignItems.FlexStart,
            };

            _ = b.OpenRow(in columnsStyle, b.OwnerId.Value, 101u);
            try
            {
                // Left column: fragment-nested adapter child + live OwnerId trace.
                Style leftColStyle = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    FlexGrow = 1f,
                    FlexBasis = Dimension.Px(0f),
                    GapRow = 6f,
                };
                _ = b.OpenCol(in leftColStyle, b.OwnerId.Value, 102u);
                try
                {
                    if (!b.TryGetChild(selfId, 1u, 1u, out AdapterHostCard? card, out ComponentId cardId))
                    {
                        card = new AdapterHostCard();
                        cardId = b.MountChild(selfId, 1u, 1u, card);
                    }

                    card.ChildContent = new RenderFragment(this, selfId, s_cardFragmentThunk, CardScopeKey);
                    b.RenderChild(card, cardId, paramsChanged: false, forceRender: true);
                    LastCardOwnerBeforeFragment = card.LastOwnerBeforeFragment;
                    LastCardOwnerAfterFragment = card.LastOwnerAfterFragment;
                }
                finally
                {
                    b.CloseCol();
                }

                // Right column: lazy secondary-host probe + interactive Click canvas tile.
                Style rightColStyle = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Px(376f),
                    FlexShrink = 0f,
                    GapRow = 8f,
                };
                _ = b.OpenCol(in rightColStyle, b.OwnerId.Value, 103u);
                try
                {
                    RenderSecondaryHostProbePanel(ref b);
                    RenderInteractiveCanvasPanel(ref b);
                }
                finally
                {
                    b.CloseCol();
                }
            }
            finally
            {
                b.CloseRow();
            }

            _ = b.Text(
                SubtleStyle(),
                $"Trace: Page={LastPageOwner.Value} -> Card={LastCardOwnerBeforeFragment.Value} -> Frag={LastFragmentOwner.Value} -> Adapter={LastAdapterOwner.Value} -> FragRestored={LastFragmentOwnerAfterAdapter.Value} -> CardRestored={LastCardOwnerAfterFragment.Value}");
        }
        finally
        {
            b.CloseCol();
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == FragBeforeResolvedKey)
        {
            _fragBeforeClicks++;
        }
        else if (e.StableKey == FragAfterResolvedKey)
        {
            _fragAfterClicks++;
        }
        else if (e.StableKey == ProbeButtonKey)
        {
            RunSecondaryHostProbe();
        }
        else if (e.StableKey == CanvasTileKey)
        {
            _canvasClicks++;
            _canvasActive = !_canvasActive;
        }
        else
        {
            return;
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        try
        {
            _probeHost?.Clear();
        }
        finally
        {
            _probeHost = null;
            _probeArena?.Dispose();
            _probeArena = null;
            _probeRoot = null;
            _probeRootId = ComponentId.None;
        }

        base.OnUnmount();
    }

    private void RunSecondaryHostProbe()
    {
        if (_probeHost is null || _probeArena is null || _probeRoot is null)
        {
            _probeHost = new ComponentHost();
            _probeArena = new FrameArena();
            _probeRoot = new IsolatedProbeRoot();
            _probeRootId = _probeHost.MountRoot(_probeRoot);
        }

        var clickEv = new UiEvent(UiEventKind.Click, stableKey: IsolatedProbeRoot.LocalActionKey);
        _ = _probeHost.DispatchEvent(_probeRootId, ElementNode.SimpleEventSlot, in clickEv);

        _probeHost.BeginRenderFrame();
        InteractionSnapshot emptyInteraction = default;
        FrameBuilder probeBuilder = _probeArena.BeginFrame(320f, 120f, 1f, in emptyInteraction, _probeHost);
        _probeHost.RenderRoot(ref probeBuilder, _probeRootId);
        _probeHost.PruneUnvisitedChildren();

        _probeRunCount++;
        LastProbeRootOwner = _probeRoot.ObservedOwner;
        LastProbeNodeCount = probeBuilder.NodeCount;
    }

    private void RenderSecondaryHostProbePanel(scoped ref FrameBuilder b)
    {
        Style panelStyle = PanelStyle();
        _ = b.OpenCol(in panelStyle, b.OwnerId.Value, 120u);
        try
        {
            _ = b.Text(SectionTitleStyle(), "Isolated Secondary Host Probe (Lazy + Reused)"u8);
            InteractionState btnState = b.GetInteraction(ProbeButtonKey);
            _ = b.Text(
                SubtleStyle(),
                $"Runs={_probeRunCount} | ArenaAllocated={HasAllocatedProbe} | Hover={btnState.IsHovered}");
            _ = b.Text(
                SubtleStyle(),
                $"ProbeOwner={LastProbeRootOwner.Value} | Nodes={LastProbeNodeCount} | LocalClicks={LastProbeClicks}");
            _ = b.Button($"Run Secondary Host Probe ({_probeRunCount})", key: ProbeButtonKey);
        }
        finally
        {
            b.CloseCol();
        }
    }

    private void RenderInteractiveCanvasPanel(scoped ref FrameBuilder b)
    {
        Style panelStyle = PanelStyle();
        _ = b.OpenCol(in panelStyle, b.OwnerId.Value, 130u);
        try
        {
            _ = b.Text(SectionTitleStyle(), "Scoped Interactive Canvas Tile (InteractionMode.Click)"u8);
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(348f),
                Height = Dimension.Px(88f),
                BorderRadius = Corners.All(8f),
            };

            uint canvasNode;
            uint canvasKey;
            var c = b.Canvas(in canvasStyle, InteractionMode.Click, key: CanvasTileKey);
            try
            {
                canvasNode = c.NodeIndex;
                canvasKey = c.StableKey;
                if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                {
                    ColorToken bg = _canvasActive
                        ? ColorToken.FromTheme(ThemeColorId.Accent)
                        : c.State.IsHovered
                            ? ColorToken.FromTheme(ThemeColorId.SurfaceElevated)
                            : ColorToken.FromTheme(ThemeColorId.Surface);
                    c.FillRect(0f, 0f, c.Width, c.Height, bg, radius: 8f);

                    ColorToken border = c.State.ShowFocusRing
                        ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                        : ColorToken.FromTheme(ThemeColorId.BorderSubtle);
                    c.StrokeRect(1f, 1f, c.Width - 2f, c.Height - 2f, border, c.State.ShowFocusRing ? 2f : 1f, radius: 7f);

                    ColorToken fg = _canvasActive
                        ? ColorToken.FromHexRgba(0xFFFFFFFFu)
                        : ColorToken.FromTheme(ThemeColorId.TextPrimary);
                    c.DrawText(12f, 16f, c.Width - 24f, 14f, fg, $"Canvas Tile Clicks={_canvasClicks} | Active={_canvasActive}");
                    c.DrawText(12f, 44f, c.Width - 24f, 12f, fg, $"Hovered={c.State.IsHovered} Pressed={c.State.IsPressed} Key={canvasKey}");
                }
            }
            finally
            {
                c.Dispose();
            }

            if (canvasNode != ElementNode.NoneIndex)
            {
                _ = b.TryAttachCursorStyle(canvasNode, CursorStyle.Pointer);
                b.SetTestId(canvasNode, b.OwnerId.Value, canvasKey, "lane-d-canvas-tile");
            }
        }
        finally
        {
            b.CloseCol();
        }
    }

    private static void RenderCardFragment(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey)
    {
        var page = (LaneDShowcasePage)ownerObj;
        page.LastFragmentOwner = fb.OwnerId;

        _ = fb.Text(SubtleStyle(), $"Parent Fragment: Owner={fb.OwnerId.Value}, scope={scopeKey}, before={page._fragBeforeClicks}, after={page._fragAfterClicks}");
        _ = fb.Button($"Frag Before Adapter ({page._fragBeforeClicks})", key: FragBeforeLocalKey);

        uint adapterKey = RaviaKeys.Combine(scopeKey, AdapterChildSlotKey);
        if (!fb.TryGetChild(authorId, 10u, adapterKey, out SimulatedAdapterChild? adapter, out ComponentId adapterId))
        {
            adapter = new SimulatedAdapterChild();
            adapterId = fb.MountChild(authorId, 10u, adapterKey, adapter);
        }

        fb.RenderChild(adapter, adapterId, paramsChanged: false, forceRender: true);
        page.LastAdapterOwner = adapter.LastReconcileOwner;
        page.LastFragmentOwnerAfterAdapter = fb.OwnerId;

        _ = fb.Button($"Frag After Adapter ({page._fragAfterClicks})", key: FragAfterLocalKey);
    }

    private static Style PanelStyle() => Style.Default with
    {
        Direction = FlexDirection.Column,
        Padding = Edges.All(10f),
        GapRow = 6f,
        BorderWidth = 1f,
        BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        BorderRadius = Corners.All(10f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    private static Style HeadingStyle() => Style.Default with
    {
        FontSize = 14f,
        FontWeight = 700,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static Style SectionTitleStyle() => Style.Default with
    {
        FontSize = 12.5f,
        FontWeight = 700,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };

    private static Style SubtleStyle() => Style.Default with
    {
        FontSize = 11.5f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
    };

    private sealed class AdapterHostCard : RaviaComponent
    {
        private const uint HeaderKey = 1u;
        private const uint FooterKey = 2u;

        private int _headerClicks;
        private int _footerClicks;

        public RenderFragment ChildContent { get; set; }

        public ComponentId LastOwnerBeforeFragment { get; private set; }

        public ComponentId LastOwnerAfterFragment { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            Style cardStyle = PanelStyle();
            _ = b.OpenCol(in cardStyle, b.OwnerId.Value, 10u);
            try
            {
                LastOwnerBeforeFragment = b.OwnerId;
                _ = b.Text(SectionTitleStyle(), $"AdapterHostCard (Owner={b.OwnerId.Value}, hdr={_headerClicks}, ftr={_footerClicks})");
                _ = b.Button($"Card Header Action ({_headerClicks})", key: HeaderKey);

                ChildContent.Invoke(ref b);

                LastOwnerAfterFragment = b.OwnerId;
                _ = b.Button($"Card Footer Action ({_footerClicks})", key: FooterKey);
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == HeaderKey)
            {
                _headerClicks++;
                StateHasChanged();
            }
            else if (e.StableKey == FooterKey)
            {
                _footerClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class SimulatedAdapterChild : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_reconcileThunk = static (object ownerObj, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            var child = (SimulatedAdapterChild)ownerObj;
            child.LastReconcileOwner = fb.OwnerId;
            child._reconcileCount++;

            Style badgeStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Padding = new Edges(6f, 10f, 6f, 10f),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            _ = fb.OpenRow(in badgeStyle, fb.OwnerId.Value, 1u);
            try
            {
                _ = fb.Text(SubtleStyle(), $"Adapter ReconcileFragment: Owner={fb.OwnerId.Value}, passes={child._reconcileCount}");
            }
            finally
            {
                fb.CloseRow();
            }
        };

        private int _reconcileCount;

        public ComponentId LastReconcileOwner { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            // Mirrors WebCameraAdapterRegistry's RenderFragment reconciliation without friend APIs.
            var reconcileFragment = new RenderFragment(this, selfId, s_reconcileThunk);
            reconcileFragment.Invoke(ref b);
        }
    }

    private sealed class IsolatedProbeRoot : RaviaComponent
    {
        public const uint LocalActionKey = 1u;

        public ComponentId ObservedOwner { get; private set; }

        public int LocalClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = selfId;
            ObservedOwner = b.OwnerId;
            _ = b.OpenCol(Style.Default, b.OwnerId.Value, 10u);
            try
            {
                _ = b.Button($"Isolated Probe ({LocalClicks})", key: LocalActionKey);
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == LocalActionKey)
            {
                LocalClicks++;
                StateHasChanged();
            }
        }
    }
}
