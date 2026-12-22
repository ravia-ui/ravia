namespace Ravia.Samples.M1;

/// <summary>
/// Zero-GC custom <see cref="RaviaComponent"/> demonstrating <see cref="AnimationPool"/> spring
/// interpolation with <see cref="StyleFlags.ActiveMotionNoSnap"/> and auto-sleep on settle.
/// </summary>
public sealed class SpringBar : RaviaComponent
{
    /// <summary>Target fill percentage (<c>0..100</c>).</summary>
    [Parameter]
    public float Progress { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float animatedPct = b.UseSpring(selfId, 1u, Progress, SpringConfig.Snappy, out bool animating);
        b.Fluent(selfId)
            .OpenBox(TrackStyle(), stableKey: 1u)
            .Box(FillStyle(animatedPct, animating), stableKey: 2u)
            .Close();
    }

    private static Style TrackStyle() => Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Px(8f),
        Overflow = OverflowMode.Clip,
        BorderRadius = Corners.All(999f),
        Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
    };

    private static Style FillStyle(float pct, bool animating) => Style.Default with
    {
        Width = Dimension.Percent(Math.Clamp(pct, 0f, 100f)),
        Height = Dimension.Percent(100f),
        BorderRadius = Corners.All(999f),
        Background = ColorToken.FromTheme(ThemeColorId.Accent),
        Flags = animating ? StyleFlags.ActiveMotionNoSnap : StyleFlags.None,
    };
}
