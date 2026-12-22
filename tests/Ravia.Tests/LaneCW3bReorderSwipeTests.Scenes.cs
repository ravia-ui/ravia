using Ravia.Controls;

namespace Ravia.Tests;

public sealed partial class LaneCW3bReorderSwipeTests
{
    internal sealed record ReorderItem(string Id, int Height);

    internal sealed class ReorderScene : RaviaComponent
    {
        public const float LabelInsetPt = 8f;

        private static readonly Func<ReorderItem, string> s_key = static item => item.Id;
        private static readonly Func<ReorderItem, int, bool> s_lockFirst = static (_, index) => index != 0;
        private static readonly RenderFragmentDelegate<ReorderableItemContext<ReorderItem>> s_template = RenderItem;
        private static readonly RaviaCallbackDelegate<ReorderEvent> s_onReorder = static (o, e) =>
        {
            var s = (ReorderScene)o;
            e.ApplyTo(s.Items);
            s.ReorderCount++;
            s.LastReorder = e;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<int> s_onStart = static (o, _) => ((ReorderScene)o).StartCount++;
        private static readonly RaviaCallbackDelegate<int> s_onCancel = static (o, _) => ((ReorderScene)o).CancelCount++;

        public ReorderScene(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Items.Add(new ReorderItem(i.ToString(System.Globalization.CultureInfo.InvariantCulture), 44 + ((i * 7) % 5 * 10)));
            }
        }

        public List<ReorderItem> Items { get; } = [];

        public int ReorderCount { get; private set; }

        public int StartCount { get; private set; }

        public int CancelCount { get; private set; }

        public ReorderEvent LastReorder { get; private set; }

        public bool LockFirst { get; set; }

        public ReorderTrigger Trigger { get; set; }

        public ReorderableList<ReorderItem>? ListRef { get; private set; }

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
            if (!b.TryGetChild(selfId, 1u, 0u, out ReorderableList<ReorderItem>? list, out ComponentId id))
            {
                list = new ReorderableList<ReorderItem>();
                id = b.MountChild(selfId, 1u, 0u, list);
            }

            ListRef = list;
            list.Items = Items;
            list.KeySelector = s_key;
            list.ItemTemplate = new RenderFragment<ReorderableItemContext<ReorderItem>>(this, selfId, s_template);
            list.OnReorder = new RaviaCallback<ReorderEvent>(this, s_onReorder);
            list.OnReorderStart = new RaviaCallback<int>(this, s_onStart);
            list.OnReorderCancel = new RaviaCallback<int>(this, s_onCancel);
            list.CanDrag = LockFirst ? s_lockFirst : null;
            list.Trigger = Trigger;
            list.TestId = "reorder-list";
            list.AriaLabel = "Reorderable items";
            b.RenderChild(list, id, paramsChanged: true, forceRender: true);
            b.CloseBox();
        }

        private static void RenderItem(object o, scoped ref FrameBuilder b, ComponentId id, uint scopeKey, in ReorderableItemContext<ReorderItem> ctx)
        {
            Style row = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(ctx.Item.Height),
                Direction = FlexDirection.Column,
                Padding = new Edges(LabelInsetPt, 12f, 0f, 12f),
                BorderWidth = 0f,
            };
            _ = b.OpenBox(in row);
            Style text = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in text, $"Item {ctx.Item.Id}");
            b.CloseBox();
        }
    }

    internal sealed class SwipeRowBinding(SwipeScene scene, int index)
    {
        public SwipeScene Scene { get; } = scene;

        public int Index { get; } = index;
    }

    internal sealed class SwipeScene : RaviaComponent
    {
        private const int RowCount = 5;

        private static readonly SwipeAction[] s_pin = [new("pin", "Pin", RaviaIcon.None, SwipeActionTone.Neutral)];
        private static readonly SwipeAction[] s_archiveDelete =
        [
            new("archive", "Archive", RaviaIcon.None, SwipeActionTone.Primary),
            new("delete", "Delete", RaviaIcon.None, SwipeActionTone.Destructive),
        ];

        private static readonly SwipeAction[] s_more = [new("more", "More")];
        private static readonly SwipeAction[] s_flag = [new("flag", "Flag")];

        private static readonly RenderFragmentDelegate s_content = static (o, ref b, id, _) =>
        {
            var binding = (SwipeRowBinding)o;
            Style box = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(56f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in box);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, $"Row {binding.Index}");
            b.CloseBox();
        };

        private static readonly RaviaCallbackDelegate<SwipeRevealState> s_revealed = static (o, v) =>
        {
            var binding = (SwipeRowBinding)o;
            binding.Scene.Revealed[binding.Index] = v;
        };

        private static readonly RaviaCallbackDelegate<SwipeActionEvent> s_action = static (o, e) => ((SwipeScene)o).LastAction = e;

        private static readonly RaviaCallbackDelegate<SwipeEdge> s_dismissed = static (o, edge) =>
        {
            var s = (SwipeScene)o;
            s.DismissCount++;
            s.LastDismissEdge = edge;
        };

        private readonly SwipeRowBinding[] _bindings = new SwipeRowBinding[RowCount];

        public SwipeScene()
        {
            for (int i = 0; i < RowCount; i++)
            {
                _bindings[i] = new SwipeRowBinding(this, i);
            }
        }

        public SwipeableRow?[] Rows { get; } = new SwipeableRow?[RowCount];

        public SwipeRevealState[] Revealed { get; } = new SwipeRevealState[RowCount];

        public SwipeActionEvent LastAction { get; private set; }

        public int DismissCount { get; private set; }

        public SwipeEdge LastDismissEdge { get; private set; }

        public TextDirection Direction { get; set; } = TextDirection.Ltr;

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
                for (int i = 0; i < RowCount; i++)
                {
                    if (!b.TryGetChild(selfId, 1u, (uint)i + 1u, out SwipeableRow? row, out ComponentId id))
                    {
                        row = new SwipeableRow();
                        id = b.MountChild(selfId, 1u, (uint)i + 1u, row);
                    }

                    Rows[i] = row;
                    row.ChildContent = new RenderFragment(_bindings[i], selfId, s_content);
                    row.RevealedChanged = new RaviaCallback<SwipeRevealState>(_bindings[i], s_revealed);
                    row.Revealed = Revealed[i];
                    row.OnAction = new RaviaCallback<SwipeActionEvent>(this, s_action);
                    row.OnDismissed = new RaviaCallback<SwipeEdge>(this, s_dismissed);
                    row.AriaLabel = "Swipe row";
                    switch (i)
                    {
                        case 0:
                            row.LeadingActions = s_pin;
                            row.TrailingActions = s_archiveDelete;
                            row.FullSwipeEdges = SwipeDismissEdges.Trailing;
                            break;
                        case 1:
                            row.TrailingActions = s_more;
                            row.OpenThreshold = 0.4f;

                            // Real-time pan velocity includes per-move pump cost; a lower fling bar keeps the gesture fling deterministic.
                            row.FlingVelocity = 300f;
                            break;
                        case 2:
                            row.TrailingActions = s_flag;
                            break;
                        case 3:
                            row.TrailingActions = s_flag;
                            row.FullSwipeEdges = SwipeDismissEdges.Both;
                            row.CollapseOnDismiss = false;
                            break;
                        default:
                            row.TrailingActions = s_archiveDelete;
                            break;
                    }

                    b.RenderChild(row, id, paramsChanged: true, forceRender: true);
                }

                b.CloseBox();
            }
        }
    }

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
