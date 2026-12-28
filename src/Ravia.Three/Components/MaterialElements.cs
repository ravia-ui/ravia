using System.Diagnostics;
using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// Base of the material elements (<c>&lt;MeshBasicMaterial Color="orange" /&gt;</c>, R3F <c>&lt;meshBasicMaterial color="orange" /&gt;</c>).
/// Adds no layout node: it creates its material once, sets it on the enclosing <c>&lt;Mesh&gt;</c> (or primitive mesh),
/// copies only the parameters that changed (a <see langword="null"/> parameter leaves the material's current value: the r186 default until something set it) without
/// recreating the material, and disposes it on unmount.
/// </summary>
/// <typeparam name="TMaterial">The material class.</typeparam>
public abstract partial class MaterialElement<TMaterial> : RaviaComponent
    where TMaterial : Material, new()
{
    private THREE.Mesh? _target;
    private Mesh? _targetElement;
    private Material? _previous;
    private ThreeState? _state;
    private Object3D? _parent;
    private Mesh? _meshElement;
    private bool _warned;
    private bool _applied;
    private Side? _side;
    private bool? _transparent;
    private float? _opacity;
    private bool? _depthTest;
    private bool? _depthWrite;
    private bool? _visible;
    private float? _alphaTest;
    private bool? _vertexColors;
    private string? _name;

    /// <summary>How changes of colours, opacity, emissive intensity, roughness and metalness are shown.</summary>
    [Parameter]
    public Motion3D Motion { get; set; }

    /// <summary>The material (R3F <c>ref.current</c>).</summary>
    public TMaterial Object { get; } = new();

    /// <summary><c>material.side</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public Side? Side { get; set; }

    /// <summary><c>material.transparent</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Transparent { get; set; }

    /// <summary><c>material.opacity</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? Opacity { get; set; }

    /// <summary><c>material.depthTest</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? DepthTest { get; set; }

    /// <summary><c>material.depthWrite</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? DepthWrite { get; set; }

    /// <summary><c>material.visible</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Visible { get; set; }

    /// <summary><c>material.alphaTest</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public float? AlphaTest { get; set; }

    /// <summary><c>material.vertexColors</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? VertexColors { get; set; }

    /// <summary><c>material.name</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public string? Name { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(name: null, out Object3D? parent);
        _ = b.TryReadCascadingValue(name: null, out ThreeState? state);
        _ = b.TryReadCascadingValue(name: null, out Mesh? meshElement);
        bool changed = !ReferenceEquals(parent, _parent) || !ReferenceEquals(state, _state) || !ReferenceEquals(meshElement, _meshElement);
        _parent = parent;
        _state = state;
        _meshElement = meshElement;
        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        bool fresh = !_applied;
        _applied = true;
        bool changed = ApplyBase(fresh) | ApplyOwn(fresh) | ApplyMaps(fresh) | ApplyEnvironment(fresh);
        changed |= SyncTarget();
        if (changed && _state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Release();
        _state?.StopMotion(Object);
        Object.Dispose();
        if (_state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }

        _state = null;
        base.OnUnmount();
    }

    /// <summary>Copies the material's own changed parameters; returns whether anything changed.</summary>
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

    /// <summary>Shows a new number, with <see cref="Motion"/> unless the element is new.</summary>
    private protected void Place(AnimatedKind kind, float value, bool fresh) =>
        ThreeState.Place(_state, AnimatedProperty.Of(Object, kind), [value], Motion, fresh);

    /// <summary>Shows a new colour, with <see cref="Motion"/> unless the element is new.</summary>
    private protected void Place(AnimatedKind kind, Color value, bool fresh) =>
        ThreeState.Place(_state, AnimatedProperty.Of(Object, kind), [value.R, value.G, value.B], Motion, fresh);

    private bool ApplyBase(bool fresh)
    {
        TMaterial m = Object;
        bool changed = false;
        if (ChangedEnum(ref _side, Side, fresh))
        {
            m.Side = _side!.Value;
            changed = true;
        }

        if (Changed(ref _transparent, Transparent, fresh))
        {
            m.Transparent = _transparent!.Value;
            changed = true;
        }

        if (Changed(ref _opacity, Opacity, fresh))
        {
            Place(AnimatedKind.Opacity, _opacity!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _depthTest, DepthTest, fresh))
        {
            m.DepthTest = _depthTest!.Value;
            changed = true;
        }

        if (Changed(ref _depthWrite, DepthWrite, fresh))
        {
            m.DepthWrite = _depthWrite!.Value;
            changed = true;
        }

        if (Changed(ref _visible, Visible, fresh))
        {
            m.Visible = _visible!.Value;
            changed = true;
        }

        if (Changed(ref _alphaTest, AlphaTest, fresh))
        {
            m.AlphaTest = _alphaTest!.Value;
            changed = true;
        }

        if (Changed(ref _vertexColors, VertexColors, fresh))
        {
            m.VertexColors = _vertexColors!.Value;
            changed = true;
        }

        if ((fresh || !string.Equals(_name, Name, StringComparison.Ordinal)) && Name is not null)
        {
            m.Name = Name;
            changed = true;
        }

        _name = Name;
        return changed;
    }

    private static bool ChangedEnum(ref Side? last, Side? next, bool fresh)
    {
        if (!fresh && last == next)
        {
            return false;
        }

        last = next;
        return next.HasValue;
    }

    private bool SyncTarget()
    {
        THREE.Mesh? target = _parent as THREE.Mesh;
        Mesh? element = _meshElement is { } m && ReferenceEquals(m.Object, target) ? m : null;
        if (ReferenceEquals(target, _target) && ReferenceEquals(element, _targetElement))
        {
            return false;
        }

        Release();
        if (target is null)
        {
            if (!_warned)
            {
                _warned = true;
                Debug.WriteLine($"THREE.{GetType().Name}: a material element must be inside a <Mesh> (or a primitive mesh); nothing is attached.");
            }

            return false;
        }

        _target = target;
        _targetElement = element;
        if (element is not null)
        {
            element.SetChildMaterial(Object);
        }
        else
        {
            _previous = target.Material;
            target.Material = Object;
        }

        return true;
    }

    private void Release()
    {
        if (_targetElement is { } element)
        {
            element.ClearChildMaterial(Object);
        }
        else if (_target is { } target && ReferenceEquals(target.Material, Object) && _previous is { IsDisposed: false } previous)
        {
            target.Material = previous;
        }

        _target = null;
        _targetElement = null;
        _previous = null;
    }
}

/// <summary><c>&lt;MeshBasicMaterial&gt;</c> (R3F <c>&lt;meshBasicMaterial&gt;</c>): an unlit <see cref="THREE.MeshBasicMaterial"/>.</summary>
public sealed partial class MeshBasicMaterial : MaterialElement<THREE.MeshBasicMaterial>
{
    private bool? _fog;
    private Color? _color;
    private bool? _wireframe;

    /// <summary><c>material.color</c> (<c>Color="orange"</c>, <c>Color="@0xff8800"</c>); <see langword="null"/> leaves the current colour (white by default).</summary>
    [Parameter]
    public Color? Color { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value (true).</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _color, Color, fresh))
        {
            Place(AnimatedKind.Color, _color!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        return changed;
    }
}

/// <summary><c>&lt;MeshNormalMaterial&gt;</c> (R3F <c>&lt;meshNormalMaterial&gt;</c>): colours faces by their normals.</summary>
public sealed partial class MeshNormalMaterial : MaterialElement<THREE.MeshNormalMaterial>
{
    private bool? _fog;
    private bool? _flatShading;
    private bool? _wireframe;

    /// <summary><c>material.flatShading</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? FlatShading { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <summary><c>material.fog</c> (scene fog applies); <see langword="null"/> keeps the value (true).</summary>
    [Parameter]
    public bool? Fog { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if (Changed(ref _flatShading, FlatShading, fresh))
        {
            Object.FlatShading = _flatShading!.Value;
            changed = true;
        }

        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        if (Changed(ref _fog, Fog, fresh))
        {
            Object.Fog = _fog!.Value;
            changed = true;
        }

        return changed;
    }
}

/// <summary><c>&lt;MeshDepthMaterial&gt;</c> (R3F <c>&lt;meshDepthMaterial&gt;</c>): shades by depth (<see cref="DepthPacking.Basic"/>).</summary>
public sealed partial class MeshDepthMaterial : MaterialElement<THREE.MeshDepthMaterial>
{
    private bool? _wireframe;
    private DepthPacking? _depthPacking;

    /// <summary><c>material.depthPacking</c>; <see langword="null"/> keeps <see cref="DepthPacking.Basic"/>.</summary>
    [Parameter]
    public DepthPacking? DepthPacking { get; set; }

    /// <summary><c>material.wireframe</c>; <see langword="null"/> keeps the value.</summary>
    [Parameter]
    public bool? Wireframe { get; set; }

    /// <inheritdoc />
    private protected override bool ApplyOwn(bool fresh)
    {
        bool changed = false;
        if ((fresh || _depthPacking != DepthPacking) && DepthPacking is { } packing)
        {
            Object.DepthPacking = packing;
            changed = true;
        }

        _depthPacking = DepthPacking;
        if (Changed(ref _wireframe, Wireframe, fresh))
        {
            Object.Wireframe = _wireframe!.Value;
            changed = true;
        }

        return changed;
    }
}
