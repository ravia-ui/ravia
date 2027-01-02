using Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// Renderer stress scene (plan F1b B13): 1,000 <see cref="MeshNormalMaterial"/> boxes in a 10×10×10 grid sharing one
/// geometry and one material, a slowly spinning group and an orbiting camera. The overlay shows the live
/// <see cref="RendererInfo"/> counters (draw calls, frustum-culled objects, effective MSAA samples and pixel ratio,
/// scene-target MiB and the budget-ladder state). The animation loop is a static lambda (0 B per frame) and the
/// overlay text is formatted into the frame arena; it is refreshed a few times per second (every
/// <see cref="StatsInterval"/> loop ticks), not every frame.
/// </summary>
public partial class StressThousandMeshes
{
    /// <summary>Boxes per grid axis (10³ = 1,000 meshes).</summary>
    public const int GridSize = 10;

    /// <summary>Loop ticks between overlay refreshes (about four per second at 60 Hz).</summary>
    public const int StatsInterval = 15;

    private const float Spacing = 1.5f;
    private const float OrbitRadius = 11f;
    private const float MiB = 1024f * 1024f;

    private readonly Scene _scene = new();
    private readonly Group _grid = new();
    private readonly PerspectiveCamera _camera = new(55, 1, 0.1f, 100);
    private readonly WebGPURenderer _renderer;
    private readonly BoxGeometry _geometry = new(0.7f, 0.7f, 0.7f);
    private readonly MeshNormalMaterial _material = new();
    private float _orbit;
    private long _ticks;
    private long _drawCalls;
    private long _culled;
    private int _sampleCount;
    private float _pixelRatio;
    private float _targetMiB;
    private bool _degraded;
    private bool _overBudget;

    /// <summary>Builds the grid and starts the animation loop.</summary>
    [RaviaActivator]
    public StressThousandMeshes()
        : this(null)
    {
    }

    /// <summary>Builds the grid with an optional per-renderer scene-target cap (tests force the budget ladder).</summary>
    /// <param name="maxTargetBytes">Per-renderer target budget in bytes, or <see langword="null"/> for the process budget only.</param>
    public StressThousandMeshes(long? maxTargetBytes)
    {
        _renderer = new WebGPURenderer(new WebGPURendererParameters { Antialias = true, MaxTargetBytes = maxTargetBytes });
        float offset = (GridSize - 1) * Spacing * 0.5f;
        for (int x = 0; x < GridSize; x++)
        {
            for (int y = 0; y < GridSize; y++)
            {
                for (int z = 0; z < GridSize; z++)
                {
                    var mesh = new Mesh(_geometry, _material);
                    mesh.Position.Set((x * Spacing) - offset, (y * Spacing) - offset, (z * Spacing) - offset);
                    _grid.Add(mesh);
                }
            }
        }

        _scene.Add(_grid);
        PlaceCamera();
        _renderer.SetAnimationLoop(this, static (self, _) => self.Tick());
    }

    /// <summary>The group holding the 1,000 boxes.</summary>
    public Group Grid => _grid;

    /// <summary>The renderer shown by the page's <see cref="ThreeView"/>.</summary>
    public WebGPURenderer Renderer => _renderer;

    /// <summary>The orbiting camera.</summary>
    public PerspectiveCamera Camera => _camera;

    /// <summary>Animation-loop ticks so far.</summary>
    public long Ticks => _ticks;

    /// <summary>Draw calls shown by the overlay (last refresh).</summary>
    public long ShownDrawCalls => _drawCalls;

    /// <summary>Frustum-culled objects shown by the overlay (last refresh).</summary>
    public long ShownCulled => _culled;

    /// <summary>Effective MSAA sample count shown by the overlay (last refresh).</summary>
    public int ShownSampleCount => _sampleCount;

    /// <summary>Whether the overlay shows a budget-ladder step (last refresh).</summary>
    public bool ShownDegraded => _degraded;

    /// <summary>Whether the overlay shows the over-budget floor (last refresh).</summary>
    public bool ShownOverBudget => _overBudget;

    private string Status => _renderer.IsAvailable
        ? "WebGPURenderer → native wgpu: 1,000 meshes, one shared BoxGeometry + MeshNormalMaterial, frustum culling, scene targets under the F3 budget."
        : "Ravia.Three renderer unavailable (native engine missing): the scene updates but nothing is drawn.";

    private string BudgetSuffix => _overBudget ? " · over budget (floor)" : _degraded ? " · degraded" : string.Empty;

    /// <summary>Stops the loop and releases the renderer and the shared GPU resources.</summary>
    public void Dispose()
    {
        _renderer.SetAnimationLoop(null);
        _geometry.Dispose();
        _material.Dispose();
        _renderer.Dispose();
    }

    private void Tick()
    {
        _grid.Rotation.Y += 0.002f;
        _grid.Rotation.X += 0.001f;
        _orbit += 0.003f;
        PlaceCamera();
        _renderer.Render(_scene, _camera);
        if (_ticks++ % StatsInterval == 0)
        {
            RefreshStats();
        }
    }

    private void PlaceCamera()
    {
        _camera.Position.Set(MathF.Sin(_orbit) * OrbitRadius, 4f, MathF.Cos(_orbit) * OrbitRadius);
        _camera.LookAt(0, 0, 0);
    }

    private void RefreshStats()
    {
        RendererRenderInfo render = _renderer.Info.Render;
        _drawCalls = render.DrawCalls;
        _culled = render.Culled;
        _sampleCount = render.SampleCount;
        _pixelRatio = render.PixelRatio;
        _targetMiB = render.TargetBytes / MiB;
        _degraded = render.Degraded;
        _overBudget = render.OverBudget;
        StateHasChanged();
    }
}

/// <summary>Compile-time <c>[RaviaPreview]</c> factory for the 1,000-mesh stress route.</summary>
public static class M10StressPreviews
{
    /// <summary>Builds the 1,000-mesh stress page (WebGPURenderer through <see cref="ThreeView"/>).</summary>
    [RaviaPreview(Name = "M10StressThousandMeshes", Group = "M10", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateStressThousandMeshes() => new StressThousandMeshes();
}
