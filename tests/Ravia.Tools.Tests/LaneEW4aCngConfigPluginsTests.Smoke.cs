using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Tools.Tests;

public sealed partial class LaneEW4aCngConfigPluginsTests
{
    private const string MetalBanner = StarterSmoke.MetalBanner;

    private const string StartupFailure = "[Ravia M0 SmokeCheck] Mode=MetalWindow\n" +
        "FAIL: GPU swapchain init 473,22 ms >= 50,00 ms\nFAIL: engine first frame 481,90 ms >= 100,00 ms";

    [Theory]
    [InlineData(0, MetalBanner, 0)]
    [InlineData(1, StartupFailure, 1)]
    [InlineData(0, "[Ravia M14 SmokeCheck] Mode=MacOsCpuWindow", 1)]
    [InlineData(0, "[Ravia M0 SmokeCheck] Mode=HeadlessMetal", 1)]
    public async Task StarterSmoke_RetriesOnceInFreshDirectoryAndKeepsBothResults(int retryExit, string banner, int expected)
    {
        string root = CreateTempDir("smoke");
        try
        {
            string publish = Directory.CreateDirectory(Path.Combine(root, "publish")).FullName;
            string executable = Path.Combine(publish, "starter");
            File.WriteAllText(executable, "same binary");
            var calls = new List<string>();
            Task<(int, string)> Run(string path, string[] args, string cwd)
            {
                Assert.Equal(Path.GetDirectoryName(path), cwd);
                Assert.Equal("same binary", File.ReadAllText(path));
                Assert.Equal(calls.Count < 2 ? executable : Path.Combine(publish + "-retry", "starter"), path);
                calls.Add(Assert.Single(args));
                return Task.FromResult(calls.Count switch
                {
                    2 => (1, StartupFailure),
                    4 => (retryExit, banner + "\nsecond measurement"),
                    _ => (0, "warm"),
                });
            }

            var result = await StarterSmoke.RunAsync(executable, true, Run);
            Assert.Equal(expected, result.ExitCode);
            Assert.Contains(StartupFailure, result.Output, StringComparison.Ordinal);
            Assert.Contains("second measurement", result.Output, StringComparison.Ordinal);
            Assert.Equal(new[] { "--warmup-shader-cache", "--smoke-check", "--warmup-shader-cache", "--smoke-check" }, calls);
        }
        finally
        {
            CleanupTempDir(root);
        }
    }

    [Fact]
    public async Task StarterSmoke_StopsOnWarmupFailure()
    {
        var result = await StarterSmoke.RunAsync(Path.Combine("publish", "starter"), true, (_, args, _) =>
        {
            Assert.Equal("--warmup-shader-cache", Assert.Single(args));
            return Task.FromResult((1, StartupFailure));
        });
        Assert.Equal((1, StartupFailure), result);
    }

    [Theory]
    [InlineData(false, 1, StartupFailure)]
    [InlineData(true, 1, StartupFailure + "\nFAIL: GC heap allocated 4 bytes during warm frames")]
    [InlineData(true, 1, "FAIL: GPU swapchain init 200 ms")]
    [InlineData(true, 137, StartupFailure)]
    [InlineData(true, 0, "PASS")]
    public async Task StarterSmoke_DoesNotRetryOtherOutcomes(bool macOS, int exit, string output)
    {
        int calls = 0;
        var result = await StarterSmoke.RunAsync(Path.Combine("publish", "starter"), macOS,
            (_, _, _) => Task.FromResult(++calls == 1 ? (0, "warm") : (exit, output)));
        Assert.Equal((exit, output), result);
        Assert.Equal(2, calls);
    }
}
