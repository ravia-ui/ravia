namespace Ravia.Tests.WebParity;

/// <summary>
/// Deterministic structural <see cref="FrameBuilder"/> trees covering all 6 <c>M12p</c> parity
/// capability groups for headless <c>WebGpuFlexLayout</c> ↔ <c>taffy</c> differential verification.
/// All leaf text/media/canvas nodes specify explicit logical dimensions so structural Flexbox/Grid/border/scroll
/// layout math is validated strictly at <c>&lt;= 1.5 px</c> independent of OS font shaping engines.
/// </summary>
internal static class ParityDifferentialTrees
{
    public static readonly float[] StandardViewportWidths = [390f, 600f, 1024f, 1280f];
    public const float StandardViewportHeight = 800f;

    /// <summary>Group 1 (<c>layout-flex-grid</c>): flex row/col, wrap, shrink/grow, justify/align, aspect ratio, CSS Grid fixed + auto-fit + spans, RTL.</summary>
    public static void BuildLayoutFlexGridTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 100u);

        // 1. Header row: fixed + flex-1 + shrink-0 with align/justify.
        Style header = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(44f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            GapColumn = 8f,
        };
        b.OpenRow(in header, 1u, 101u);
        b.Box(Style.Default with { Width = Dimension.Px(96f), Height = Dimension.Px(32f), FlexShrink = 0f }, 1u, 102u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Px(32f) }, 1u, 103u);
        b.Box(Style.Default with { Width = Dimension.Px(72f), Height = Dimension.Px(28f), FlexShrink = 0f }, 1u, 104u);
        b.CloseRow();

        // 2. Wrapped row of pills (tests FlexWrap.Wrap across narrow 390px vs wide 1280px).
        Style wrapRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 8f,
            GapRow = 8f,
        };
        b.OpenRow(in wrapRow, 1u, 110u);
        for (int i = 0; i < 5; i++)
        {
            b.Box(Style.Default with { Width = Dimension.Px(110f), Height = Dimension.Px(28f) }, 1u, (uint)(111 + i));
        }

        b.CloseRow();

        // 3. Fixed 3-column CSS Grid with col-span-2 and col-span-full.
        Style fixedGrid = Style.Default with
        {
            Width = Dimension.Percent(100f),
            GapColumn = 10f,
            GapRow = 10f,
        };
        fixedGrid.GridColumns = 3;
        b.OpenCol(in fixedGrid, 1u, 120u);
        b.Box(Style.Default with { Height = Dimension.Px(40f) }, 1u, 121u);
        Style span2 = Style.Default with { Height = Dimension.Px(40f) };
        span2.GridColSpan = 2;
        b.Box(in span2, 1u, 122u);
        Style spanFull = Style.Default with { Height = Dimension.Px(36f) };
        spanFull.GridColSpan = Style.GridColSpanFull;
        b.Box(in spanFull, 1u, 123u);
        b.CloseCol();

        // 4. Auto-fit responsive CSS Grid (repeat(auto-fit, minmax(160px, 1fr))).
        Style autoGrid = Style.Default with
        {
            Width = Dimension.Percent(100f),
            GapColumn = 8f,
            GapRow = 8f,
        };
        autoGrid.GridAutoFitMinPx = 160;
        b.OpenCol(in autoGrid, 1u, 130u);
        for (int i = 0; i < 8; i++)
        {
            b.Box(Style.Default with { Height = Dimension.Px(48f) }, 1u, (uint)(131 + i));
        }

        b.CloseCol();

        // 5. FlexShrink row + AspectRatio 16:9 box.
        Style bottomRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            GapColumn = 12f,
            AlignItems = AlignItems.FlexStart,
        };
        b.OpenRow(in bottomRow, 1u, 140u);
        b.Box(Style.Default with { Width = Dimension.Px(160f), AspectRatio = AspectRatioPreset.Video, FlexShrink = 0f }, 1u, 141u);
        b.Box(Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(40f), FlexShrink = 1f }, 1u, 142u);
        b.Box(Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(40f), FlexShrink = 1f }, 1u, 143u);
        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>
    /// Sizes other than 100%: a percentage resolved twice still looks right at 100%, so only these reveal it.
    /// </summary>
    public static void BuildPartialPercentageTree(ref FrameBuilder b)
    {
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) }, 1u, 150u);

        // In-flow children of a row and of a column, on both axes.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(80f), FlexShrink = 0f }, 1u, 151u);
        b.Box(Style.Default with { Width = Dimension.Percent(60f), Height = Dimension.Percent(50f), FlexShrink = 0f }, 1u, 152u);
        b.CloseRow();
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(200f), Height = Dimension.Px(80f), FlexShrink = 0f }, 1u, 153u);
        b.Box(Style.Default with { Width = Dimension.Percent(60f), Height = Dimension.Percent(50f), FlexShrink = 0f }, 1u, 154u);
        b.CloseCol();

        // A percentage limit on a fixed size.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(80f), FlexShrink = 0f }, 1u, 155u);
        b.Box(Style.Default with { Width = Dimension.Px(180f), MaxWidth = Dimension.Percent(50f), Height = Dimension.Px(70f), MaxHeight = Dimension.Percent(50f), FlexShrink = 0f }, 1u, 156u);
        b.CloseRow();

        // A percentage of a parent whose own size is limited: 50% of 120px and of 60px, not of 200px and 100px.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), MaxWidth = Dimension.Px(120f), Height = Dimension.Px(100f), MaxHeight = Dimension.Px(60f), FlexShrink = 0f }, 1u, 160u);
        b.Box(Style.Default with { Width = Dimension.Percent(50f), Height = Dimension.Percent(50f), FlexShrink = 0f }, 1u, 161u);
        b.CloseRow();

        // A full-width grid that must shrink beside a fixed sibling.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(40f), FlexShrink = 0f }, 1u, 162u);
        b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f), FlexShrink = 0f }, 1u, 163u);
        Style grid = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(20f), FlexShrink = 1f };
        grid.IsGrid = true;
        grid.GridColumns = 2;
        b.OpenCol(in grid, 1u, 164u);
        b.Box(Style.Default with { Height = Dimension.Px(20f) }, 1u, 165u);
        b.Box(Style.Default with { Height = Dimension.Px(20f) }, 1u, 166u);
        b.CloseCol();
        b.CloseRow();

        // A shrunk 80% child whose items fit on one line at its final 100px, but not at 80% of it.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), FlexShrink = 0f }, 1u, 167u);
        b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(10f), FlexShrink = 0f }, 1u, 168u);
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, Width = Dimension.Percent(80f), FlexShrink = 1f }, 1u, 169u);
        for (uint i = 0u; i < 3u; i++)
        {
            b.Box(Style.Default with { Width = Dimension.Px(30f), Height = Dimension.Px(19f), FlexShrink = 0f }, 1u, 170u + i);
        }

        b.CloseRow();
        b.CloseRow();

        // An absolute child, with a percentage child of its own.
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(200f), Height = Dimension.Px(80f), FlexShrink = 0f }, 1u, 157u);
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Position = PositionMode.Absolute, Inset = Edges.All(0f), Width = Dimension.Percent(50f), Height = Dimension.Percent(50f) }, 1u, 158u);
        b.Box(Style.Default with { Width = Dimension.Percent(25f), Height = Dimension.Percent(50f), FlexShrink = 0f }, 1u, 159u);
        b.CloseCol();
        b.CloseCol();

        // A dialog takes percentages of the window.
        Style dialog = Style.Default with { Direction = FlexDirection.Column, Flags = StyleFlags.OverlayPortal, OverlayPlacement = OverlayPlacement.ViewportCenter, Width = Dimension.Percent(50f), Height = Dimension.Px(80f) };
        b.OpenCol(in dialog, 1u, 174u);
        b.Box(Style.Default with { Width = Dimension.Percent(50f), Height = Dimension.Px(20f), FlexShrink = 0f }, 1u, 175u);
        b.CloseCol();

        b.CloseCol();
    }

    /// <summary>Grid placement cases: hidden and absolute children, row spans, vertical alignment and aspect ratios.</summary>
    public static void BuildGridPlacementTree(ref FrameBuilder b)
    {
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 8f }, 1u, 180u);

        // Hidden and absolute children take no cell. The tall item spans two rows, so later items go around it.
        Style grid = Style.Default with { Width = Dimension.Px(320f), GapColumn = 10f, GapRow = 6f, FlexShrink = 0f };
        grid.GridColumns = 3;
        b.OpenCol(in grid, 1u, 181u);
        Style tall = Style.Default with { Height = Dimension.Px(66f) };
        tall.GridRowSpan = 2;
        b.Box(in tall, 1u, 182u);
        b.Box(Style.Default with { Height = Dimension.Px(30f), Flags = StyleFlags.DisplayNone }, 1u, 183u);
        b.Box(Style.Default with { Position = PositionMode.Absolute, Inset = Edges.All(0f), Width = Dimension.Px(10f), Height = Dimension.Px(10f) }, 1u, 184u);
        for (uint i = 0u; i < 5u; i++)
        {
            b.Box(Style.Default with { Height = Dimension.Px(30f) }, 1u, 185u + i);
        }

        b.CloseCol();

        // Short items next to a tall one, aligned to the center and to the end of the row.
        foreach (AlignItems align in new[] { AlignItems.Center, AlignItems.FlexEnd })
        {
            Style aligned = Style.Default with { Width = Dimension.Px(300f), AlignItems = align, FlexShrink = 0f };
            aligned.GridColumns = 2;
            uint key = 190u + ((uint)align * 4u);
            b.OpenCol(in aligned, 1u, key);
            b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(50f) }, 1u, key + 1u);
            b.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) }, 1u, key + 2u);
            b.CloseCol();
        }

        // One size is set and the ratio gives the other. A hidden child in a row takes no space.
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(300f), AlignItems = AlignItems.FlexStart, GapColumn = 8f, FlexShrink = 0f }, 1u, 220u);
        b.Box(Style.Default with { Width = Dimension.Px(40f), AspectRatio = AspectRatioPreset.Square, FlexShrink = 0f }, 1u, 221u);
        b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f), Flags = StyleFlags.DisplayNone }, 1u, 222u);
        b.Box(Style.Default with { Height = Dimension.Px(30f), AspectRatio = AspectRatioPreset.Photo, FlexShrink = 0f }, 1u, 223u);
        b.Box(Style.Default with { Height = Dimension.Px(48f), AspectRatio = AspectRatioPreset.Portrait, FlexShrink = 0f }, 1u, 224u);
        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 2 (<c>typography-icons-media</c>): constrained text/icon/image/canvas cards and aspect-ratio media frames.</summary>
    public static void BuildTypographyIconsMediaTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 200u);

        // Title + icon badge row.
        Style titleRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            AlignItems = AlignItems.Center,
            GapColumn = 10f,
        };
        b.OpenRow(in titleRow, 1u, 201u);
        b.Box(Style.Default with { Width = Dimension.Px(24f), Height = Dimension.Px(24f), FlexShrink = 0f }, 1u, 202u);
        b.Text(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(24f) }, "Typography & Media"u8, 1u, 203u);
        b.CloseRow();

        // Media gallery row: square image + 16:9 image + fixed canvas box.
        Style mediaRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 12f,
            GapRow = 12f,
        };
        b.OpenRow(in mediaRow, 1u, 210u);
        b.Box(Style.Default with { Width = Dimension.Px(96f), AspectRatio = AspectRatioPreset.Square }, 1u, 211u);
        b.Box(Style.Default with { Width = Dimension.Px(160f), AspectRatio = AspectRatioPreset.Video }, 1u, 212u);
        b.Box(Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(90f) }, 1u, 213u);
        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 3 (<c>clip-effects-theme</c>): uniform and asymmetric per-side border insets, padding + border box-sizing, clipped nested cards.</summary>
    public static void BuildClipEffectsThemeTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 300u);

        // Uniform 2px border + 12px padding container (border-box inset check!).
        Style uniformBorderCard = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            BorderWidth = 2f,
            Overflow = OverflowMode.Clip,
            GapRow = 8f,
        };
        b.OpenCol(in uniformBorderCard, 1u, 301u);
        b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(32f) }, 1u, 302u);
        b.Box(Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(28f) }, 1u, 303u);
        b.CloseCol();

        // Asymmetric per-side borders via NodeLayoutExt (border-t-4 border-l-6 border-r-2 border-b-1).
        Style asymCard = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(72f),
            Padding = Edges.All(8f),
            GapColumn = 8f,
        };
        uint asymIdx = b.OpenRow(in asymCard, 1u, 310u);
        b.AttachNodeLayoutExt(asymIdx, NodeLayoutExt.FromBorderWidths(top: 4f, right: 2f, bottom: 1f, left: 6f));
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f) }, 1u, 311u);
        b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Percent(100f), FlexShrink = 0f }, 1u, 312u);
        b.CloseRow();

        // Theme swatch strip (4 equal flex-1 boxes).
        Style swatches = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(48f),
            GapColumn = 8f,
        };
        b.OpenRow(in swatches, 1u, 320u);
        for (int i = 0; i < 4; i++)
        {
            b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), BorderWidth = 1f }, 1u, (uint)(321 + i));
        }

        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 4 (<c>scroll-virtualize</c>): vertical + horizontal <c>OverflowMode.Scroll</c> containers and virtualizer spacer/row stack.</summary>
    public static void BuildScrollVirtualizeTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 400u);

        // Vertical ScrollView with explicit viewport height and taller virtualized content.
        Style vScroll = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(220f),
            Overflow = OverflowMode.Scroll,
            Padding = Edges.All(8f),
            GapRow = 6f,
        };
        b.OpenCol(in vScroll, 1u, 401u);
        // Top spacer + 8 fixed-height rows + bottom spacer.
        b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f), FlexShrink = 0f }, 1u, 402u);
        for (int i = 0; i < 8; i++)
        {
            b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(44f), FlexShrink = 0f }, 1u, (uint)(410 + i));
        }

        b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(120f), FlexShrink = 0f }, 1u, 420u);
        b.CloseCol();

        // Horizontal ScrollView row.
        Style hScroll = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(80f),
            Overflow = OverflowMode.Scroll,
            Padding = Edges.All(8f),
            GapColumn = 8f,
        };
        b.OpenRow(in hScroll, 1u, 430u);
        for (int i = 0; i < 6; i++)
        {
            b.Box(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(64f), FlexShrink = 0f }, 1u, (uint)(431 + i));
        }

        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 5 (<c>nav-input-overlays</c>): absolute positioning insets, anchored overlay portals, and form input rows.</summary>
    public static void BuildNavInputOverlaysTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 500u);

        // Action row with button + badge.
        Style actionRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(44f),
            GapColumn = 10f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in actionRow, 1u, 501u);
        b.Box(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(36f) }, 1u, 502u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Px(36f), BorderWidth = 1f }, 1u, 503u);
        b.CloseRow();

        // Relative container with absolute-positioned top-right badge & bottom-left pill.
        Style relCard = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(120f),
            Padding = Edges.All(12f),
            BorderWidth = 1f,
        };
        b.OpenCol(in relCard, 1u, 510u);
        b.Box(Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(32f) }, 1u, 511u);
        b.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(8f, 10f, float.NaN, float.NaN),
            Width = Dimension.Px(64f),
            Height = Dimension.Px(24f),
        }, 1u, 512u);
        b.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(float.NaN, float.NaN, 8f, 10f),
            Width = Dimension.Px(90f),
            Height = Dimension.Px(24f),
        }, 1u, 513u);
        b.CloseCol();

        // Anchor box with OverlayPortal popover anchored BottomStart (offset 6px).
        Style anchorBox = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Px(160f),
            Height = Dimension.Px(36f),
        };
        b.OpenRow(in anchorBox, 1u, 520u);
        Style popover = Style.Default with
        {
            Flags = StyleFlags.OverlayPortal,
            OverlayPlacement = OverlayPlacement.BottomStart,
            OverlayOffsetPx = 6,
            Width = Dimension.Px(200f),
            Height = Dimension.Px(80f),
            Padding = Edges.All(8f),
        };
        b.OpenCol(in popover, 1u, 521u);
        b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(24f) }, 1u, 522u);
        b.CloseCol();
        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 6 (<c>controls-rich</c>): TabBar strip, Slider track, SplitView panes, DataGrid header/rows, and RichTextEditor toolbar + body frame.</summary>
    public static void BuildControlsRichTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        b.OpenCol(in root, 1u, 600u);

        // Tab strip (3 tabs).
        Style tabBar = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(40f),
            GapColumn = 6f,
            Padding = Edges.All(4f),
            BorderWidth = 1f,
        };
        b.OpenRow(in tabBar, 1u, 601u);
        for (int i = 0; i < 3; i++)
        {
            b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f) }, 1u, (uint)(602 + i));
        }

        b.CloseRow();

        // Controls row: slider track + switch + checkbox.
        Style controlsRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(36f),
            AlignItems = AlignItems.Center,
            GapColumn = 12f,
        };
        b.OpenRow(in controlsRow, 1u, 610u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Px(12f) }, 1u, 611u);
        b.Box(Style.Default with { Width = Dimension.Px(44f), Height = Dimension.Px(24f), FlexShrink = 0f }, 1u, 612u);
        b.Box(Style.Default with { Width = Dimension.Px(22f), Height = Dimension.Px(22f), FlexShrink = 0f }, 1u, 613u);
        b.CloseRow();

        // Compact 3-column DataGrid header + 3 rows.
        Style grid = Style.Default with
        {
            Width = Dimension.Percent(100f),
            BorderWidth = 1f,
            Padding = Edges.All(4f),
            GapColumn = 4f,
            GapRow = 4f,
        };
        grid.GridColumns = 3;
        b.OpenCol(in grid, 1u, 620u);
        for (int i = 0; i < 12; i++)
        {
            b.Box(Style.Default with { Height = Dimension.Px(28f) }, 1u, (uint)(621 + i));
        }

        b.CloseCol();

        // RichTextEditor toolbar + body frame.
        Style editor = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(140f),
            BorderWidth = 1f,
            Padding = Edges.All(8f),
            GapRow = 6f,
        };
        b.OpenCol(in editor, 1u, 640u);
        b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(32f), FlexShrink = 0f }, 1u, 641u);
        b.Box(Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f }, 1u, 642u);
        b.CloseCol();

        b.CloseCol();
    }

    /// <summary>Group 7 (<c>visual-fx-glass-light</c>): Mesh/Aurora/InnerShadow row, scoped 2.5D SDF LightScene with Liquid/Fluted Glass cards, and compute GpuViewport + toggle row.</summary>
    public static void BuildVisualFxGlassLightTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 10f,
        };
        b.OpenCol(in root, 1u, 700u);

        Style topRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(74f),
            GapColumn = 10f,
        };
        b.OpenRow(in topRow, 1u, 701u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), Padding = Edges.All(8f) }, 1u, 702u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), Padding = Edges.All(8f) }, 1u, 703u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), Padding = Edges.All(8f), BorderWidth = 2f }, 1u, 704u);
        b.CloseRow();

        Style lightScene = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(120f),
            Padding = Edges.All(12f),
            GapColumn = 12f,
        };
        b.OpenRow(in lightScene, 1u, 710u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), Padding = Edges.All(10f) }, 1u, 711u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), Padding = Edges.All(10f) }, 1u, 712u);
        b.CloseRow();

        Style bottomRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(96f),
            GapColumn = 10f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in bottomRow, 1u, 720u);
        b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Percent(100f), BorderWidth = 1f }, 1u, 721u);
        b.Box(Style.Default with { Width = Dimension.Px(148f), Height = Dimension.Px(40f), Padding = Edges.All(8f) }, 1u, 722u);
        b.CloseRow();

        b.CloseCol();
    }

    /// <summary>Group 8 (<c>m15-authoring-canvas</c>): dual steppers row, fragment swap header, 2-row reorderable fragment list, and passive + clickable explicit-px Canvas pair.</summary>
    public static void BuildM15AuthoringCanvasTree(ref FrameBuilder b)
    {
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(12f),
            GapRow = 10f,
        };
        b.OpenCol(in root, 1u, 800u);

        Style stepperRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(48f),
            GapColumn = 10f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in stepperRow, 1u, 801u);
        Style stepperCard = Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexGrow = 1f,
            Height = Dimension.Px(44f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = new Edges(6f, 10f, 6f, 10f),
            BorderWidth = 1f,
        };
        b.OpenRow(in stepperCard, 1u, 802u);
        b.Box(Style.Default with { Width = Dimension.Px(28f), Height = Dimension.Px(28f) }, 1u, 803u);
        b.CloseRow();
        b.OpenRow(in stepperCard, 1u, 804u);
        b.Box(Style.Default with { Width = Dimension.Px(28f), Height = Dimension.Px(28f) }, 1u, 805u);
        b.CloseRow();
        b.CloseRow();

        Style fragHeader = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(44f),
            GapColumn = 10f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in fragHeader, 1u, 810u);
        b.Box(Style.Default with { Width = Dimension.Px(96f), Height = Dimension.Px(34f) }, 1u, 811u);
        b.Box(Style.Default with { Width = Dimension.Px(110f), Height = Dimension.Px(18f) }, 1u, 812u);
        b.CloseRow();

        Style fragList = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(104f),
            GapRow = 8f,
        };
        b.OpenCol(in fragList, 1u, 820u);
        Style fragRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(48f),
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = new Edges(6f, 10f, 6f, 10f),
            BorderWidth = 1f,
        };
        b.OpenRow(in fragRow, 1u, 821u);
        b.Box(Style.Default with { Width = Dimension.Px(88f), Height = Dimension.Px(32f) }, 1u, 822u);
        b.CloseRow();
        b.OpenRow(in fragRow, 1u, 823u);
        b.Box(Style.Default with { Width = Dimension.Px(88f), Height = Dimension.Px(32f) }, 1u, 824u);
        b.CloseRow();
        b.CloseCol();

        Style canvasRow = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Percent(100f),
            Height = Dimension.Px(84f),
            GapColumn = 12f,
            AlignItems = AlignItems.Center,
        };
        b.OpenRow(in canvasRow, 1u, 830u);
        b.Box(Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(76f), BorderWidth = 1f }, 1u, 831u);
        b.Box(Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(76f), BorderWidth = 1f }, 1u, 832u);
        b.CloseRow();

        b.CloseCol();
    }
}
