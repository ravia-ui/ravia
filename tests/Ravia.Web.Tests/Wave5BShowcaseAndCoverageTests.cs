using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave5BShowcaseAndCoverageTests
{
    private sealed class StyleAndAriaMutationFixture : RaviaComponent
    {
        public int Phase { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = Phase == 0 ? FlexDirection.RowReverse : FlexDirection.ColumnReverse,
                FlexWrap = Phase == 0 ? FlexWrap.Wrap : FlexWrap.WrapReverse,
                JustifyContent = Phase == 0 ? JustifyContent.SpaceBetween : JustifyContent.SpaceEvenly,
                AlignItems = Phase == 0 ? AlignItems.FlexEnd : AlignItems.Center,
                GapRow = Phase == 0 ? 8f : 12f,
                GapColumn = Phase == 0 ? 8f : 4f,
                BorderWidth = 1f,
                BorderColor = Phase == 0 ? ColorToken.Transparent : ColorToken.FromHexRgba(0x11223380u),
                Background = ColorToken.FromThemeSlot((ushort)ThemeColorId.Accent, alphaScale: 128),
                Width = Dimension.Px(480f),
                Height = Dimension.Px(320f),
                MinWidth = Dimension.Px(100f),
                MaxWidth = Dimension.Px(800f),
                FlexGrow = 1f,
                FlexShrink = 0f,
                FlexBasis = Dimension.Px(200f),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // Grid container + JustifyContent variants + Absolute inset.
            Style gridStyle = Style.Default with
            {
                Flags = StyleFlags.DisplayGrid,
                JustifyContent = Phase == 0 ? JustifyContent.FlexEnd : JustifyContent.SpaceAround,
                AlignItems = AlignItems.FlexStart,
                Position = PositionMode.Absolute,
                Inset = new Edges(4f, 6f, 8f, 10f),
                Padding = new Edges(2f, 4f, 6f, 8f),
                Margin = new Edges(1f, 2f, 3f, 4f),
                BorderRadius = new Corners(2f, 4f, 6f, 8f),
                Overflow = OverflowMode.Clip,
                FontSize = 18f,
            };
            uint gridIdx = b.OpenBox(in gridStyle, selfId.Value, 2u);
            b.SetAccessibilityRole(gridIdx, selfId.Value, 2u, AccessibilityRole.Slider);
            b.SetAccessibilityState(
                gridIdx,
                selfId.Value,
                2u,
                Phase == 0 ? AccessibilityStates.Selected | AccessibilityStates.Expanded : AccessibilityStates.Disabled);
            if (Phase == 0)
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, "42"u8);
            }
            else if (Phase == 1)
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, "custom"u8);
            }
            else
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, ReadOnlySpan<byte>.Empty);
            }

            // RichText spans exercising letter-spacing, italic/normal, underline+strikethrough, strikethrough, tabular-nums, alpha color.
            Style rtStyle = Style.Default with { FontSize = 15f };
            b.BeginRichText(in rtStyle, componentId: selfId.Value, stableKey: 3u);
            RichTextSpan spanAll = RichTextSpan.Inherit;
            spanAll.Color = ColorToken.FromHexRgba(0x336699AAu);
            spanAll.FontSize = 16f;
            spanAll.FontWeight = 600;
            spanAll.LetterSpacingPx = 1.5f;
            spanAll.Flags = RichTextSpanFlags.Italic | RichTextSpanFlags.Underline |
                            RichTextSpanFlags.Strikethrough | RichTextSpanFlags.TabularNums;
            _ = b.AddRichTextSpan("Styled"u8, in spanAll);

            RichTextSpan spanNormalStrike = RichTextSpan.Inherit;
            spanNormalStrike.Color = ColorToken.FromThemeSlot((ushort)ThemeColorId.TextPrimary, alphaScale: 180);
            spanNormalStrike.Flags = RichTextSpanFlags.NotItalic | RichTextSpanFlags.Strikethrough;
            _ = b.AddRichTextSpan("Strike"u8, in spanNormalStrike);

            RichTextSpan spanUnderline = RichTextSpan.Inherit;
            spanUnderline.Color = ColorToken.FromHexRgba(0x224466FFu);
            spanUnderline.Flags = RichTextSpanFlags.Underline;
            _ = b.AddRichTextSpan("Under"u8, in spanUnderline);
            _ = b.EndRichText();

            b.CloseBox();
            b.CloseBox();
        }
    }

    private sealed class WebAriaDiffMutationFixture : RaviaComponent, IRaviaWebRenderable
    {
        public int Phase { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, "aria-diff"u8, b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "gap-2"u8);

            // Range + extra ARIA attrs transitioning across phases (create -> update -> NaN/remove).
            int sliderIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 10u, "p-2"u8, testId: "aria-slider");
            b.SetNodeSemantics(sliderIdx, AccessibilityRole.Slider, Phase == 0 ? AccessibilityStates.Expanded : AccessibilityStates.None, tabIndex: 0);
            if (Phase == 0)
            {
                b.SetNodeAriaRange(sliderIdx, 0f, 100f, 25f);
                b.SetNodeAriaExtras(sliderIdx, orientation: 1, hasPopupUtf8: "listbox"u8, controlsUtf8: "list-1"u8);
            }
            else if (Phase == 1)
            {
                b.SetNodeAriaRange(sliderIdx, 10f, 200f, float.NaN);
                b.SetNodeAriaExtras(sliderIdx, orientation: 2, hasPopupUtf8: "menu"u8, controlsUtf8: "menu-2"u8);
            }
            else
            {
                b.SetNodeAriaExtras(sliderIdx, orientation: 0, hasPopupUtf8: ReadOnlySpan<byte>.Empty, controlsUtf8: ReadOnlySpan<byte>.Empty);
            }

            b.TextSpan(selfId.Value, 11u, "slider"u8);
            b.CloseElement();

            // Numeric -> non-numeric -> empty aria-valuetext transitions without explicit AriaRange.
            int valueIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, "p-2"u8, testId: "aria-val");
            b.SetNodeSemantics(
                valueIdx,
                AccessibilityRole.ProgressBar,
                AccessibilityStates.None,
                valueUtf8: Phase == 0 ? "50%"u8 : (Phase == 1 ? "loading"u8 : ReadOnlySpan<byte>.Empty));
            b.TextSpan(selfId.Value, 21u, "val"u8);
            b.CloseElement();

            b.CloseElement();
        }
    }

    [Fact]
    public void WebFrameArenaStyleEmitter_And_WebTreeDiffer_CoverDynamicStyleAndAriaDiffPaths()
    {
        // 1. FrameArena -> Web style emitter branches (grid, reverse flex, wraps, justifies, alpha colors, RichText spans).
        using var dom1 = new InMemoryWebDomBackend();
        using var host1 = new RaviaWebHost(dom1);
        var styleFixture = new StyleAndAriaMutationFixture { Phase = 0 };
        _ = host1.MountRoot(styleFixture, "style-root");
        string html0 = dom1.RenderHtmlSnapshot();
        Assert.Contains("display:grid;", html0, StringComparison.Ordinal);
        Assert.Contains("flex-direction:row-reverse;", html0, StringComparison.Ordinal);
        Assert.Contains("letter-spacing:", html0, StringComparison.Ordinal);
        Assert.Contains("text-decoration:underline line-through;", html0, StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric:tabular-nums;", html0, StringComparison.Ordinal);

        styleFixture.Phase = 1;
        styleFixture.TriggerRender();
        Assert.True(host1.RenderFrame() > 0);
        string html1 = dom1.RenderHtmlSnapshot();
        Assert.Contains("flex-direction:column-reverse;", html1, StringComparison.Ordinal);
        Assert.Contains("rgba(", html1, StringComparison.Ordinal);

        styleFixture.Phase = 2;
        styleFixture.TriggerRender();
        Assert.True(host1.RenderFrame() > 0);

        // 2. WebTreeDiffer SemanticsAndOverlays update & removal branches (aria-valuemin/max/now, orientation, haspopup, controls, valuetext).
        using var dom2 = new InMemoryWebDomBackend();
        using var host2 = new RaviaWebHost(dom2);
        var ariaFixture = new WebAriaDiffMutationFixture { Phase = 0 };
        _ = host2.MountRoot(ariaFixture, "aria-root");

        Assert.True(dom2.TryFindNodeByTestId("aria-slider", out uint sComp, out uint sKey, out _));
        Assert.True(dom2.TryFindNodeByTestId("aria-val", out uint vComp, out uint vKey, out _));
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string vMin0));
        Assert.Equal("0", vMin0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string vMax0));
        Assert.Equal("100", vMax0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuenow", out string vNow0));
        Assert.Equal("25", vNow0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string ori0));
        Assert.Equal("horizontal", ori0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string pop0));
        Assert.Equal("listbox", pop0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string ctrl0));
        Assert.Equal("list-1", ctrl0);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string vt0));
        Assert.Equal("50%", vt0);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuenow", out string vn0));
        Assert.Equal("50", vn0);

        // Phase 1: range bounds updated, valuenow -> NaN (removed), orientation -> vertical, valuetext -> non-numeric (valuenow removed).
        ariaFixture.Phase = 1;
        ariaFixture.TriggerRender();
        Assert.True(host2.RenderFrame() > 0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string vMin1));
        Assert.Equal("10", vMin1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string vMax1));
        Assert.Equal("200", vMax1);
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuenow", out string _));
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string ori1));
        Assert.Equal("vertical", ori1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string pop1));
        Assert.Equal("menu", pop1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string ctrl1));
        Assert.Equal("menu-2", ctrl1);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string vt1));
        Assert.Equal("loading", vt1);
        Assert.False(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuenow", out string _));

        // Phase 2: range removed completely, extra ARIA attributes removed, valuetext cleared.
        ariaFixture.Phase = 2;
        ariaFixture.TriggerRender();
        Assert.True(host2.RenderFrame() > 0);
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string _));
        Assert.False(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string _));
    }
}
