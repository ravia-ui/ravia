using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// <c>&lt;Mesh&gt;</c> (R3F <c>&lt;mesh&gt;</c>): a <see cref="THREE.Mesh"/> attached to the enclosing element. A child geometry or
/// material element sets its geometry/material; otherwise the <see cref="Geometry"/>/<see cref="Material"/>
/// parameters (yours, never disposed), else three.js's defaults (an empty <see cref="BufferGeometry"/> and a
/// <see cref="THREE.MeshBasicMaterial"/>).
/// </summary>
public sealed class Mesh : Object3DElement
{
    private const uint ObjectCascadeCallSite = 1u;
    private const uint MeshCascadeCallSite = 2u;

    private readonly BufferGeometry _defaultGeometry;
    private readonly Material _defaultMaterial;
    private bool _unmounted;
    private BufferGeometry? _childGeometry;
    private Material? _childMaterial;

    /// <summary>Creates the element and its mesh.</summary>
    public Mesh()
    {
        Object = new THREE.Mesh();
        _defaultGeometry = Object.Geometry;
        _defaultMaterial = Object.Material;
    }

    /// <summary>The mesh (R3F <c>ref.current</c>).</summary>
    public THREE.Mesh Object { get; }

    /// <summary>A geometry you own (R3F <c>geometry</c> prop); a child geometry element takes precedence.</summary>
    [Parameter]
    public BufferGeometry? Geometry { get; set; }

    /// <summary>A material you own (R3F <c>material</c> prop); a child material element takes precedence.</summary>
    [Parameter]
    public Material? Material { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => Object;

    /// <inheritdoc />
    private protected override bool IsAccessible => true;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (!ChildContent.HasValue)
        {
            return;
        }

        Object3D target = Object;
        Mesh self = this;
        using CascadingValueScope<Object3D> objectScope = b.PushCascadingValue(selfId, ObjectCascadeCallSite, 0u, in target, isFixed: true);
        using CascadingValueScope<Mesh> meshScope = b.PushCascadingValue(selfId, MeshCascadeCallSite, 0u, in self, isFixed: true);
        ChildContent.Invoke(ref b);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        base.OnUnmount();
        _unmounted = true;
        _defaultGeometry.Dispose();
        _defaultMaterial.Dispose();
    }

    /// <summary>A child geometry element attaches (or replaces) its geometry.</summary>
    internal void SetChildGeometry(BufferGeometry geometry)
    {
        _childGeometry = geometry;
        ApplyGeometry();
        InvalidateCanvas();
    }

    /// <summary>A child geometry element detaches; the mesh goes back to the parameter or the default.</summary>
    internal void ClearChildGeometry(BufferGeometry geometry)
    {
        if (ReferenceEquals(_childGeometry, geometry))
        {
            _childGeometry = null;
            ApplyGeometry();
            InvalidateCanvas();
        }
    }

    /// <summary>A child material element attaches (or replaces) its material.</summary>
    internal void SetChildMaterial(Material material)
    {
        _childMaterial = material;
        ApplyMaterial();
        InvalidateCanvas();
    }

    /// <summary>A child material element detaches; the mesh goes back to the parameter or the default.</summary>
    internal void ClearChildMaterial(Material material)
    {
        if (ReferenceEquals(_childMaterial, material))
        {
            _childMaterial = null;
            ApplyMaterial();
            InvalidateCanvas();
        }
    }

    /// <inheritdoc />
    private protected override bool ApplyElementParameters(bool fresh) => ApplyGeometry() | ApplyMaterial();

    private bool ApplyGeometry()
    {
        if (_unmounted)
        {
            // A sibling element unmounting after the mesh: leave the detached mesh alone (defaults are disposed).
            return false;
        }

        BufferGeometry geometry = _childGeometry ?? Geometry ?? _defaultGeometry;
        if (ReferenceEquals(Object.Geometry, geometry))
        {
            return false;
        }

        Object.Geometry = geometry;
        return true;
    }

    private bool ApplyMaterial()
    {
        if (_unmounted)
        {
            // A sibling element unmounting after the mesh: leave the detached mesh alone (defaults are disposed).
            return false;
        }

        Material material = _childMaterial ?? Material ?? _defaultMaterial;
        if (ReferenceEquals(Object.Material, material))
        {
            return false;
        }

        Object.Material = material;
        return true;
    }
}

/// <summary><c>&lt;Group&gt;</c> (R3F <c>&lt;group&gt;</c>): a <see cref="THREE.Group"/> that its child elements attach to.</summary>
public sealed class Group : Object3DElement
{
    /// <summary>The group (R3F <c>ref.current</c>).</summary>
    public THREE.Group Object { get; } = new();

    /// <inheritdoc />
    protected override Object3D? Target => Object;
}

/// <summary>
/// <c>&lt;Primitive Object="@obj" /&gt;</c> (R3F <c>&lt;primitive object={obj} /&gt;</c>): attaches an object you created (a loaded
/// model, an imperative subtree). It is never disposed; swapping <see cref="Object"/> moves the element's children
/// to the new object.
/// </summary>
public sealed class Primitive : Object3DElement
{
    /// <summary>The object to attach (required).</summary>
    [Parameter]
    public Object3D? Object { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => Object;

    /// <inheritdoc />
    private protected override bool TargetCanChange => true;

    /// <inheritdoc />
    private protected override bool IsAccessible => true;
}
