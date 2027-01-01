using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>PreWave6AbiSyncTests</c> cases, used by more than one suite.</summary>
internal static unsafe class PreWave6AbiSyncTestsSupport
{
    internal sealed class FakeNativeHostSurface : INativeHostSurface
    {
        public nint NativeViewHandle => (nint)0x1234;
    }

    internal sealed class FakeNativeHostBackend : INativeHostBackend
    {
        public void SetUnderlayModeActive(bool active) { }
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) { }
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) { }
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) { }
    }

    internal sealed class FakeSystemMaterialProvider : ISystemMaterialProvider
    {
        private readonly FakeNativeHostSurface _surface = new();
        public bool IsSupported { get; set; }
        public uint AvailabilityEpoch { get; set; }
        public bool ShouldReturnSurface { get; set; }

        public bool TryAcquireMaterialSurface(
            ComponentId componentId,
            uint stableKey,
            WindowMaterial material,
            [MaybeNullWhen(false)] out INativeHostSurface surface)
        {
            if (IsSupported && ShouldReturnSurface)
            {
                surface = _surface;
                return true;
            }

            surface = null;
            return false;
        }
    }

    internal sealed class FakeComputeViewportBackend : IGpuViewportBackend
    {
        private uint _nextId = 1;
        public int CreatedComputePipelines;
        public int DestroyedComputePipelines;
        public int DispatchedComputes;
        public GpuComputeDispatchCommand LastDispatch;
        public byte[] LastUniformBytes = [];

        public bool SupportsCompute => true;
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(_nextId++, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(_nextId++, 1u);
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(_nextId++, 1u);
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
        {
        }

        public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
        {
            CreatedComputePipelines++;
            return new GpuComputePipelineHandle(_nextId++, 1u);
        }

        public void DestroyComputePipeline(GpuComputePipelineHandle handle) => DestroyedComputePipelines++;

        public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
        {
            DispatchedComputes++;
            LastDispatch = command;
            LastUniformBytes = inlineUniformBytes.ToArray();
        }
    }
}
