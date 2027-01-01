using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a2ExternalTextureAhbTests</c> cases, used by more than one suite.</summary>
internal static class M6a2ExternalTextureAhbTestsSupport
{
    internal static int s_releaseCount;
    internal static nint s_lastReleasedContext;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void TestAhbReleaseCallback(nint context)
    {
        Interlocked.Increment(ref s_releaseCount);
        Volatile.Write(ref s_lastReleasedContext, context);
    }

    internal static unsafe nint GetReleaseCallbackPtr()
    {
        delegate* unmanaged[Cdecl]<nint, void> fn = &TestAhbReleaseCallback;
        return (nint)fn;
    }

    internal sealed class FakeAhbViewportBackend : IGpuViewportBackend
    {
        private uint _nextHandle = 1;

        public bool ImportShouldSucceed { get; set; }
        public bool ImportBudgetExceeded { get; set; }
        public bool ImportShouldThrow { get; set; }
        public int ImportCallCount { get; private set; }
        public int UploadRgba8CallCount { get; private set; }
        public int LastImportedFenceFd { get; private set; } = -999;
        public nint LastImportedAhbPtr { get; private set; }
        public nint LastImportedReleaseCb { get; private set; }
        public nint LastImportedReleaseCtx { get; private set; }

        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(_nextHandle++, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => default;
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => default;
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }

        public void ExecuteViewportPass(
            GpuViewportHandle handle,
            ReadOnlySpan<GpuDrawCommand> commands,
            ReadOnlySpan<byte> inlineUniformBytes,
            float clearR,
            float clearG,
            float clearB,
            float clearA,
            float clearDepth,
            GpuLoadOp loadOp,
            GpuDepthLoadOp depthLoadOp)
        { }

        public bool TryUploadViewportRgba8(
            GpuViewportHandle handle,
            ReadOnlySpan<byte> rgba8,
            uint width,
            uint height,
            uint strideBytes,
            GpuViewportFlags flags = GpuViewportFlags.None)
        {
            UploadRgba8CallCount++;
            return true;
        }

        public unsafe bool TryImportAndroidHardwareBuffer(
            GpuViewportHandle handle,
            nint hardwareBufferPtr,
            int fenceFd,
            uint expectedWidth,
            uint expectedHeight,
            GpuViewportFlags flags,
            nint releaseCallback,
            nint releaseContext,
            out bool budgetExceeded)
        {
            ImportCallCount++;
            LastImportedAhbPtr = hardwareBufferPtr;
            LastImportedFenceFd = fenceFd;
            LastImportedReleaseCb = releaseCallback;
            LastImportedReleaseCtx = releaseContext;
            budgetExceeded = ImportBudgetExceeded;

            if (ImportShouldThrow)
            {
                throw new InvalidOperationException("Simulated backend AHB import exception.");
            }

            if (ImportShouldSucceed)
            {
                if (releaseCallback != 0)
                {
                    ((delegate* unmanaged[Cdecl]<nint, void>)releaseCallback)(releaseContext);
                }

                return true;
            }

            return false;
        }
    }
}
