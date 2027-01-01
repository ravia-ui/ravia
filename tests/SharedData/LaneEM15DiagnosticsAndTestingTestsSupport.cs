namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM15DiagnosticsAndTestingTests</c> cases, used by more than one suite.</summary>
internal static class LaneEM15DiagnosticsAndTestingTestsSupport
{
    internal sealed class LocalStepper : RaviaComponent
    {
        public const uint DownKey = 1u;
        public const uint UpKey = 2u;

        public int Value { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style row = Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                GapColumn = 8f,
            };
            _ = b.OpenRow(in row, selfId.Value, 10u);
            try
            {
                _ = b.Button("Down"u8, key: DownKey);
                _ = b.Button("Up"u8, key: UpKey);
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

    internal sealed class DualStepperHostPage : RaviaComponent
    {
        private const uint StepperTypeId = 1u;

        public uint SecondInstanceKey { get; set; } = 2u;
        public bool MountLeadingFiller { get; set; }
        public LocalStepper? First { get; private set; }
        public LocalStepper? Second { get; private set; }
        public ComponentId FirstId { get; private set; }
        public ComponentId SecondId { get; private set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in col, selfId.Value, 100u);
            try
            {
                if (MountLeadingFiller)
                {
                    if (!b.TryGetChild(selfId, 99u, 1u, out PassiveUnkeyedChild? filler, out ComponentId fillerId))
                    {
                        filler = new PassiveUnkeyedChild();
                        fillerId = b.MountChild(selfId, 99u, 1u, filler);
                    }

                    b.RenderChild(filler, fillerId, paramsChanged: false, forceRender: true);
                }

                if (!b.TryGetChild(selfId, StepperTypeId, 1u, out LocalStepper? first, out ComponentId firstId))
                {
                    first = new LocalStepper();
                    firstId = b.MountChild(selfId, StepperTypeId, 1u, first);
                }

                if (!b.TryGetChild(selfId, StepperTypeId, SecondInstanceKey, out LocalStepper? second, out ComponentId secondId))
                {
                    second = new LocalStepper();
                    secondId = b.MountChild(selfId, StepperTypeId, SecondInstanceKey, second);
                }

                First = first;
                Second = second;
                FirstId = firstId;
                SecondId = secondId;
                b.RenderChild(first, firstId, paramsChanged: false, forceRender: true);
                b.RenderChild(second, secondId, paramsChanged: false, forceRender: true);
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    internal sealed class PassiveUnkeyedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.OpenBox(Style.Default, selfId.Value, 0u);
            _ = b.Text(in labelStyle, "Cross-Boundary Child Text"u8);
            b.CloseBox();
        }
    }
}
