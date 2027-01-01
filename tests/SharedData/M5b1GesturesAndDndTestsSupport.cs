namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5b1GesturesAndDndTests</c> cases, used by more than one suite.</summary>
internal static class M5b1GesturesAndDndTestsSupport
{
    internal sealed class GestureAndNestedScrollPage : RaviaComponent
    {
        public int PinchStartCount;
        public int PinchUpdateCount;
        public int PinchEndCount;
        public float LastPinchScale = 1f;
        public float CumulativePinchRotation;
        public float TotalPinchFocalDx;
        public float TotalPinchFocalDy;
        public int PanStartCount;
        public int PanUpdateCount;
        public int PanEndCount;
        public float TotalPanDx;
        public float TotalPanDy;
        public int DoubleTapCount;
        public int LongPressCount;
        public bool EagerPan = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style outerScroll = Style.Default with
            {
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in outerScroll, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 10u);

            // Eager-pan + pinch + double-tap + long-press box inside outer ScrollView.
            Style gestureBox = Style.Default with
            {
                Width = Dimension.Px(380f),
                Height = Dimension.Px(140f),
                Background = ColorToken.FromHexRgba(0x1E293BFFu),
            };
            uint gNode = b.OpenBox(in gestureBox, selfId.Value, 20u, InteractionFlags.Clickable, eventSlotId: 1);
            GestureCapabilities caps = GestureCapabilities.Pinch | GestureCapabilities.Pan | GestureCapabilities.DoubleTap | GestureCapabilities.LongPress;
            if (EagerPan)
            {
                caps |= GestureCapabilities.PanEager;
            }

            b.RegisterGestureTarget(selfId.Value, 20u, gNode, eventSlotId: 1, caps);
            b.CloseBox();

            // Inner vertical ScrollView nested inside outer vertical ScrollView.
            Style innerScroll = Style.Default with
            {
                Width = Dimension.Px(380f),
                Height = Dimension.Px(120f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenScrollView(in innerScroll, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 30u);
            Style innerContent = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(200f) };
            _ = b.Box(in innerContent, selfId.Value, 31u);
            b.CloseScrollView();

            // Extra outer height so outer ScrollView has 400+ pt of scroll travel.
            Style tail = Style.Default with { Width = Dimension.Px(380f), Height = Dimension.Px(500f) };
            _ = b.Box(in tail, selfId.Value, 40u);

            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId != 1)
            {
                return;
            }

            switch (e.Kind)
            {
                case UiEventKind.PinchStart:
                    PinchStartCount++;
                    LastPinchScale = 1f;
                    CumulativePinchRotation = 0f;
                    TotalPinchFocalDx = 0f;
                    TotalPinchFocalDy = 0f;
                    break;
                case UiEventKind.PinchUpdate:
                    PinchUpdateCount++;
                    LastPinchScale *= e.Scale;
                    CumulativePinchRotation += e.RotationRadians;
                    TotalPinchFocalDx += e.DeltaX;
                    TotalPinchFocalDy += e.DeltaY;
                    break;
                case UiEventKind.PinchEnd:
                    PinchEndCount++;
                    LastPinchScale *= e.Scale;
                    CumulativePinchRotation += e.RotationRadians;
                    break;
                case UiEventKind.PanStart:
                    PanStartCount++;
                    break;
                case UiEventKind.PanUpdate:
                    PanUpdateCount++;
                    TotalPanDx += e.DeltaX;
                    TotalPanDy += e.DeltaY;
                    break;
                case UiEventKind.PanEnd:
                    PanEndCount++;
                    break;
                case UiEventKind.DoubleTap:
                    DoubleTapCount++;
                    break;
                case UiEventKind.LongPress:
                    LongPressCount++;
                    break;
            }
        }
    }
}
