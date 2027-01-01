using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEW1AssetsAndGoldenFontTests</c> cases, used by more than one suite.</summary>
internal static class LaneEW1AssetsAndGoldenFontTestsSupport
{
    internal static void ClickAt(RaviaTestHost host, UiRect bounds)
    {
        float cx = bounds.X + MathF.Min(12f, bounds.Width * 0.5f);
        float cy = bounds.Y + MathF.Min(12f, bounds.Height * 0.5f);
        var down = new PointerInputEvent(PointerEventKind.Down, cx, cy, modality: InputModality.Pointer);
        var up = new PointerInputEvent(PointerEventKind.Up, cx, cy, modality: InputModality.Pointer);
        _ = host.Controller.HandlePointerEvent(in down);
        _ = host.Controller.HandlePointerEvent(in up);
        _ = host.Pump();
    }

    internal static UiTreeNode FindByTestId(UiTreeSnapshot tree, string testId)
    {
        for (int i = 0; i < tree.Roots.Count; i++)
        {
            UiTreeNode? hit = FindByTestIdRecursive(tree.Roots[i], testId);
            if (hit is not null)
            {
                return hit;
            }
        }

        throw new InvalidOperationException($"TestId '{testId}' not found in UiTreeSnapshot.");
    }

    internal static UiTreeNode? FindByTestIdRecursive(UiTreeNode node, string testId)
    {
        if (string.Equals(node.TestId, testId, StringComparison.Ordinal))
        {
            return node;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTreeNode? childHit = FindByTestIdRecursive(node.Children[i], testId);
            if (childHit is not null)
            {
                return childHit;
            }
        }

        return null;
    }

    internal sealed class TypographyProbeComponent(ushort explicitCustomId) : RaviaComponent
    {
        private readonly ushort _explicitCustomId = explicitCustomId;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 8f,
                AlignItems = AlignItems.FlexStart,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style textBase = Style.Default with
            {
                FontSize = 16f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style textBold = textBase with { FontWeight = 700 };

            _ = b.OpenCol(in root, selfId.Value, 1u);

            uint nNarrow = b.Text(in textBase, "iiii"u8, selfId.Value, 2u);
            b.SetTestId(nNarrow, selfId.Value, 2u, "probe-narrow");

            uint nWide = b.Text(in textBase, "WWWW"u8, selfId.Value, 3u);
            b.SetTestId(nWide, selfId.Value, 3u, "probe-wide");

            uint nReg = b.Text(in textBase, "Ravia Golden 0123456789"u8, selfId.Value, 4u);
            b.SetTestId(nReg, selfId.Value, 4u, "probe-reg");

            uint nBold = b.Text(in textBold, "Ravia Golden 0123456789"u8, selfId.Value, 5u);
            b.SetTestId(nBold, selfId.Value, 5u, "probe-bold");

            NodeExt customExt = new() { FontFamilyId = _explicitCustomId };
            uint nCustom = b.Text(in textBase, in customExt, "Explicit Custom Font"u8, selfId.Value, 6u);
            b.SetTestId(nCustom, selfId.Value, 6u, "probe-custom");

            NodeExt sysExt = new() { FontFamilyId = RaviaFontRegistry.DefaultSansFamilyId };
            uint nSys = b.Text(in textBase, in sysExt, "Explicit System Font"u8, selfId.Value, 7u);
            b.SetTestId(nSys, selfId.Value, 7u, "probe-system");

            b.BeginRichText(in textBase, default, selfId.Value, 8u);
            _ = b.AddRichTextSpan("Rich "u8);
            RichTextSpan boldSpan = RichTextSpan.Inherit with { FontWeight = 700 };
            _ = b.AddRichTextSpan("Bold · …"u8, in boldSpan);
            uint nRich = b.EndRichText();
            b.SetTestId(nRich, selfId.Value, 8u, "probe-rich");

            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(44f),
                Padding = Edges.Symmetric(10f, 12f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint nPwd = b.TextInput(in inputStyle, "secret123", hasControlledValue: true, "Password"u8, isPassword: true, componentId: selfId.Value, stableKey: 9u);
            b.SetTestId(nPwd, selfId.Value, 9u, "probe-password");

            Style areaStyle = inputStyle with { Height = Dimension.Px(96f) };
            uint nArea = b.TextAreaUtf8(in areaStyle, "\nAlpha\n\nBeta\n"u8, applySyncUtf8: true, rows: 4, componentId: selfId.Value, stableKey: 10u);
            b.SetTestId(nArea, selfId.Value, 10u, "probe-textarea");

            b.CloseCol();
        }
    }

    internal sealed class MemoizedLeafChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public uint LastTextNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            LastTextNodeIndex = b.Text(in s, "Memoized golden child"u8, selfId.Value, 1u);
        }
    }

    internal sealed class ZeroGcGoldenSceneComponent : RaviaComponent
    {
        private readonly MemoizedLeafChildComponent _memoChild = new();
        private int _tick;

        public void BumpTick()
        {
            _tick++;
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
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style textStyle = Style.Default with
            {
                FontSize = 15f,
                FontWeight = 400,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style boldStyle = textStyle with { FontWeight = 700 };
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(44f),
                Padding = Edges.Symmetric(10f, 12f),
                FontSize = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            Style areaStyle = inputStyle with { Height = Dimension.Px(84f) };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            _ = b.Text(in boldStyle, $"Frame #{_tick} · RaviaGoldenSans", selfId.Value, 2u);
            _ = b.Text(in textStyle, "Zero-GC steady-state layout & glyph shaping"u8, selfId.Value, 3u);
            if (!b.TryGetChild(selfId, callSiteId: 4u, stableKey: 4u, out MemoizedLeafChildComponent? memo, out ComponentId memoId))
            {
                memo = _memoChild;
                memoId = b.MountChild(selfId, callSiteId: 4u, stableKey: 4u, memo);
            }

            b.RenderChild(memo, memoId, paramsChanged: false);
            uint nInput = b.TextInput(in inputStyle, value: "GoldenCaretTest", hasControlledValue: _tick == 0, placeholderUtf8: "Search..."u8, componentId: selfId.Value, stableKey: 5u);
            b.SetTestId(nInput, selfId.Value, 5u, "zerogc-input");
            uint nArea = b.TextAreaUtf8(in areaStyle, "Line 1\n\nLine 3\n"u8, applySyncUtf8: _tick == 0, rows: 3, componentId: selfId.Value, stableKey: 6u);
            b.SetTestId(nArea, selfId.Value, 6u, "zerogc-textarea");
            b.CloseCol();
        }
    }
}
