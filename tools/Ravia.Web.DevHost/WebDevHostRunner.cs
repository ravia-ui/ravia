using System.Diagnostics;

namespace Ravia.Web.DevHost;

/// <summary>
/// Pure-.NET development host wrapper around the .NET SDK's <c>WasmAppHost.dll</c>.
/// Translates <c>App url: &lt;url&gt;</c> into Kestrel's standard <c>Now listening on: &lt;url&gt;</c>
/// (so <c>dotnet watch</c>, Rider, and Visual Studio auto-open the browser identically to Blazor) and
/// opens the default OS browser automatically on direct <c>dotnet run</c>.
/// </summary>
public static class WebDevHostRunner
{
    private const string AppUrlPrefix = "App url:";
    private const string NowListeningPrefix = "Now listening on:";

    /// <summary>
    /// Extracts a validated <c>http://</c> or <c>https://</c> URL from a <c>WasmAppHost</c> or Kestrel stdout line.
    /// </summary>
    public static bool TryExtractListeningUrl(string? line, out string url, out bool isAppUrlLine)
    {
        url = string.Empty;
        isAppUrlLine = false;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = line.AsSpan().Trim();
        ReadOnlySpan<char> candidate;
        if (trimmed.StartsWith(AppUrlPrefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            isAppUrlLine = true;
            candidate = trimmed.Slice(AppUrlPrefix.Length).Trim();
        }
        else if (trimmed.StartsWith(NowListeningPrefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            candidate = trimmed.Slice(NowListeningPrefix.Length).Trim();
        }
        else
        {
            return false;
        }

        int spaceIdx = candidate.IndexOfAny(' ', '\t');
        if (spaceIdx > 0)
        {
            candidate = candidate.Slice(0, spaceIdx);
        }

        string candidateStr = candidate.ToString();
        if (!IsSafeHttpUrl(candidateStr))
        {
            return false;
        }

        url = candidateStr;
        return true;
    }

    /// <summary>Validates that <paramref name="url"/> is an absolute <c>http://</c> or <c>https://</c> URI.</summary>
    public static bool IsSafeHttpUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) &&
        (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Processes a single stdout line from <c>WasmAppHost.dll</c>, forwarding it verbatim,
    /// emitting <c>Now listening on: &lt;url&gt;</c> when <c>App url:</c> is seen, and triggering
    /// the OS browser launcher once when <paramref name="shouldLaunchBrowser"/> is <see langword="true"/>.
    /// </summary>
    public static void ProcessHostOutputLine(
        string line,
        TextWriter stdout,
        bool shouldLaunchBrowser,
        ref bool browserLaunched,
        Action<string> openBrowser)
    {
        stdout.WriteLine(line);
        if (!TryExtractListeningUrl(line, out string url, out bool isAppUrlLine))
        {
            return;
        }

        if (isAppUrlLine)
        {
            stdout.WriteLine($"{NowListeningPrefix} {url}");
        }

        stdout.Flush();

        if (shouldLaunchBrowser && !browserLaunched)
        {
            browserLaunched = true;
            openBrowser(url);
        }
    }

    /// <summary>Builds a shell-injection-safe <see cref="ProcessStartInfo"/> to open <paramref name="url"/> in the default OS browser.</summary>
    public static ProcessStartInfo? CreateBrowserLaunchStartInfo(string url, bool isMacOs, bool isWindows, bool isLinux)
    {
        if (!IsSafeHttpUrl(url))
        {
            return null;
        }

        if (isMacOs)
        {
            var psi = new ProcessStartInfo("open")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(url);
            return psi;
        }

        if (isWindows)
        {
            return new ProcessStartInfo(url)
            {
                UseShellExecute = true,
            };
        }

        if (isLinux)
        {
            var psi = new ProcessStartInfo("xdg-open")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(url);
            return psi;
        }

        return null;
    }

    /// <summary>Builds the <see cref="ProcessStartInfo"/> that executes <c>dotnet exec WasmAppHost.dll ...</c>.</summary>
    public static ProcessStartInfo CreateWasmHostStartInfo(WebDevHostOptions options)
    {
        var psi = new ProcessStartInfo(options.DotnetHostPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = false,
        };
        psi.ArgumentList.Add("exec");
        psi.ArgumentList.Add(options.WasmAppHostPath);
        foreach (string arg in options.ForwardedArguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }

    /// <summary>Executes <c>WasmAppHost.dll</c> and relays stdout/stderr, URL translation, browser launch, and termination.</summary>
    public static async Task<int> RunAsync(
        WebDevHostOptions options,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?> getEnv,
        Action<string>? openBrowserOverride = null)
    {
        if (!File.Exists(options.WasmAppHostPath))
        {
            await stderr.WriteLineAsync($"[Ravia.Web.DevHost] WasmAppHost.dll not found at '{options.WasmAppHostPath}'.").ConfigureAwait(false);
            return 1;
        }

        bool shouldLaunchBrowser = WebDevHostOptions.ShouldAutoLaunchBrowser(
            options.LaunchBrowserMode,
            options.ProjectDirectory,
            getEnv);

        Action<string> openBrowser = openBrowserOverride ?? (url => TryOpenDefaultBrowser(url, stderr));
        ProcessStartInfo psi = CreateWasmHostStartInfo(options);

        using var child = new Process { StartInfo = psi };
        if (!child.Start())
        {
            await stderr.WriteLineAsync("[Ravia.Web.DevHost] Failed to start WasmAppHost process.").ConfigureAwait(false);
            return 1;
        }

        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            TryTerminateProcess(child);
        };
        EventHandler exitHandler = (_, _) => TryTerminateProcess(child);

        Console.CancelKeyPress += cancelHandler;
        AppDomain.CurrentDomain.ProcessExit += exitHandler;
        try
        {
            bool browserLaunched = false;
            Task stdoutTask = Task.Run(async () =>
            {
                while (await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    ProcessHostOutputLine(line, stdout, shouldLaunchBrowser, ref browserLaunched, openBrowser);
                }
            });

            Task stderrTask = Task.Run(async () =>
            {
                while (await child.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    await stderr.WriteLineAsync(line).ConfigureAwait(false);
                }
            });

            await Task.WhenAll(stdoutTask, stderrTask, child.WaitForExitAsync()).ConfigureAwait(false);
            return child.ExitCode;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            AppDomain.CurrentDomain.ProcessExit -= exitHandler;
        }
    }

    private static void TryOpenDefaultBrowser(string url, TextWriter stderr)
    {
        ProcessStartInfo? psi = CreateBrowserLaunchStartInfo(
            url,
            OperatingSystem.IsMacOS(),
            OperatingSystem.IsWindows(),
            OperatingSystem.IsLinux());
        if (psi is null)
        {
            return;
        }

        try
        {
            using Process? proc = Process.Start(psi);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            stderr.WriteLine($"[Ravia.Web.DevHost] Could not auto-open browser for {url}: {ex.Message}");
        }
    }

    private static void TryTerminateProcess(Process child)
    {
        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Best-effort shutdown.
        }
    }
}
