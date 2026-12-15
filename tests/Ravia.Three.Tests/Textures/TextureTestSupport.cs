using System.Diagnostics;

namespace Ravia.Three.Tests.Textures;

/// <summary>Waits for the texture decode workers and applies their results on the test (UI) thread.</summary>
internal static class DecodeWait
{
    /// <summary>Drains decode completions until <paramref name="done"/> holds (fails after <paramref name="timeoutMs"/>).</summary>
    public static void Until(Func<bool> done, int timeoutMs = 20_000)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            DecodeScheduler.DrainCompletions();
            if (done())
            {
                return;
            }

            if (watch.ElapsedMilliseconds > timeoutMs)
            {
                throw new TimeoutException("texture decodes did not settle");
            }

            Thread.Sleep(1);
        }
    }

    /// <summary>Waits until every texture finished loading (ready or failed).</summary>
    public static void Settled(params Texture[] textures) =>
        Until(() => textures.All(t => t.Source.LoadState is TextureLoadState.Ready or TextureLoadState.Failed));

    /// <summary>Waits until nothing is queued, running or waiting to be applied.</summary>
    public static void Idle() => Until(() => DecodeScheduler.IsIdle);

    /// <summary>Collects every distinct texture referenced by the materials of <paramref name="scene"/>.</summary>
    public static Texture[] TexturesOf(Object3D scene)
    {
        var set = new HashSet<Texture>();
        scene.Traverse(o =>
        {
            if (o is SpotLight { Map: { } map }) _ = set.Add(map);
            if (o is Mesh { Material: { } m })
            {
                foreach (Texture? t in MapsOf(m))
                {
                    if (t is not null)
                    {
                        _ = set.Add(t);
                    }
                }
            }
        });
        return [.. set];
    }

    private static IEnumerable<Texture?> MapsOf(Material m) => m switch
    {
        MeshPhysicalMaterial p => [p.Map, p.AlphaMap, p.AoMap, p.LightMap, p.EmissiveMap, p.BumpMap, p.NormalMap, p.DisplacementMap, p.RoughnessMap, p.MetalnessMap, p.ClearcoatMap, p.ClearcoatRoughnessMap, p.ClearcoatNormalMap, p.SheenColorMap, p.SheenRoughnessMap, p.SpecularIntensityMap, p.SpecularColorMap],
        MeshStandardMaterial s => [s.Map, s.AlphaMap, s.AoMap, s.LightMap, s.EmissiveMap, s.BumpMap, s.NormalMap, s.DisplacementMap, s.RoughnessMap, s.MetalnessMap],
        MeshPhongMaterial p => [p.Map, p.AlphaMap, p.AoMap, p.LightMap, p.EmissiveMap, p.BumpMap, p.NormalMap, p.DisplacementMap, p.SpecularMap],
        MeshLambertMaterial l => [l.Map, l.AlphaMap, l.AoMap, l.LightMap, l.EmissiveMap, l.BumpMap, l.NormalMap, l.DisplacementMap],
        MeshToonMaterial t => [t.Map, t.AlphaMap, t.AoMap, t.LightMap, t.EmissiveMap, t.BumpMap, t.NormalMap, t.DisplacementMap, t.GradientMap],
        MeshMatcapMaterial c => [c.Map, c.AlphaMap, c.Matcap, c.BumpMap, c.NormalMap, c.DisplacementMap],
        MeshBasicMaterial b => [b.Map, b.AlphaMap, b.AoMap, b.LightMap],
        _ => [],
    };
}
