using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW7aRendererSelectionAndCpuLoopTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW7aRendererSelectionAndCpuLoopTestsSupport
{
    internal sealed class MinimalSolidScene : IRaviaScene
    {
        private bool _dirty = true;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool HasPendingUpdates => _dirty;

        public void MarkDirty() => _dirty = true;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            _ = key;
            _ = invalidation;
            return false;
        }

        public void Render(ref FrameBuilder builder, ViewportMetrics metrics)
        {
            _dirty = false;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(metrics.LogicalWidth),
                Height = Dimension.Px(metrics.LogicalHeight),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = builder.OpenBox(in rootStyle, componentId: 1u, stableKey: 1u);
            builder.CloseBox();
        }
    }
}
