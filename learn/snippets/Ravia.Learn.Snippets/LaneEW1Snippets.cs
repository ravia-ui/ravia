using Ravia.Testing;

namespace Ravia.Learn.Snippets;

public static class LaneEW1Snippets
{
    public static async Task VerifyCrossOsDeterministicGoldenAsync(string goldenPngPath, CancellationToken ct = default)
    {
        // UseDeterministicTestFont defaults to true, applying bundled "RaviaGoldenSans" (400 & 700)
        // across macOS, Linux, and Windows CI with 0 B production binary impact and 0 B steady-state GC.
        using RaviaTestHost<M4cTestingExample> host = RaviaTestHost.Create(
            new M4cTestingExample(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                DpiScale = 2f,
            });

        host.AssertNoVisualIssues();
        host.AssertSteadyStateZeroGc();
        _ = await host.AssertMatchesGoldenAsync(goldenPngPath, ct: ct);
    }

    public static void OptOutToNativeSystemFont()
    {
        // Set UseDeterministicTestFont = false (or pass --system-font to `ravia preview`)
        // when testing platform-specific OS sans-serif shaping (SF Pro, Roboto, Segoe UI).
        using RaviaTestHost<M4cTestingExample> host = RaviaTestHost.Create(
            new M4cTestingExample(),
            new RaviaTestHostOptions
            {
                UseDeterministicTestFont = false,
            });

        ushort goldenFamilyId = RaviaGoldenFont.EnsureRegistered();
        _ = (host.Arena.NodeCount, goldenFamilyId);
    }
}
