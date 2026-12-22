namespace Ravia;

/// <summary>
/// Optional wrapper component tagging its subtree with a cross-route <see cref="HeroKey"/>
/// shared-element flight identifier across <c>NavHost</c> Push, Pop, and interactive swipe-back transitions.
/// </summary>
public sealed class Hero : RaviaComponent
{
    /// <summary>Shared-element key matching a counterpart on the outgoing or incoming route.</summary>
    [Parameter]
    public HeroKey Key { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Child content participating in the shared-element flight.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style boxStyle = global::Ravia.Style.Default;
        Style.ApplyTo(ref boxStyle);
        if (Style.HasVisualEffect)
        {
            VisualEffect fx = VisualEffect.Identity;
            Style.ApplyVisualEffectTo(ref fx);
            b.AttachVisualEffect(ref boxStyle, in fx);
        }

        uint nodeIdx = b.OpenBox(in boxStyle, selfId.Value, Key.IsValid ? Key.Value : 1u);
        StyleOverride styleOverride = Style;
        if (styleOverride.HasNodeExt)
        {
            NodeExt ext = default;
            styleOverride.ApplyNodeExtTo(ref ext);
            _ = b.TryAttachNodeExt(nodeIdx, in ext);
        }

        if (styleOverride.HasGradient && !styleOverride.GradientCleared)
        {
            _ = b.TryAttachGradient(nodeIdx, in styleOverride.Gradient);
        }

        if (styleOverride.HasEffects)
        {
            b.ApplyStyleOverrideEffects(nodeIdx, in styleOverride);
        }

        if (styleOverride.HasFxPatch)
        {
            b.ApplyStyleOverrideFx(nodeIdx, in styleOverride);
        }

        b.ApplyStyleOverrideLayout(nodeIdx, in styleOverride);

        if (Key.IsValid)
        {
            b.RegisterHeroTarget(selfId, Key, nodeIdx);
        }

        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }
}
