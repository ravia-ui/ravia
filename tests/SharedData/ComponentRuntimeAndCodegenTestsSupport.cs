namespace Ravia.Tests;

/// <summary>Helpers of the <c>ComponentRuntimeAndCodegenTests</c> cases, used by more than one suite.</summary>
internal static class ComponentRuntimeAndCodegenTestsSupport
{
    internal sealed class ReentrantUnmountComponent : RaviaComponent
    {
        private readonly ComponentHost _host;

        public ReentrantUnmountComponent(ComponentHost host) => _host = host;

        public int UnmountCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Box(Style.Default, selfId.Value, 1u);
        }

        public override void OnUnmount()
        {
            UnmountCalls++;
            _host.Clear(); // Re-entrant call must be a safe no-op.
        }
    }
}
