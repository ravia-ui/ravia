using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>The 15 Ravia.Three primitive geometries offered by the <see cref="ProjectedWireframes"/> picker.</summary>
public static class WireframeCatalog
{
    /// <summary>Number of catalog entries.</summary>
    public const int Count = 15;

    /// <summary>Picker labels, one per catalog entry.</summary>
    public static readonly string[] Names =
    [
        "Box", "Plane", "Sphere", "Cylinder", "Cone", "Circle", "Ring", "Torus", "TorusKnot", "Capsule",
        "Icosahedron", "Octahedron", "Tetrahedron", "Dodecahedron", "Polyhedron",
    ];

    /// <summary>Picker button test ids (static so rendering never formats strings).</summary>
    public static readonly string[] TestIds =
    [
        "shape-box", "shape-plane", "shape-sphere", "shape-cylinder", "shape-cone", "shape-circle", "shape-ring",
        "shape-torus", "shape-torusknot", "shape-capsule", "shape-icosahedron", "shape-octahedron",
        "shape-tetrahedron", "shape-dodecahedron", "shape-polyhedron",
    ];

    /// <summary>Catalog indices <c>0..14</c> for the picker loop.</summary>
    public static readonly int[] Indices = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14];

    // A cube (8 corners, 12 triangles) projected onto a sphere and subdivided once by PolyhedronGeometry.
    private static readonly float[] s_cubeVertices = [-1, -1, -1, 1, -1, -1, 1, 1, -1, -1, 1, -1, -1, -1, 1, 1, -1, 1, 1, 1, 1, -1, 1, 1];
    private static readonly int[] s_cubeIndices = [2, 1, 0, 0, 3, 2, 0, 4, 7, 7, 3, 0, 0, 1, 5, 5, 4, 0, 1, 2, 6, 6, 5, 1, 2, 3, 7, 7, 6, 2, 4, 5, 6, 6, 7, 4];

    /// <summary>Builds the geometry for <paramref name="index"/> (setup-time; allocates). Sphere, TorusKnot and Capsule use reduced segment counts.</summary>
    public static BufferGeometry Create(int index) => index switch
    {
        0 => new BoxGeometry(1.4f, 1.4f, 1.4f, 2, 2, 2),
        1 => new PlaneGeometry(1.8f, 1.8f, 6, 6),
        2 => new SphereGeometry(1, 24, 16),
        3 => new CylinderGeometry(0.8f, 0.8f, 1.6f, 24, 2),
        4 => new ConeGeometry(0.9f, 1.6f, 24, 2),
        5 => new CircleGeometry(1, 32),
        6 => new RingGeometry(0.5f, 1, 32, 2),
        7 => new TorusGeometry(0.9f, 0.35f, 12, 36),
        8 => new TorusKnotGeometry(0.8f, 0.25f, 64, 6),
        9 => new CapsuleGeometry(0.5f, 1, 4, 12, 1),
        10 => new IcosahedronGeometry(1, 1),
        11 => new OctahedronGeometry(1),
        12 => new TetrahedronGeometry(1),
        13 => new DodecahedronGeometry(1),
        14 => new PolyhedronGeometry(s_cubeVertices, s_cubeIndices, 1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };
}

/// <summary>
/// A geometry prepared for wireframe projection: vertices welded by position and a deduplicated edge list, both built
/// once at construction (setup-time). <see cref="Draw"/> poses the mesh, projects every welded vertex once through the
/// camera and emits one <c>DrawLine</c> per edge, capped at <see cref="MaxLines"/>, with 0 B of managed allocation.
/// </summary>
public sealed class WireframeModel
{
    /// <summary>Most lines drawn per frame (<c>FrameArena.MaxCanvasCommands</c> is 2,048 for the whole frame).</summary>
    public const int MaxLines = 1800;

    private const float FitRadius = 1.3f;
    private const float WeldQuantum = 1e-4f;

    private static readonly ColorToken s_frontColor = ColorToken.FromHexRgba(0x7DD3FCFFu);
    private static readonly ColorToken s_backColor = ColorToken.FromHexRgba(0x7DD3FC55u);

    private readonly float[] _positions;
    private readonly int[] _edges;
    private readonly float[] _screen;
    private readonly float[] _depth;
    private Matrix4 _modelView = new();

    /// <summary>Welds <paramref name="geometry"/> by position and collects its unique triangle edges (allocates).</summary>
    public WireframeModel(string name, BufferGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        Name = name;
        Geometry = geometry;
        BufferAttribute position = geometry.GetAttribute("position")
            ?? throw new ArgumentException("The geometry has no position attribute.", nameof(geometry));

        // Weld: equal (quantised) positions share one id, so seams, poles and per-face box vertices collapse.
        var weld = new Dictionary<(int, int, int), int>(position.Count);
        var remap = new int[position.Count];
        var welded = new List<float>(position.Count * 3);
        for (int i = 0; i < position.Count; i++)
        {
            float x = position.GetX(i), y = position.GetY(i), z = position.GetZ(i);
            var key = ((int)MathF.Round(x / WeldQuantum), (int)MathF.Round(y / WeldQuantum), (int)MathF.Round(z / WeldQuantum));
            if (!weld.TryGetValue(key, out int id))
            {
                id = weld.Count;
                weld.Add(key, id);
                welded.Add(x);
                welded.Add(y);
                welded.Add(z);
            }

            remap[i] = id;
        }

        // Unique edges from triangles: indexed geometries use index triples, non-indexed ones consecutive vertices.
        BufferAttribute? index = geometry.Index;
        int corners = index?.Count ?? position.Count;
        var seen = new HashSet<long>();
        var edges = new List<int>();
        int faces = 0;
        for (int t = 0; t + 2 < corners; t += 3)
        {
            int a = remap[Corner(index, t)], b = remap[Corner(index, t + 1)], c = remap[Corner(index, t + 2)];
            if (a == b || b == c || a == c)
            {
                continue; // degenerate after welding (pole fans, cone apex)
            }

            faces++;
            AddEdge(seen, edges, a, b);
            AddEdge(seen, edges, b, c);
            AddEdge(seen, edges, c, a);
        }

        _positions = [.. welded];
        _edges = [.. edges];
        VertexCount = weld.Count;
        EdgeCount = _edges.Length / 2;
        FaceCount = faces;
        _screen = new float[VertexCount * 2];
        _depth = new float[VertexCount];

        // Scale to a common radius so every primitive fills the canvas similarly.
        geometry.ComputeBoundingSphere();
        float radius = geometry.BoundingSphere is { } sphere && sphere.Radius > 0 ? sphere.Radius : 1;
        Mesh = new Mesh(geometry, new MeshBasicMaterial());
        Mesh.Scale.SetScalar(FitRadius / radius);
        Camera = new PerspectiveCamera(50, 1, 0.1f, 100);
        Camera.Position.Set(0, 0, 4);
        Camera.UpdateMatrixWorld();
    }

    /// <summary>Picker label of the geometry.</summary>
    public string Name { get; }

    /// <summary>The source geometry.</summary>
    public BufferGeometry Geometry { get; }

    /// <summary>The mesh rotated by the loop phase.</summary>
    public Mesh Mesh { get; }

    /// <summary>The camera at <c>(0, 0, 4)</c> looking down −Z.</summary>
    public PerspectiveCamera Camera { get; }

    /// <summary>Number of position-welded vertices.</summary>
    public int VertexCount { get; }

    /// <summary>Number of unique edges.</summary>
    public int EdgeCount { get; }

    /// <summary>Number of non-degenerate triangles after welding.</summary>
    public int FaceCount { get; }

    /// <summary>True when <see cref="EdgeCount"/> exceeds <see cref="MaxLines"/> and drawing is capped.</summary>
    public bool IsClipped => EdgeCount > MaxLines;

    /// <summary>Unique edges as welded vertex-id pairs <c>(a0, b0, a1, b1, …)</c>.</summary>
    public ReadOnlySpan<int> Edges => _edges;

    /// <summary>Last projected canvas-space vertex positions <c>(x0, y0, x1, y1, …)</c>.</summary>
    public ReadOnlySpan<float> ScreenPositions => _screen;

    /// <summary>
    /// Rotates the mesh by <paramref name="phase"/> (<c>[0, 1)</c>), projects the welded vertices into a
    /// <paramref name="width"/> × <paramref name="height"/> canvas and draws up to <see cref="MaxLines"/> edges (0 B).
    /// </summary>
    /// <returns>The number of lines emitted.</returns>
    public int Draw(ref CanvasDrawContext ctx, float width, float height, float phase)
    {
        Project(width, height, phase);
        int count = Math.Min(EdgeCount, MaxLines);
        for (int e = 0; e < count; e++)
        {
            int a = _edges[2 * e], b = _edges[(2 * e) + 1];
            bool front = _depth[a] + _depth[b] < 8f; // nearer than the origin (camera distance 4)
            ctx.DrawLine(_screen[2 * a], _screen[(2 * a) + 1], _screen[2 * b], _screen[(2 * b) + 1], front ? 1.5f : 1f, front ? s_frontColor : s_backColor);
        }

        return count;
    }

    /// <summary>Poses the mesh and camera for <paramref name="phase"/> and fills <see cref="ScreenPositions"/> (0 B).</summary>
    public void Project(float width, float height, float phase)
    {
        float turn = phase * MathF.Tau;
        Mesh.Rotation.Set(0.45f + (0.25f * MathF.Sin(turn)), turn, 0);
        Mesh.UpdateMatrixWorld();
        float aspect = height > 0 && width > 0 ? width / height : 1;
        Camera.Aspect = aspect;

        // Portrait viewports: widen the vertical FOV so the horizontal FOV stays 50° and the model is not cut off.
        Camera.Fov = aspect >= 1
            ? 50f
            : 2f * MathF.Atan(MathF.Tan(25f * MathUtils.DEG2RAD) / aspect) * MathUtils.RAD2DEG;
        Camera.UpdateProjectionMatrix();
        _modelView.MultiplyMatrices(Camera.MatrixWorldInverse, Mesh.MatrixWorld);

        for (int i = 0; i < VertexCount; i++)
        {
            var v = new Vector3(_positions[3 * i], _positions[(3 * i) + 1], _positions[(3 * i) + 2]);
            v.ApplyMatrix4(_modelView);
            _depth[i] = -v.Z;
            v.ApplyMatrix4(Camera.ProjectionMatrix);
            _screen[2 * i] = (v.X + 1) * 0.5f * width;
            _screen[(2 * i) + 1] = (1 - v.Y) * 0.5f * height;
        }
    }

    private static int Corner(BufferAttribute? index, int i) => index is null ? i : (int)index.GetX(i);

    private static void AddEdge(HashSet<long> seen, List<int> edges, int a, int b)
    {
        (int lo, int hi) = a < b ? (a, b) : (b, a);
        if (seen.Add(((long)lo << 32) | (uint)hi))
        {
            edges.Add(lo);
            edges.Add(hi);
        }
    }
}

/// <summary>
/// Canvas that redraws a <see cref="WireframeModel"/> every animation tick: the rotation comes from
/// <c>UseLoopPhase</c> (static under reduced motion), and the whole render path allocates 0 B.
/// </summary>
public sealed class WireframeCanvas : RaviaComponent
{
    private const uint LoopKey = 1u;
    private const uint CanvasKey = 2u;

    private static readonly Style s_canvasStyle = Style.Default with
    {
        FlexGrow = 1f,
        Width = Dimension.Percent(100f),
        MinHeight = Dimension.Px(220f),
        BorderRadius = Corners.All(12f),
        Overflow = OverflowMode.Clip,
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    /// <summary>The model to draw (built at selection time by the page).</summary>
    [Parameter]
    public WireframeModel? Model { get; set; }

    /// <summary>Lines emitted by the last render.</summary>
    public int LastLineCount { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float phase = b.UseLoopPhase(selfId, LoopKey, 16f);
        CanvasDrawContext ctx = b.BeginCanvas(in s_canvasStyle, out uint node, out float width, out float height, selfId.Value, CanvasKey);
        if (node != ElementNode.NoneIndex)
        {
            LastLineCount = Model is not null && width > 0f && height > 0f ? Model.Draw(ref ctx, width, height, phase) : 0;
            b.CommitCanvasCommands(node, ctx);
        }

        b.EndCanvas();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factories for the M10a wireframe route and the M10 route switcher.</summary>
public static class M10WireframePreviews
{
    /// <summary>Builds the projected-wireframes page (15 Ravia.Three primitives drawn with Canvas lines).</summary>
    [RaviaPreview(Name = "M10ProjectedWireframes", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateProjectedWireframes() => new ProjectedWireframes();

    /// <summary>Builds the M10 route switcher (pre-wave seams / projected wireframes / creating a scene / 1,000 meshes).</summary>
    [RaviaPreview(Name = "M10Routes", Group = "M10", Viewports = ["desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateRoutes() => new M10Routes();
}
