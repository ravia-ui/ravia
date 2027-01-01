using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests.Mobile;

/// <summary>Helpers of the <c>SafeAreaAndLifecycleTests</c> cases, used by more than one suite.</summary>
internal static class SafeAreaAndLifecycleTestsSupport
{
    internal sealed class SafeAreaRootComponent : RaviaComponent
    {
        private bool _springActive;

        public SafeAreaChildComponent? SafeChild { get; private set; }
        public AppLifecycleState? LastLifecycleState { get; private set; }
        public MemoryPressureLevel? LastMemoryPressure { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public void TriggerSpring()
        {
            _springActive = !_springActive;
            StateHasChanged();
        }

        protected override void OnLifecycleChanged(AppLifecycleState state) => LastLifecycleState = state;
        protected override void OnMemoryPressure(MemoryPressureLevel level) => LastMemoryPressure = level;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = UseSpring(ref b, 1u, _springActive ? 100f : 0f);
            b.OpenScrollView(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) }, ScrollDirection.Vertical, true, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 0u, out SafeAreaChildComponent? child, out ComponentId childId))
            {
                child = new SafeAreaChildComponent();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            SafeChild = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseScrollView();
        }
    }

    internal sealed class SafeAreaChildComponent : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public SafeAreaInsets LastSeenSafeArea { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastSeenSafeArea = b.SafeAreaInsets;
            b.OpenBox(Style.Default with
            {
                Padding = new Edges(b.SafeAreaInsets.Top, b.SafeAreaInsets.Right, b.SafeAreaInsets.EffectiveBottom, b.SafeAreaInsets.Left),
            }, selfId.Value, 10u);
            b.CloseBox();
        }
    }

    internal sealed class TrackingRenderer : IFrameRenderer
    {
        public int ResizeCount { get; private set; }
        public int RenderCount { get; private set; }
        public int ThemeSetCount { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) => ResizeCount++;
        public void SetTheme(in ThemePalette palette) => ThemeSetCount++;
        public bool ComputeLayoutOnly(FrameArena arena) => true;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCount++;
            return new RaviaRenderStats(1, arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);
    }
}
