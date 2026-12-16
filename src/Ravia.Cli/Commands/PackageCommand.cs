using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia package &lt;target&gt; [options]</c>, routing <c>macos</c>, <c>ios</c>, and <c>android</c>
/// and reporting actionable M9 status for future desktop targets.
/// </summary>
internal static class PackageCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        Func<ISvgAssetRasterizer>? rasterizerFactory = null,
        CancellationToken ct = default)
    {
        if (args.Count == 0)
        {
            WriteHelp(stdout);
            await stderr.WriteLineAsync("Specify a packaging target (e.g., 'ravia package macos|ios|android --project <path>').").ConfigureAwait(false);
            return 2;
        }

        if (args[0] is "-h" or "--help")
        {
            WriteHelp(stdout);
            return 0;
        }

        string target = args[0].Trim().ToLowerInvariant();
        string[] rest = args.Count > 1 ? args.Skip(1).ToArray() : Array.Empty<string>();

        switch (target)
        {
            case "macos":
            case "osx":
                return await PackageMacOsCommand.RunAsync(rest, stdout, stderr, runner, environment, rasterizerFactory, ct).ConfigureAwait(false);

            case "ios":
                return await PackageIosCommand.RunAsync(rest, stdout, stderr, runner, environment, ct).ConfigureAwait(false);

            case "android":
                return await PackageAndroidCommand.RunAsync(rest, stdout, stderr, runner, environment, ct).ConfigureAwait(false);

            case "web":
            case "wasm":
                return await PackageWebCommand.RunAsync(rest, stdout, stderr, runner, environment, ct).ConfigureAwait(false);

            case "windows":
            case "linux":
                await stderr.WriteLineAsync(
                    $"Target 'ravia package {target}' is scheduled for hardware-gated milestone M9 (Windows .msix/.exe Authenticode and Linux AppImage/.deb/.desktop). Currently supported: macos, ios, android, web.").ConfigureAwait(false);
                return 2;

            default:
                await stderr.WriteLineAsync(
                    $"Unknown package target '{target}'. Supported targets: macos, ios, android, web (windows/linux planned for M9). Run 'ravia package --help' for usage.").ConfigureAwait(false);
                return 2;
        }
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia package <target> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Bundle a Ravia UI application into a platform-native distribution package.");
        stdout.WriteLine();
        stdout.WriteLine("Targets:");
        stdout.WriteLine("  macos     Assemble a signed/notarized macOS .app bundle with optional .dmg and .pkg archives");
        stdout.WriteLine("  ios       Build, sign, and verify an iOS .ipa archive (Microsoft.iOS.Sdk BuildIpa + codesign)");
        stdout.WriteLine("  android   Build, sign, and verify Android .aab / .apk packages with zero-argv secrets");
        stdout.WriteLine("  web       Publish trimmed WASM static dist/ with Brotli/Gzip, opt-in PWA, and COOP/COEP host presets");
        stdout.WriteLine("  windows   Planned for hardware-gated milestone M9 (.msix / .exe Authenticode)");
        stdout.WriteLine("  linux     Planned for hardware-gated milestone M9 (AppImage / .deb / .desktop)");
        stdout.WriteLine();
        stdout.WriteLine("Run 'ravia package macos --help', 'ravia package ios --help', 'ravia package android --help', or 'ravia package web --help' for options.");
    }
}
