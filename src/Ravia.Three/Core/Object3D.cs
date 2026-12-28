// Ported from three.js r186 (src/core/Object3D.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A4–A8): a managed class whose transform structs are exposed by ref (obj.Position.Set(...),
// obj.Position = (0, 0, 5), obj.Rotation.Y += 0.1f). Rotation and Quaternion stay in sync through snapshot
// reconciliation instead of three.js onChange callbacks (see Object3D.Transforms.cs). Partial files:
// Object3D.Transforms.cs (rotation sync, transforms, matrix updates, world queries) and Object3D.Hierarchy.cs
// (Add/Remove/Attach/Clear, traversal, lookups).
//
// Not ported: isObject3D (use `is`), EventDispatcher events ('added', 'removed', 'childadded', 'childremoved',
// 'dispose') and dispose(), toJSON, getObjectByProperty/getObjectsByProperty (JS-dynamic property lookup; use
// GetObjectById/GetObjectByName or Traverse), onBeforeRender/onAfterRender/onBeforeShadow/onAfterShadow (F1b
// renderer hooks), intersectsFrustum (renderer hook), raycast (Raycaster ships in M10d), animations (a glTF asset has them),
// customDepthMaterial/customDistanceMaterial (shadows, later milestone). userData and the tag are copied by
// reference (three.js deep-clones userData through JSON).

using System.Diagnostics.CodeAnalysis;

namespace Ravia.Three;

/// <summary>
/// The base class for most objects in three.js (three.js <c>Object3D</c>): a node of the scene graph with a local
/// transform (position, rotation/quaternion, scale), a world matrix and children.
/// </summary>
public partial class Object3D
{
    private static int s_nextId = -1;
    private static Vector3 s_defaultUp = new(0, 1, 0);

    private readonly ChildCollection _children = new();
    private string? _uuid;
    private ImportedName? _imported;
    private object? _tag;
    private Vector3 _up;
    private Vector3 _position;
    private Euler _rotation = new();
    private Quaternion _quaternion = new();
    private Vector3 _scale = new(1, 1, 1);
    private Vector3 _pivot;
    private bool _hasPivot;
    private Matrix4 _matrix = new();
    private Matrix4 _matrixWorld = new();
    private Matrix4 _modelViewMatrix = new();
    private Matrix3 _normalMatrix = new();
    private Layers _layers = new();

    /// <summary>Constructs a new 3D object with three.js defaults.</summary>
    public Object3D()
    {
        Id = Interlocked.Increment(ref s_nextId);
        _up = s_defaultUp;
        MatrixAutoUpdate = DefaultMatrixAutoUpdate;
        MatrixWorldAutoUpdate = DefaultMatrixWorldAutoUpdate;
    }

    /// <summary>
    /// The default <see cref="Up"/> direction copied into new objects (three.js <c>Object3D.DEFAULT_UP</c>, (0, 1, 0)).
    /// Returned by reference: <c>Object3D.DefaultUp.Set(0, 0, 1)</c> changes it process-wide.
    /// </summary>
    public static ref Vector3 DefaultUp => ref s_defaultUp;

    /// <summary>The default <see cref="MatrixAutoUpdate"/> for new objects (three.js <c>DEFAULT_MATRIX_AUTO_UPDATE</c>, true).</summary>
    public static bool DefaultMatrixAutoUpdate { get; set; } = true;

    /// <summary>The default <see cref="MatrixWorldAutoUpdate"/> for new objects (three.js <c>DEFAULT_MATRIX_WORLD_AUTO_UPDATE</c>, true).</summary>
    public static bool DefaultMatrixWorldAutoUpdate { get; set; } = true;

    /// <summary>The ID of the object (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The UUID of the object (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>The name of the object (default empty; not required to be unique).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The name three.js would give this object of a glTF file: sanitized, and unique within the file. Clips go by it while the
    /// object has the <see cref="Name"/> it had when this was set. Null at other times and for all other objects.
    /// </summary>
    internal string? ClipName
    {
        get => _imported is { } imported && string.Equals(imported.Name, Name, StringComparison.Ordinal) ? imported.ClipName : null;
        set => Import(value, isNode: false);
    }

    private sealed record ImportedName(string Name, string ClipName, bool IsNode);

    /// <summary>Sets <see cref="ClipName"/>.</summary>
    /// <param name="clipName">The name.</param>
    /// <param name="isNode">Whether three.js gives the object the name of its node instead, so that clips must not find it by this one
    /// while <see cref="StandsForParent"/> is set.</param>
    internal void Import(string? clipName, bool isNode) =>
        _imported = clipName == null && !isNode ? null : new ImportedName(Name, clipName ?? string.Empty, isNode);

    /// <summary>
    /// Whether this mesh, camera or light is all that its parent has, a node of a glTF file. In three.js it would be that node. Ends
    /// when the object gets another parent.
    /// </summary>
    internal bool StandsForParent { get; set; }

    /// <summary>Whether a path with this node name means the object. Also takes a UUID, but does not create one.</summary>
    internal bool Matches(string name) =>
        (!(StandsForParent && ClipName != null && _imported!.IsNode) && MatchesName(name)) || (_uuid != null && string.Equals(_uuid, name, StringComparison.Ordinal));

    private bool MatchesName(string name) => ClipName is { } clipName
        ? PropertyBinding.IsSanitized(name, clipName)
        : string.Equals(Name, name, StringComparison.Ordinal) || PropertyBinding.IsSanitized(Name, name);

    /// <summary>The type of the object (three.js <c>type</c>, e.g. <c>"Object3D"</c>, <c>"Mesh"</c>).</summary>
    public virtual string Type => "Object3D";

    /// <summary>The parent in the scene graph, or <see langword="null"/>. Change it with <see cref="Add(Object3D)"/>/<see cref="Remove(Object3D)"/>.</summary>
    public Object3D? Parent
    {
        get;
        private set
        {
            field = value;
            StandsForParent = false;
            if (value is not null) DetachedTarget = false;
        }
    }

    internal bool DetachedTarget { get; set; }
    internal virtual Object3D? TakeOwnedTarget() => null;

    internal static void RollbackTree(Object3D node)
    {
        if (node.TakeOwnedTarget() is { } target) RollbackTree(target);
        var items = node._children.Items;
        for (int i = items.Count - 1; i >= 0; i--) RollbackTree(items[i]);
        if (node is ICloneLeaseRoot root) root.RollbackClone();
    }

    internal void RollbackChildren(int count)
    {
        while (_children.Items.Count > count)
        {
            Object3D child = _children.Items[^1];
            Remove(child);
            RollbackTree(child);
        }
    }

    /// <summary>The child objects (read-only view; see <see cref="ChildCollection"/>).</summary>
    public ChildCollection Children => _children;

    /// <summary>The up direction, used by <see cref="LookAt(in Vector3)"/> (default <see cref="DefaultUp"/>). Returned by reference.</summary>
    public ref Vector3 Up => ref _up;

    /// <summary>The local position (default (0, 0, 0)). Returned by reference: <c>obj.Position.X = 1</c> works.</summary>
    public ref Vector3 Position => ref _position;

    /// <summary>The local scale (default (1, 1, 1)). Returned by reference.</summary>
    public ref Vector3 Scale => ref _scale;

    /// <summary>
    /// The pivot point the rotation and scale are applied around, in local space, or <see langword="null"/> (default)
    /// for the origin (three.js r186 <c>pivot</c>).
    /// </summary>
    public Vector3? Pivot
    {
        get => _hasPivot ? _pivot : null;
        set
        {
            _hasPivot = value.HasValue;
            _pivot = value.GetValueOrDefault();
        }
    }

    /// <summary>The local transform matrix. Returned by reference.</summary>
    public ref Matrix4 Matrix => ref _matrix;

    /// <summary>The world transform matrix (the local matrix combined with the parents' world matrices). Returned by reference.</summary>
    public ref Matrix4 MatrixWorld => ref _matrixWorld;

    /// <summary>The model-view matrix, written by the renderer (F1b). Returned by reference.</summary>
    public ref Matrix4 ModelViewMatrix => ref _modelViewMatrix;

    /// <summary>The normal matrix, written by the renderer (F1b). Returned by reference.</summary>
    public ref Matrix3 NormalMatrix => ref _normalMatrix;

    /// <summary>Whether the local matrix is recomputed from position/quaternion/scale every frame (default <see cref="DefaultMatrixAutoUpdate"/>).</summary>
    public bool MatrixAutoUpdate { get; set; }

    /// <summary>Whether the world matrix is recomputed automatically (default <see cref="DefaultMatrixWorldAutoUpdate"/>).</summary>
    public bool MatrixWorldAutoUpdate { get; set; }

    /// <summary>Whether the world matrix must be recomputed in the next <see cref="UpdateMatrixWorld"/>.</summary>
    public bool MatrixWorldNeedsUpdate { get; set; }

    /// <summary>The layers the object belongs to (default layer 0). Returned by reference.</summary>
    public ref Layers Layers => ref _layers;

    /// <summary>Whether the object is rendered (default <see langword="true"/>).</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Whether the object is rendered into shadow maps (default <see langword="false"/>; stored only in F1a).</summary>
    public bool CastShadow { get; set; }

    /// <summary>Whether the material receives shadows (default <see langword="false"/>; stored only in F1a).</summary>
    public bool ReceiveShadow { get; set; }

    /// <summary>Whether the object is frustum-culled before rendering (default <see langword="true"/>).</summary>
    public bool FrustumCulled { get; set; } = true;

    /// <summary>Overrides the default render sort order (default 0; lower renders first).</summary>
    public int RenderOrder { get; set; }

    /// <summary>Whether the object is static (three.js r186 <c>static</c>, a renderer optimisation hint; default <see langword="false"/>).</summary>
    public bool Static { get; set; }

    /// <summary>Custom user data (setup-time; three.js <c>userData</c>). Copied by reference by <see cref="Copy"/>.</summary>
    public object? UserData { get; set; }

    /// <summary>Attaches a reference-type tag to the object (one slot; replaces any previous tag; nothing boxes).</summary>
    public void SetTag<T>(T? value)
        where T : class => _tag = value;

    /// <summary>Returns the tag if one of type <typeparamref name="T"/> is attached.</summary>
    public bool TryGetTag<T>([NotNullWhen(true)] out T? value)
        where T : class
    {
        value = _tag as T;
        return value is not null;
    }

    /// <summary>Returns a clone of this object and, when <paramref name="recursive"/> is set, of its descendants (setup-time, allocates).</summary>
    public virtual Object3D Clone(bool recursive = true) => new Object3D().Copy(this, recursive);

    /// <summary>
    /// Copies the given object into this one (setup-time). When <paramref name="recursive"/> is set, clones of the
    /// source's children are added. Geometry/material references of subclasses are shared, like three.js.
    /// </summary>
    public virtual Object3D Copy(Object3D source, bool recursive = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        _imported = source._imported;
        _up = source._up;
        _position = source._position;
        source.EnsureQuaternion();
        _rotation.Order = source._rotation.Order;
        _quaternion = source._quaternion;
        MarkQuaternionWritten();
        _scale = source._scale;
        Pivot = source.Pivot;
        _matrix = source._matrix;
        _matrixWorld = source._matrixWorld;
        MatrixAutoUpdate = source.MatrixAutoUpdate;
        MatrixWorldAutoUpdate = source.MatrixWorldAutoUpdate;
        MatrixWorldNeedsUpdate = source.MatrixWorldNeedsUpdate;
        _layers.Mask = source._layers.Mask;
        Visible = source.Visible;
        CastShadow = source.CastShadow;
        ReceiveShadow = source.ReceiveShadow;
        FrustumCulled = source.FrustumCulled;
        RenderOrder = source.RenderOrder;
        Static = source.Static;
        UserData = source.UserData;
        _tag = source._tag;

        if (recursive)
        {
            List<Object3D> children = source._children.Items;
            if (ReferenceEquals(source, this)) throw new InvalidOperationException("Recursive self-copy.");
            int count = _children.Items.Count;
            _children.Items.EnsureCapacity(checked(count + children.Count));
            Object3D? pending = null;
            try
            {
                for (int i = 0; i < children.Count; i++)
                {
                    pending = children[i].Clone();
                    Add(pending);
                    pending.StandsForParent = children[i].StandsForParent;
                    pending = null;
                }
            }
            catch
            {
                if (pending is not null)
                {
                    pending.RemoveFromParent();
                    RollbackTree(pending);
                }

                RollbackChildren(count);
                throw;
            }
        }

        return this;
    }

    /// <summary>
    /// The geometry whose bounds represent this object for <see cref="Box3.ExpandByObject"/> and
    /// <see cref="Frustum.IntersectsObject"/> (three.js <c>object.geometry</c>), or <see langword="null"/>.
    /// </summary>
    internal virtual BufferGeometry? BoundsGeometry => null;

    /// <summary>Whether <see cref="LookAt(in Vector3)"/> points the local −Z axis at the target (cameras and lights) instead of +Z.</summary>
    protected virtual bool IsLookAtInverted => false;

    /// <inheritdoc />
    public override string ToString() => Name.Length == 0 ? $"{Type}#{Id}" : $"{Type}#{Id} '{Name}'";
}

/// <summary>Owned scene roots participate in clone rollback without a dependency on Addons.</summary>
internal interface ICloneLeaseRoot
{
    void RollbackClone();
}
