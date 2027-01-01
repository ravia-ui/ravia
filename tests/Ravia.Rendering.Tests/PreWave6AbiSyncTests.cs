using Ravia.Bridge;
using Ravia.Fx;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class PreWave6AbiSyncTests
{
    // Ravia.Fx stub metadata and Bridge / Host default hooks. The layouts are in Ravia.Runtime.Tests and Ravia.Engine.Tests.
    [Fact]
    public void M13_FxMetadataAndHostDefaults_StayDisabled()
    {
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
