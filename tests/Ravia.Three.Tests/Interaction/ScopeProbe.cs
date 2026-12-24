namespace Ravia.Three.Tests.Interaction;

/// <summary>Records the style scopes a label's content renders under.</summary>
public sealed class ScopeProbe : RaviaComponent
{
    /// <summary>The scopes seen by the last render.</summary>
    internal static StyleScopeChain Seen { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        Seen = b.CaptureStyleScopeChain();
        ComponentId id = b.OwnerId;
        Style style = Style.Default with { Width = Dimension.Px(10), Height = Dimension.Px(10) };
        b.OpenBox(in style, id.Value, 1);
        b.CloseBox();
    }
}
