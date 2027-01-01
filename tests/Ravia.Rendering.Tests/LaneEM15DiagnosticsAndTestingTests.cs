using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneEM15DiagnosticsAndTestingTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEM15DiagnosticsAndTestingTests
{
    [Fact]
    public void E8a_MF1_UiTargetByIdentityAndTestHostLookups_ValidateZeroContractsAndDescribe()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(0u, 1u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(1u, 0u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(ComponentId.None, 1u));
        Assert.Throws<ArgumentOutOfRangeException>(() => UiTarget.ByIdentity(new ComponentId(5u), 0u));

        // Raw ComponentId (without generation) is accepted so standalone raw-ID scenes work.
        UiTarget rawTarget = UiTarget.ByIdentity(new ComponentId(42u), 7u);
        Assert.Equal(UiTargetKind.Element, rawTarget.Kind);
        Assert.Equal(42u, rawTarget.ComponentId);
        Assert.Equal(7u, rawTarget.StableKey);
        Assert.Equal(ElementNode.NoneIndex, rawTarget.NodeIndex);
        Assert.Equal("Identity(comp=42, key=7)", rawTarget.Describe());

        using RaviaTestHost<DualStepperHostPage> host = RaviaTestHost.Create(new DualStepperHostPage());
        host.PumpAndSettle();

        Assert.Null(host.FindByIdentity(0u, LocalStepper.UpKey));
        Assert.Null(host.FindByIdentity(host.Root.FirstId, 0u));
        Assert.Null(host.FindByIdentity(ComponentId.None, LocalStepper.UpKey));
        Assert.Empty(host.FindAllByStableKey(0u));
    }
}
