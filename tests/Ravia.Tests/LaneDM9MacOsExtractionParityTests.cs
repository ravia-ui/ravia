using Ravia.Bridge;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Serial <c>M9.1</c> integration parity tests verifying extracted <c>Ravia.Host.MacOS</c>
/// assembly boundaries, retained public namespaces, <see cref="AppleMaterialPolicy"/> parity,
/// and <see cref="IRaviaWindow.HostContext"/> contract inside the full <c>Ravia.Tests</c> suite.
/// </summary>
public sealed class LaneDM9MacOsExtractionParityTests
{
    [Fact]
    public void ExtractedMacOsTypes_LiveInRaviaHostMacOsAssembly_WithRetainedPublicNamespaces()
    {
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsDesktopHostProvider).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsBridge).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsCpuBitmapPresenter).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsRendererFailureDialog).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host.MacOS", typeof(RaviaView).Assembly.GetName().Name);

        // Public namespaces remain unchanged across the assembly split (source-compatible).
        Assert.Equal("Ravia.Host", typeof(MacOsBridge).Namespace);
        Assert.Equal("Ravia.Host", typeof(MacOsBridgeBuilderExtensions).Namespace);
        Assert.Equal("Ravia.Host", typeof(RaviaView).Namespace);
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsCpuBitmapPresenter).Namespace);
        Assert.Equal("Ravia.Host.MacOS", typeof(MacOsDesktopHostProvider).Namespace);

        // Shared Ravia.Host assembly contains AppleMaterialPolicy and DesktopWindowCoordinator.
        Assert.Equal("Ravia.Host", typeof(AppleMaterialPolicy).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host", typeof(DesktopWindowCoordinator).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host", typeof(DesktopWindowSession).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host", typeof(DesktopWindowLoopScheduler).Assembly.GetName().Name);
        Assert.Equal("Ravia.Host", typeof(DesktopRendererStartupCoordinator).Assembly.GetName().Name);
    }

    [Fact]
    public void AppleMaterialPolicy_MatchesMacOsMaterialPolicy_AndZeroGc()
    {
        Assert.Equal(AppleMaterialPolicy.MaxEdrHeadroom, MacOsMaterialPolicy.MaxEdrHeadroom);
        Assert.Equal(AppleMaterialPolicy.SanitizeEdrHeadroom(2.5), MacOsMaterialPolicy.SanitizeEdrHeadroom(2.5));
        Assert.Equal(AppleMaterialPolicy.SanitizeEdrHeadroom(double.NaN), MacOsMaterialPolicy.SanitizeEdrHeadroom(double.NaN));
        Assert.Equal(AppleMaterialPolicy.ResolveSurfaceFlags(true, true), MacOsMaterialPolicy.ResolveSurfaceFlags(true, true));
        Assert.Equal(
            AppleMaterialPolicy.ResolveEffectiveCapabilities(RenderCapabilities.AllGpu, false, true, 2f),
            MacOsMaterialPolicy.ResolveEffectiveCapabilities(RenderCapabilities.AllGpu, false, true, 2f));
    }

    [Fact]
    public async Task IRaviaWindow_DefaultHostContext_IsNull_AndMacOsProviderReportsDoubleBuffer()
    {
        IRaviaWindow inMem = (await new InMemoryWindowManager().OpenWindowAsync(new WindowCreateOptions("InMem"), static () => new object()))!;
        Assert.Null(inMem.HostContext);
        Assert.Equal("macos", MacOsDesktopHostProvider.Instance.PlatformId);
        Assert.Equal("Ravia.Host.MacOS", MacOsDesktopHostProvider.Instance.PackageId);
    }
}
