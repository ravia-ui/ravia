using System.Diagnostics;

namespace Ravia.Tests.Fixtures;

/// <summary>The Release engine in <c>native/target/release</c> that NativeAOT publishes and native packages link.</summary>
internal static class ReleaseEngine
{
    /// <summary>
    /// Why this host cannot build it, or <see langword="null"/> when it can: <c>tools/ravia-cargo-build.sh</c> knows the
    /// desktop libraries of macOS and Linux only.
    /// </summary>
    public static string? UnsupportedReason =>
        OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()
            ? null
            : "tools/ravia-cargo-build.sh builds the desktop engine on macOS and Linux only.";

    /// <summary>
    /// Builds the dynamic and static library. It always runs: the build is incremental, and a library left by an older
    /// source must not be used.
    /// </summary>
    public static async Task BuildAsync(string repoRoot)
    {
        var start = new ProcessStartInfo("bash")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in (string[])
            [
                Path.Combine(repoRoot, "tools", "ravia-cargo-build.sh"),
                "--manifest", Path.Combine(repoRoot, "native", "Cargo.toml"),
                "--package", "ravia_native", "--lib-name", "ravia_native",
                "--target-os", "desktop", "--profile", "release", "--crate-type", "both",
            ])
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start ravia-cargo-build.sh.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"ravia-cargo-build.sh failed ({process.ExitCode}):\nSTDOUT:\n{await output}\nSTDERR:\n{await error}");
        }
    }
}
