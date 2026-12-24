namespace Ravia.Three.Tests.Interaction;

/// <summary>Label content that reads the current language.</summary>
public sealed class CultureProbe : RaviaComponent
{
    /// <summary>The language of the last render.</summary>
    internal static string? Seen { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Seen = b.Localization?.CurrentCulture;
        ComponentId id = b.OwnerId;
        Style style = Style.Default with { Width = Dimension.Px(10), Height = Dimension.Px(10) };
        b.OpenBox(in style, id.Value, 1);
        b.CloseBox();
    }
}
