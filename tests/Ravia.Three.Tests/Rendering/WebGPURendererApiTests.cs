using System.Runtime.CompilerServices;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary><see cref="WebGPURenderer"/> API defaults and r186 semantics (plan F1b B8).</summary>
public sealed class WebGPURendererApiTests
{
    [Fact]
    public void Defaults_FollowR186()
    {
        using var renderer = new WebGPURenderer();
        Assert.True(renderer.IsAvailable);
        Assert.False(renderer.Antialias);
        Assert.True(renderer.Alpha);
        Assert.Equal(0, renderer.Samples);
        Assert.True(renderer.Depth);
        Assert.Null(renderer.RendererMaxTargetBytes);
        Assert.Equal(0f, renderer.GetClearAlpha());
        Assert.Equal(1f, renderer.GetPixelRatio());
        Assert.True(renderer.SortObjects);
        Assert.True(renderer.AutoClear);
        Assert.Equal(ToneMapping.None, renderer.ToneMapping);
        Assert.Equal(1f, renderer.ToneMappingExposure);
        Assert.Equal(ColorSpace.SRGB, renderer.OutputColorSpace);
        Assert.True(renderer.Info.AutoReset);
        Assert.True(renderer.Init().IsCompletedSuccessfully);
        Assert.True(renderer.InitAsync().IsCompletedSuccessfully);

        using var opaque = new WebGPURenderer(new WebGPURendererParameters { Alpha = false, Samples = 4, MaxTargetBytes = 1024 });
        Assert.Equal(1f, opaque.GetClearAlpha());
        Assert.Equal(4, opaque.Samples);
        Assert.Equal(1024, opaque.RendererMaxTargetBytes);
    }

    [Fact]
    public void ClearColor_SetClearColorResetsAlphaToOne()
    {
        using var renderer = new WebGPURenderer();
        renderer.SetClearColor(new Color(0xff0000));
        Assert.Equal(1f, renderer.GetClearAlpha());
        Color c = default;
        Assert.Equal(1f, renderer.GetClearColor(ref c).R);
        renderer.SetClearAlpha(0.25f);
        Assert.Equal(0.25f, renderer.GetClearAlpha());
        renderer.SetClearColor(new Color(0, 0, 1), 0.5f);
        Assert.Equal(0.5f, renderer.GetClearAlpha());
    }

    [Fact]
    public void SizeAndPixelRatio()
    {
        using var renderer = new WebGPURenderer();
        renderer.SetSize(100.5f, 50, updateStyle: false);
        renderer.SetPixelRatio(1.5f);
        Vector2 v = default;
        Assert.Equal(100.5f, renderer.GetSize(ref v).X);
        Assert.Equal(150f, renderer.GetDrawingBufferSize(ref v).X);
        Assert.Equal(75f, v.Y);
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SetPixelRatio(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SetPixelRatio(float.NaN));
    }

    [Fact]
    public void Info_ResetClearsPerFrameCounters_AndCallsAccumulate()
    {
        using var renderer = new WebGPURenderer();
        var scene = new Scene();
        var camera = new PerspectiveCamera();
        renderer.Render(scene, camera);
        renderer.Render(scene, camera);
        Assert.Equal(2, renderer.Info.Calls);
        Assert.Equal(2, renderer.Info.Render.Calls);
        Assert.Equal(2, renderer.Info.Render.FrameCalls);
        renderer.Info.Reset();
        Assert.Equal(0, renderer.Info.Render.FrameCalls);
        Assert.Equal(2, renderer.Info.Render.Calls);
        Assert.Equal(1, renderer.Info.Render.SampleCount);
        Assert.False(renderer.Info.Render.Degraded);
        Assert.False(renderer.Info.Render.OverBudget);
    }

    [Fact]
    public void Loop_StatefulAndPlain_InvokeAndClear()
    {
        using var renderer = new WebGPURenderer();
        var box = new StrongBox<double>();
        renderer.SetAnimationLoop(box, static (b, t) => b.Value = t);
        Assert.True(renderer.InvokeAnimationLoop(12.5));
        Assert.Equal(12.5, box.Value);
        renderer.SetAnimationLoop<StrongBox<double>>(box, null);
        Assert.False(renderer.InvokeAnimationLoop(1));
        double seen = 0;
        renderer.SetAnimationLoop(t => seen = t);
        Assert.True(renderer.InvokeAnimationLoop(3));
        Assert.Equal(3, seen);
        renderer.SetAnimationLoop(null);
        Assert.False(renderer.HasAnimationLoop);
    }

    [Fact]
    public void Dispose_IsIdempotent_AndRenderThrows()
    {
        var renderer = new WebGPURenderer();
        renderer.SetAnimationLoop(static _ => { });
        renderer.Dispose();
        renderer.Dispose();
        Assert.False(renderer.HasAnimationLoop);
        Assert.Throws<ObjectDisposedException>(() => renderer.Render(new Scene(), new PerspectiveCamera()));
        Assert.Throws<ArgumentNullException>(() => new WebGPURenderer().Render(null!, new PerspectiveCamera()));
    }

    [Fact]
    public void DisposedGeometryAfterRendererDispose_IsIgnored()
    {
        var renderer = new WebGPURenderer();
        var mesh = new Mesh(new BoxGeometry(), new MeshNormalMaterial());
        var scene = new Scene();
        scene.Add(mesh);
        renderer.Render(scene, new PerspectiveCamera());
        renderer.Dispose();
        mesh.Geometry.Dispose();
        mesh.Material.Dispose();
        Assert.Null(mesh.Material.RendererSlots);
    }

    [Fact]
    public void SharedGeometry_TwoRenderers_GetTheirOwnSlots()
    {
        var mesh = new Mesh(new BoxGeometry(), new MeshNormalMaterial());
        var scene = new Scene();
        scene.Add(mesh);
        using var a = new WebGPURenderer();
        using var b = new WebGPURenderer();
        a.Render(scene, new PerspectiveCamera());
        b.Render(scene, new PerspectiveCamera());
        a.Render(scene, new PerspectiveCamera());
        Assert.NotNull(mesh.Geometry.RendererSlots?.Next);
        Assert.Null(mesh.Geometry.RendererSlots!.Next!.Next);
    }

#pragma warning disable CS0618 // WebGLRenderer is obsolete by design.
    [Fact]
    public void WebGLRenderer_IsAnObsoleteWebGPURenderer()
    {
        using var renderer = new WebGLRenderer(new WebGPURendererParameters { Antialias = true });
        Assert.IsAssignableFrom<WebGPURenderer>(renderer);
        Assert.True(renderer.Antialias);
        Assert.NotNull(typeof(WebGLRenderer).GetCustomAttributes(typeof(ObsoleteAttribute), false).SingleOrDefault());
    }
#pragma warning restore CS0618

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void NonPositivePerRendererCap_Throws(long cap) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebGPURenderer(new WebGPURendererParameters { MaxTargetBytes = cap }));
}
