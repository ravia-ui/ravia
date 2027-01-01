namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneBM15RenderCutoverAndCacheTests</c> cases, used by more than one suite.</summary>
internal static class LaneBM15RenderCutoverAndCacheTestsSupport
{
    internal readonly struct TodoRow(uint id)
    {
        public readonly uint Id = id;
    }

    internal sealed class StepperComponent : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;

        public int Value { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenRow(Style.Default);
            try
            {
                _ = b.Button("Decrease"u8, key: DownKey);
                _ = b.Button($"Increase ({Value})", key: UpKey);
            }
            finally { b.CloseRow(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == DownKey)
            {
                Value--;
                StateHasChanged();
            }
            else if (e.StableKey == UpKey)
            {
                Value++;
                StateHasChanged();
            }
        }
    }

    internal sealed class ToggleComponent : RaviaComponent
    {
        public bool IsOn { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            InteractionState state = b.GetInteraction();
            Style s = Style.Default with
            {
                Background = ColorToken.FromTheme(IsOn ? ThemeColorId.Accent : state.IsHovered ? ThemeColorId.SurfaceHover : ThemeColorId.Surface),
            };
            _ = b.OpenButton(in s, b.OwnerId.Value, 1u, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            try { _ = b.Text(Style.Default, IsOn ? "On"u8 : "Off"u8); }
            finally { b.CloseButton(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == 1u)
            {
                IsOn = !IsOn;
                StateHasChanged();
            }
        }
    }

    internal sealed class ForwardedCardComponent : RaviaComponent
    {
        public const uint CardButtonKey = 1u;
        public RenderFragment ChildContent { get; set; }
        public int CardClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try
            {
                ChildContent.Invoke(ref b);
                _ = b.Button("Card"u8, key: CardButtonKey);
            }
            finally { b.CloseCol(); }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind == UiEventKind.Click && e.StableKey == CardButtonKey)
            {
                CardClicks++;
                StateHasChanged();
            }
        }
    }

    internal sealed class OneArgWorkbenchScene : RaviaComponent
    {
        private const uint CanvasKey = 50u;
        private const uint ItemActionKey = 7u;
        private const uint ListScopeKey = 19u;

        private static readonly RenderFragmentDelegate s_cardContent = RenderCardContent;
        private static readonly RenderFragmentDelegate<TodoRow> s_rowThunk = RenderRow;
        private static readonly RenderFragmentDelegate s_faultingThunk = RenderFaulting;
        private static readonly RenderFragmentDelegate<Exception> s_fallbackThunk = RenderFallback;

        public TodoRow[] Rows { get; set; } = [new(101u), new(102u)];
        public bool TriggerFault { get; set; }
        public int ParentRowClicks { get; private set; }
        public uint LastClickedRowEffectiveKey { get; private set; }
        public int CanvasClicks { get; private set; }
        public ComponentId OwnerAfterErrorBoundary { get; private set; }
        public StepperComponent? FirstStepper { get; private set; }
        public StepperComponent? SecondStepper { get; private set; }
        public ComponentId FirstStepperId { get; private set; }
        public ComponentId SecondStepperId { get; private set; }
        public ForwardedCardComponent? Card { get; private set; }
        public ComponentId CardId { get; private set; }
        public ToggleComponent? Toggle { get; private set; }
        public ComponentId ToggleId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default);
            try
            {
                if (!b.TryGetChild(selfId, 1u, 1u, out StepperComponent? s1, out ComponentId s1Id))
                {
                    s1 = new StepperComponent();
                    s1Id = b.MountChild(selfId, 1u, 1u, s1);
                }

                if (!b.TryGetChild(selfId, 1u, 2u, out StepperComponent? s2, out ComponentId s2Id))
                {
                    s2 = new StepperComponent();
                    s2Id = b.MountChild(selfId, 1u, 2u, s2);
                }

                if (!b.TryGetChild(selfId, 2u, 1u, out ToggleComponent? toggle, out ComponentId toggleId))
                {
                    toggle = new ToggleComponent();
                    toggleId = b.MountChild(selfId, 2u, 1u, toggle);
                }

                if (!b.TryGetChild(selfId, 3u, 1u, out ForwardedCardComponent? card, out ComponentId cardId))
                {
                    card = new ForwardedCardComponent();
                    cardId = b.MountChild(selfId, 3u, 1u, card);
                }

                if (!b.TryGetChild(selfId, 4u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
                {
                    eb = new ErrorBoundary();
                    ebId = b.MountChild(selfId, 4u, 1u, eb);
                }

                FirstStepper = s1;
                SecondStepper = s2;
                FirstStepperId = s1Id;
                SecondStepperId = s2Id;
                Toggle = toggle;
                ToggleId = toggleId;
                Card = card;
                CardId = cardId;

                b.RenderChild(s1, s1Id, paramsChanged: false);
                b.RenderChild(s2, s2Id, paramsChanged: false);
                b.RenderChild(toggle, toggleId, paramsChanged: false);

                card.ChildContent = new RenderFragment(this, selfId, s_cardContent, scopeKey: ListScopeKey);
                b.RenderChild(card, cardId, paramsChanged: true, forceRender: true);

                eb.ChildContent = new RenderFragment(this, selfId, s_faultingThunk, scopeKey: 99u);
                eb.ErrorContent = new RenderFragment<Exception>(this, selfId, s_fallbackThunk, scopeKey: 100u);
                b.RenderChild(eb, ebId, paramsChanged: true, forceRender: true);
                OwnerAfterErrorBoundary = b.OwnerId;

                _ = b.GetInteraction(CanvasKey);
                Style canvasStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
                CanvasScope c = b.Canvas(in canvasStyle, InteractionMode.Click, key: CanvasKey);
                try
                {
                    if (c.IsOpen && c.RemainingBudget.CanFit(commands: 1u))
                    {
                        c.FillRect(0f, 0f, 120f, 40f, ColorToken.FromTheme(ThemeColorId.Accent));
                    }
                }
                finally { c.Dispose(); }
            }
            finally { b.CloseCol(); }
        }

        private static void RenderCardContent(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            var scene = (OneArgWorkbenchScene)owner;
            var rowFragment = new RenderFragment<TodoRow>(scene, ownerId, s_rowThunk, scopeKey);
            TodoRow[] rows = scene.Rows;
            for (int i = 0; i < rows.Length; i++)
            {
                rowFragment.Invoke(ref b, in rows[i], itemKey: rows[i].Id);
            }
        }

        private static void RenderRow(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in TodoRow row)
        {
            _ = owner;
            _ = ownerId;
            _ = scopeKey;
            _ = b.Button($"Row #{row.Id}", key: ItemActionKey);
        }

        private static void RenderFaulting(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = ownerId;
            _ = scopeKey;
            var scene = (OneArgWorkbenchScene)owner;
            if (scene.TriggerFault)
            {
                throw new InvalidOperationException("B8c injected fault");
            }

            _ = b.Text(Style.Default, "Healthy"u8);
        }

        private static void RenderFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in Exception ex)
        {
            _ = owner;
            _ = ownerId;
            _ = scopeKey;
            _ = ex;
            _ = b.Text(Style.Default, "Recovered"u8);
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == CanvasKey)
            {
                CanvasClicks++;
                StateHasChanged();
                return;
            }

            ParentRowClicks++;
            LastClickedRowEffectiveKey = e.StableKey;
            StateHasChanged();
        }
    }
}
