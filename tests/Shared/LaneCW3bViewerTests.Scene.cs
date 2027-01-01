using Ravia.Controls;

namespace Ravia.Tests;

public sealed partial class LaneCW3bViewerTests
{
    internal const float VpW = 400f;
    internal const float VpH = 300f;

    /// <summary>Viewer scene: a 400×300 viewer (optionally inside a vertical ScrollView) with a clickable child box.</summary>
    internal sealed class ViewerScene : RaviaComponent
    {
        public const uint OuterScrollKey = 0x5653_4F53u;
        private const uint ButtonKey = 0x5653_4254u;

        private static readonly RenderFragmentDelegate s_content = static (o, ref b, id, _) => ((ViewerScene)o).RenderContent(ref b, id);
        private static readonly RaviaCallbackDelegate<ViewerTransform> s_onEnd = static (o, _) => ((ViewerScene)o).InteractionEnds++;

        public InteractiveViewerController Controller { get; } = new();
        public bool Constrained { get; set; } = true;
        public float ContentW { get; set; }
        public float ContentH { get; set; }
        public bool NaturalChild { get; set; }
        public bool InScroll { get; set; }
        public float ViewerWidth { get; set; } = VpW;
        public int Clicks { get; private set; }
        public int InteractionEnds { get; private set; }
        public InteractiveViewer? ViewerRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public float OuterScrollY() =>
            TryGetScrollMetrics(OuterScrollKey, out _, out float oy, out _, out _, out _, out _) ? oy : 0f;

        public void ScrollOuterTo(float y) => SetScrollOffset(OuterScrollKey, 0f, y);

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Clicks++;
            }
        }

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
            if (InScroll)
            {
                _ = b.OpenScrollView(in root, ScrollDirection.Vertical, showScrollbar: false, selfId.Value, OuterScrollKey, InteractionFlags.Scrollable);
                _ = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(120f), FlexShrink = 0f });
            }
            else
            {
                _ = b.OpenBox(in root);
            }

            if (!b.TryGetChild(selfId, 1u, 1u, out InteractiveViewer? viewer, out ComponentId id))
            {
                viewer = new InteractiveViewer();
                id = b.MountChild(selfId, 1u, 1u, viewer);
            }

            ViewerRef = viewer;
            viewer.Constrained = Constrained;
            viewer.ContentWidth = ContentW;
            viewer.ContentHeight = ContentH;
            viewer.Controller = Controller;
            viewer.OnInteractionEnd = new RaviaCallback<ViewerTransform>(this, s_onEnd);
            viewer.TestId = "viewer";
            viewer.AriaLabel = "Floor plan";
            Style size = Style.Default with
            {
                Width = Dimension.Px(ViewerWidth),
                Height = Dimension.Px(VpH),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            viewer.Style = new StyleOverride(in size, StyleOverrideMask.Width | StyleOverrideMask.Height | StyleOverrideMask.Background);
            viewer.ChildContent = new RenderFragment(this, selfId, s_content);
            b.RenderChild(viewer, id, paramsChanged: true);

            if (InScroll)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(900f), FlexShrink = 0f });
                b.CloseScrollView();
            }
            else
            {
                b.CloseBox();
            }
        }

        private void RenderContent(scoped ref FrameBuilder b, ComponentId ownerId)
        {
            Style plan = Style.Default with
            {
                Width = NaturalChild ? Dimension.Px(900f) : Dimension.Percent(100f),
                Height = NaturalChild ? Dimension.Px(700f) : Dimension.Percent(100f),
                Position = PositionMode.Relative,
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            _ = b.OpenBox(in plan);
            Style button = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(100f, float.NaN, float.NaN, 100f),
                Width = Dimension.Px(60f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.Box(in button, ownerId.Value, ButtonKey, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.CloseBox();
        }
    }
}
