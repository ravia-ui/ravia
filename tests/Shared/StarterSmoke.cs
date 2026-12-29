namespace Ravia.Tests.Fixtures;

/// <summary>Runs a published starter app's warm-up and smoke check, with the single isolated retry for a slow Metal start.</summary>
internal static class StarterSmoke
{
    public static async Task<(int ExitCode, string Output)> RunAsync(
        string executable,
        bool isMacOS,
        Func<string, string[], string, Task<(int ExitCode, string Output)>> run)
    {
        string publish = Path.GetDirectoryName(executable)!;
        var warm = await run(executable, ["--warmup-shader-cache"], publish);
        if (warm.ExitCode != 0)
        {
            return warm;
        }

        var first = await run(executable, ["--smoke-check"], publish);
        if (!isMacOS || first.ExitCode != 1 || !IsMetalStartupFailure(first.Output))
        {
            return first;
        }

        // Recreate the isolated diagnostic that passed with the same published binary.
        // Keep the existing single retry and run the complete warm-up and smoke sequence.
        string retry = publish + "-retry";
        CopyDirectory(publish, retry);
        string copy = Path.Combine(retry, Path.GetFileName(executable));
        var second = await run(copy, ["--warmup-shader-cache"], retry);
        if (second.ExitCode == 0)
        {
            second = await run(copy, ["--smoke-check"], retry);
        }

        if (second.ExitCode == 0 && !ReportsMetalWindow(second.Output))
        {
            second = (1, $"Expected MetalWindow on retry.\n{second.Output}");
        }

        return (second.ExitCode, $"{first.Output}\nIsolated Metal retry:\n{second.Output}");
    }

    internal const string MetalBanner = "[Ravia M0 SmokeCheck] Mode=MetalWindow";

    private static bool ReportsMetalWindow(string output) =>
        output.Split('\n', StringSplitOptions.TrimEntries).Contains(MetalBanner, StringComparer.Ordinal);

    private static bool IsMetalStartupFailure(string output)
    {
        if (!ReportsMetalWindow(output))
        {
            return false;
        }

        bool swapchain = false;
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("FAIL: GPU swapchain init ", StringComparison.Ordinal))
            {
                swapchain = true;
            }
            else if (line.StartsWith("FAIL:", StringComparison.Ordinal) &&
                !line.StartsWith("FAIL: engine first frame ", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return swapchain;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string dir in Directory.GetDirectories(sourceDir))
        {
            string name = Path.GetFileName(dir);
            if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectory(dir, Path.Combine(destDir, name));
        }
    }
}
