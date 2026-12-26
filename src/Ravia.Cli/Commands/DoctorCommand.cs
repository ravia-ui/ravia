using System.Globalization;
using System.Text.Json;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia doctor [--target all|portable|desktop|macos|windows|linux|ios|android|web|rust] [--native-mode managed-only|prebuilt|source] [--json] [--strict] [--timeout N]</c>
/// to validate .NET 11, Xcode/iOS/macOS, Android SDK/NDK/JDK/Vulkan AVD, and optional Rust/UniFFI prerequisites.
/// </summary>
internal static class DoctorCommand
{
    private const int DefaultTimeoutSeconds = 5;
    private const int MinTimeoutSeconds = 1;
    private const int MaxTimeoutSeconds = 120;

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        CancellationToken ct = default)
    {
        string target = "all";
        string? nativeMode = null;
        bool asJson = false;
        bool strict = false;
        int timeoutSeconds = DefaultTimeoutSeconds;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                case "--json":
                    asJson = true;
                    break;
                case "--strict":
                    strict = true;
                    break;
                case "--target":
                case "-t":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync($"Option '{args[i]}' requires a value (all|portable|desktop|macos|windows|linux|ios|android|web|rust).").ConfigureAwait(false);
                        return 2;
                    }

                    string rawTarget = args[++i].Trim().ToLowerInvariant();
                    if (rawTarget is not ("all" or "portable" or "desktop" or "macos" or "windows" or "linux" or "ios" or "android" or "web" or "rust"))
                    {
                        await stderr.WriteLineAsync($"Unknown --target value '{rawTarget}' (expected all, portable, desktop, macos, windows, linux, ios, android, web, or rust).").ConfigureAwait(false);
                        return 2;
                    }

                    target = rawTarget;
                    break;
                case "--native-mode":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--native-mode' requires a value (managed-only|prebuilt|source).").ConfigureAwait(false);
                        return 2;
                    }

                    if (!DesktopTargetResolver.TryNormalizeNativeMode(args[++i], out _, out nativeMode, out string? nativeModeErr))
                    {
                        await stderr.WriteLineAsync(nativeModeErr).ConfigureAwait(false);
                        return 2;
                    }

                    break;
                case "--timeout":
                    if (i + 1 >= args.Count ||
                        !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out timeoutSeconds) ||
                        timeoutSeconds < MinTimeoutSeconds ||
                        timeoutSeconds > MaxTimeoutSeconds)
                    {
                        await stderr.WriteLineAsync($"Invalid --timeout value (expected integer seconds in range {MinTimeoutSeconds}..{MaxTimeoutSeconds}).").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia doctor'. Run 'ravia doctor --help' for usage.").ConfigureAwait(false);
                    return 2;
            }
        }

        IDoctorEnvironment env = environment ?? SystemDoctorEnvironment.Instance;
        TimeSpan timeout = TimeSpan.FromSeconds(timeoutSeconds);

        Task<IReadOnlyList<DoctorCheckResult>> dotnetTask = DoctorProbes.ProbeDotNetAsync(env, runner, target, nativeMode, timeout, ct);
        Task<IReadOnlyList<DoctorCheckResult>> appleTask = DoctorProbes.ProbeAppleAsync(env, runner, target, nativeMode, timeout, ct);
        Task<IReadOnlyList<DoctorCheckResult>> androidTask = DoctorProbes.ProbeAndroidAsync(env, runner, target, nativeMode, timeout, ct);
        Task<IReadOnlyList<DoctorCheckResult>> rustTask = DoctorProbes.ProbeRustAsync(env, runner, target, nativeMode, timeout, ct);

        await Task.WhenAll(dotnetTask, appleTask, androidTask, rustTask).ConfigureAwait(false);

        var checks = new List<DoctorCheckResult>(16);
        checks.AddRange(dotnetTask.Result);
        checks.Add(DoctorProbes.ProbeSoftwareRenderer(env, target, nativeMode));
        checks.AddRange(appleTask.Result);
        checks.AddRange(androidTask.Result);
        checks.AddRange(rustTask.Result);

        DoctorCheckStatus overall = ComputeOverallStatus(checks);
        int exitCode = overall == DoctorCheckStatus.Fail || (strict && overall == DoctorCheckStatus.Warn) ? 1 : 0;

        var report = new DoctorReport(
            SchemaVersion: "1.0",
            HostOs: env.OsDisplayName,
            HostArchitecture: env.ProcessArchitecture.ToString(),
            Target: target,
            Strict: strict,
            OverallStatus: overall,
            ExitCode: exitCode,
            Checks: checks,
            NativeMode: nativeMode);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.DoctorReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
            return exitCode;
        }

        await WriteHumanReportAsync(report, stdout).ConfigureAwait(false);
        return exitCode;
    }

    private static DoctorCheckStatus ComputeOverallStatus(IReadOnlyList<DoctorCheckResult> checks)
    {
        bool anyWarn = false;
        for (int i = 0; i < checks.Count; i++)
        {
            DoctorCheckStatus st = checks[i].Status;
            if (st == DoctorCheckStatus.Fail)
            {
                return DoctorCheckStatus.Fail;
            }

            if (st == DoctorCheckStatus.Warn)
            {
                anyWarn = true;
            }
        }

        return anyWarn ? DoctorCheckStatus.Warn : DoctorCheckStatus.Pass;
    }

    private static async Task WriteHumanReportAsync(DoctorReport report, TextWriter stdout)
    {
        await stdout.WriteLineAsync($"Ravia Doctor ({report.HostOs} {report.HostArchitecture}, target: {report.Target}{(report.Strict ? ", strict" : string.Empty)})").ConfigureAwait(false);
        await stdout.WriteLineAsync().ConfigureAwait(false);

        int passCount = 0;
        int warnCount = 0;
        int failCount = 0;
        int skipCount = 0;

        for (int i = 0; i < report.Checks.Count; i++)
        {
            DoctorCheckResult check = report.Checks[i];
            string badge = check.Status switch
            {
                DoctorCheckStatus.Pass => "[PASS]",
                DoctorCheckStatus.Warn => "[WARN]",
                DoctorCheckStatus.Fail => "[FAIL]",
                _ => "[SKIP]",
            };

            switch (check.Status)
            {
                case DoctorCheckStatus.Pass: passCount++; break;
                case DoctorCheckStatus.Warn: warnCount++; break;
                case DoctorCheckStatus.Fail: failCount++; break;
                default: skipCount++; break;
            }

            await stdout.WriteLineAsync($"{badge} {check.Name} ({check.Id}): {check.Summary}").ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(check.FixCommand))
            {
                await stdout.WriteLineAsync($"       Fix: {check.FixCommand}").ConfigureAwait(false);
            }
        }

        await stdout.WriteLineAsync().ConfigureAwait(false);
        await stdout.WriteLineAsync($"Summary: {passCount} passed, {warnCount} warnings, {failCount} failed, {skipCount} skipped (exit {report.ExitCode}).").ConfigureAwait(false);
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia doctor [options]");
        stdout.WriteLine();
        stdout.WriteLine("Validate .NET 11, Xcode/iOS/macOS, Android SDK/NDK/JDK/Vulkan AVD, and optional Rust/UniFFI prerequisites.");
        stdout.WriteLine();
        stdout.WriteLine("Changes nothing. To install what is missing, run 'ravia setup'.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -t, --target <target>         Scope required checks: all (default), portable, desktop, macos, windows, linux, ios, android, web, rust");
        stdout.WriteLine("  --native-mode <mode>          Scope native/Rust checks: managed-only, prebuilt, source");
        stdout.WriteLine("  --json                  Emit machine-readable JSON report (camelCase, lowercase status enums)");
        stdout.WriteLine("  --strict                Treat warnings as exit code 1");
        stdout.WriteLine("  --timeout <seconds>     Per-probe subprocess timeout in seconds (1..120, default: 5)");
        stdout.WriteLine("  -h, --help              Show this help message");
    }
}
