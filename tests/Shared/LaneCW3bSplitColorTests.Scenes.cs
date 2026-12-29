using Ravia.Controls;

namespace Ravia.Tests;

public sealed partial class LaneCW3bSplitColorTests
{
    internal sealed class SplitScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_master = static (o, ref b, id, _) => ((SplitScene)o).RenderPane(ref b, "Master pane"u8, 6);
        private static readonly RenderFragmentDelegate s_detail = static (o, ref b, id, _) => ((SplitScene)o).RenderPane(ref b, "Detail pane"u8, 3);
        private static readonly RaviaCallbackDelegate<float> s_onWidth = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.MasterWidth = v;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<float> s_onResizeEnd = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.ResizeEnds++;
            s.LastResizeEnd = v;
        };

        private static readonly RaviaCallbackDelegate<bool> s_onCollapsed = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.Collapsed = v;
            s.StateHasChanged();
        };

        public bool Resizable { get; set; }
        public bool Collapsible { get; set; }
        public SplitOrientation Orientation { get; set; }
        public float MasterWidth { get; set; } = 320f;
        public float MinMasterWidth { get; set; } = 200f;
        public float MaxMasterWidth { get; set; } = float.PositiveInfinity;
        public float MinDetailWidth { get; set; } = 280f;
        public bool Collapsed { get; set; }
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int ResizeEnds { get; private set; }
        public float LastResizeEnd { get; private set; }
        public SplitView? SplitRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style root = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Direction = FlexDirection.Column,
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                };
                _ = b.OpenBox(in root);
                if (!b.TryGetChild(selfId, 1u, 0u, out SplitView? split, out ComponentId splitId))
                {
                    split = new SplitView();
                    splitId = b.MountChild(selfId, 1u, 0u, split);
                }

                SplitRef = split;
                split.HasDetail = true;
                split.MasterWidth = MasterWidth;
                split.Master = new RenderFragment(this, selfId, s_master);
                split.Detail = new RenderFragment(this, selfId, s_detail);
                if (Resizable)
                {
                    split.Resizable = true;
                    split.Collapsible = Collapsible;
                    split.Orientation = Orientation;
                    split.MinMasterWidth = MinMasterWidth;
                    split.MaxMasterWidth = MaxMasterWidth;
                    split.MinDetailWidth = MinDetailWidth;
                    split.IsMasterCollapsed = Collapsed;
                    split.MasterWidthChanged = new RaviaCallback<float>(this, s_onWidth);
                    split.OnResizeEnd = new RaviaCallback<float>(this, s_onResizeEnd);
                    split.IsMasterCollapsedChanged = new RaviaCallback<bool>(this, s_onCollapsed);
                }

                b.RenderChild(split, splitId, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }

        private void RenderPane(scoped ref FrameBuilder b, ReadOnlySpan<byte> title, int rows)
        {
            Style col = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in col);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, title);
            for (int i = 0; i < rows; i++)
            {
                Style row = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(28f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                _ = b.Box(in row);
            }

            b.CloseBox();
        }
    }

    internal sealed class ColorScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<RgbaColor> s_changed = static (o, v) =>
        {
            var s = (ColorScene)o;
            s.Value = v;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<RgbaColor> s_committed = static (o, _) => ((ColorScene)o).Commits++;

        public RgbaColor Value { get; set; }
        public bool ShowRgb { get; set; }
        public bool ShowAlpha { get; set; } = true;
        public bool ShowHex { get; set; } = true;
        public bool Disabled { get; set; }
        public ColorPickerVariant Variant { get; set; }
        public IReadOnlyList<RgbaColor>? Swatches { get; set; }
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int Commits { get; private set; }
        public ColorPicker? PickerRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style root = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Direction = FlexDirection.Column,
                    Padding = Edges.All(16f),
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                };
                _ = b.OpenBox(in root);
                if (!b.TryGetChild(selfId, 1u, 0u, out ColorPicker? picker, out ComponentId id))
                {
                    picker = new ColorPicker();
                    id = b.MountChild(selfId, 1u, 0u, picker);
                }

                PickerRef = picker;
                picker.Value = Value;
                picker.ValueChanged = new RaviaCallback<RgbaColor>(this, s_changed);
                picker.OnValueCommitted = new RaviaCallback<RgbaColor>(this, s_committed);
                picker.ShowRgbInputs = ShowRgb;
                picker.ShowAlpha = ShowAlpha;
                picker.ShowHexInput = ShowHex;
                picker.Swatches = Swatches;
                picker.Variant = Variant;
                picker.Disabled = Disabled;
                b.RenderChild(picker, id, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }
    }
}
