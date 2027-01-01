namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6c1aVisualPolishTests</c> cases, used by more than one suite.</summary>
internal static class M6c1aVisualPolishTestsSupport
{
    internal static (byte R, byte G, byte B, byte A) SamplePixel(byte[] rgba, uint width, int x, int y)
    {
        int i = ((y * (int)width) + x) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]);
    }

    // -------------------------------------------------------------------------
    // Must-Fail #8: ThemeFollowMode.System pre-Frame-1 sync, CachedThemeRedraw & KeyCode.T override
    // -------------------------------------------------------------------------

    internal sealed class PlainNoA11yConsumerRoot : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.Box(in root, selfId.Value, 1u);
        }
    }
}
