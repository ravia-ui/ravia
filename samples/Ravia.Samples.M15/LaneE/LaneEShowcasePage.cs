namespace Ravia.Samples.M15.LaneE;

/// <summary>
/// Isolated Wave 8C showcase page owned by Lane E (<c>E8a</c> / <c>E8b</c>), strictly using public
/// <see cref="FrameBuilder"/> APIs (zero <c>Ravia.Testing</c> dependency) in a compact 2-column
/// <c>960 × 620</c> layout with <c>0 B</c> steady-state GC: dual <see cref="LaneEStepper"/> instances
/// sharing local keys (<c>1</c>, <c>2</c>), a reorderable <see cref="RenderFragment{TContext}"/> list,
/// a passive + interactive <see cref="CanvasScope"/> pair, and a live duplicate-target toggle
/// (defaulting to <c>false</c>).
/// </summary>
public sealed class LaneEShowcasePage : RaviaComponent
{
    private const uint StepperChildTypeId = 2001u;
    private const uint ListChildTypeId = 2002u;
    private const uint ItemListScopeKey = 40u;
    private const uint RowActionLocalKey = 1u;

    /// <summary>Component-local key for the row-reorder toggle button.</summary>
    public const uint SwapRowsKey = 10u;

    /// <summary>Component-local key for the passive measured <see cref="ElementKind.Canvas"/> surface.</summary>
    public const uint PassiveCanvasKey = 20u;

    /// <summary>Component-local key for the clickable <see cref="ElementKind.Canvas"/> surface.</summary>
    public const uint InteractiveCanvasKey = 21u;

    /// <summary>Component-local key for the duplicate-target diagnostic demo toggle button.</summary>
    public const uint ToggleDuplicateKey = 30u;

    /// <summary>Resolved stable key for row item <c>101</c>'s parent-owned action button.</summary>
    public static readonly uint Item101ActionKey = RaviaKeys.Combine(RaviaKeys.Combine(ItemListScopeKey, 101u), RowActionLocalKey);

    /// <summary>Resolved stable key for row item <c>102</c>'s parent-owned action button.</summary>
    public static readonly uint Item102ActionKey = RaviaKeys.Combine(RaviaKeys.Combine(ItemListScopeKey, 102u), RowActionLocalKey);

    private static readonly RenderFragmentDelegate<ShowcaseRowItem> s_renderRowItem = RenderRowItem;

    private readonly ShowcaseRowItem[] _items = [new(101u), new(102u)];
    private int _item101Clicks;
    private int _item102Clicks;
    private int _interactiveCanvasClicks;
    private bool _injectDuplicateTarget;

    /// <summary>Mounted first <see cref="LaneEStepper"/> instance (available after first render).</summary>
    public LaneEStepper? StepperA { get; private set; }

    /// <summary>Mounted second <see cref="LaneEStepper"/> instance (available after first render).</summary>
    public LaneEStepper? StepperB { get; private set; }

    /// <summary>Component identifier of <see cref="StepperA"/>.</summary>
    public ComponentId StepperAId { get; private set; }

    /// <summary>Component identifier of <see cref="StepperB"/>.</summary>
    public ComponentId StepperBId { get; private set; }

    /// <summary>Current integer value of <see cref="StepperA"/>.</summary>
    public int StepperAValue => StepperA?.Value ?? 0;

    /// <summary>Current integer value of <see cref="StepperB"/>.</summary>
    public int StepperBValue => StepperB?.Value ?? 0;

    /// <summary>Identifier of the first item currently rendered in the reorderable list (<c>101</c> or <c>102</c>).</summary>
    public uint FirstItemId => _items[0].Id;

    /// <summary>Total clicks routed to this page from item <c>101</c>'s fragment button.</summary>
    public int Item101Clicks => _item101Clicks;

    /// <summary>Total clicks routed to this page from item <c>102</c>'s fragment button.</summary>
    public int Item102Clicks => _item102Clicks;

    /// <summary>Total clicks routed to the interactive <see cref="ElementKind.Canvas"/> surface.</summary>
    public int InteractiveCanvasClicks => _interactiveCanvasClicks;

    /// <summary>Whether the intentional duplicate-target demo is enabled (defaults to <c>false</c>).</summary>
    public bool InjectDuplicateTarget => _injectDuplicateTarget;

    /// <summary>Last result observed from <see cref="FrameBuilder.TryFindDuplicateTarget"/>.</summary>
    public bool LastHadDuplicateTarget { get; private set; }

    /// <summary>Last collision details observed when <see cref="LastHadDuplicateTarget"/> was <c>true</c>.</summary>
    public DuplicateTargetDiagnostic LastDuplicateDiagnostic { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style cardStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            GapRow = 8f,
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style titleStyle = Style.Default with
        {
            FontSize = 14f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        Style subtitleStyle = Style.Default with
        {
            FontSize = 11f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        Style sectionStyle = Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        Style columnsStyle = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Stretch,
            GapColumn = 12f,
        };
        Style colStyle = Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Column,
            Padding = Edges.All(10f),
            GapRow = 7f,
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };

        _ = b.OpenCol(in cardStyle, selfId.Value, 100u);
        try
        {
            _ = b.Text(in titleStyle, "Lane E — Identity, Inspection, Duplicate Targets & Canvas"u8);
            _ = b.Text(in subtitleStyle, "Dual Steppers (shared local keys 1/2), reorderable RenderFragment<T>, passive+interactive Canvas & diagnostics."u8);

            _ = b.OpenRow(in columnsStyle);
            try
            {
                _ = b.OpenCol(in colStyle);
                try
                {
                    RenderLeftColumn(ref b, selfId, in sectionStyle, in subtitleStyle);
                }
                finally
                {
                    b.CloseCol();
                }

                _ = b.OpenCol(in colStyle);
                try
                {
                    RenderRightColumn(ref b, in sectionStyle, in subtitleStyle);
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

            bool hasDup = b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic diag);
            LastHadDuplicateTarget = hasDup;
            LastDuplicateDiagnostic = diag;
            Style statusStyle = Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            if (hasDup)
            {
                _ = b.Text(in statusStyle, $"Duplicate target active: comp={diag.OwnerId.Value}, key={diag.StableKey}, nodes=({diag.FirstNodeIndex}, {diag.DuplicateNodeIndex})");
            }
            else
            {
                _ = b.Text(in statusStyle, "Duplicate targets: none (0 collisions across dual Steppers, fragments & Canvas)"u8);
            }
        }
        finally
        {
            b.CloseCol();
        }
    }

    private void RenderLeftColumn(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        in Style sectionStyle,
        in Style subtitleStyle)
    {
        _ = b.Text(in sectionStyle, "1. Dual Steppers (Shared Local Keys 1 & 2)"u8);

        if (!b.TryGetChild(selfId, StepperChildTypeId, 1u, out LaneEStepper? stepperA, out ComponentId stepperAId))
        {
            stepperA = new LaneEStepper("Stepper A");
            stepperAId = b.MountChild(selfId, StepperChildTypeId, 1u, stepperA);
        }

        if (!b.TryGetChild(selfId, StepperChildTypeId, 2u, out LaneEStepper? stepperB, out ComponentId stepperBId))
        {
            stepperB = new LaneEStepper("Stepper B");
            stepperBId = b.MountChild(selfId, StepperChildTypeId, 2u, stepperB);
        }

        StepperA = stepperA;
        StepperB = stepperB;
        StepperAId = stepperAId;
        StepperBId = stepperBId;
        b.RenderChild(stepperA, stepperAId, paramsChanged: false, forceRender: true);
        b.RenderChild(stepperB, stepperBId, paramsChanged: false, forceRender: true);
        _ = b.Text(in subtitleStyle, $"CompIds: A={stepperAId.Value} (val={stepperA.Value}) | B={stepperBId.Value} (val={stepperB.Value})");

        _ = b.Text(in sectionStyle, "2. Reorderable RenderFragment<T> List"u8);
        Style actionRowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in actionRowStyle);
        try
        {
            _ = b.Button("Swap Rows"u8, key: SwapRowsKey);
            _ = b.Text(in subtitleStyle, $"Order: [{_items[0].Id}, {_items[1].Id}]");
        }
        finally
        {
            b.CloseRow();
        }

        if (!b.TryGetChild(selfId, ListChildTypeId, 1u, out ShowcaseFragmentList? list, out ComponentId listId))
        {
            list = new ShowcaseFragmentList();
            listId = b.MountChild(selfId, ListChildTypeId, 1u, list);
        }

        list.Items = _items;
        list.ItemTemplate = new RenderFragment<ShowcaseRowItem>(this, selfId, s_renderRowItem, ItemListScopeKey);
        b.RenderChild(list, listId, paramsChanged: false, forceRender: true);
    }

    private void RenderRightColumn(
        scoped ref FrameBuilder b,
        in Style sectionStyle,
        in Style subtitleStyle)
    {
        _ = b.Text(in sectionStyle, "3. Passive & Interactive Canvas Pair"u8);
        Style canvasRowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in canvasRowStyle);
        try
        {
            RenderPassiveCanvas(ref b);
            RenderInteractiveCanvas(ref b);
        }
        finally
        {
            b.CloseRow();
        }

        _ = b.Text(in subtitleStyle, $"Passive key={PassiveCanvasKey} (Mode=None) | Interactive key={InteractiveCanvasKey} (clicks={_interactiveCanvasClicks})");

        _ = b.Text(in sectionStyle, "4. Duplicate-Target Diagnostic Toggle"u8);
        Style toggleRowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 8f,
        };
        _ = b.OpenRow(in toggleRowStyle);
        try
        {
            ReadOnlySpan<byte> label = _injectDuplicateTarget ? "Clear Duplicate"u8 : "Inject Duplicate"u8;
            _ = b.Button(label, key: ToggleDuplicateKey);
            if (_injectDuplicateTarget)
            {
                _ = b.Button("Colliding Key"u8, key: ToggleDuplicateKey);
            }
        }
        finally
        {
            b.CloseRow();
        }

        _ = b.Text(in subtitleStyle, "Toggle injects a second key=30 target for TryFindDuplicateTarget & RPC inspection."u8);
    }

    private static void RenderPassiveCanvas(scoped ref FrameBuilder b)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(180f),
            Height = Dimension.Px(68f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };

        var c = b.Canvas(in style, InteractionMode.None, key: PassiveCanvasKey);
        try
        {
            if (c.IsOpen && c.Width > 0f && c.Height > 0f && c.RemainingBudget.CanFit(commands: 4u, points: 4u, utf8Bytes: 24u))
            {
                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Surface), radius: 7f);
                Span<CanvasPoint> wave = stackalloc CanvasPoint[4];
                wave[0] = new CanvasPoint(12f, 52f);
                wave[1] = new CanvasPoint(62f, 32f);
                wave[2] = new CanvasPoint(116f, 46f);
                wave[3] = new CanvasPoint(168f, 24f);
                c.DrawPolyline(wave, 2.5f, ColorToken.FromTheme(ThemeColorId.Accent), roundCapsAndJoins: true);
                c.DrawText(10f, 8f, c.Width - 20f, 11f, ColorToken.FromTheme(ThemeColorId.TextPrimary), "Passive Canvas"u8);
            }
        }
        finally
        {
            c.Dispose();
        }
    }

    private void RenderInteractiveCanvas(scoped ref FrameBuilder b)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(180f),
            Height = Dimension.Px(68f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };

        var c = b.Canvas(in style, InteractionMode.Click, key: InteractiveCanvasKey);
        try
        {
            if (c.IsOpen && c.Width > 0f && c.Height > 0f && c.RemainingBudget.CanFit(commands: 4u, utf8Bytes: 32u))
            {
                ColorToken fill = c.State.IsPressed
                    ? ColorToken.FromTheme(ThemeColorId.SurfaceHover)
                    : ColorToken.FromTheme(ThemeColorId.Surface);
                c.FillRect(0f, 0f, c.Width, c.Height, fill, radius: 7f);
                float cx = 24f + ((_interactiveCanvasClicks % 5) * 26f);
                c.DrawCircle(cx, 44f, 10f, ColorToken.FromTheme(ThemeColorId.Accent));
                if (c.State.ShowFocusRing || c.State.IsHovered)
                {
                    c.StrokeRect(1f, 1f, c.Width - 2f, c.Height - 2f, ColorToken.FromTheme(ThemeColorId.FocusRing), 2f, radius: 6f);
                }

                c.DrawText(10f, 8f, c.Width - 20f, 11f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"Click Canvas ({_interactiveCanvasClicks})");
            }
        }
        finally
        {
            c.Dispose();
        }
    }

    private static void RenderRowItem(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in ShowcaseRowItem item)
    {
        _ = authorId;
        var page = (LaneEShowcasePage)ownerObj;
        int clicks = item.Id == 101u ? page._item101Clicks : page._item102Clicks;
        Style rowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
            Padding = new Edges(5f, 8f, 5f, 8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(6f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        Style labelStyle = Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        _ = fb.OpenRow(in rowStyle, fb.OwnerId.Value, RaviaKeys.Combine(scopeKey, 10u));
        try
        {
            _ = fb.Text(in labelStyle, $"Item #{item.Id} (clicks={clicks})");
            _ = fb.Button($"Ping #{item.Id}", key: RowActionLocalKey);
        }
        finally
        {
            fb.CloseRow();
        }
    }

    /// <inheritdoc />
    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
        {
            return;
        }

        if (e.StableKey == SwapRowsKey)
        {
            (_items[0], _items[1]) = (_items[1], _items[0]);
        }
        else if (e.StableKey == Item101ActionKey)
        {
            _item101Clicks++;
        }
        else if (e.StableKey == Item102ActionKey)
        {
            _item102Clicks++;
        }
        else if (e.StableKey == InteractiveCanvasKey)
        {
            _interactiveCanvasClicks++;
        }
        else if (e.StableKey == ToggleDuplicateKey)
        {
            _injectDuplicateTarget = !_injectDuplicateTarget;
        }
        else
        {
            return;
        }

        StateHasChanged();
    }

    private readonly struct ShowcaseRowItem(uint id)
    {
        public readonly uint Id = id;
    }

    private sealed class ShowcaseFragmentList : RaviaComponent
    {
        public ShowcaseRowItem[] Items { get; set; } = [];

        public RenderFragment<ShowcaseRowItem> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style listStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 6f,
            };
            _ = b.OpenCol(in listStyle, selfId.Value, 1u);
            try
            {
                ShowcaseRowItem[] items = Items;
                for (int i = 0; i < items.Length; i++)
                {
                    ItemTemplate.Invoke(ref b, in items[i], itemKey: items[i].Id);
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    /// <summary>
    /// Reusable stepper component using local keys <see cref="DownKey"/> (<c>1</c>) and <see cref="UpKey"/> (<c>2</c>)
    /// via <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/> and <see cref="RaviaComponent.OnEvent(in UiEvent)"/>.
    /// </summary>
    public sealed class LaneEStepper : RaviaComponent
    {
        /// <summary>Component-local decrement button key (<c>1</c>).</summary>
        public const uint DownKey = 1u;

        /// <summary>Component-local increment button key (<c>2</c>).</summary>
        public const uint UpKey = 2u;

        private readonly byte[] _titleUtf8;
        private int _value;

        /// <summary>Creates a <see cref="LaneEStepper"/> with a static UTF-8 title.</summary>
        public LaneEStepper(string title)
        {
            _titleUtf8 = System.Text.Encoding.UTF8.GetBytes(title);
        }

        /// <summary>Current integer stepper value.</summary>
        public int Value => _value;

        /// <inheritdoc />
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.SpaceBetween,
                GapColumn = 8f,
                Padding = new Edges(4f, 8f, 4f, 8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(6f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style controlsRow = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 6f,
            };

            _ = b.OpenRow(in rowStyle, selfId.Value, 10u);
            try
            {
                _ = b.Text(in labelStyle, _titleUtf8);
                _ = b.OpenRow(in controlsRow);
                try
                {
                    _ = b.Button("-"u8, key: DownKey);
                    _ = b.Text(in labelStyle, $"{_value}");
                    _ = b.Button("+"u8, key: UpKey);
                }
                finally
                {
                    b.CloseRow();
                }
            }
            finally
            {
                b.CloseRow();
            }
        }

        /// <inheritdoc />
        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == DownKey)
            {
                _value--;
            }
            else if (e.StableKey == UpKey)
            {
                _value++;
            }
            else
            {
                return;
            }

            StateHasChanged();
        }
    }
}
