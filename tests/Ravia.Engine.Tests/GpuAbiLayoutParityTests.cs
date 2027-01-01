using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Engine.Tests;

/// <summary>Sizes, offsets and status codes of the descriptors that <c>Ravia.Gpu</c> passes to the native engine.</summary>
public sealed unsafe class GpuAbiLayoutParityTests
{
    [Fact]
    public void CSharpAndRust_GpuDescriptorSizesAndOffsets_MatchExactly()
    {
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(16, sizeof(RaviaRenderStats));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Kind)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.DpiScale)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));
        Assert.Equal(80, sizeof(RaviaGpuPipelineDescNative));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexEntryUtf8)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.FragmentEntryUtf8)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexAttrs)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.WgslLen)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexEntryLen)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.FragmentEntryLen)));
        Assert.Equal((nint)44, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexAttrCount)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.VertexStride)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.Topology)));
        Assert.Equal((nint)56, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.CullMode)));
        Assert.Equal((nint)60, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.BlendMode)));
        Assert.Equal((nint)64, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.DepthMode)));
        Assert.Equal((nint)68, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.UniformBindingSize)));
        Assert.Equal((nint)72, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.SampleCount)));
        Assert.Equal((nint)76, Marshal.OffsetOf<RaviaGpuPipelineDescNative>(nameof(RaviaGpuPipelineDescNative.Reserved)));
        Assert.Equal(40, sizeof(RaviaGpuComputePipelineDescNative));
        Assert.Equal((nint)0, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.WgslUtf8)));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.EntryUtf8)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.WgslLen)));
        Assert.Equal((nint)20, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.EntryLen)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.StorageBufferCount)));
        Assert.Equal((nint)28, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.StorageBufferReadOnlyMask)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.UniformBindingSize)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaGpuComputePipelineDescNative>(nameof(RaviaGpuComputePipelineDescNative.Reserved)));
        Assert.Equal(16u, (uint)RaviaStatus.Unsupported);
        Assert.Equal(56, sizeof(RaviaViewportPassDescNative));
        Assert.Equal((nint)8, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.InlineUniformBytes)));
        Assert.Equal((nint)16, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.CommandCount)));
        Assert.Equal((nint)20, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.InlineUniformLen)));
        Assert.Equal((nint)24, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearR)));
        Assert.Equal((nint)28, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearG)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearB)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearA)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.ClearDepth)));
        Assert.Equal((nint)44, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.LoadOp)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.DepthLoadOp)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaViewportPassDescNative>(nameof(RaviaViewportPassDescNative.Reserved)));
        Assert.Equal(64, sizeof(RaviaVideoYuvPlanesDescNative));
        Assert.Equal((nint)0, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.Meta)));
        Assert.Equal((nint)32, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YPtr)));
        Assert.Equal((nint)40, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvPtr)));
        Assert.Equal((nint)48, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YStrideBytes)));
        Assert.Equal((nint)52, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvStrideBytes)));
        Assert.Equal((nint)56, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.YByteLen)));
        Assert.Equal((nint)60, Marshal.OffsetOf<RaviaVideoYuvPlanesDescNative>(nameof(RaviaVideoYuvPlanesDescNative.UvByteLen)));
    }

    // PreWave6 Must-Fail Row #1
    [Fact]
    public void AbiLayoutParity_M13GpuDescriptors_ZeroGrowthExactOffsets()
    {
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(40, sizeof(RaviaGpuComputePipelineDescNative));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));
    }

    // PreWave7 Must-Fail #1: Exact C-ABI struct sizes, offsets & 0 B growth on existing structs.
    [Fact]
    public void PreWave7_AbiLayoutParity_ExactSizesAndOffsets()
    {
        Assert.Equal(40, Marshal.SizeOf<RaviaSurfaceDesc>());
        Assert.Equal(16, Marshal.SizeOf<RaviaRenderStats>());

        // New M14 structs match Rust abi_m14.rs byte-for-byte.
        Assert.Equal(24, Marshal.SizeOf<RaviaNativeRendererCapabilities>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.AbiVersion)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.Flags)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuWidth)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuHeight)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.MaxCpuBufferMiB)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaNativeRendererCapabilities>(nameof(RaviaNativeRendererCapabilities.DefaultCpuImageCacheMiB)));

        Assert.Equal(24, Marshal.SizeOf<RaviaSoftwareRendererOptions>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Width)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Height)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.PreferredFormat)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.Flags)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaSoftwareRendererOptions>(nameof(RaviaSoftwareRendererOptions.MaxImageCacheBytes)));

        Assert.Equal(40, Marshal.SizeOf<RaviaCpuPixelBufferView>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.DataPtr)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.ByteLength)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Width)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Height)));
        Assert.Equal(24, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.StrideBytes)));
        Assert.Equal(28, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.PixelFormat)));
        Assert.Equal(32, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.ColorSpace)));
        Assert.Equal(36, (int)Marshal.OffsetOf<RaviaCpuPixelBufferView>(nameof(RaviaCpuPixelBufferView.Generation)));

        Assert.Equal(32, Marshal.SizeOf<RaviaAdapterAttemptInfo>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.AttemptIndex)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.BackendKind)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.FailureStage)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.Status)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.WgpuDeviceType)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.VendorId)));
        Assert.Equal(24, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.DeviceId)));
        Assert.Equal(28, (int)Marshal.OffsetOf<RaviaAdapterAttemptInfo>(nameof(RaviaAdapterAttemptInfo.Flags)));

        Assert.Equal(24, Marshal.SizeOf<RaviaGpuSelectionReport>());
        Assert.Equal(0, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedBackendKind)));
        Assert.Equal(4, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.FailureStage)));
        Assert.Equal(8, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.AttemptCount)));
        Assert.Equal(12, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedWgpuDeviceType)));
        Assert.Equal(16, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedVendorId)));
        Assert.Equal(20, (int)Marshal.OffsetOf<RaviaGpuSelectionReport>(nameof(RaviaGpuSelectionReport.SelectedDeviceId)));
    }

    // Must-Fail #3: Native capabilities query and checked CPU buffer bounds.
    [Fact]
    public void PreWave7_NativeCapabilities_And_CheckedBufferBounds()
    {
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        Assert.Equal(1u, caps.AbiVersion);
        Assert.True(caps.IsSoftwareCompiled);
        Assert.True(caps.IsHardwareProbeSupported);
        Assert.True(caps.IsSystemSoftwareProbeSupported);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, caps.MaxCpuWidth);
        Assert.Equal(CpuPixelBufferBounds.MaxDimension, caps.MaxCpuHeight);
        Assert.Equal(128u, caps.MaxCpuBufferMiB);
        Assert.Equal(48u, caps.DefaultCpuImageCacheMiB);
        Assert.True(caps == RaviaSoftwareRenderer.QueryNativeCapabilities());
        Assert.False(caps != RaviaSoftwareRenderer.QueryNativeCapabilities());
        Assert.Equal(caps.GetHashCode(), RaviaSoftwareRenderer.QueryNativeCapabilities().GetHashCode());

        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(960, 620, out uint stride, out ulong bytes, out bool exceedsBudget));
        Assert.Equal(3840u, stride);
        Assert.Equal(2_380_800UL, bytes);
        Assert.False(exceedsBudget);

        // Frozen 4-parameter overload (§4.7A) matches 5-parameter overload.
        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(960, 620, out ulong bytes4, out bool exceeds4));
        Assert.Equal(bytes, bytes4);
        Assert.False(exceeds4);
        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(8192, 4097, out _, out exceeds4));
        Assert.True(exceeds4);

        // Overflow-safe RaviaCpuPixelBufferView.IsValid regression checks (Lens A High finding).
        var overflowZeroStride = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: 0,
            width: 0x4000_0000u,
            height: 1u,
            strideBytes: 0u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overflowZeroStride.IsValid);

        var overflowSmallStride = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: 4,
            width: 0x4000_0001u,
            height: 1u,
            strideBytes: 4u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overflowSmallStride.IsValid);

        var overBudgetView = new RaviaCpuPixelBufferView(
            dataPtr: 0x1000,
            byteLength: (nuint)(16_384UL * 16_384UL * 4UL),
            width: 16_384u,
            height: 16_384u,
            strideBytes: 16_384u * 4u,
            pixelFormat: RaviaCpuPixelFormat.Rgba8Premul,
            colorSpace: RaviaCpuColorSpace.Srgb,
            generation: 1u);
        Assert.False(overBudgetView.IsValid);

        Assert.True(CpuPixelBufferBounds.TryComputeBufferLength(3840, 2160, out stride, out bytes, out exceedsBudget));
        Assert.Equal(15_360u, stride);
        Assert.Equal(33_177_600UL, bytes);
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(0, 100, out _, out _, out exceedsBudget));
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(CpuPixelBufferBounds.MaxDimension + 1, 10, out _, out _, out exceedsBudget));
        Assert.False(exceedsBudget);

        Assert.False(CpuPixelBufferBounds.TryComputeBufferLength(8192, 4097, out _, out _, out exceedsBudget));
        Assert.True(exceedsBudget);
    }
}
