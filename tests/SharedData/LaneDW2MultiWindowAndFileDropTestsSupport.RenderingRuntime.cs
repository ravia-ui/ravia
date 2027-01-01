namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW2MultiWindowAndFileDropTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneDW2MultiWindowAndFileDropTestsSupport
{
    internal sealed class SecondaryProbeComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1);
            b.Text(Style.Default with { FontSize = 14f }, "Secondary Probe"u8, selfId.Value, 2);
            b.CloseCol();
        }
    }
}
