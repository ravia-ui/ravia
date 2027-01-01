using Xunit;

namespace Ravia.Samples.M7d.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave3AWebEdgeCaseCoverageTests
{
    [Fact]
    public async Task M7dWebProgram_SelfCheck_And_ShutdownBrowserHosts()
    {
        int code = await Ravia.Samples.M7d.Web.Program.Main(["--self-check"]);
        Assert.Equal(0, code);
        int codeNoArgs = await Ravia.Samples.M7d.Web.Program.Main([]);
        Assert.Equal(0, codeNoArgs);
        Ravia.Samples.M7d.Web.Program.ShutdownBrowserHosts();
    }
}
