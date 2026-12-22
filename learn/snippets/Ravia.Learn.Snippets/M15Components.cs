using Ravia.Diagnostics;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked M15 Learn snippets using the 1-arg <see cref="RaviaComponent.Render(ref FrameBuilder)"/>
/// contract, covering <c>Counter</c>, dual <c>Stepper</c>, <c>Toggle</c>, disabled pattern, forwarded/repeated
/// <see cref="RenderFragment{TContext}"/>, draggable &amp; multi-target <see cref="CanvasScope"/> with
/// <see cref="CanvasBudget"/>, and <see cref="RaviaTestHost"/> / <see cref="RaviaRemoteDriver"/> inspection.
/// </summary>
public static class M15Components
{
    #region M15Counter
    public sealed class Counter : RaviaComponent
    {
        private int _count;

        public override void Render(scoped ref FrameBuilder b)
        {
            Style col = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
            };
            _ = b.OpenCol(in col);
            try
            {
                // Default key = 1u; routes Click to OnEvent via ElementNode.SimpleEventSlot.
                _ = b.Button($"Count: {_count}");
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                _count++;
                StateHasChanged();
            }
        }
    }
    #endregion

    #region M15Stepper
    public sealed class Stepper : RaviaComponent
    {
        public const uint Down = 1u;
        public const uint Up = 2u;

        private int _value;

        public int Value => _value;

        public override void Render(scoped ref FrameBuilder b)
        {
            Style row = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
            };
            Style label = Style.Default with
            {
                FontSize = 14f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenRow(in row);
            try
            {
                _ = b.Button("Decrease"u8, key: Down);
                _ = b.Text(in label, $"Value: {_value}");
                _ = b.Button($"Increase ({_value})", key: Up);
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

            if (e.StableKey == Down)
            {
                _value--;
                StateHasChanged();
            }
            else if (e.StableKey == Up)
            {
                _value++;
                StateHasChanged();
            }
        }
    }

    public sealed class DualStepperPage : RaviaComponent
    {
        private const uint StepperTypeId = 1u;

        public Stepper? First { get; private set; }
        public Stepper? Second { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
            };
            _ = b.OpenCol(in col);
            try
            {
                if (!b.TryGetChild(selfId, StepperTypeId, 1u, out Stepper? first, out ComponentId firstId))
                {
                    first = new Stepper();
                    firstId = b.MountChild(selfId, StepperTypeId, 1u, first);
                }

                if (!b.TryGetChild(selfId, StepperTypeId, 2u, out Stepper? second, out ComponentId secondId))
                {
                    second = new Stepper();
                    secondId = b.MountChild(selfId, StepperTypeId, 2u, second);
                }

                First = first;
                Second = second;
                b.RenderChild(first, firstId, paramsChanged: false, forceRender: true);
                b.RenderChild(second, secondId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }
    #endregion

    #region M15Toggle
    public sealed class Toggle : RaviaComponent
    {
        private const uint SwitchKey = 1u;
        private bool _isOn;

        public bool IsOn => _isOn;

        public override void Render(scoped ref FrameBuilder b)
        {
            InteractionState state = b.GetInteraction(SwitchKey);
            ThemeColorId bg = _isOn
                ? (state.IsHovered ? ThemeColorId.AccentHover : ThemeColorId.Accent)
                : (state.IsHovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface);

            Style switchStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                Padding = new Edges(8f, 14f, 8f, 14f),
                MinHeight = Dimension.Px(36f),
                BorderRadius = Corners.All(18f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(state.ShowFocusRing ? ThemeColorId.FocusRing : ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(bg),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenButton(
                in switchStyle,
                b.OwnerId.Value,
                SwitchKey,
                InteractionPresets.Click,
                ElementNode.SimpleEventSlot,
                applyDefaultFocusRing: true);
            try
            {
                _ = b.Text(in labelStyle, _isOn ? "Toggle: On"u8 : "Toggle: Off"u8);
            }
            finally
            {
                b.CloseButton();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == SwitchKey)
            {
                _isOn = !_isOn;
                StateHasChanged();
            }
        }
    }
    #endregion

    #region M15DisabledPattern
    public sealed class DisabledActionButton : RaviaComponent
    {
        private const uint ActionKey = 1u;

        public bool Disabled { get; set; }
        public int ClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            if (Disabled)
            {
                Style disabledStyle = FrameBuilder.ButtonDefaultStyle with
                {
                    MinHeight = Dimension.Px(36f),
                    Padding = new Edges(8f, 14f, 8f, 14f),
                    BorderRadius = Corners.All(8f),
                    BorderWidth = 1f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                };
                Style disabledLabel = Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = 600,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                };

                // Omit GetInteraction, interactive flags, and event slot when disabled.
                _ = b.OpenBox(in disabledStyle, b.OwnerId.Value, ActionKey, InteractionPresets.None, ElementNode.NoEventSlot);
                try
                {
                    _ = b.Text(in disabledLabel, "Unavailable"u8);
                }
                finally
                {
                    b.CloseBox();
                }

                return;
            }

            _ = b.Button($"Submit ({ClickCount})", key: ActionKey);
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (!Disabled && e.Kind == UiEventKind.Click && e.StableKey == ActionKey)
            {
                ClickCount++;
                StateHasChanged();
            }
        }
    }
    #endregion

    #region M15Fragments
    public readonly struct TodoItem(uint id, string title)
    {
        public readonly uint Id = id;
        public readonly string Title = title;
    }

    public sealed class CardPanel : RaviaComponent
    {
        public RenderFragment Header { get; set; }
        public RenderFragment ChildContent { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style card = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                BorderRadius = Corners.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenCol(in card);
            try
            {
                Header.Invoke(ref b);
                ChildContent.Invoke(ref b);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    public sealed class RepeatedItemList : RaviaComponent
    {
        public TodoItem[] Items { get; set; } = [];
        public RenderFragment<TodoItem> ItemTemplate { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style list = Style.Default with { Direction = FlexDirection.Column, GapRow = 6f };
            _ = b.OpenCol(in list);
            try
            {
                for (int i = 0; i < Items.Length; i++)
                {
                    ItemTemplate.Invoke(ref b, in Items[i], itemKey: Items[i].Id);
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    public sealed class FragmentOwnerPage : RaviaComponent
    {
        private const uint ListScopeKey = 10u;
        private const uint ItemActionLocalKey = 1u;

        private static readonly RenderFragmentDelegate s_headerThunk = RenderHeader;
        private static readonly RenderFragmentDelegate<TodoItem> s_rowThunk = RenderRow;
        private readonly TodoItem[] _items = [new(101u, "Alpha"), new(102u, "Beta")];
        private int _selectedCount;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out CardPanel? card, out ComponentId cardId))
            {
                card = new CardPanel();
                cardId = b.MountChild(selfId, 1u, 1u, card);
            }

            if (!b.TryGetChild(selfId, 2u, 1u, out RepeatedItemList? list, out ComponentId listId))
            {
                list = new RepeatedItemList();
                listId = b.MountChild(selfId, 2u, 1u, list);
            }

            card.Header = new RenderFragment(this, selfId, s_headerThunk, scopeKey: 5u);
            list.Items = _items;
            list.ItemTemplate = new RenderFragment<TodoItem>(this, selfId, s_rowThunk, scopeKey: ListScopeKey);

            Style col = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f };
            _ = b.OpenCol(in col);
            try
            {
                b.RenderChild(card, cardId, paramsChanged: false, forceRender: true);
                b.RenderChild(list, listId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }

        private static void RenderHeader(object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey)
        {
            _ = ownerId;
            _ = scopeKey;
            var page = (FragmentOwnerPage)owner;
            Style title = Style.Default with { FontSize = 14f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = fb.Text(in title, $"Selected: {page._selectedCount}");
        }

        private static void RenderRow(object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey, in TodoItem item)
        {
            _ = owner;
            _ = ownerId;
            _ = scopeKey;
            _ = fb.Button($"Select #{item.Id}", key: ItemActionLocalKey);
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click)
            {
                _selectedCount++;
                StateHasChanged();
            }
        }
    }
    #endregion

    #region M15DraggableAndMultiTargetCanvas
    public sealed class DualCanvasControl : RaviaComponent
    {
        public const uint SliderCanvasKey = 1u;
        public const uint PreviewCanvasKey = 2u;

        private float _fraction = 0.5f;
        private bool _dragging;
        private int _previewClicks;

        public override void Render(scoped ref FrameBuilder b)
        {
            Style col = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f };
            _ = b.OpenCol(in col);
            try
            {
                Style sliderStyle = Style.Default with { Width = Dimension.Px(280f), Height = Dimension.Px(48f), BorderRadius = Corners.All(8f) };
                var dragCanvas = b.Canvas(in sliderStyle, InteractionMode.Drag, key: SliderCanvasKey);
                try
                {
                    if (dragCanvas.IsOpen && dragCanvas.Width > 0f && dragCanvas.Height > 0f)
                    {
                        if (dragCanvas.RemainingBudget.CanFit(commands: 4u, utf8Bytes: 24u))
                        {
                            dragCanvas.FillRect(0f, 0f, dragCanvas.Width, dragCanvas.Height, ColorToken.FromTheme(ThemeColorId.Surface), radius: 8f);
                            float cx = 12f + ((dragCanvas.Width - 24f) * _fraction);
                            dragCanvas.DrawLine(12f, 24f, dragCanvas.Width - 12f, 24f, 3f, ColorToken.FromTheme(ThemeColorId.BorderStrong));
                            dragCanvas.DrawCircle(cx, 24f, 8f, ColorToken.FromTheme(ThemeColorId.Accent));
                        }
                        else if (dragCanvas.RemainingBudget.CanFit(commands: 1u))
                        {
                            dragCanvas.FillRect(0f, 0f, dragCanvas.Width, dragCanvas.Height, ColorToken.FromTheme(ThemeColorId.Surface));
                        }
                    }
                }
                finally
                {
                    dragCanvas.Dispose();
                }

                Style previewStyle = Style.Default with { Width = Dimension.Px(280f), Height = Dimension.Px(48f), BorderRadius = Corners.All(8f) };
                var clickCanvas = b.Canvas(in previewStyle, InteractionMode.Click, key: PreviewCanvasKey);
                try
                {
                    if (clickCanvas.IsOpen && clickCanvas.Width > 0f && clickCanvas.Height > 0f && clickCanvas.RemainingBudget.CanFit(commands: 2u, utf8Bytes: 24u))
                    {
                        clickCanvas.FillRect(0f, 0f, clickCanvas.Width, clickCanvas.Height, ColorToken.FromTheme(ThemeColorId.SurfaceElevated), radius: 8f);
                        clickCanvas.DrawText(10f, 16f, clickCanvas.Width - 20f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"Preview clicks: {_previewClicks}");
                    }
                }
                finally
                {
                    clickCanvas.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.StableKey == PreviewCanvasKey && e.Kind == UiEventKind.Click)
            {
                _previewClicks++;
                StateHasChanged();
                return;
            }

            if (e.StableKey != SliderCanvasKey)
            {
                return;
            }

            if (e.Kind == UiEventKind.PointerDown)
            {
                _dragging = true;
                UpdateFromPointerX(e.PointerX);
            }
            else if (e.Kind == UiEventKind.PointerMove && _dragging)
            {
                UpdateFromPointerX(e.PointerX);
            }
            else if (e.Kind is UiEventKind.PointerUp or UiEventKind.PointerCancel)
            {
                _dragging = false;
                StateHasChanged();
            }
        }

        private void UpdateFromPointerX(float viewportX)
        {
            if (TryGetSettledLayoutBox(out LayoutBox box, SliderCanvasKey) && box.Width > 24f)
            {
                _fraction = Math.Clamp((viewportX - (box.X + 12f)) / (box.Width - 24f), 0f, 1f);
                StateHasChanged();
            }
        }
    }
    #endregion

    #region M15TestingAndDiagnosticsInspection
    public static async Task DriveAndInspectDualSteppersAsync(RaviaRemoteDriver remoteDriver)
    {
        // 1. In-process headless testing with RaviaTestHost:
        using RaviaTestHost<DualStepperPage> host = RaviaTestHost.Create(new DualStepperPage());
        host.PumpAndSettle();

        IReadOnlyList<UiElementRef> upButtons = host.FindAllByStableKey(Stepper.Up);
        UiTarget secondUp = UiTarget.ByIdentity(upButtons[1].ComponentId, upButtons[1].StableKey);

        await host.TapAsync(secondUp);
        await host.WaitForSettledAsync();
        host.AssertNoDuplicateTargets();

        // 2. Remote diagnostics inspection — resolve identities from the remote host's own UI tree:
        IReadOnlyList<UiElementRef> remoteIncreaseLabels = await remoteDriver.FindAllByTextAsync(
            "Increase (",
            TextMatchMode.Contains);
        if (remoteIncreaseLabels.Count >= 2)
        {
            DiagnosticsElementInspection? labelInspection = await remoteDriver.InspectElementAsync(
                UiTarget.FromElement(remoteIncreaseLabels[1]));
            if (labelInspection is { OwnerComponentId: > 0u, OwnerStableKey: > 0u })
            {
                UiTarget remoteSecondUp = UiTarget.ByIdentity(
                    labelInspection.OwnerComponentId,
                    labelInspection.OwnerStableKey);
                DiagnosticsElementInspection? buttonInspection = await remoteDriver.InspectElementAsync(remoteSecondUp);
                _ = buttonInspection?.Element.EventSlotId;
                _ = buttonInspection?.OwnerComponentId;
                _ = buttonInspection?.OwnerStableKey;
                _ = buttonInspection?.OwnerEventSlotId;
            }
        }

        DiagnosticsDuplicateTargetInfo? duplicate = await remoteDriver.GetDuplicateTargetAsync();
        _ = duplicate;
    }
    #endregion

    #region M15OwnerIdAndRenderChild
    public sealed class ChildHostExample : RaviaComponent
    {
        private const uint ChildTypeId = 10u;

        public override void Render(scoped ref FrameBuilder b)
        {
            // Read the active generational ComponentId directly from FrameBuilder.OwnerId.
            ComponentId selfId = b.OwnerId;

            if (!b.TryGetChild(selfId, ChildTypeId, stableKey: 1u, out Counter? child, out ComponentId childId))
            {
                child = new Counter();
                childId = b.MountChild(selfId, ChildTypeId, stableKey: 1u, child);
            }

            // ALWAYS render children through b.RenderChild(...) so ComponentHost switches
            // FrameBuilder.OwnerId to childId and restores selfId in finally.
            // NEVER call child.Render(ref b) directly: that leaves OwnerId pointing at selfId
            // and routes the child's events back to the parent instead of the child.
            b.RenderChild(child, childId, paramsChanged: false);
        }
    }
    #endregion
}
