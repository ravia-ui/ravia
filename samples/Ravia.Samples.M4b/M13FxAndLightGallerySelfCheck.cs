using System.Runtime.CompilerServices;
using Ravia.Fx;

namespace Ravia.Samples.M4b;

/// <summary>
/// Deterministic NativeAOT post-smoke self-check verifying M13c <c>Ravia.Fx</c> typed specs,
/// <see cref="NeonHeatCooling"/> decay &amp; lease release, <see cref="M13FxGalleryPage"/>,
/// <see cref="M13LightLabPage"/>, M14 capability-disabled readable substitutes, and <c>0 B</c> steady-state GC.
/// </summary>
public static class M13FxAndLightGallerySelfCheck
{
    /// <summary>Runs the M13c <c>Ravia.Fx</c> &amp; 2.5D <see cref="LightScene"/> NativeAOT self-check.</summary>
    public static void RunAotSelfCheck()
    {
        // 1. Verify blittable FxSpec layout & NeonHeatCooling math.
        if (Unsafe.SizeOf<FxSpec>() != 76)
        {
            throw new InvalidOperationException($"M13c AOT check failed: expected sizeof(FxSpec) == 76, got {Unsafe.SizeOf<FxSpec>()}.");
        }

        float settleSec = NeonHeatCooling.ComputeSettleDurationSeconds(1.5f, 2.5f);
        if (settleSec <= 0f || NeonHeatCooling.EvaluateHeat(1.5f, 2.5f, settleSec + 0.01f) != 0f)
        {
            throw new InvalidOperationException($"M13c AOT check failed: NeonHeatCooling settle invariant failed (settleSec={settleSec}).");
        }

        // 2. Render M13FxGalleryPage in GPU mode and M14 capability-disabled mode (verifying lease release).
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var gallery = new M13FxGalleryPage();
        ComponentId rootId = host.MountRoot(gallery);

        void RenderOnce(ComponentId root)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(1024f, 680f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, root);
            host.PruneUnvisitedChildren();
        }

        arena.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        RenderOnce(rootId);
        if (arena.FxDescriptorCount == 0 || host.Animations.HasActiveAnimations)
        {
            throw new InvalidOperationException("M13c AOT check failed: initial paused M13FxGalleryPage must emit FX descriptors with 0 animation leases.");
        }

        gallery.SetLivePlayback(animated: true, shimmerActive: true);
        RenderOnce(rootId);
        if (arena.FxDescriptorCount == 0 || !host.Animations.HasActiveAnimations)
        {
            throw new InvalidOperationException("M13c AOT check failed: expected active FX descriptors and animations when live playback is enabled.");
        }

        arena.SetRenderCapabilities(RenderCapabilities.None);
        RenderOnce(rootId);
        if (arena.FxDescriptorCount != 0 || host.Animations.HasActiveAnimations || host.Animations.ActiveCount != 0)
        {
            throw new InvalidOperationException(
                $"M13c AOT check failed: M14 capability-disabled mode must emit 0 FX descriptors and release all leases (fx={arena.FxDescriptorCount}, active={host.Animations.ActiveCount}).");
        }

        // 3. Render M13LightLabPage at 0 B steady-state GC with 0 active animation leases.
        using var lightArena = new FrameArena();
        var lightHost = new ComponentHost();
        var lightLab = new M13LightLabPage();
        ComponentId lightRoot = lightHost.MountRoot(lightLab);

        void RenderLightLab()
        {
            lightHost.BeginRenderFrame();
            FrameBuilder b = lightArena.BeginFrame(1024f, 680f, 1f);
            b.AttachContext(default, lightHost);
            lightHost.RenderRoot(ref b, lightRoot);
            lightHost.PruneUnvisitedChildren();
        }

        for (int w = 0; w < 4; w++)
        {
            RenderLightLab();
        }

        if (lightArena.LightSceneCount == 0 || lightHost.Animations.HasActiveAnimations)
        {
            throw new InvalidOperationException("M13c AOT check failed: M13LightLabPage must emit a LightScene with 0 animation leases when idle.");
        }

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 10; m++)
        {
            RenderLightLab();
        }

        long deltaBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        if (deltaBytes != 0)
        {
            throw new InvalidOperationException($"M13c AOT check failed: M13LightLabPage allocated {deltaBytes} B in steady state (expected 0 B).");
        }

        // 4. Verify steady-state 0 B GC on animated M13FxGalleryPage in StandardGpu mode.
        arena.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        for (int w = 0; w < 4; w++)
        {
            _ = host.Animations.Step(1f / 60f, host);
            RenderOnce(rootId);
        }

        long fxBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 10; m++)
        {
            _ = host.Animations.Step(1f / 60f, host);
            RenderOnce(rootId);
        }

        long fxDelta = GC.GetAllocatedBytesForCurrentThread() - fxBefore;
        if (fxDelta != 0)
        {
            throw new InvalidOperationException($"M13c AOT check failed: animated M13FxGalleryPage allocated {fxDelta} B in steady state (expected 0 B).");
        }
    }
}
