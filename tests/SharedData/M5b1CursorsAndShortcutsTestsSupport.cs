namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5b1CursorsAndShortcutsTests</c> cases, used by more than one suite.</summary>
internal static class M5b1CursorsAndShortcutsTestsSupport
{
    internal sealed class CursorAndShortcutPage : RaviaComponent, IModifierObserver
    {
        public readonly ShortcutMap OuterShortcuts = new();
        public readonly ShortcutMap InnerShortcuts = new();
        public readonly ShortcutMap ModalShortcuts = new();

        public bool ShowInnerScope = true;
        public bool ShowModalTrap { get; set; }
        public int OuterUndoCount;
        public int InnerUndoCount;
        public int ModalSaveCount;
        public int TextInputAllowedCount;
        public int RepeatShortcutCount;
        public int KeyUpCount;
        public KeyCode LastKeyUp;
        public KeyModifiers LastObservedModifiers;
        public int ModifierNotifyCount;

        protected override void OnInitialized()
        {
            RegisterModifierObserver(this);
            OuterShortcuts
                .Bind(ShortcutChord.Primary(KeyCode.Z), () => OuterUndoCount++)
                .Bind(ShortcutChord.Primary(KeyCode.S, allowInTextInput: true), () => TextInputAllowedCount++)
                .Bind(new ShortcutChord(KeyCode.R, KeyModifiers.None, includeRepeats: true), () => RepeatShortcutCount++);
            InnerShortcuts.Bind(ShortcutChord.Primary(KeyCode.Z), () => InnerUndoCount++);
            ModalShortcuts.Bind(ShortcutChord.Primary(KeyCode.K), () => ModalSaveCount++);
        }

        public void OnHeldModifiersChanged(KeyModifiers heldModifiers)
        {
            LastObservedModifiers = heldModifiers;
            ModifierNotifyCount++;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Column, Padding = new Edges(10f, 10f, 10f, 10f), GapRow = 8f };
            _ = b.BeginShortcutScope(in rootStyle, OuterShortcuts, active: true, selfId.Value, 1u);

            // Outer grab cursor box with inner crosshair child overriding it.
            Style outerBox = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) };
            uint outerNode = b.OpenBox(in outerBox, selfId.Value, 10u);
            _ = b.TryAttachCursorStyle(outerNode, CursorStyle.Grab);
            Style innerBox = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            uint innerNode = b.OpenBox(in innerBox, selfId.Value, 11u);
            _ = b.TryAttachCursorStyle(innerNode, CursorStyle.Crosshair);
            b.CloseBox();
            b.CloseBox();

            // Focusable KeyInput box for OnKeyUp verification.
            Style keyBox = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) };
            _ = b.OpenBox(in keyBox, selfId.Value, 20u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, eventSlotId: 1);
            b.CloseBox();

            // TextInput for deferral check.
            Style inputStyle = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(32f) };
            _ = b.TextInput(in inputStyle, placeholderUtf8: "type"u8, componentId: selfId.Value, stableKey: 30u, eventSlotId: 2);

            // Inner nested ShortcutScope (LIFO precedence).
            Style scopeStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) };
            _ = b.BeginShortcutScope(in scopeStyle, InnerShortcuts, active: ShowInnerScope, selfId.Value, 40u);
            b.EndShortcutScope();

            if (ShowModalTrap)
            {
                Style modalStyle = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, 20f, 20f, 20f),
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(160f),
                    Flags = StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap | StyleFlags.OverlayOccludesPointer,
                };
                _ = b.OpenBox(in modalStyle, selfId.Value, 50u);
                Style modalScope = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) };
                _ = b.BeginShortcutScope(in modalScope, ModalShortcuts, active: true, selfId.Value, 51u);
                b.EndShortcutScope();
                b.CloseBox();
            }

            b.EndShortcutScope();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.KeyUp)
            {
                KeyUpCount++;
                LastKeyUp = (KeyCode)e.KeyCode;
            }
        }
    }
}
