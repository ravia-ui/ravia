using System.ComponentModel;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia setup [--target android|ios|desktop|web]... [--dry-run] [--yes] [--accept-android-licenses]</c>:
/// installs what is missing to build for the chosen platforms. It runs only official installers, always asks first, never
/// uses <c>sudo</c> and never changes a shell profile.
/// </summary>
internal static class SetupCommand
{
    private const string LicenseUrl = "https://developer.android.com/studio/terms";
    private const string TargetValues = "android, ios, desktop or web";

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        IDoctorEnvironment? environment = null,
        RunCommandDependencies? dependencies = null,
        CancellationToken ct = default)
    {
        var targets = new List<string>(4);
        bool dryRun = false;
        bool yes = false;
        bool licenseAccepted = false;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "-y":
                case "--yes":
                    yes = true;
                    break;
                case "--accept-android-licenses":
                    licenseAccepted = true;
                    break;
                case "-t":
                case "--target":
                    if (!TryAddTargets(i + 1 < args.Count ? args[++i] : string.Empty, targets))
                    {
                        await stderr.WriteLineAsync($"Option '--target' needs {TargetValues}.").ConfigureAwait(false);
                        return 2;
                    }

                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{args[i]}' for 'ravia setup'. Run 'ravia setup --help' for usage.").ConfigureAwait(false);
                    return 2;
            }
        }

        TextReader? input = dependencies is not null ? dependencies.InteractiveInput : Console.IsInputRedirected ? null : Console.In;
        try
        {
            if (targets.Count == 0)
            {
                if (input is null)
                {
                    await stderr.WriteLineAsync($"Choose what to prepare: --target {TargetValues}. The option can be repeated.").ConfigureAwait(false);
                    return 2;
                }

                await stdout.WriteAsync("What do you want to build for? (android, ios, desktop, web; several with spaces) ").ConfigureAwait(false);
                if (!TryAddTargets(await ReadLineAsync(input, ct).ConfigureAwait(false), targets))
                {
                    await stderr.WriteLineAsync($"Please answer with {TargetValues}.").ConfigureAwait(false);
                    return 2;
                }
            }

            IDoctorEnvironment env = environment ?? SystemDoctorEnvironment.Instance;
            string workingDirectory = dependencies?.WorkingDirectory ?? Environment.CurrentDirectory;
            using var workspace = new SetupWorkspace(workingDirectory);
            var session = new Session(
                stdout,
                stderr,
                input,
                new SetupPlanner(env, runner, targets, workspace),
                dependencies?.StreamingRunner ?? SystemStreamingProcessRunner.Instance,
                workingDirectory,
                workspace.Root,
                dryRun,
                yes,
                licenseAccepted);
            return await session.RunAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Stopped. Run 'ravia setup' again to continue.").ConfigureAwait(false);
            return 1;
        }
    }

    private static bool TryAddTargets(string? text, List<string> targets)
    {
        string[] names = (text ?? string.Empty).ToLowerInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string name in names)
        {
            if (name is not ("android" or "ios" or "desktop" or "web"))
            {
                return false;
            }

            if (!targets.Contains(name))
            {
                targets.Add(name);
            }
        }

        return names.Length > 0;
    }

    /// <summary>Reads on another thread, because a console read cannot be cancelled and would swallow Ctrl+C.</summary>
    private static Task<string?> ReadLineAsync(TextReader input, CancellationToken ct) =>
        Task.Run(input.ReadLine, CancellationToken.None).WaitAsync(ct);

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia setup [--target <platform>]... [options]");
        stdout.WriteLine();
        stdout.WriteLine("Install what is missing to build Ravia apps. Shows the list first and asks before it installs anything.");
        stdout.WriteLine("What needs administrator rights or Xcode is not installed; setup prints the command for you instead.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -t, --target <platform>      android, ios, desktop or web; can be repeated. Without it, setup asks.");
        stdout.WriteLine("  --dry-run                    Show the list and the exact commands, install nothing");
        stdout.WriteLine("  -y, --yes                    Do not ask (for CI). Does not accept the Android licence");
        stdout.WriteLine("  --accept-android-licenses    Accept Google's Android SDK licence: " + LicenseUrl);
        stdout.WriteLine("  -h, --help                   Show this help message");
        stdout.WriteLine();
        stdout.WriteLine("Exit codes: 0 everything is ready, 1 something is still missing, 2 wrong options.");
    }

    /// <summary>One run: check, show, ask, install one step, check again.</summary>
    private sealed class Session(
        TextWriter stdout,
        TextWriter stderr,
        TextReader? input,
        SetupPlanner planner,
        IStreamingProcessRunner streamingRunner,
        string workingDirectory,
        string temporaryFolder,
        bool dryRun,
        bool yes,
        bool licenseAccepted)
    {
        private readonly HashSet<string> _agreed = new(StringComparer.Ordinal);
        private readonly HashSet<string> _attempted = new(StringComparer.Ordinal);

        public async Task<int> RunAsync(CancellationToken ct)
        {
            await stdout.WriteLineAsync("Checking this computer...").ConfigureAwait(false);
            while (true)
            {
                IReadOnlyList<SetupStep> steps = await planner.CreatePlanAsync(ct).ConfigureAwait(false);
                SetupStep? next = steps.FirstOrDefault(s => s.State == SetupStepState.Missing && !_attempted.Contains(s.Id));
                bool needsAnswer = next is not null && !_agreed.Contains(next.Id);
                if (next is null || needsAnswer || dryRun)
                {
                    await WriteListAsync(steps).ConfigureAwait(false);
                }

                if (next is null || dryRun)
                {
                    return await FinishAsync(steps).ConfigureAwait(false);
                }

                if (needsAnswer && !await AskAsync(steps, ct).ConfigureAwait(false))
                {
                    return 1;
                }

                if (_attempted.Add(next.Id))
                {
                    await InstallAsync(next, ct).ConfigureAwait(false);
                }
            }
        }

        private async Task<int> FinishAsync(IReadOnlyList<SetupStep> steps)
        {
            if (steps.All(static s => s.State == SetupStepState.Ready))
            {
                await stdout.WriteLineAsync("Everything is ready.").ConfigureAwait(false);
                return 0;
            }

            await stdout.WriteLineAsync(dryRun
                ? "Nothing was installed (--dry-run)."
                : "Not ready yet. Do the steps above, then run 'ravia setup' again.").ConfigureAwait(false);
            return 1;
        }

        /// <summary>Asks once for everything setup can install, and separately for Google's licence.</summary>
        private async Task<bool> AskAsync(IReadOnlyList<SetupStep> steps, CancellationToken ct)
        {
            // Waiting steps follow without another question, unless they wait for something only the developer can do.
            bool includeWaiting = steps.Any(static s => s.Id == SetupPlanner.WorkloadsId && s.State == SetupStepState.Missing);
            SetupStep[] offered = [.. steps.Where(s =>
                !_agreed.Contains(s.Id) && !_attempted.Contains(s.Id) &&
                (s.State == SetupStepState.Missing || (includeWaiting && s.State == SetupStepState.Waiting)))];

            if (!yes)
            {
                if (input is null)
                {
                    await stderr.WriteLineAsync("Nothing was installed: there is no terminal to ask in. Add --yes to install without a question.").ConfigureAwait(false);
                    return false;
                }

                if (!await ConfirmAsync(offered.Length == 1 ? "Install this?" : $"Install these {offered.Length}?", ct).ConfigureAwait(false))
                {
                    await stdout.WriteLineAsync("Nothing was installed.").ConfigureAwait(false);
                    return false;
                }
            }

            foreach (SetupStep step in offered)
            {
                _agreed.Add(step.Id);
            }

            SetupStep? licensed = offered.FirstOrDefault(static s => s.NeedsAndroidLicense);
            if (licensed is null || licenseAccepted)
            {
                return true;
            }

            if (yes || input is null)
            {
                await stderr.WriteLineAsync($"Skipped: {licensed.Title}. Read Google's licence at {LicenseUrl} and add --accept-android-licenses to accept it.").ConfigureAwait(false);
            }
            else
            {
                await stdout.WriteLineAsync($"The Android SDK has its own licence: {LicenseUrl}").ConfigureAwait(false);
                licenseAccepted = await ConfirmAsync("Do you accept Google's licence?", ct).ConfigureAwait(false);
            }

            if (!licenseAccepted)
            {
                _attempted.Add(licensed.Id);
            }

            return true;
        }

        private async Task<bool> ConfirmAsync(string question, CancellationToken ct)
        {
            await stdout.WriteAsync(question + " [y/N] ").ConfigureAwait(false);
            string? answer = await ReadLineAsync(input!, ct).ConfigureAwait(false);
            return answer?.Trim().ToLowerInvariant() is "y" or "yes";
        }

        private async Task InstallAsync(SetupStep step, CancellationToken ct)
        {
            await stdout.WriteLineAsync($"==> {step.Title}").ConfigureAwait(false);
            var outputLock = new Lock();
            void WriteLine(string line)
            {
                lock (outputLock)
                {
                    stdout.WriteLine("    " + line);
                }
            }

            SetupCommandLine command = step.Command!;
            try
            {
                IStreamingProcessHandle process = streamingRunner.Start(
                    new StreamingProcessStartInfo(command.FileName, command.Arguments, workingDirectory),
                    WriteLine,
                    WriteLine);
                await using (process.ConfigureAwait(false))
                {
                    int exitCode = await process.WaitForExitAsync(ct).ConfigureAwait(false);
                    if (exitCode != 0)
                    {
                        await stderr.WriteLineAsync($"Failed: {step.Title} (exit code {exitCode}). The messages above say why.").ConfigureAwait(false);
                    }
                }
            }
            catch (Win32Exception ex)
            {
                await stderr.WriteLineAsync($"Could not start '{command.FileName}': {ex.Message}").ConfigureAwait(false);
            }
        }

        private async Task WriteListAsync(IReadOnlyList<SetupStep> steps)
        {
            await stdout.WriteLineAsync().ConfigureAwait(false);
            int number = 0;
            int workloadNumber = 0;
            foreach (SetupStep step in steps)
            {
                if (step.State == SetupStepState.Ready)
                {
                    await stdout.WriteLineAsync($"Ready     {step.Title}").ConfigureAwait(false);
                }
                else
                {
                    number++;
                    workloadNumber = step.Id == SetupPlanner.WorkloadsId ? number : workloadNumber;
                    (string label, string suffix) = step.State switch
                    {
                        SetupStepState.Missing => ("Missing  ", string.Empty),
                        SetupStepState.Waiting => ("Waiting  ", $" (after step {workloadNumber})"),
                        _ => ("To do    ", string.Empty),
                    };
                    await stdout.WriteLineAsync($"{label} {number}. {step.Title}{suffix}").ConfigureAwait(false);
                }

                if (step.Detail is not null)
                {
                    await stdout.WriteLineAsync($"             {step.Detail}").ConfigureAwait(false);
                }

                if (dryRun && step.Command is not null)
                {
                    await stdout.WriteLineAsync($"             {step.Command.ToString().Replace(temporaryFolder, "<temporary folder>", StringComparison.Ordinal)}").ConfigureAwait(false);
                }
            }

            await stdout.WriteLineAsync().ConfigureAwait(false);
        }
    }
}
