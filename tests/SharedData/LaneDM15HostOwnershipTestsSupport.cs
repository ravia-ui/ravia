using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDM15HostOwnershipTests</c> cases, used by more than one suite.</summary>
internal static unsafe class LaneDM15HostOwnershipTestsSupport
{
    internal sealed class IsolatedWindowComponent : RaviaComponent
    {
        public const uint Key1 = 1u;
        public const uint Key2 = 2u;
        public const uint CanvasKey = 3u;
        private const uint FragScope = 31u;
        public static readonly uint FragKey2Resolved = RaviaKeys.Combine(FragScope, Key2);

        private static readonly RenderFragmentDelegate s_fragmentThunk = static (object ownerObj, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            var comp = (IsolatedWindowComponent)ownerObj;
            comp.ObservedFragmentOwner = fb.OwnerId;
            _ = fb.Button($"FragKey2 ({comp.Key2Clicks})", key: Key2);
        };

        public int Key1Clicks { get; private set; }

        public int Key2Clicks { get; private set; }

        public int CanvasClicks { get; private set; }

        public int UnmountCount { get; private set; }

        public ComponentId ObservedOwner { get; private set; }

        public ComponentId ObservedFragmentOwner { get; private set; }

        public InteractionState ObservedKey1State { get; private set; }

        public InteractionState ObservedCanvasState { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ObservedOwner = b.OwnerId;
            ObservedKey1State = b.GetInteraction(Key1);

            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(200f),
                Padding = Edges.All(8f),
                GapRow = 6f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };

            _ = b.OpenCol(in rootStyle, b.OwnerId.Value, 100u);
            try
            {
                _ = b.Button($"Key1 ({Key1Clicks})", key: Key1);
                _ = b.Button($"Key2 ({Key2Clicks})", key: Key2);

                var frag = new RenderFragment(this, b.OwnerId, s_fragmentThunk, FragScope);
                frag.Invoke(ref b);

                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(140f),
                    Height = Dimension.Px(44f),
                    BorderRadius = Corners.All(6f),
                };
                var c = b.Canvas(in canvasStyle, InteractionMode.Click, key: CanvasKey);
                try
                {
                    ObservedCanvasState = c.State;
                    if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                    {
                        c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Accent), radius: 6f);
                        c.DrawText(8f, 12f, c.Width - 16f, 12f, ColorToken.FromHexRgba(0xFFFFFFFFu), $"C={CanvasClicks}");
                    }
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == Key1)
            {
                Key1Clicks++;
            }
            else if (e.StableKey == Key2 || e.StableKey == FragKey2Resolved)
            {
                Key2Clicks++;
            }
            else if (e.StableKey == CanvasKey)
            {
                CanvasClicks++;
            }
            else
            {
                return;
            }

            StateHasChanged();
        }

        public override void OnUnmount()
        {
            UnmountCount++;
            base.OnUnmount();
        }
    }

    internal sealed class CountingNoOpRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            // Zero active layout boxes so recycled native arena slabs never leak stale sizes into CanvasSizeStore.
            FramePacket packet = arena.BuildPacket();
            if (packet.LayoutBoxesOut != null && packet.NodeCount > 0)
            {
                new Span<LayoutBox>(packet.LayoutBoxesOut, (int)packet.NodeCount).Clear();
            }

            RenderCount++;
            return default;
        }

        public RaviaRenderStats RedrawCached()
        {
            RenderCount++;
            return default;
        }
    }
}
