namespace Ravia.Maps;

/// <summary>
/// GPU-projected declarative <c>.ravia</c> overlay positioned at WGS-84 (<see cref="Latitude"/>,
/// <see cref="Longitude"/>) inside a <see cref="MapView"/>. Anchors at <c>(0, 0)</c> and applies
/// post-layout GPU <see cref="VisualEffect.TranslateX"/>/<see cref="VisualEffect.TranslateY"/> so auto-sized badges never shrink-wrap near
/// the right/bottom map edge, pan/zoom triggers zero marker relayouts, off-screen markers are culled,
/// and interactive child controls preserve full <see cref="HitTester"/> inverse-transform accuracy.
/// </summary>
public sealed class MapMarker : RaviaComponent
{
    private const uint MarkerRootKey = 0x4D4D_5254u; // 'MMRT'

    private MapViewportSnapshot _viewport;
    private bool _hasViewport;

    /// <summary>WGS-84 latitude in degrees.</summary>
    [Parameter]
    public double Latitude { get; set; }

    /// <summary>WGS-84 longitude in degrees.</summary>
    [Parameter]
    public double Longitude { get; set; }

    /// <summary>Normalized horizontal anchor in <c>[0, 1]</c> (<c>0.5</c> centers marker horizontally over the coordinate).</summary>
    [Parameter]
    public float AnchorX { get; set; } = 0.5f;

    /// <summary>Normalized vertical anchor in <c>[0, 1]</c> (<c>1.0</c> pins the marker's bottom edge to the coordinate).</summary>
    [Parameter]
    public float AnchorY { get; set; } = 1.0f;

    /// <summary>Optional explicit logical width in points (when <c>&lt;= 0</c>, measured automatically via <see cref="LayoutBox"/> settle).</summary>
    [Parameter]
    public float Width { get; set; }

    /// <summary>Optional explicit logical height in points (when <c>&lt;= 0</c>, measured automatically via <see cref="LayoutBox"/> settle).</summary>
    [Parameter]
    public float Height { get; set; }

    /// <summary>Viewport culling margin in logical points outside the visible map bounds (default <c>96</c>).</summary>
    [Parameter]
    public float CullMargin { get; set; } = 96f;

    /// <summary>Optional <c>Class</c>/<c>Style</c> override applied to the marker wrapper container.</summary>
    [Parameter]
    public StyleOverride? Style { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> for <c>Ravia.Testing</c>.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional accessibility label.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional zero-based marker index forwarded to <see cref="Template"/> inside <c>@for</c> loops (0 B GC, zero closures).</summary>
    [Parameter]
    public int Index { get; set; }

    /// <summary>Arbitrary <c>.ravia</c> content rendered at the projected map position (for static markers).</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Indexed template receiving <see cref="Index"/> for zero-GC looped markers inside <c>@for</c> without capturing loop variables.</summary>
    [Parameter]
    public RenderFragment<int> Template { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out MapViewportSnapshot next) &&
            (!_hasViewport || next != _viewport))
        {
            _viewport = next;
            _hasViewport = true;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (!_hasViewport || (!ChildContent.HasValue && !Template.HasValue))
        {
            return;
        }

        bool hasExplicitSize = float.IsFinite(Width) && Width > 0f && float.IsFinite(Height) && Height > 0f;
        float anchorX = float.IsFinite(AnchorX) ? Math.Clamp(AnchorX, 0f, 1f) : 0.5f;
        float anchorY = float.IsFinite(AnchorY) ? Math.Clamp(AnchorY, 0f, 1f) : 1.0f;

        // On Pass 0 before MapView settles its dimensions, emit invisibly so BeginLayoutBox settles in parallel.
        if (!_viewport.HasSettledSize)
        {
            EmitMarkerContainer(ref b, selfId, tx: 0f, ty: 0f, opacity: 0f, hasExplicitSize);
            return;
        }

        _viewport.Project(Latitude, Longitude, out float px, out float py);
        if (!float.IsFinite(px) || !float.IsFinite(py))
        {
            return;
        }

        float cull = float.IsFinite(CullMargin) && CullMargin >= 0f ? CullMargin : 96f;
        if (px < -cull || px > _viewport.Width + cull || py < -cull || py > _viewport.Height + cull)
        {
            return;
        }

        float resolvedW;
        float resolvedH;
        bool hasSize;
        if (hasExplicitSize)
        {
            resolvedW = Width;
            resolvedH = Height;
            hasSize = true;
        }
        else if (TryGetSettledLayoutBox(out LayoutBox settled, MarkerRootKey) &&
                 settled.Width > 0f &&
                 settled.Height > 0f)
        {
            resolvedW = settled.Width;
            resolvedH = settled.Height;
            hasSize = true;
        }
        else
        {
            resolvedW = 0f;
            resolvedH = 0f;
            hasSize = false;
        }

        float tx = px - (resolvedW * anchorX);
        float ty = py - (resolvedH * anchorY);
        EmitMarkerContainer(ref b, selfId, tx, ty, opacity: hasSize ? 1f : 0f, hasExplicitSize);
    }

    private void EmitMarkerContainer(
        ref FrameBuilder b,
        ComponentId selfId,
        float tx,
        float ty,
        float opacity,
        bool hasExplicitSize)
    {
        Style markerStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, float.NaN, float.NaN, 0f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            FlexShrink = 0f,
        };

        if (hasExplicitSize)
        {
            markerStyle.Width = Dimension.Px(Width);
            markerStyle.Height = Dimension.Px(Height);
        }

        Style?.ApplyTo(ref markerStyle);
        markerStyle.Position = PositionMode.Absolute;
        markerStyle.Inset = new Edges(0f, float.NaN, float.NaN, 0f);

        VisualEffect fx = VisualEffect.Identity with
        {
            TranslateX = tx,
            TranslateY = ty,
            Opacity = opacity,
        };
        b.AttachVisualEffect(ref markerStyle, in fx);

        uint nodeIdx = b.OpenBox(in markerStyle, selfId.Value, MarkerRootKey);
        if (nodeIdx != ElementNode.NoneIndex)
        {
            if (!hasExplicitSize)
            {
                _ = b.BeginLayoutBox(selfId, MarkerRootKey, nodeIdx);
            }

            if (!string.IsNullOrEmpty(AriaLabel))
            {
                b.SetAccessibilityLabel(nodeIdx, selfId.Value, MarkerRootKey, AriaLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(nodeIdx, selfId.Value, MarkerRootKey, TestId);
            }
        }

        if (Template.HasValue)
        {
            int idx = Index;
            Template.Invoke(ref b, in idx);
        }
        else
        {
            ChildContent.Invoke(ref b);
        }

        b.CloseBox();
    }
}
