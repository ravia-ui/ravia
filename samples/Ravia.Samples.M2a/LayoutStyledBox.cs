namespace Ravia.Samples.M2a;

/// <summary>
/// Minimal zero-GC showcase container applying compile-time <see cref="Style"/> plus a fluent
/// <see cref="StyleOverride"/> (<see cref="LayoutStyle"/>) for live per-side borders and directionality.
/// </summary>
public sealed class LayoutStyledBox : RaviaComponent
{
    /// <summary>Optional compile-time style override bound from <c>Class="..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional fluent layout/border override (e.g., <c>WithBorderLeft</c>, <c>WithBorderBottom</c>).</summary>
    [Parameter]
    public StyleOverride LayoutStyle { get; set; }

    /// <summary>Child content rendered inside the styled box.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style boxStyle = global::Ravia.Style.Default;
        Style.ApplyTo(ref boxStyle);
        LayoutStyle.ApplyTo(ref boxStyle);

        uint nodeIdx = b.OpenBox(in boxStyle, selfId.Value, 1u);
        StyleOverride baseOverride = Style;
        StyleOverride layoutOverride = LayoutStyle;
        b.ApplyStyleOverrideLayout(nodeIdx, in baseOverride);
        b.ApplyStyleOverrideLayout(nodeIdx, in layoutOverride);

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }
}
