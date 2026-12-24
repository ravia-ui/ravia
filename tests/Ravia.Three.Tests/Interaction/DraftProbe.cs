namespace Ravia.Three.Tests.Interaction;

/// <summary>Like <c>NumericField</c>: holds a draft, drops it when it is drawn without input, and commits it on blur.</summary>
public sealed class DraftProbe : RaviaComponent
{
    internal static int Draft { get; private set; }

    internal static int Committed { get; private set; }

    internal static void Reset() => Draft = Committed = 0;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (b.IsInteractionSuppressed) Draft = 0;
        Style style = Ravia.Style.Default with { Width = Dimension.Percent(100), Height = Dimension.Percent(100) };
        _ = b.OpenBox(in style, b.OwnerId.Value, 1, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click) Draft = 42;
        else if (e.Kind == UiEventKind.Blur) Committed = Draft;
    }
}
