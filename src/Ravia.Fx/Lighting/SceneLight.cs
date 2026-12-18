namespace Ravia.Fx;

/// <summary>
/// Declarative zero-node 2.5D light emitter (<c>&lt;SceneLight /&gt;</c>) placed inside an enclosing
/// <see cref="LightScene"/> (named <c>SceneLight</c> to avoid <c>CS0104</c> ambiguity with the core
/// blittable <see cref="LightSource"/> struct under compiler-emitted <c>using Ravia;</c>).
/// </summary>
public sealed class SceneLight : RaviaComponent
{
    private LightSceneFrameToken? _token;

    /// <summary>Light geometry kind (<see cref="LightKind.Point"/>, <see cref="LightKind.Spot"/>, or <see cref="LightKind.Directional"/>).</summary>
    [Parameter]
    public LightKind Kind { get; set; } = LightKind.Point;

    /// <summary>Horizontal light coordinate in logical points (relative to <see cref="LightScene"/> when <see cref="SceneLocalCoords"/> is <c>true</c>).</summary>
    [Parameter]
    public float X { get; set; }

    /// <summary>Vertical light coordinate in logical points (relative to <see cref="LightScene"/> when <see cref="SceneLocalCoords"/> is <c>true</c>).</summary>
    [Parameter]
    public float Y { get; set; }

    /// <summary>Height above the UI plane in logical points (default <c>64 pt</c>).</summary>
    [Parameter]
    public float Z { get; set; } = 64f;

    /// <summary>Attenuation radius in logical points (default <c>256 pt</c>).</summary>
    [Parameter]
    public float Radius { get; set; } = 256f;

    /// <summary>Light intensity (<c>[0, 8]</c>, default <c>1.0</c>; values &gt; <c>1.0</c> utilize EDR headroom when active).</summary>
    [Parameter]
    public float Intensity { get; set; } = 1f;

    /// <summary>Attenuation falloff exponent (default <c>2.0</c>).</summary>
    [Parameter]
    public float Falloff { get; set; } = 2f;

    /// <summary>Spotlight or directional light horizontal vector component.</summary>
    [Parameter]
    public float DirX { get; set; }

    /// <summary>Spotlight or directional light vertical vector component.</summary>
    [Parameter]
    public float DirY { get; set; } = 1f;

    /// <summary>Spotlight outer cone cosine (<c>&lt;= -1.0</c> for omnidirectional point light; e.g. <c>0.7</c> for ~45° half-angle cone).</summary>
    [Parameter]
    public float ConeCosOuter { get; set; } = -1f;

    /// <summary>Theme-aware light color token (defaults to <see cref="ThemeColorId.Accent"/>).</summary>
    [Parameter]
    public ColorToken Color { get; set; } = ColorToken.FromTheme(ThemeColorId.Accent);

    /// <summary>When <c>true</c> (default), casts 2.5D SDF soft shadows from scene occluders.</summary>
    [Parameter]
    public bool CastsShadows { get; set; } = true;

    /// <summary>When <c>true</c> (default), <see cref="X"/> and <see cref="Y"/> are relative to the owning <see cref="LightScene"/> origin.</summary>
    [Parameter]
    public bool SceneLocalCoords { get; set; } = true;

    /// <summary>When <c>false</c>, suppresses this light without unmounting the component (default <c>true</c>).</summary>
    [Parameter]
    public bool Enabled { get; set; } = true;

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
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        _ = selfId;
        LightSceneFrameToken? token = _token;
        if (token is null && b.TryReadCascadingValue(name: null, out LightSceneFrameToken? ambient))
        {
            token = ambient;
            _token = ambient;
        }

        if (!Enabled || token is null)
        {
            return;
        }

        float safeIntensity = float.IsFinite(Intensity) ? Math.Clamp(Intensity, 0f, 8f) : 0f;
        if (safeIntensity <= 1e-4f)
        {
            return;
        }

        LightKind kind = (byte)Kind <= (byte)LightKind.Directional ? Kind : LightKind.Point;
        LightSourceFlags flags = (CastsShadows ? LightSourceFlags.CastsShadows : LightSourceFlags.None) |
                                 (SceneLocalCoords ? LightSourceFlags.SceneLocalCoords : LightSourceFlags.None);
        var source = new LightSource
        {
            X = float.IsFinite(X) ? X : 0f,
            Y = float.IsFinite(Y) ? Y : 0f,
            Z = float.IsFinite(Z) && Z > 0f ? Z : 64f,
            Radius = float.IsFinite(Radius) && Radius > 0f ? Radius : 256f,
            Intensity = safeIntensity,
            Falloff = float.IsFinite(Falloff) && Falloff > 0f ? Falloff : 2f,
            DirX = float.IsFinite(DirX) ? DirX : 0f,
            DirY = float.IsFinite(DirY) ? DirY : 0f,
            ConeCosOuter = kind == LightKind.Spot
                ? Math.Clamp(float.IsFinite(ConeCosOuter) ? ConeCosOuter : 0.7f, -1f, 0.998f)
                : -1f,
            Kind = kind,
            Flags = flags,
            Color = Color.IsVisible ? Color : ColorToken.FromTheme(ThemeColorId.Accent),
        };
        _ = token.Collector.TryAddLight(in source);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }
}
