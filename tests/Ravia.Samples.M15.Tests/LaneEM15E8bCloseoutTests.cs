using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM15E8bCloseoutTests
{
    // E8b-MF7: Negative smoke verification fails cleanly with an actionable failure reason when an
    // expectation is broken, and passes cleanly on the live 1-arg Render contract.
    [Fact]
    public void E8b_MF7_M15SyncSmokeVerifier_PassesOnValidContract_AndFailsOnBrokenExpectation()
    {
        Assert.True(M15SyncSmokeVerifier.TryVerify(out string? okReason), okReason);
        Assert.Null(okReason);

        Assert.False(M15SyncSmokeVerifier.TryVerify(out string? failReason, injectBrokenExpectation: true));
        Assert.False(string.IsNullOrWhiteSpace(failReason));
        Assert.Contains("SimpleEventSlot", failReason, StringComparison.Ordinal);
    }
}
