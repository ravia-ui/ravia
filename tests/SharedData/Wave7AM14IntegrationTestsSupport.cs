using Ravia.Samples.M14.Shared;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>Wave7AM14IntegrationTests</c> cases, used by more than one suite.</summary>
internal static class Wave7AM14IntegrationTestsSupport
{
    internal sealed class RootViewportWrapper(M14SharedFormScene child) : RaviaComponent
    {
        private readonly M14SharedFormScene _child = child;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, stableKey: 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 2u, out M14SharedFormScene? mounted, out ComponentId childId))
            {
                mounted = _child;
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 2u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseCol();
        }
    }
}
