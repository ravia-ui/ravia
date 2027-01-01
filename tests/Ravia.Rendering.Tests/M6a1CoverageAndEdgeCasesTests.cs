using Ravia.Bridge;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M6a1CoverageAndEdgeCasesTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M6a1CoverageAndEdgeCasesTests
{
    [Fact]
    public void RaviaTestHost_CreateFromBuilder_WithoutOverrides_WiresDefaultOptionsAndHostContext()
    {
        IBridgeHostContext? capturedCtx = null;
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseWindowTitle("Default Options Host")
            .UseInitialSize(320f, 200f)
            .ConfigureBridge((_, ctx) => capturedCtx = ctx)
            .UseRoot<ParameterlessRoot>();

        using RaviaTestHost host = RaviaTestHost.Create(builder);
        Assert.NotNull(capturedCtx);
        Assert.Equal("Default Options Host", capturedCtx!.ApplicationTitle);
        Assert.Equal(0, capturedCtx.WindowHandle);
        Assert.Equal(0, capturedCtx.ViewHandle);
        Assert.Equal(0, capturedCtx.ApplicationHandle);
        capturedCtx.GetLogicalContentSize(out float w, out float h);
        Assert.Equal(320f, w);
        Assert.Equal(200f, h);
        capturedCtx.RequestClose();
        bool posted = false;
        capturedCtx.PostMainThreadAction(() => posted = true);
        _ = host.Pump();
        Assert.True(posted);
        Assert.True(capturedCtx.TryGetHostExtension<IAppleHostHooks>(out IAppleHostHooks? appleHooks));
        Assert.NotNull(appleHooks);
        Assert.False(capturedCtx.TryGetHostExtension<ILazyService>(out ILazyService? absent));
        Assert.Null(absent);
    }
}
