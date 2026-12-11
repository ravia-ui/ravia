namespace Ravia;

/// <summary>
/// Declarative zero-GC component scoping ambient <see cref="TextDirection"/> for its descendant subtree
/// without emitting an extra layout wrapper node.
/// </summary>
public sealed class Directionality : RaviaComponent
{
    /// <summary>Target reading and layout direction applied to <see cref="ChildContent"/>.</summary>
    [Parameter]
    public TextDirection Direction { get; set; } = TextDirection.Inherit;

    /// <summary>Descendant content rendered within the scoped <see cref="Direction"/>.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        if (ChildContent is not { HasValue: true } content)
        {
            return;
        }

        using DirectionScope scope = b.PushDirection(Direction);
        content.Invoke(ref b);
    }
}
