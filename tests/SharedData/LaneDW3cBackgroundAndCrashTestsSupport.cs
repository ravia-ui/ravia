using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW3cBackgroundAndCrashTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW3cBackgroundAndCrashTestsSupport
{
    internal sealed class FaultingChild : RaviaComponent
    {
        public bool ShouldThrowInRender { get; set; }

        public override void Render(scoped ref FrameBuilder builder)
        {
            ComponentId selfId = builder.OwnerId;
            if (ShouldThrowInRender)
            {
                throw new InvalidOperationException("ErrorBoundary child boom");
            }

            _ = builder.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) }, selfId.Value, 1u);
        }

        public void TriggerAsyncFault()
        {
            RunAsync(static async () =>
            {
                await Task.Yield();
                throw new ApplicationException("RunAsync boom");
            });
        }
    }

    internal sealed class ErrorBoundaryHostRoot : RaviaComponent
    {
        public FaultingChild? Child { get; private set; }
        public bool FaultChild { get; set; }
        public int FallbackRenders { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public void TriggerAsyncFault()
        {
            RunAsync(static async () =>
            {
                await Task.Yield();
                throw new ApplicationException("RunAsync boom");
            });
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 2u, 1u, out ErrorBoundary? eb, out ComponentId ebId))
            {
                eb = new ErrorBoundary();
                ebId = b.MountChild(selfId, 2u, 1u, eb);
            }

            eb.ChildContent = new RenderFragment(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                var self = (ErrorBoundaryHostRoot)owner;
                if (!fb.TryGetChild(ownerId, 21u, 1u, out FaultingChild? child, out ComponentId childId))
                {
                    child = new FaultingChild();
                    childId = fb.MountChild(ownerId, 21u, 1u, child);
                    self.Child = child;
                }

                child.ShouldThrowInRender = self.FaultChild;
                fb.RenderChild(child, childId, paramsChanged: true);
            });
            eb.ErrorContent = new RenderFragment<Exception>(this, selfId, static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _, in Exception _) =>
            {
                var self = (ErrorBoundaryHostRoot)owner;
                self.FallbackRenders++;
                _ = fb.Box(Style.Default with { Width = Dimension.Px(30f), Height = Dimension.Px(10f) }, ownerId.Value, 22u);
            });
            b.RenderChild(eb, ebId, paramsChanged: true);
        }
    }

    internal sealed class DummyFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => default;
        public RaviaRenderStats RedrawCached() => default;
    }
}
