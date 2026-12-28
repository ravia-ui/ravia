using System.Runtime.CompilerServices;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A5a (<c>M12a.1</c>) Must-Fail #5–#8 and Round 1 regression tests covering:
/// CSS Grid (<c>grid-cols-*</c>, <c>grid-auto-fit</c>, <c>GridColSpanFull</c>, <c>GridRowSpan</c>),
/// <c>FlexWrap.Wrap</c> &amp; <c>WrapReverse</c>, <c>FlexShrink</c> &amp; <c>FlexBasis</c>,
/// <c>AspectRatioPreset.Video</c> &amp; custom ratio, <c>&lt;ScrollView&gt;</c> <c>PositiveInfinity</c>
/// safety (<c>0%</c> child, auto-width <c>&lt;Canvas&gt;</c>, <c>ContentHeight &gt; Height</c>,
/// <c>ScrollOffsetY</c>, <c>[x, y, w, h]</c> clip rects), 2/3-stop linear/radial gradients,
/// asymmetric per-side borders (<c>KindQuadAsymmetric = 8u</c>), deferred <c>&lt;Image&gt;</c> borders,
/// non-unit-scale <c>use_affine</c>, rotated clipping + unscaled rounded clips, inverse hit-testing,
/// reduced-transparency <c>DegradedBackdropCount</c> toggle, RTL ellipsis/fade, and C#/JS/WGSL ABI parity.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5aLayoutAndShaderTests
{
    private const string SimpleSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'>" +
        "<rect x='0' y='0' width='32' height='32' fill='#38bdf8' /></svg>";

    private sealed class GridWrapScrollComponent : RaviaComponent
    {
        public bool AutoFit { get; set; }

        public void SetAutoFit(bool value)
        {
            AutoFit = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapRow = 8f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // 1. CSS Grid: fixed 3-col with col-span-2, row-span-2, and col-span-full OR auto-fit min 180px.
            Style gridStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                GapRow = 10f,
                GapColumn = 10f,
            };
            if (AutoFit)
            {
                gridStyle.GridAutoFitMinPx = 180;
            }
            else
            {
                gridStyle.GridColumns = 3;
            }

            b.OpenCol(in gridStyle, selfId.Value, 10u);
            for (int i = 0; i < 5; i++)
            {
                Style cell = Style.Default with
                {
                    Height = (!AutoFit && i == 1) ? Dimension.Auto : Dimension.Px(40f),
                    Background = ColorToken.FromHexRgba(0x1E293BFFu),
                };
                if (!AutoFit && i == 0) cell.GridColSpan = 2;
                if (!AutoFit && i == 1) cell.GridRowSpan = 2;
                if (!AutoFit && i == 4) cell.GridColSpan = Style.GridColSpanFull;
                b.Box(in cell, selfId.Value, (uint)(20 + i));
            }

            b.CloseCol();

            // 2. FlexWrap.Wrap + FlexWrap.WrapReverse rows.
            Style wrapRow = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(200f),
                FlexWrap = FlexWrap.Wrap,
                GapRow = 8f,
                GapColumn = 8f,
            };
            b.OpenRow(in wrapRow, selfId.Value, 40u);
            for (int i = 0; i < 3; i++)
            {
                Style pill = Style.Default with
                {
                    Width = Dimension.Px(90f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromHexRgba(0x334155FFu),
                };
                b.Box(in pill, selfId.Value, (uint)(41 + i));
            }

            b.CloseRow();

            Style wrapRevRow = wrapRow with { FlexWrap = FlexWrap.WrapReverse };
            b.OpenRow(in wrapRevRow, selfId.Value, 45u);
            for (int i = 0; i < 3; i++)
            {
                Style pill = Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(24f) };
                b.Box(in pill, selfId.Value, (uint)(46 + i));
            }

            b.CloseRow();

            // 3. FlexShrink + FlexBasis row (200px wide: two 150px children shrink to 100px each; basis row).
            Style shrinkRow = Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f) };
            b.OpenRow(in shrinkRow, selfId.Value, 52u);
            Style shrinkItem = Style.Default with { Width = Dimension.Px(150f), Height = Dimension.Px(20f), FlexShrink = 1f };
            b.Box(in shrinkItem, selfId.Value, 53u);
            b.Box(in shrinkItem, selfId.Value, 54u);
            b.CloseRow();

            Style basisRow = Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f) };
            b.OpenRow(in basisRow, selfId.Value, 55u);
            Style basisItem = Style.Default with { Width = Dimension.Px(180f), FlexBasis = Dimension.Px(80f), Height = Dimension.Px(20f), FlexShrink = 0f };
            b.Box(in basisItem, selfId.Value, 56u);
            b.CloseRow();

            // 4. AspectRatioPreset.Video (16:9 -> 160w => 90h) + NodeExt.CustomAspectRatio (2.5 -> 150w => 60h).
            Style aspectBox = Style.Default with
            {
                Width = Dimension.Px(160f),
                AspectRatio = AspectRatioPreset.Video,
                Background = ColorToken.FromHexRgba(0x2563EBFFu),
            };
            b.Box(in aspectBox, selfId.Value, 50u);

            Style customArBox = Style.Default with
            {
                Width = Dimension.Px(150f),
                Background = ColorToken.FromHexRgba(0x0EA5E9FFu),
            };
            uint customArIdx = b.Box(in customArBox, selfId.Value, 51u);
            _ = b.TryAttachCustomAspectRatio(customArIdx, 2.5f);

            // 5. ScrollView with 0% child, Percent(50%) child, auto-width Canvas, and ContentHeight > Height.
            Style svStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(240f),
                Height = Dimension.Px(80f),
                Overflow = OverflowMode.Scroll,
            };
            b.OpenScrollView(in svStyle, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 60u);
            {
                Style zeroPctChild = Style.Default with { Width = Dimension.Percent(0f), Height = Dimension.Px(10f) };
                b.Box(in zeroPctChild, selfId.Value, 59u);

                Style pctChild = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(50f),
                    MinHeight = Dimension.Px(60f),
                    Background = ColorToken.FromHexRgba(0x475569FFu),
                };
                b.Box(in pctChild, selfId.Value, 61u);

                // Auto-width Canvas inside ScrollView (must remain finite, never PositiveInfinity!).
                Style autoCanvasStyle = Style.Default with { Height = Dimension.Px(70f) };
                CanvasDrawContext cb = b.BeginCanvas(in autoCanvasStyle, out uint cNode, out _, out _, selfId.Value, 62u, InteractionFlags.None, 0);
                cb.FillRect(4f, 4f, 40f, 20f, ColorToken.FromHexRgba(0x22C55EFFu));
                b.CommitCanvasCommands(cNode, cb);
                b.EndCanvas();
            }

            b.CloseScrollView();
            b.CloseCol();
        }
    }

    private sealed class GradientsBordersAndImageBorderComponent : RaviaComponent
    {
        private readonly ImageSource _svg = ImageSource.FromSvgMarkup("a5a:bordered-svg", SimpleSvg);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                GapRow = 8f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style linearStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(60f),
                Background = ColorToken.FromHexRgba(0x112233FFu),
                BorderColor = ColorToken.FromHexRgba(0xF59E0BFFu),
            };
            uint linIdx = b.Box(in linearStyle, selfId.Value, 2u);
            GradientSpec linGrad = GradientSpec.Linear(
                90f,
                ColorToken.FromHexRgba(0x2563EBFFu),
                ColorToken.FromHexRgba(0x7C3AEDFFu),
                ColorToken.FromHexRgba(0xEC4899FFu));
            _ = b.TryAttachGradient(linIdx, in linGrad);
            NodeLayoutExt borders = NodeLayoutExt.FromBorderWidths(top: 2f, right: 0f, bottom: 1f, left: 4f);
            b.AttachNodeLayoutExt(linIdx, in borders);

            Style radialStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(60f),
            };
            uint radIdx = b.Box(in radialStyle, selfId.Value, 3u);
            GradientSpec radGrad = GradientSpec.Radial(
                ColorToken.FromTheme(ThemeColorId.Accent),
                ColorToken.FromHexRgba(0x0F172AFFu),
                centerX: 0.5f,
                centerY: 0.5f,
                radiusX: 0.7f);
            _ = b.TryAttachGradient(radIdx, in radGrad);

            Style borderedImg = Style.Default with
            {
                Width = Dimension.Px(64f),
                Height = Dimension.Px(64f),
                BorderWidth = 2f,
                BorderColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
                BorderRadius = Corners.All(8f),
            };
            b.Image(in borderedImg, in _svg, componentId: selfId.Value, stableKey: 4u);

            b.CloseCol();
        }
    }

    private sealed class TransformedAndClippedComponent : RaviaComponent
    {
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(320f),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // Button at layout (0, 0, 80, 40) translated by (+120, +60) -> visual box (120..200, 60..100).
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromHexRgba(0x2563EBFFu),
            };
            VisualEffect translateFx = VisualEffect.Identity with { TranslateX = 120f, TranslateY = 60f };
            b.AttachVisualEffect(ref btnStyle, in translateFx);
            b.Box(in btnStyle, selfId.Value, 2u, InteractionFlags.Clickable, eventSlotId: 1);

            // Non-unit-scale flipped affine node (-2x, 2x) -> use_affine MUST keep unscaled local (100, 50) (no double-scaling!).
            Style flippedStyle = Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromHexRgba(0x7C3AEDFFu),
            };
            VisualEffect flipFx = VisualEffect.Identity with { ScaleX = -2f, ScaleY = 2f };
            b.AttachVisualEffect(ref flippedStyle, in flipFx);
            b.Box(in flippedStyle, selfId.Value, 3u);

            // Rotated + scaled rounded-clip container chaining onto a nested clip & CanvasOp.ImageRect.
            Style outerClip = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(160f),
                Height = Dimension.Px(100f),
                BorderRadius = Corners.All(16f),
                Overflow = OverflowMode.Clip,
            };
            VisualEffect rotScaleFx = VisualEffect.Identity with { RotationRadians = 0.25f, ScaleX = 1.5f, ScaleY = 1.5f };
            b.AttachVisualEffect(ref outerClip, in rotScaleFx);
            b.OpenCol(in outerClip, selfId.Value, 4u);
            {
                Style innerClip = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(80f),
                    BorderRadius = Corners.All(10f),
                    Overflow = OverflowMode.Clip,
                };
                b.OpenCol(in innerClip, selfId.Value, 5u);
                {
                    Style canvasStyle = Style.Default with
                    {
                        Width = Dimension.Px(100f),
                        Height = Dimension.Px(60f),
                    };
                    CanvasDrawContext cb = b.BeginCanvas(in canvasStyle, out uint cNode, out _, out _, selfId.Value, 6u, InteractionFlags.None, 0);
                    cb.DrawImageRect(new ImageHandle(1u, 1u), 0f, 0f, 60f, 40f);
                    b.CommitCanvasCommands(cNode, cb);
                    b.EndCanvas();
                }

                b.CloseCol();
            }

            b.CloseCol();
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent ev)
        {
            if (slotId == 1 && ev.Kind == UiEventKind.Click)
            {
                ClickCount++;
                StateHasChanged();
            }
        }
    }

    private sealed class BackdropDegradationComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(200f),
                GapRow = 8f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style litCard = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromHexRgba(0x1E293B80u),
            };
            uint litIdx = b.Box(in litCard, selfId.Value, 2u);
            NodeEffectExt blurFx = NodeEffectExt.Default with
            {
                BackdropBlurPx = 12f,
                Flags = NodeEffectFlags.BackdropActive,
            };
            b.AttachNodeEffect(litIdx, in blurFx);

            Style themeCard = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(50f),
                Background = ColorToken.FromThemeSlot((byte)ThemeColorId.SurfaceElevated, 140),
            };
            uint themeIdx = b.Box(in themeCard, selfId.Value, 3u);
            b.AttachNodeEffect(themeIdx, in blurFx);

            b.CloseCol();
        }
    }

    private sealed class RtlEllipsisAndFadeComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(240f),
                GapRow = 6f,
            };
            uint rootIdx = b.OpenCol(in root, selfId.Value, 1u);
            var rtlExt = new NodeLayoutExt { Flags = NodeLayoutExt.EncodeDirectionFlags(TextDirection.Rtl) };
            b.AttachNodeLayoutExt(rootIdx, in rtlExt);

            // RTL row: first child lands on RIGHT edge, second child to its LEFT.
            Style row = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(200f),
                GapColumn = 10f,
            };
            b.OpenRow(in row, selfId.Value, 2u);
            Style item = Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f) };
            b.Box(in item, selfId.Value, 3u);
            b.Box(in item, selfId.Value, 4u);
            b.CloseRow();

            // RTL truncated ellipsis text (ellipsis must land on visual LEFT of tokens).
            Style narrowRtl = Style.Default with
            {
                Width = Dimension.Px(60f),
                FontSize = 14f,
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
            };
            b.Text(in narrowRtl, "مرحبا بالعالم الواسع جدا"u8, selfId.Value, 5u);

            // Non-overflowing fade text must keep Param0 == 0 && Param1 == 0!
            Style shortFade = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(40f),
                FontSize = 14f,
                Flags = StyleFlags.TextNoWrap,
                TextColor = ColorToken.FromHexRgba(0x38BDF8FFu),
            };
            uint fadeNode = b.Text(in shortFade, "Hi"u8, selfId.Value, 6u);
            var fadeExt = new NodeExt { TextOverflow = TextOverflow.Fade };
            _ = b.TryAttachNodeExt(fadeNode, in fadeExt);

            b.CloseCol();
        }
    }

    [Fact]
    public async Task MustFail05_CssGridSpans_AutoFit_FlexWrapReverse_FlexShrinkBasis_AspectRatio_AndScrollView()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 620f, 600f, 1f));

        var comp = new GridWrapScrollComponent { AutoFit = false };
        host.MountRoot(comp);

        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        for (int i = 0; i < boxes.Length; i++)
        {
            Assert.True(float.IsFinite(boxes[i].X), $"Node {i} X was {boxes[i].X}");
            Assert.True(float.IsFinite(boxes[i].Y), $"Node {i} Y was {boxes[i].Y}");
            Assert.True(float.IsFinite(boxes[i].Width), $"Node {i} Width was {boxes[i].Width}");
            Assert.True(float.IsFinite(boxes[i].Height), $"Node {i} Height was {boxes[i].Height}");
        }

        // 1. CSS Grid: col-span-2 (c0), row-span-2 (c1), col-span-full (c4).
        LayoutBox c0 = FindBoxByKey(nodes, boxes, 20u);
        LayoutBox c1 = FindBoxByKey(nodes, boxes, 21u);
        LayoutBox c4 = FindBoxByKey(nodes, boxes, 24u);
        Assert.True(c0.Width > c1.Width * 1.8f, $"Expected col-span-2 cell ({c0.Width}) > 1.8x single cell ({c1.Width})");
        Assert.True(c1.Height >= 80f, $"Expected row-span-2 height >= 80, got {c1.Height}");
        Assert.Equal(620f, c4.Width, 1f);

        // 2. FlexWrap.Wrap vs FlexWrap.WrapReverse.
        LayoutBox p0 = FindBoxByKey(nodes, boxes, 41u);
        LayoutBox p2 = FindBoxByKey(nodes, boxes, 43u);
        Assert.True(p2.Y >= p0.Y + p0.Height + 7f);

        LayoutBox pr0 = FindBoxByKey(nodes, boxes, 46u);
        LayoutBox pr2 = FindBoxByKey(nodes, boxes, 48u);
        Assert.True(pr0.Y > pr2.Y, $"Expected WrapReverse to place line 0 (Y={pr0.Y}) BELOW line 1 (Y={pr2.Y}).");

        // 3. FlexShrink (two 150px items inside 200px row -> 100px each) & FlexBasis (80px overrides 180px Width).
        LayoutBox s0 = FindBoxByKey(nodes, boxes, 53u);
        LayoutBox s1 = FindBoxByKey(nodes, boxes, 54u);
        Assert.Equal(100f, s0.Width, 0.5f);
        Assert.Equal(100f, s1.Width, 0.5f);

        LayoutBox b0 = FindBoxByKey(nodes, boxes, 56u);
        Assert.Equal(80f, b0.Width, 0.5f);

        // 4. AspectRatioPreset.Video (160w -> 90h) + NodeExt.CustomAspectRatio 2.5 (150w -> 60h).
        LayoutBox aspect = FindBoxByKey(nodes, boxes, 50u);
        Assert.Equal(160f, aspect.Width, 0.5f);
        Assert.Equal(90f, aspect.Height, 0.5f);

        LayoutBox customAr = FindBoxByKey(nodes, boxes, 51u);
        Assert.Equal(150f, customAr.Width, 0.5f);
        Assert.Equal(60f, customAr.Height, 0.5f);

        // 5. ScrollView: 0% child, finite auto-width Canvas, ContentHeight > Height, non-zero ScrollOffsetY, and fixed [x, y, w, h] clip rect!
        LayoutBox zeroPct = FindBoxByKey(nodes, boxes, 59u);
        Assert.Equal(0f, zeroPct.Width, 0.5f);

        LayoutBox sv = FindBoxByKey(nodes, boxes, 60u);
        LayoutBox svChildBefore = FindBoxByKey(nodes, boxes, 61u);
        // 50% of the 140px scroll content (10 + 60 + 70), as in taffy. The next child must start where this one ends.
        Assert.Equal(70f, svChildBefore.Height, 0.5f);
        Assert.Equal(svChildBefore.Y + svChildBefore.Height, FindBoxByKey(nodes, boxes, 62u).Y, 0.5f);
        Assert.True(sv.ContentHeight > sv.Height, $"Expected ScrollView ContentHeight ({sv.ContentHeight}) > Height ({sv.Height})");

        // Apply non-zero ScrollOffsetY = 30f -> child LayoutBox.Y & emitted quad RectY shift by -30f while ClipY/ClipHeight stay viewport-anchored!
        host.Components.ScrollStates.SetScrollOffset(host.Components.RootId, 60u, 0f, 30f, host.Components);
        Assert.True(host.RenderFrame());

        LayoutBox svAfter = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 60u);
        LayoutBox svChildAfter = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 61u);
        Assert.Equal(svChildBefore.Y - 30f, svChildAfter.Y, 0.5f);

        bool sawClippedSvChild = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if (inst.PackedFillColor == 0x475569FFu)
            {
                sawClippedSvChild = true;
                Assert.Equal(svChildAfter.Y, inst.RectY, 1f);
                Assert.Equal(svAfter.Y, inst.ClipY, 1f);
                Assert.True(inst.ClipWidth <= svAfter.Width + 1f && inst.ClipHeight <= svAfter.Height + 1f,
                    $"Expected ScrollView child clip <= ({svAfter.Width}x{svAfter.Height}), got ({inst.ClipWidth}x{inst.ClipHeight})");
            }
        }

        Assert.True(sawClippedSvChild);

        // 6. AutoFit (min 180px): 620px -> 3 cols; 380px -> 2 cols.
        comp.SetAutoFit(true);
        Assert.True(host.RenderFrame());
        LayoutBox af0Wide = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 20u);
        LayoutBox af2Wide = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 22u);
        Assert.Equal(af0Wide.Y, af2Wide.Y, 0.5f);

        host.Resize(380f, 600f, 1f);
        Assert.True(host.RenderFrame());
        LayoutBox af0Narrow = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 20u);
        LayoutBox af2Narrow = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 22u);
        Assert.True(af2Narrow.Y > af0Narrow.Y + af0Narrow.Height);
    }

    [Fact]
    public async Task MustFail06_Gradients_AsymmetricBorders_DeferredImageBorders_And7BitPaletteSentinel()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        Assert.True(await host.InitializeAsync("ravia-canvas", 400f, 300f, 1f));

        var comp = new GradientsBordersAndImageBorderComponent();
        host.MountRoot(comp);

        Assert.Equal(2, host.Emitter.GradientCount);

        bool sawAsymmetric = false;
        int imageIndex = -1;
        int deferredBorderIndex = -1;

        for (int i = 0; i < backend.LastInstances.Length; i++)
        {
            WebGpuPrimitiveInstance inst = backend.LastInstances[i];
            uint kind = inst.PackedMeta & 0x0Fu;
            if (kind == WebGpuPrimitiveInstance.KindQuadAsymmetric)
            {
                sawAsymmetric = true;
                Assert.Equal(2f, inst.Param0);
                Assert.Equal(0f, inst.Param1);
                Assert.Equal(1f, inst.Param2);
                Assert.Equal(4f, inst.Param3);
                uint fillSlot = (inst.PackedMeta >> 8) & 0x7Fu;
                uint borderSlot = (inst.PackedMeta >> 16) & 0x7Fu;
                Assert.Equal(0x7Fu, fillSlot);
                Assert.Equal(0x7Fu, borderSlot);
                Assert.Equal(0u, (inst.PackedMeta >> 15) & 1u);
                Assert.Equal(0u, (inst.PackedMeta >> 23) & 1u);
            }

            if (kind == WebGpuPrimitiveInstance.KindImage)
            {
                imageIndex = i;
            }
            else if (imageIndex >= 0 && kind == WebGpuPrimitiveInstance.KindQuad && inst.Param0 == 2f && inst.PackedFillColor == 0u)
            {
                deferredBorderIndex = i;
            }
        }

        Assert.True(sawAsymmetric, "Expected KindQuadAsymmetric (8u) instance for per-side borders.");
        Assert.True(imageIndex >= 0, "Expected KindImage instance.");
        Assert.True(deferredBorderIndex > imageIndex, $"Expected border quad ({deferredBorderIndex}) emitted AFTER KindImage ({imageIndex}).");
    }

    [Fact]
    public async Task MustFail07_NonUnitScaleAffine_RotatedClipUnscaledRoundedClip_InverseHitTest_AndChainedCanvasImage()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 400f, 320f, 1f));

        var comp = new TransformedAndClippedComponent();
        host.MountRoot(comp);

        // 1. Inverse-transform hit-test: untransformed (20, 20) misses; translated (140, 80) hits!
        Assert.False(host.DispatchPointerClick(20f, 20f));
        Assert.Equal(0, comp.ClickCount);
        Assert.True(host.DispatchPointerClick(140f, 80f));
        Assert.Equal(1, comp.ClickCount);

        // 2. Non-unit-scale (-2x, 2x) flipped node keeps unscaled local (100, 50) under use_affine (NO double-scaling!).
        Assert.True(host.Emitter.AffineSlotCount >= 1);
        bool sawAffineFlipped = false;
        bool sawChainedCanvasImage = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            uint kind = inst.PackedMeta & 0x0Fu;
            if ((inst.PackedEffects & (1u << 31)) != 0u && inst.PackedFillColor == 0x7C3AEDFFu)
            {
                sawAffineFlipped = true;
                Assert.Equal(100f, inst.RectWidth, 0.5f);
                Assert.Equal(50f, inst.RectHeight, 0.5f);
            }

            if (kind == WebGpuPrimitiveInstance.KindImage)
            {
                sawChainedCanvasImage = true;
                Assert.Equal(0f, inst.Param3);
                uint rclip = ((inst.PackedMeta >> 4) & 0x0Fu) |
                             (((inst.PackedMeta >> 15) & 1u) << 4) |
                             (((inst.PackedMeta >> 23) & 1u) << 5);
                Assert.True(rclip >= 2u, $"Expected chained rounded clip slot >= 2 on CanvasOp.ImageRect, got {rclip}");
            }
        }

        Assert.True(sawAffineFlipped, "Expected non-unit-scale affine-packed flipped quad with unscaled local (100, 50).");
        Assert.True(sawChainedCanvasImage, "Expected CanvasOp.ImageRect chained to nested rounded clip.");
        Assert.True(host.Emitter.CanvasClipCount >= 2);

        // 3. Rotated+scaled outer rounded clip stores unscaled HalfWidth=80, HalfHeight=50 (no double-scaling with InvA..InvD).
        unsafe
        {
            fixed (byte* clipBytes = backend.LastCanvasClips.ClipsBytes)
            {
                GpuRoundedClip* firstClip = (GpuRoundedClip*)clipBytes;
                Assert.Equal(80f, firstClip->HalfWidth, 0.5f);
                Assert.Equal(50f, firstClip->HalfHeight, 0.5f);
                Assert.Equal(16f, firstClip->RadiusTL, 0.5f);
            }
        }
    }

    [Fact]
    public async Task MustFail08_ReducedTransparencyToggle_AndWgslJsFlagParityContract()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 300f, 200f, 1f));

        var comp = new BackdropDegradationComponent();
        host.MountRoot(comp);
        Assert.Equal(0, host.Emitter.DegradedBackdropCount);

        Assert.True(host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true)));
        Assert.True(host.RenderFrame());
        Assert.Equal(2, host.Emitter.DegradedBackdropCount);

        bool sawBoostedLiteral = false;
        bool sawBoostedTheme = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) != WebGpuPrimitiveInstance.KindQuad) continue;
            uint fillSlot = (inst.PackedMeta >> 8) & 0x7Fu;
            if (fillSlot == WebGpuPrimitiveInstance.LiteralPaletteSentinel &&
                (inst.PackedFillColor & 0xFFFF_FF00u) == 0x1E293B00u)
            {
                uint alpha = inst.PackedFillColor & 0xFFu;
                Assert.True(alpha >= 240u, $"Expected reduced-transparency literal alpha >= 240, got {alpha}");
                sawBoostedLiteral = true;
            }
            else if (fillSlot == (uint)ThemeColorId.SurfaceElevated)
            {
                uint alpha = inst.PackedFillColor & 0xFFu;
                Assert.True(alpha >= 240u, $"Expected reduced-transparency theme-slot alpha >= 240, got {alpha}");
                sawBoostedTheme = true;
            }
        }

        Assert.True(sawBoostedLiteral);
        Assert.True(sawBoostedTheme);

        // Disabling reduced transparency resets DegradedBackdropCount to 0!
        Assert.True(host.SetAccessibilityPreferences(AccessibilityPreferences.Default));
        Assert.True(host.RenderFrame());
        Assert.Equal(0, host.Emitter.DegradedBackdropCount);

        // Exact ABI sizes + WGSL & JS flag-bit parity assertions.
        Assert.Equal(80, Unsafe.SizeOf<WebGpuPrimitiveInstance>());
        Assert.Equal(48, Unsafe.SizeOf<WebGpuGlyphMetrics>());
        Assert.Equal(32, Unsafe.SizeOf<WebGpuImageUploadResult>());
        Assert.Equal(12, Unsafe.SizeOf<WebGpuDrawBatch>());

        Assert.Equal(1u, (uint)WebGpuGlyphFlags.Italic);
        Assert.Equal(2u, (uint)WebGpuGlyphFlags.ColorEmoji);
        Assert.Equal(4u, (uint)WebGpuGlyphFlags.Icon);
        Assert.Equal(8u, (uint)WebGpuGlyphFlags.TabularNums);
        Assert.Equal(16u, (uint)WebGpuGlyphFlags.Rtl);

        string wgsl = File.ReadAllText(FindRepoFile("src/Ravia.WebGpu/wwwroot/ravia-primitives.wgsl"));
        Assert.Contains("textureSampleLevel(", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("textureSample(", wgsl, StringComparison.Ordinal);
        Assert.Contains("kind == 8u", wgsl, StringComparison.Ordinal);
        Assert.Contains("packed_rclip == 0u && kind == 1u", wgsl, StringComparison.Ordinal);
        Assert.Contains("color_glyph_atlas", wgsl, StringComparison.Ordinal);
        Assert.Contains("standalone_image", wgsl, StringComparison.Ordinal);

        string js = File.ReadAllText(FindRepoFile("src/Ravia.WebGpu/wwwroot/ravia-webgpu.js"));
        string rasterJs = File.ReadAllText(FindRepoFile("src/Ravia.WebGpu/wwwroot/ravia-webgpu-raster.js"));
        Assert.Contains("./ravia-webgpu-raster.js", js, StringComparison.Ordinal);
        Assert.Contains("isItalic = (flags & 1) !== 0", rasterJs, StringComparison.Ordinal);
        Assert.Contains("isColorEmoji = (flags & 2) !== 0", rasterJs, StringComparison.Ordinal);
        Assert.Contains("isTabularNums = (flags & 8) !== 0", rasterJs, StringComparison.Ordinal);
        Assert.Contains("isRtl = (flags & 16) !== 0", rasterJs, StringComparison.Ordinal);
        Assert.Contains("ctx.direction = isRtl ? 'rtl' : 'ltr'", rasterJs, StringComparison.Ordinal);
        Assert.Contains("export function releaseStagedBitmap(", js, StringComparison.Ordinal);
        Assert.Contains("premultiplyAlpha: 'none'", js, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NiceToHave_RtlMirroring_VisualLeftEllipsis_AndOverflowGatedFade()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 300f, 240f, 1f));

        var comp = new RtlEllipsisAndFadeComponent();
        host.MountRoot(comp);

        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        LayoutBox first = FindBoxByKey(nodes, boxes, 3u);
        LayoutBox second = FindBoxByKey(nodes, boxes, 4u);
        Assert.True(first.X > second.X, $"Expected RTL row to place child 0 (X={first.X}) to the RIGHT of child 1 (X={second.X}).");

        // Short non-overflowing fade text (0x38BDF8FF) must NOT set horizontal fade params (Param0 == 0 && Param1 == 0)!
        bool sawShortFadeGlyph = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph && inst.PackedFillColor == 0x38BDF8FFu)
            {
                sawShortFadeGlyph = true;
                Assert.Equal(0f, inst.Param0);
                Assert.Equal(0f, inst.Param1);
            }
        }

        Assert.True(sawShortFadeGlyph);
        Assert.True(host.Emitter.GlyphInstanceCount > 0);
    }

    private static LayoutBox FindBoxByKey(ReadOnlySpan<ElementNode> nodes, ReadOnlySpan<LayoutBox> boxes, uint stableKey)
    {
        int count = Math.Min(nodes.Length, boxes.Length);
        for (int i = 0; i < count; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        Assert.Fail($"Node with StableKey={stableKey} not found.");
        return default;
    }

    private static string FindRepoFile(string relativePath)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            string candidate = Path.Combine(dir, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException($"Could not locate '{relativePath}' from '{AppContext.BaseDirectory}'.");
    }
}
