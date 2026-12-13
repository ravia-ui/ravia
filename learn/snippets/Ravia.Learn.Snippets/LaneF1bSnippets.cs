using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneF1bSnippets
{
    public static THREE.WebGPURenderer CreateBudgetedRenderer()
    {
        #region TargetBudget
        // Process-wide cap shared by every renderer (default 80 MiB on iOS/Android, 256 MiB elsewhere).
        THREE.WebGPURenderer.MaxTargetBytes = 128L * 1024 * 1024;

        // Optional per-renderer cap on top of it.
        var renderer = new THREE.WebGPURenderer(new THREE.WebGPURendererParameters
        {
            Antialias = true,
            MaxTargetBytes = 24L * 1024 * 1024,
        });
        #endregion
        return renderer;
    }

    public static void ReportBudget(THREE.WebGPURenderer renderer)
    {
        #region ReadBudget
        THREE.RendererRenderInfo render = renderer.Info.Render;
        int samples = render.SampleCount;   // 4 with Antialias, 1 after the first ladder step
        float ratio = render.PixelRatio;    // effective pixel ratio of the scene targets
        long bytes = render.TargetBytes;    // this renderer's share of the process budget
        bool degraded = render.Degraded;    // any ladder step taken
        bool overBudget = render.OverBudget; // even the floor did not fit; still rendered at the floor
        #endregion
        _ = (samples, ratio, bytes, degraded, overBudget);
    }

    public static THREE.Mesh CreateDepthMesh()
    {
        #region DepthMaterial
        // Near is white, far is black, between the camera's Near and Far planes.
        var mesh = new THREE.Mesh(
            new THREE.TorusKnotGeometry(1, 0.3f, 128, 16),
            new THREE.MeshDepthMaterial());
        #endregion
        return mesh;
    }

    public static void Release(THREE.Mesh mesh, THREE.WebGPURenderer renderer)
    {
        #region Disposal
        // three.js rules: dispose what you created. GPU buffers go at the next Render.
        mesh.Geometry.Dispose();
        mesh.Material.Dispose();
        renderer.Dispose();
        #endregion
    }
}
