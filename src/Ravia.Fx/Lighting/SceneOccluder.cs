namespace Ravia.Fx;

/// <summary>
/// Declarative 2.5D SDF light occluder (<c>&lt;SceneOccluder /&gt;</c>) placed inside an enclosing
/// <see cref="LightScene"/>, supporting either explicit scene-local rounded-box geometry (zero emitted nodes)
/// or node-bound occlusion wrapping <see cref="ChildContent"/> via <see cref="LightOccluder.FromNode"/> (0 B GC).
/// </summary>
public sealed class SceneOccluder : RaviaComponent
{
    private const uint RootKey = 0x534F_4343u; // 'SOCC'

    private LightSceneFrameToken? _token;

    /// <summary>Explicit scene-local horizontal origin in logical points (used when <see cref="ChildContent"/> is empty).</summary>
    [Parameter]
    public float X { get; set; }

    /// <summary>Explicit scene-local vertical origin in logical points (used when <see cref="ChildContent"/> is empty).</summary>
    [Parameter]
    public float Y { get; set; }

    /// <summary>Explicit logical width in points (used when <see cref="ChildContent"/> is empty).</summary>
    [Parameter]
    public float Width { get; set; }

    /// <summary>Explicit logical height in points (used when <see cref="ChildContent"/> is empty).</summary>
    [Parameter]
    public float Height { get; set; }

    /// <summary>Explicit rounded-box corner radius in logical points (used when <see cref="ChildContent"/> is empty).</summary>
    [Parameter]
    public float CornerRadius { get; set; }

    /// <summary>2.5D occluder elevation height in logical points (default <c>8 pt</c>).</summary>
    [Parameter]
    public float Elevation { get; set; } = 8f;

    /// <summary>Shadow occlusion opacity (<c>[0, 1]</c>, default <c>1.0</c>).</summary>
    [Parameter]
    public float Opacity { get; set; } = 1f;

    /// <summary>When <c>false</c>, suppresses shadow occlusion without unmounting children (default <c>true</c>).</summary>
    [Parameter]
    public bool Enabled { get; set; } = true;

    /// <summary>Optional compile-time style override applied to the wrapper container when <see cref="ChildContent"/> is present.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional child content whose laid-out wrapper box is registered as a node-bound occluder.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        LightSceneFrameToken? next = b.TryReadCascadingValue(name: null, out LightSceneFrameToken? found)
            ? found
            : null;
        if (!ReferenceEquals(_token, next))
        {
            _token = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        LightSceneFrameToken? token = _token;
        if (token is null && b.TryReadCascadingValue(name: null, out LightSceneFrameToken? ambient))
        {
            token = ambient;
            _token = ambient;
        }

        float safeOpacity = float.IsFinite(Opacity) ? Math.Clamp(Opacity, 0f, 1f) : 0f;

        if (ChildContent.HasValue)
        {
            Style style = global::Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
            };
            StyleOverride styleOverride = Style;
            if (styleOverride.HasAny)
            {
                styleOverride.ApplyTo(ref style);
            }

            uint boxIdx = FxComponentHelpers.OpenStyledBox(
                ref b,
                ref style,
                in styleOverride,
                selfId.Value,
                RootKey);
            ChildContent.Invoke(ref b);
            b.CloseBox();

            if (Enabled && token is not null && safeOpacity > 1e-3f && boxIdx != ElementNode.NoneIndex)
            {
                LightOccluder nodeOcc = LightOccluder.FromNode(boxIdx, Elevation, safeOpacity);
                _ = token.Collector.TryAddOccluder(in nodeOcc);
            }

            return;
        }

        if (!Enabled || token is null || safeOpacity <= 1e-3f)
        {
            return;
        }

        if (!float.IsFinite(Width) || Width <= 0f || !float.IsFinite(Height) || Height <= 0f)
        {
            return;
        }

        LightOccluder rectOcc = LightOccluder.FromRect(X, Y, Width, Height, CornerRadius, Elevation, safeOpacity);
        _ = token.Collector.TryAddOccluder(in rectOcc);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
