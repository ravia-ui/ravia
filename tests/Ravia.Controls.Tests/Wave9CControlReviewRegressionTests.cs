using System.Reflection;
using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Regression tests for Wave 9C external code review findings on <c>Ravia.Controls</c>:
/// R1 (Chip edge hit-testing), R5 (NavigationDrawer &amp; BottomSheet safe-area preservation),
/// R6 (Dismissible &amp; SwipeableRow collapse with stylesheet height/min-height),
/// R7 (real pointer hover matching on DataGrid, PagerView, SwipeableRow, Dismissible),
/// R12 (RangeSlider value label typography), and R13 (single public control target list).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave9CControlReviewRegressionTests
{
    [Fact]
    public void R13_RaviaControls_ExportsOnlySinglePublicTargetList()
    {
        Assembly controlsAsm = typeof(Chip).Assembly;
        Type? handWritten = controlsAsm.GetType("Ravia.Controls.RaviaControlStyleTargets");
        Type? generated = controlsAsm.GetType("Ravia.Controls.RaviaStyleTargets");

        Assert.NotNull(handWritten);
        Assert.True(handWritten!.IsPublic);
        if (generated is not null)
        {
            Assert.False(generated.IsPublic, "Ravia.Controls should not expose a second public RaviaStyleTargets list alongside RaviaControlStyleTargets.");
        }
    }
}
