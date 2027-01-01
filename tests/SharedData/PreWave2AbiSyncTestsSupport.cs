namespace Ravia.Tests;

/// <summary>Helpers of the <c>PreWave2AbiSyncTests</c> cases, used by more than one suite.</summary>
internal static class PreWave2AbiSyncTestsSupport
{
    internal sealed class LeafMemoChild : RaviaComponent
    {
        public int RenderCount;
        public bool LastObservedIsRtl;
        public TextDirection LastObservedScoped;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastObservedIsRtl = b.IsRtl;
            LastObservedScoped = b.ScopedDirection;
            uint idx = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) }, selfId.Value, 1u);
            b.ApplyStyleOverrideLayout(idx, StyleOverride.Empty.WithBorderBottom(2f));
        }
    }
}
