using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// Base of the light elements (<c>&lt;AmbientLight Intensity="0.5" /&gt;</c>, R3F <c>&lt;ambientLight intensity={0.5} /&gt;</c>). The
/// element owns its light: it attaches it like any object element, copies only changed parameters (a
/// <see langword="null"/> parameter keeps the light's value, the r186 default until set) and disposes it on unmount.
/// </summary>
/// <typeparam name="TLight">The light class.</typeparam>
public abstract class LightElement<TLight> : Object3DElement
    where TLight : THREE.Light
{
    private Color? _color;
    private float? _intensity;

    /// <summary>Creates the element around its light.</summary>
    private protected LightElement(TLight light) => Object = light;

    /// <summary>The light (R3F <c>ref.current</c>).</summary>
    public TLight Object { get; }

    /// <summary><c>light.color</c>; <see langword="null"/> keeps the value (white).</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>light.intensity</c>; <see langword="null"/> keeps the value (1).</summary>
    [Parameter]
    public float? Intensity { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => Object;

    /// <inheritdoc />
    public override void OnUnmount()
    {
        base.OnUnmount();
        Object.Dispose();
    }

    /// <inheritdoc />
    private protected sealed override bool ApplyElementParameters(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.LightColor, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _intensity, Intensity, fresh))
        {
            Place(AnimatedKind.Intensity, _intensity!.Value, fresh);
            changed = true;
        }

        return ApplyLight(fresh) | changed;
    }

    private void Place(AnimatedKind kind, float value, bool fresh) =>
        ThreeState.Place(State, AnimatedProperty.Of(Object, kind), [value], Motion, fresh);

    private void Place(AnimatedKind kind, Color value, bool fresh) =>
        ThreeState.Place(State, AnimatedProperty.Of(Object, kind), [value.R, value.G, value.B], Motion, fresh);

    /// <summary>Copies the light's own changed parameters; returns whether anything changed.</summary>
    private protected virtual bool ApplyLight(bool fresh) => false;

    /// <summary>Records a changed nullable parameter; true when it should be written.</summary>
    private protected static bool Changed<T>(ref T? last, T? next, bool fresh)
        where T : struct, IEquatable<T>
    {
        if (!fresh && Nullable.Equals(last, next))
        {
            return false;
        }

        last = next;
        return next.HasValue;
    }

    /// <summary>
    /// Moves a directional/spot target and updates its matrix itself, so it works without being added to the scene
    /// (R3F behaviour; r186 reads <c>target.matrixWorld</c> as-is).
    /// </summary>
    private protected static void MoveTarget(Object3D target, in Vector3 position)
    {
        target.Position.Copy(position);
        target.UpdateMatrixWorld();
    }
}

/// <summary><c>&lt;AmbientLight&gt;</c> (R3F <c>&lt;ambientLight&gt;</c>): lights every object equally.</summary>
public sealed class AmbientLight : LightElement<THREE.AmbientLight>
{
    /// <summary>Creates the element and its light.</summary>
    public AmbientLight()
        : base(new THREE.AmbientLight())
    {
    }
}

/// <summary><c>&lt;HemisphereLight&gt;</c> (R3F <c>&lt;hemisphereLight&gt;</c>): sky colour from above, ground colour from below.</summary>
public sealed class HemisphereLight : LightElement<THREE.HemisphereLight>
{
    private Color? _groundColor;

    /// <summary>Creates the element and its light.</summary>
    public HemisphereLight()
        : base(new THREE.HemisphereLight())
    {
    }

    /// <summary><c>light.groundColor</c>; <see langword="null"/> keeps the value (white).</summary>
    [Parameter]
    public Color? GroundColor { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyLight(bool fresh)
    {
        if (Changed(ref _groundColor, GroundColor, fresh))
        {
            Object.GroundColor = _groundColor!.Value;
            return true;
        }

        return false;
    }
}

/// <summary><c>&lt;DirectionalLight&gt;</c> (R3F <c>&lt;directionalLight&gt;</c>): parallel rays from its position towards its target.</summary>
public sealed class DirectionalLight : ShadowLightElement<THREE.DirectionalLight>
{
    private Vector3? _target;

    /// <summary>Creates the element and its light.</summary>
    public DirectionalLight()
        : this(new THREE.DirectionalLight())
    {
    }

    private DirectionalLight(THREE.DirectionalLight light) : base(light, light.Shadow)
    {
    }

    /// <summary>World position the light points at (<c>light.target.position</c>); <see langword="null"/> keeps the current target position (the origin until set).</summary>
    /// <remarks>Hides the base <c>Object3DElement.Target</c> (the attached object, still dispatched virtually); inside this class <c>Target</c> means this position.</remarks>
    [Parameter]
    public new Vector3? Target { get; set; }

    /// <inheritdoc />
    private protected override bool ApplySource(bool fresh)
    {
        if (Changed(ref _target, Target, fresh))
        {
            MoveTarget(Object.Target, _target!.Value);
            return true;
        }

        return false;
    }
}

/// <summary><c>&lt;PointLight&gt;</c> (R3F <c>&lt;pointLight&gt;</c>): emits in all directions from its position.</summary>
public sealed class PointLight : ShadowLightElement<THREE.PointLight>
{
    private float? _distance;
    private float? _decay;

    /// <summary>Creates the element and its light.</summary>
    public PointLight()
        : this(new THREE.PointLight())
    {
    }

    private PointLight(THREE.PointLight light) : base(light, light.Shadow)
    {
    }

    /// <summary><c>light.distance</c> (0 = no cutoff); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Distance { get; set; }

    /// <summary><c>light.decay</c> (2 = physically correct); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Decay { get; set; }

    /// <inheritdoc />
    private protected override bool ApplySource(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _distance, Distance, fresh))
        {
            Object.Distance = _distance!.Value;
            changed = true;
        }

        if (Changed(ref _decay, Decay, fresh))
        {
            Object.Decay = _decay!.Value;
            changed = true;
        }

        return changed;
    }
}

/// <summary><c>&lt;SpotLight&gt;</c> (R3F <c>&lt;spotLight&gt;</c>): a cone from its position towards its target.</summary>
public sealed class SpotLight : ShadowLightElement<THREE.SpotLight>
{
    private float? _distance;
    private float? _decay;
    private float? _angle;
    private float? _shadowFocus;

    /// <summary>Overrides Object.Shadow.Focus when supplied.</summary>
    [Parameter]
    public float? ShadowFocus { get; set; }

    private float? _shadowAspect;

    /// <summary>Overrides Object.Shadow.Aspect when supplied.</summary>
    [Parameter]
    public float? ShadowAspect { get; set; }

    /// <summary>Projected texture. Clear to detach without disposal.</summary>
    [Parameter]
    public Texture? Map { get; set; }

    private float? _penumbra;
    private Vector3? _target;

    /// <summary>Creates the element and its light.</summary>
    public SpotLight()
        : this(new THREE.SpotLight())
    {
    }

    private SpotLight(THREE.SpotLight light) : base(light, light.Shadow)
    {
    }

    /// <summary><c>light.distance</c> (0 = no cutoff); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Distance { get; set; }

    /// <summary><c>light.decay</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Decay { get; set; }

    /// <summary><c>light.angle</c> in radians (≤ π/2); <see langword="null"/> keeps π/3.</summary>
    [Parameter]
    public float? Angle { get; set; }

    /// <summary><c>light.penumbra</c> (0–1); <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Penumbra { get; set; }

    /// <summary>World position the light points at (<c>light.target.position</c>); <see langword="null"/> keeps the current target position (the origin until set).</summary>
    /// <remarks>Hides the base <c>Object3DElement.Target</c> (the attached object, still dispatched virtually); inside this class <c>Target</c> means this position.</remarks>
    [Parameter]
    public new Vector3? Target { get; set; }

    /// <inheritdoc />
    private protected override bool ApplySource(bool fresh)
    {
        bool changed = false;
        if (!ReferenceEquals(Object.Map, Map))
        {
            Object.Map = Map;
            changed = true;
        }

        if (Changed(ref _shadowFocus, ShadowFocus, fresh))
        {
            Object.Shadow.Focus = _shadowFocus!.Value;
            changed = true;
        }

        if (Changed(ref _shadowAspect, ShadowAspect, fresh))
        {
            Object.Shadow.Aspect = _shadowAspect!.Value;
            changed = true;
        }


        if (Changed(ref _distance, Distance, fresh))
        {
            Object.Distance = _distance!.Value;
            changed = true;
        }

        if (Changed(ref _decay, Decay, fresh))
        {
            Object.Decay = _decay!.Value;
            changed = true;
        }

        if (Changed(ref _angle, Angle, fresh))
        {
            Object.Angle = _angle!.Value;
            changed = true;
        }

        if (Changed(ref _penumbra, Penumbra, fresh))
        {
            Object.Penumbra = _penumbra!.Value;
            changed = true;
        }

        if (Changed(ref _target, Target, fresh))
        {
            MoveTarget(Object.Target, _target!.Value);
            changed = true;
        }

        return changed;
    }
}
