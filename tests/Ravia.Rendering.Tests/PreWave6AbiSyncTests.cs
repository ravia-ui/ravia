using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Fx;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed unsafe class PreWave6AbiSyncTests
{
    // Must-Fail Row #1
    [Fact]
    public void AbiLayoutParity_M13StructsAndNodeEffectExt_ZeroGrowthExactOffsets()
    {
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(32, sizeof(NodeEffectExt));
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(280, sizeof(FramePacket));
        Assert.Equal(64, sizeof(GpuFxDescriptor));
        Assert.Equal(24, sizeof(InnerShadow));
        Assert.Equal(32, sizeof(LightSceneDesc));
        Assert.Equal(48, sizeof(LightSource));
        Assert.Equal(32, sizeof(LightOccluder));
        Assert.Equal(8, sizeof(GpuComputePipelineHandle));
        Assert.Equal(40, sizeof(RaviaGpuComputePipelineDescNative));
        Assert.Equal(64, sizeof(GpuComputeDispatchCommand));

        Assert.Equal(0, FrameArena.FxDescriptorsSectionOffset % 64);
        Assert.Equal(0, FrameArena.InnerShadowsSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightScenesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightSourcesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightOccludersSectionOffset % 64);
        Assert.Equal(0, FrameArena.Utf8SectionOffset % 64);

        Assert.Equal((nint)17, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowCount)));
        Assert.Equal((nint)18, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowStart)));
        Assert.Equal((nint)28, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorStart)));
        Assert.Equal((nint)30, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorCount)));
        Assert.Equal((nint)31, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.LightSceneIndex)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));

        // Verify Ravia.Fx stub metadata and Bridge / Host default hooks.
        Assert.True((RaviaFx.RequiredCapabilities & RenderCapabilities.LiquidGlass) != 0);
        Assert.True((RaviaFx.RequiredCapabilities & RenderCapabilities.SdfLighting) != 0);
        var windowOpts = new WindowOptions("M13 Test");
        Assert.Equal(WindowMaterial.None, windowOpts.Material);
        Assert.False(windowOpts.EnableEdr);
        var createOpts = new WindowCreateOptions { Title = "M13 Bridge" };
        Assert.Equal(WindowMaterial.None, createOpts.Material);
        Assert.False(createOpts.EnableEdr);
        IDeviceInfo deviceInfo = new DefaultDeviceInfoStub();
        Assert.False(deviceInfo.IsLowPowerModeEnabled);
    }

    private sealed class DefaultDeviceInfoStub : IDeviceInfo
    {
        public bool IsSupported => true;
        public string Model => "TestModel";
        public string Manufacturer => "TestManufacturer";
        public string Name => "TestDevice";
        public string VersionString => "1.0";
        public DevicePlatformKind Platform => DevicePlatformKind.MacOS;
        public DeviceIdiomKind Idiom => DeviceIdiomKind.Desktop;
        public DeviceTypeKind DeviceType => DeviceTypeKind.Physical;
    }
}
