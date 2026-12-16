using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>Source indices and local winding normal. Single-material meshes use material index zero.</summary>
public readonly record struct TriangleFace(int A, int B, int C, Vector3 Normal, int MaterialIndex = 0);

/// <summary>A mesh hit. Point and distance are world-space. Normal is interpolated locally facing the ray.</summary>
public readonly record struct Intersection(
    Object3D Object, float Distance, Vector3 Point, int FaceIndex, TriangleFace Face,
    Vector3 Barycoord, Vector2? Uv, Vector2? Uv1, Vector3? Normal,
    int? InstanceId = null, GltfSourceIds? SourceIds = null);

/// <summary>World-space picking radius for the corresponding primitive.</summary>
public sealed class RaycasterThreshold
{
    /// <summary>Distance in world units. Defaults to one.</summary>
    public float Threshold { get; set; } = 1;
}

/// <summary>Settings reserved for line and point primitives. Mesh tests are exact.</summary>
public sealed class RaycasterParameters
{
    /// <summary>Line picking settings.</summary>
    public RaycasterThreshold Line { get; } = new();

    /// <summary>Point picking settings.</summary>
    public RaycasterThreshold Points { get; } = new();
}

/// <summary>Owner-thread mesh picking against current world matrices. Update matrices before querying.</summary>
/// <remarks>Target overloads append, then stably order all hits. Reserve list capacity for allocation-free queries.</remarks>
public sealed partial class Raycaster : IDisposable
{
    private Layers _layers = new();

    /// <summary>Current normalized world ray.</summary>
    public Ray Ray { get; private set; } = new(default, new Vector3(0, 0, -1));

    /// <summary>Inclusive minimum world distance.</summary>
    public float Near { get; set; }

    /// <summary>Inclusive maximum world distance.</summary>
    public float Far { get; set; } = float.PositiveInfinity;

    /// <summary>Last camera passed to SetFromCamera.</summary>
    public Camera? Camera { get; private set; }

    /// <summary>Filter objects independently of ancestor layers and visibility.</summary>
    public ref Layers Layers => ref _layers;

    /// <summary>Per-primitive options.</summary>
    public RaycasterParameters Params { get; } = new();

    /// <summary>Sets the world ray, normalizing a finite nonzero direction.</summary>
    public void Set(in Vector3 origin, in Vector3 direction)
    {
        float scale = MathF.Max(MathF.Abs(direction.X), MathF.Max(MathF.Abs(direction.Y), MathF.Abs(direction.Z)));
        if (!Finite(origin) || !Finite(direction) || scale == 0)
        {
            throw new ArgumentException("Expected a finite ray with nonzero direction.");
        }

        Vector3 unit = new(direction.X / scale, direction.Y / scale, direction.Z / scale);
        unit.Normalize();
        Ray = new Ray(origin, unit);
    }

    /// <summary>Sets a camera ray from normalized device coordinates, with positive Y upwards.</summary>
    public void SetFromCamera(in Vector2 ndc, Camera camera)
    {
        Vector3 origin = default;
        Vector3 direction = new(ndc.X, ndc.Y, .5f);
        if (camera is PerspectiveCamera)
        {
            origin.SetFromMatrixPosition(camera.MatrixWorld);
            direction.Unproject(camera).Sub(origin);
        }
        else if (camera is OrthographicCamera)
        {
            origin.ApplyMatrix4(camera.ProjectionMatrix);
            origin.Set(ndc.X, ndc.Y, origin.Z).Unproject(camera);
            direction.Set(0, 0, -1).TransformDirection(camera.MatrixWorld);
        }
        else
        {
            throw new ArgumentException("Expected a perspective or orthographic camera.", nameof(camera));
        }

        Set(origin, direction);
        Camera = camera;
    }

    /// <summary>Allocates a new list of intersections.</summary>
    public List<Intersection> IntersectObject(Object3D root, bool recursive = true) => IntersectObject(root, recursive, []);

    /// <summary>Allocates a new list of intersections in stable distance order.</summary>
    public List<Intersection> IntersectObjects(ReadOnlySpan<Object3D> roots, bool recursive = true) => IntersectObjects(roots, recursive, []);

    /// <summary>Appends hits to target and sorts it, retaining discovery order for ties.</summary>
    public List<Intersection> IntersectObject(Object3D root, bool recursive, List<Intersection> target)
    {
        Validate(target);
        Visit(root, recursive, target);
        return Sort(target);
    }

    /// <summary>Appends hits in root and child order and sorts target by distance.</summary>
    public List<Intersection> IntersectObjects(ReadOnlySpan<Object3D> roots, bool recursive, List<Intersection> target)
    {
        Validate(target);
        foreach (Object3D root in roots)
        {
            Visit(root, recursive, target);
        }

        return Sort(target);
    }

    private void Validate(List<Intersection> target)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(target);
        if (!float.IsFinite(Near) || Near < 0 || !(Far >= Near))
        {
            throw new InvalidOperationException("Require finite Near and 0 <= Near <= Far.");
        }
    }

    private void Visit(Object3D root, bool recursive, List<Intersection> target)
    {
        if (root is Mesh mesh && _layers.Test(root.Layers))
        {
            Pick(mesh, target);
        }

        if (recursive)
        {
            foreach (Object3D child in root.Children.Items)
            {
                Visit(child, true, target);
            }
        }
    }

    private static List<Intersection> Sort(List<Intersection> hits)
    {
        for (int i = 1; i < hits.Count; i++)
        {
            Intersection hit = hits[i];
            int j = i;
            while (j > 0 && hits[j - 1].Distance > hit.Distance)
            {
                hits[j] = hits[j - 1];
                --j;
            }

            if (j != i)
            {
                hits[j] = hit;
            }
        }

        return hits;
    }
}
