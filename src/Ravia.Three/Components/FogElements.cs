using System.Diagnostics;
using System.Runtime.CompilerServices;
using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// Base of the fog elements (<c>&lt;Fog Color="white" Near="10" Far="40" /&gt;</c>, R3F
/// <c>&lt;fog attach="fog" args={['white', 10, 40]} /&gt;</c>). Placed directly inside <c>&lt;ThreeCanvas&gt;</c>, it sets
/// <see cref="Scene.Fog"/>, copies changed parameters, and on unmount restores the previous fog and disposes nothing
/// it does not own.
/// </summary>
/// <typeparam name="TFog">The fog class.</typeparam>
public abstract class FogElement<TFog> : RaviaComponent, FogLinks.ILink
    where TFog : FogBase
{
    private Scene? _scene;
    private FogBase? _previous;
    private ThreeState? _state;
    private Object3D? _parent;
    private Color? _color;
    private bool _applied;
    private bool _warned;

    /// <summary>Creates the element around its fog.</summary>
    private protected FogElement(TFog fog) => Object = fog;

    /// <summary>The fog (R3F <c>ref.current</c>).</summary>
    public TFog Object { get; }

    /// <inheritdoc />
    FogBase FogLinks.ILink.Fog => Object;

    /// <inheritdoc />
    FogBase? FogLinks.ILink.Previous
    {
        get => _previous;
        set => _previous = value;
    }

    /// <summary><c>fog.color</c> (linear working colour); <see langword="null"/> keeps the value (white).</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(name: null, out Object3D? parent);
        _ = b.TryReadCascadingValue(name: null, out ThreeState? state);
        bool changed = !ReferenceEquals(parent, _parent) || !ReferenceEquals(state, _state);
        _parent = parent;
        _state = state;
        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        bool fresh = !_applied;
        _applied = true;
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Object.Color = _color!.Value;
            changed = true;
        }

        changed |= ApplyOwn(fresh);
        changed |= SyncScene();
        if (changed && _state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Release();
        if (_state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }

        _state = null;
        base.OnUnmount();
    }

    /// <summary>Copies the fog's own changed parameters; returns whether anything changed.</summary>
    private protected abstract bool ApplyOwn(bool fresh);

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

    private bool SyncScene()
    {
        Scene? scene = _parent as Scene;
        if (ReferenceEquals(scene, _scene))
        {
            return false;
        }

        Release();
        if (scene is null)
        {
            if (!_warned)
            {
                _warned = true;
                Debug.WriteLine($"THREE.{GetType().Name}: a fog element must be directly inside <ThreeCanvas>; nothing is attached.");
            }

            return false;
        }

        _scene = scene;
        _previous = scene.Fog;
        scene.Fog = Object;
        FogLinks.Add(scene, this);
        return true;
    }

    private void Release()
    {
        if (_scene is { } scene)
        {
            if (ReferenceEquals(scene.Fog, Object))
            {
                scene.Fog = _previous;
            }

            // A fog element that mounted after this one (e.g. swapping <Fog> for <FogExp2>) captured this fog as its
            // previous one: hand it this element's previous fog instead, so its unmount never restores a dead fog.
            FogLinks.Remove(scene, this, _previous);
        }

        _scene = null;
        _previous = null;
    }
}

/// <summary><c>&lt;Fog&gt;</c> (R3F <c>&lt;fog attach="fog" /&gt;</c>): linear fog between <see cref="Near"/> and <see cref="Far"/>.</summary>
public sealed class Fog : FogElement<THREE.Fog>
{
    private float? _near;
    private float? _far;

    /// <summary>Creates the element and its fog.</summary>
    public Fog()
        : base(new THREE.Fog(new Color(1, 1, 1)))
    {
    }

    /// <summary><c>fog.near</c>; <see langword="null"/> keeps the value (1).</summary>
    [Parameter]
    public float? Near { get; set; }

    /// <summary><c>fog.far</c>; <see langword="null"/> keeps the value (1000).</summary>
    [Parameter]
    public float? Far { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _near, Near, fresh))
        {
            Object.Near = _near!.Value;
            changed = true;
        }

        if (Changed(ref _far, Far, fresh))
        {
            Object.Far = _far!.Value;
            changed = true;
        }

        return changed;
    }
}

/// <summary><c>&lt;FogExp2&gt;</c> (R3F <c>&lt;fogExp2 attach="fog" /&gt;</c>): exponential-squared fog.</summary>
public sealed class FogExp2 : FogElement<THREE.FogExp2>
{
    private float? _density;

    /// <summary>Creates the element and its fog.</summary>
    public FogExp2()
        : base(new THREE.FogExp2(new Color(1, 1, 1)))
    {
    }

    /// <summary><c>fog.density</c>; <see langword="null"/> keeps the value (0.00025).</summary>
    [Parameter]
    public float? Density { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        if (Changed(ref _density, Density, fresh))
        {
            Object.Density = _density!.Value;
            return true;
        }

        return false;
    }
}

/// <summary>The fog elements attached to each scene, so a released element can re-link the one that captured it.</summary>
internal static class FogLinks
{
    private static readonly ConditionalWeakTable<Scene, List<ILink>> Links = [];

    internal interface ILink
    {
        FogBase Fog { get; }

        FogBase? Previous { get; set; }
    }

    internal static void Add(Scene scene, ILink link) => Links.GetOrCreateValue(scene).Add(link);

    internal static void Remove(Scene scene, ILink link, FogBase? previous)
    {
        if (!Links.TryGetValue(scene, out List<ILink>? links))
        {
            return;
        }

        _ = links.Remove(link);
        foreach (ILink other in links)
        {
            if (ReferenceEquals(other.Previous, link.Fog))
            {
                other.Previous = previous;
            }
        }
    }
}
