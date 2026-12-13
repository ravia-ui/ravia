// Ported from three.js r186 (src/objects/Mesh.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A9: a single Material (multi-material arrays arrive in M10b). Not ported yet: morphTargetDictionary/
// morphTargetInfluences/updateMorphTargets and the morph part of getVertexPosition (M10b), raycast (Raycaster ships
// in M10d), isMesh (use `is Mesh`), toJSON. Copy/Clone share the geometry and material references, like three.js.

namespace Ravia.Three;

/// <summary>A triangle-based polygon mesh: a geometry drawn with a material (three.js <c>Mesh</c>).</summary>
public class Mesh : Object3D
{
    private BufferGeometry _geometry;
    private Material _material;

    /// <summary>
    /// Constructs a mesh. A <see langword="null"/> geometry becomes a new empty <see cref="BufferGeometry"/> and a
    /// <see langword="null"/> material a new <see cref="MeshBasicMaterial"/> (three.js defaults).
    /// </summary>
    public Mesh(BufferGeometry? geometry = null, Material? material = null)
    {
        _geometry = geometry ?? new BufferGeometry();
        _material = material ?? new MeshBasicMaterial();
    }

    /// <inheritdoc />
    public override string Type => "Mesh";

    /// <summary>The geometry (shared by reference; several meshes may use one geometry).</summary>
    public BufferGeometry Geometry
    {
        get => _geometry;
        set => _geometry = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The material (shared by reference; several meshes may use one material).</summary>
    public Material Material
    {
        get => _material;
        set => _material = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The number of instances (three.js r186 <c>count</c>; 1 for a plain mesh).</summary>
    public int Count { get; set; } = 1;

    internal override BufferGeometry? BoundsGeometry => _geometry;

    /// <summary>Writes the local-space position of the vertex at <paramref name="index"/> into <paramref name="target"/> (morph targets arrive in M10b).</summary>
    /// <exception cref="InvalidOperationException">The geometry has no <c>position</c> attribute.</exception>
    public ref Vector3 GetVertexPosition(int index, ref Vector3 target)
    {
        BufferAttribute position = _geometry.GetAttribute("position")
            ?? throw new InvalidOperationException("THREE.Mesh.GetVertexPosition: the geometry has no position attribute.");
        return ref target.FromBufferAttribute(position, index);
    }

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is Mesh mesh)
        {
            _material = mesh._material;
            _geometry = mesh._geometry;
        }

        return this;
    }

    /// <inheritdoc />
    public override Mesh Clone(bool recursive = true) => (Mesh)new Mesh(_geometry, _material).Copy(this, recursive);
}
