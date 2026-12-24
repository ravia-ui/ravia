namespace Ravia.Three.Tests.Interaction;

/// <summary>A modal overlay that traps focus around its content.</summary>
public sealed class TrapPanel : RaviaComponent
{
    /// <summary>What the overlay holds.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
        Style style = Style.Default with { Position = PositionMode.Absolute, Width = Dimension.Px(80), Height = Dimension.Px(30) };
        b.OpenOverlay(in style, trapFocus: true, componentId: id.Value, stableKey: 1);
        ChildContent.Invoke(ref b);
        b.CloseOverlay();
    }
}
