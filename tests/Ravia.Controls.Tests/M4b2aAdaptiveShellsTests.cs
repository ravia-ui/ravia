using Xunit;

namespace Ravia.Controls.Tests;

public sealed class M4b2aAdaptiveShellsTests
{
    [Fact]
    public void ControlMetrics_Resolves_Touch_And_Pointer_Dimensions()
    {
        Assert.Equal(44f, ControlMetrics.ResolveMinHeight(InputModality.Touch, 32f));
        Assert.Equal(48f, ControlMetrics.ResolveMinHeight(InputModality.Touch, 32f, 48f));
        Assert.Equal(32f, ControlMetrics.ResolveMinHeight(InputModality.Pointer, 32f));
        Assert.Equal(44f, ControlMetrics.ResolveMinWidth(InputModality.Touch, 30f));
        Assert.Equal(10f, ControlMetrics.ResolveHitPadding(InputModality.Touch));
        Assert.Equal(6f, ControlMetrics.ResolveHitPadding(InputModality.Pointer));
    }

}
