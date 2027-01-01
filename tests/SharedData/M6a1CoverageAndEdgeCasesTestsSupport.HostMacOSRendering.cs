namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a1CoverageAndEdgeCasesTests</c> cases, used by more than one suite.</summary>
internal static partial class M6a1CoverageAndEdgeCasesTestsSupport
{
    internal sealed class ParameterlessRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = new() { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in s, selfId.Value);
            b.CloseCol();
        }
    }
}
