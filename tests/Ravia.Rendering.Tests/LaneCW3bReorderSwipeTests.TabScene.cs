using Ravia.Controls;

namespace Ravia.Rendering.Tests;

public sealed partial class LaneCW3bReorderSwipeTests
{
    internal sealed class TabSwipeScene : RaviaComponent
    {
        private static readonly SwipeAction[] s_more = [new("more", "More")];
        private static readonly RenderFragmentDelegate<int> s_page = RenderPage;
        private static readonly RenderFragmentDelegate s_rowContent = static (o, ref b, id, _) => Label(ref b, "Swipe me"u8);
        private static readonly RenderFragmentDelegate s_disabledContent = static (o, ref b, id, _) => Label(ref b, "Disabled row"u8);
        private static readonly RenderFragmentDelegate s_dismissContent = static (o, ref b, id, _) => Label(ref b, "Dismiss me"u8);
        private static readonly RenderFragmentDelegate s_dismissBackground = static (o, ref b, id, _) =>
        {
            Style bg = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromHexRgba(0xB91C1CFFu),
            };
            _ = b.Box(in bg);
        };

        private static readonly RaviaCallbackDelegate<int> s_onIndex = static (o, i) =>
        {
            var s = (TabSwipeScene)o;
            s.SelectedIndex = i;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<SwipeEdge> s_onDismissed = static (o, _) => ((TabSwipeScene)o).Dismissed++;

        private readonly Func<SwipeEdge, bool> _confirm;

        public TabSwipeScene()
        {
            _confirm = _ => AllowDismiss;
        }

        public int SelectedIndex { get; set; }

        public bool AllowDismiss { get; set; }

        public int Dismissed { get; private set; }

        public SwipeableRow? Row { get; private set; }

        public SwipeableRow? DisabledRow { get; private set; }

        public Dismissible? DismissibleRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out TabView? tabs, out ComponentId id))
            {
                tabs = new TabView();
                id = b.MountChild(selfId, 1u, 0u, tabs);
            }

            tabs.PageCount = 2;
            tabs.SelectedIndex = SelectedIndex;
            tabs.SelectedIndexChanged = new RaviaCallback<int>(this, s_onIndex);
            tabs.PageTemplate = new RenderFragment<int>(this, selfId, s_page);
            b.RenderChild(tabs, id, paramsChanged: true, forceRender: true);
            b.CloseBox();
        }

        private static void Label(scoped ref FrameBuilder b, ReadOnlySpan<byte> text)
        {
            Style box = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(56f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in box);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, text);
            b.CloseBox();
        }

        private static void RenderPage(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in int page)
        {
            var s = (TabSwipeScene)o;
            Style col = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 12f,
            };
            _ = b.OpenBox(in col);
            if (page != 0)
            {
                Label(ref b, "Page two"u8);
                b.CloseBox();
                return;
            }

            if (!b.TryGetChild(id, 10u, 0u, out SwipeableRow? row, out ComponentId rowId))
            {
                row = new SwipeableRow();
                rowId = b.MountChild(id, 10u, 0u, row);
            }

            s.Row = row;
            row.ChildContent = new RenderFragment(s, id, s_rowContent);
            row.TrailingActions = s_more;
            b.RenderChild(row, rowId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(id, 11u, 0u, out SwipeableRow? disabled, out ComponentId disabledId))
            {
                disabled = new SwipeableRow();
                disabledId = b.MountChild(id, 11u, 0u, disabled);
            }

            s.DisabledRow = disabled;
            disabled.ChildContent = new RenderFragment(s, id, s_disabledContent);
            disabled.TrailingActions = s_more;
            disabled.Disabled = true;
            b.RenderChild(disabled, disabledId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(id, 12u, 0u, out Dismissible? dismissible, out ComponentId dismissId))
            {
                dismissible = new Dismissible();
                dismissId = b.MountChild(id, 12u, 0u, dismissible);
            }

            s.DismissibleRef = dismissible;
            dismissible.ChildContent = new RenderFragment(s, id, s_dismissContent);
            dismissible.Background = new RenderFragment(s, id, s_dismissBackground);
            dismissible.ConfirmDismiss = s._confirm;
            dismissible.OnDismissed = new RaviaCallback<SwipeEdge>(s, s_onDismissed);
            b.RenderChild(dismissible, dismissId, paramsChanged: true, forceRender: true);
            b.CloseBox();
        }
    }
}
