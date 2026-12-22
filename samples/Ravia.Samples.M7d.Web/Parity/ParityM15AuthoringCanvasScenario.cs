namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>
/// Isolated <c>M15</c> (<c>m15-authoring-canvas</c>) parity scenario exercising single-argument
/// <see cref="RaviaComponent.Render(ref FrameBuilder)"/> authoring across <c>Ravia.Web</c> (HTML DOM +
/// Canvas2D via <c>WebFrameArenaTranslator</c>) and <c>Ravia.WebGpu</c>: dual sibling steppers sharing
/// component-local keys (<c>1</c>/<c>2</c>), a reorderable <see cref="RenderFragment{TContext}"/> list
/// routing parent-owned <see cref="FrameBuilder.Button(ReadOnlySpan{byte}, uint)"/> clicks, and a
/// passive + clickable explicit-<c>Dimension.Px</c> <see cref="CanvasScope"/> pair (<c>0 B</c> steady-state GC).
/// </summary>
public sealed class ParityM15AuthoringCanvasScenario : RaviaComponent, IParityScenarioComponent
{
    private const uint StepperChildTypeId = 3001u;
    private const uint ListChildTypeId = 3002u;
    private const uint ListScopeKey = 40u;
    private const uint RowActionLocalKey = 1u;

    /// <summary>Component-local key for the row-reorder button.</summary>
    public const uint SwapRowsKey = 10u;

    /// <summary>Component-local key for the passive measured <see cref="CanvasScope"/> surface.</summary>
    public const uint PassiveCanvasKey = 20u;

    /// <summary>Component-local key for the clickable <see cref="CanvasScope"/> surface.</summary>
    public const uint ClickCanvasKey = 21u;

    /// <summary>Resolved effective stable key for item <c>101</c>'s parent-owned fragment button.</summary>
    public static readonly uint Item101ActionKey = RaviaKeys.Combine(RaviaKeys.Combine(ListScopeKey, 101u), RowActionLocalKey);

    /// <summary>Resolved effective stable key for item <c>102</c>'s parent-owned fragment button.</summary>
    public static readonly uint Item102ActionKey = RaviaKeys.Combine(RaviaKeys.Combine(ListScopeKey, 102u), RowActionLocalKey);

    private static readonly RenderFragmentDelegate<ParityRowItem> s_renderRowItem = RenderRowItem;

    private readonly ParityRowItem[] _items = [new(101u), new(102u)];
    private ParityStepper? _stepperA;
    private ParityStepper? _stepperB;
    private ComponentId _stepperBId;
    private int _item101Clicks;
    private int _item102Clicks;
    private int _canvasClicks;

    /// <summary>Mounted component identifier of the second stepper child (available after first render).</summary>
    public ComponentId StepperBId => _stepperBId;

    /// <inheritdoc />
    public string GetParityStateSummary() =>
        $"stepperA={_stepperA?.Value ?? 0};stepperB={_stepperB?.Value ?? 0};order={_items[0].Id},{_items[1].Id};i101={_item101Clicks};i102={_item102Clicks};canvas={_canvasClicks}";

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;

        Style rootStyle = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 10f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        uint rootNode = b.OpenCol(in rootStyle, selfId.Value, 1u);
        try
        {
            b.SetAccessibilityLabel(rootNode, selfId.Value, 1u, "p:root");

            Style stepperRowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(48f),
                GapColumn = 10f,
                AlignItems = AlignItems.Center,
            };
            uint stepperRowNode = b.OpenRow(in stepperRowStyle, selfId.Value, 2u);
            try
            {
                b.SetAccessibilityLabel(stepperRowNode, selfId.Value, 2u, "p:stepper-row");

                if (!b.TryGetChild(selfId, StepperChildTypeId, 1u, out ParityStepper? stepperA, out ComponentId stepperAId))
                {
                    stepperA = new ParityStepper("A"u8, "p:stepper-a", "p:stepper-a-up");
                    stepperAId = b.MountChild(selfId, StepperChildTypeId, 1u, stepperA);
                }

                if (!b.TryGetChild(selfId, StepperChildTypeId, 2u, out ParityStepper? stepperB, out ComponentId stepperBId))
                {
                    stepperB = new ParityStepper("B"u8, "p:stepper-b", "p:stepper-b-up");
                    stepperBId = b.MountChild(selfId, StepperChildTypeId, 2u, stepperB);
                }

                _stepperA = stepperA;
                _stepperB = stepperB;
                _stepperBId = stepperBId;
                b.RenderChild(stepperA, stepperAId, paramsChanged: false, forceRender: true);
                b.RenderChild(stepperB, stepperBId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseRow();
            }

            Style headerRowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(44f),
                GapColumn = 10f,
                AlignItems = AlignItems.Center,
            };
            uint headerRowNode = b.OpenRow(in headerRowStyle, selfId.Value, 3u);
            try
            {
                b.SetAccessibilityLabel(headerRowNode, selfId.Value, 3u, "p:frag-header");
                uint swapNode = b.Button("Swap Rows"u8, key: SwapRowsKey);
                b.SetAccessibilityLabel(swapNode, selfId.Value, SwapRowsKey, "p:frag-swap");

                Style statusStyle = Style.Default with
                {
                    FontSize = 12f,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                };
                _ = b.Text(in statusStyle, $"Order: {_items[0].Id},{_items[1].Id}");
            }
            finally
            {
                b.CloseRow();
            }

            if (!b.TryGetChild(selfId, ListChildTypeId, 1u, out ParityFragmentList? list, out ComponentId listId))
            {
                list = new ParityFragmentList();
                listId = b.MountChild(selfId, ListChildTypeId, 1u, list);
            }

            list.Items = _items;
            list.ItemTemplate = new RenderFragment<ParityRowItem>(this, selfId, s_renderRowItem, ListScopeKey);
            b.RenderChild(list, listId, paramsChanged: false, forceRender: true);

            Style canvasRowStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(84f),
                GapColumn = 12f,
                AlignItems = AlignItems.Center,
            };
            uint canvasRowNode = b.OpenRow(in canvasRowStyle, selfId.Value, 4u);
            try
            {
                b.SetAccessibilityLabel(canvasRowNode, selfId.Value, 4u, "p:canvas-row");
                RenderPassiveCanvas(ref b, selfId);
                RenderClickableCanvas(ref b, selfId);
            }
            finally
            {
                b.CloseRow();
            }
        }
        finally
        {
            b.CloseCol();
        }
    }

    private static void RenderPassiveCanvas(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(260f),
            Height = Dimension.Px(76f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };

        uint node;
        uint key;
        var c = b.Canvas(in style, InteractionMode.None, key: PassiveCanvasKey);
        try
        {
            node = c.NodeIndex;
            key = c.StableKey;
            if (c.IsOpen && c.Width > 0f && c.Height > 0f && c.RemainingBudget.CanFit(commands: 4u, points: 4u, utf8Bytes: 24u))
            {
                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.SurfaceElevated), radius: 7f);
                Span<CanvasPoint> wave = stackalloc CanvasPoint[4];
                wave[0] = new CanvasPoint(14f, 56f);
                wave[1] = new CanvasPoint(92f, 34f);
                wave[2] = new CanvasPoint(170f, 50f);
                wave[3] = new CanvasPoint(244f, 26f);
                c.DrawPolyline(wave, 2.5f, ColorToken.FromTheme(ThemeColorId.Accent), roundCapsAndJoins: true);
                c.DrawText(10f, 8f, c.Width - 20f, 11f, ColorToken.FromTheme(ThemeColorId.TextPrimary), "Passive Canvas"u8);
            }
        }
        finally
        {
            c.Dispose();
        }

        if (node != ElementNode.NoneIndex)
        {
            b.SetAccessibilityLabel(node, selfId.Value, key, "p:m15-canvas-passive");
        }
    }

    private void RenderClickableCanvas(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style style = Style.Default with
        {
            Width = Dimension.Px(260f),
            Height = Dimension.Px(76f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };

        uint node;
        uint key;
        var c = b.Canvas(in style, InteractionMode.Click, key: ClickCanvasKey);
        try
        {
            node = c.NodeIndex;
            key = c.StableKey;
            if (c.IsOpen && c.Width > 0f && c.Height > 0f && c.RemainingBudget.CanFit(commands: 4u, utf8Bytes: 32u))
            {
                c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.SurfaceElevated), radius: 7f);
                float cx = 28f + ((_canvasClicks % 6) * 32f);
                c.DrawCircle(cx, 48f, 10f, ColorToken.FromTheme(ThemeColorId.Accent));
                c.DrawText(10f, 8f, c.Width - 20f, 11f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"Clicks: {_canvasClicks} (x={cx:F1})");
            }
        }
        finally
        {
            c.Dispose();
        }

        if (node != ElementNode.NoneIndex)
        {
            b.SetAccessibilityLabel(node, selfId.Value, key, "p:m15-canvas-click");
            b.SetTestId(node, selfId.Value, key, "p:m15-canvas-click");
        }
    }

    private static void RenderRowItem(object ownerObj, scoped ref FrameBuilder fb, ComponentId authorId, uint scopeKey, in ParityRowItem item)
    {
        _ = authorId;
        var scenario = (ParityM15AuthoringCanvasScenario)ownerObj;
        int clicks = item.Id == 101u ? scenario._item101Clicks : scenario._item102Clicks;

        Style rowStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(48f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = new Edges(6f, 10f, 6f, 10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        Style labelStyle = Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        _ = fb.OpenRow(in rowStyle, fb.OwnerId.Value, RaviaKeys.Combine(scopeKey, 10u));
        try
        {
            _ = fb.Text(in labelStyle, $"Item #{item.Id} ({clicks})");
            uint btnNode = fb.Button($"Ping #{item.Id}", key: RowActionLocalKey);
            uint effectiveKey = RaviaKeys.Combine(scopeKey, RowActionLocalKey);
            fb.SetAccessibilityLabel(
                btnNode,
                fb.OwnerId.Value,
                effectiveKey,
                item.Id == 101u ? "p:frag-row-101" : "p:frag-row-102");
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
        else if (e.StableKey == ClickCanvasKey)
        {
            _canvasClicks++;
        }
        else
        {
            return;
        }

        StateHasChanged();
    }

    private readonly struct ParityRowItem(uint id)
    {
        public readonly uint Id = id;
    }

    private sealed class ParityFragmentList : RaviaComponent
    {
        public ParityRowItem[] Items { get; set; } = [];
        public RenderFragment<ParityRowItem> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style listStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(104f),
                GapRow = 8f,
            };
            uint listNode = b.OpenCol(in listStyle, selfId.Value, 1u);
            try
            {
                b.SetAccessibilityLabel(listNode, selfId.Value, 1u, "p:frag-list");
                ParityRowItem[] items = Items;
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

    private sealed class ParityStepper : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;

        private readonly byte[] _prefixUtf8;
        private readonly string _rowAriaLabel;
        private readonly string _upAriaLabel;
        private int _value;

        public ParityStepper(ReadOnlySpan<byte> prefixUtf8, string rowAriaLabel, string upAriaLabel)
        {
            _prefixUtf8 = prefixUtf8.ToArray();
            _rowAriaLabel = rowAriaLabel;
            _upAriaLabel = upAriaLabel;
        }

        public int Value => _value;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style cardStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                FlexGrow = 1f,
                Height = Dimension.Px(44f),
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.SpaceBetween,
                Padding = new Edges(6f, 10f, 6f, 10f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 12f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            uint rowNode = b.OpenRow(in cardStyle, selfId.Value, 10u);
            try
            {
                b.SetAccessibilityLabel(rowNode, selfId.Value, 10u, _rowAriaLabel);
                _ = b.Text(in labelStyle, _prefixUtf8);
                _ = b.Text(in labelStyle, $"{_value}");
                uint upNode = b.Button("+"u8, key: UpKey);
                b.SetAccessibilityLabel(upNode, selfId.Value, UpKey, _upAriaLabel);
                b.SetTestId(upNode, selfId.Value, UpKey, _upAriaLabel);
            }
            finally
            {
                b.CloseRow();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == UpKey)
            {
                _value++;
                StateHasChanged();
            }
            else if (e.StableKey == DownKey)
            {
                _value--;
                StateHasChanged();
            }
        }
    }
}
