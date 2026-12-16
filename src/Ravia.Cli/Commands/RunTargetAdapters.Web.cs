using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal static partial class RunTargetAdapters
{
    private const string AppUrlPrefix = "App url:";
    private const string NowListeningPrefix = "Now listening on:";

    private static bool TryValidateAndResolveWebOptions(
        ResolvedRunProject project,
        RunCommandOptions options,
        ILoopbackPortProbe portProbe,
        IDoctorEnvironment env,
        List<string> warnings,
        out string? webRenderer,
        out bool launchBrowser,
        out string tunnelMode,
        out int? hostPort,
        out int? devicePort,
        out string? error,
        out int exitCode)
    {
        webRenderer = null;
        launchBrowser = false;
        tunnelMode = "none";
        hostPort = null;
        devicePort = null;
        error = null;
        exitCode = 0;

        if (project.Target != RunTarget.Web)
        {
            if (!string.IsNullOrWhiteSpace(options.WebRenderer))
            {
                error = $"Option '--web-renderer' is only supported for target 'web' (resolved target: '{RunOptionsParser.ToTargetToken(project.Target)}').";
                exitCode = 2;
                return false;
            }

            return true;
        }

        webRenderer = !string.IsNullOrWhiteSpace(options.WebRenderer)
            ? options.WebRenderer.Trim().ToLowerInvariant()
            : (!string.IsNullOrWhiteSpace(project.DefaultWebRenderer)
                ? project.DefaultWebRenderer.Trim().ToLowerInvariant()
                : "html");

        bool relayEnabled = !options.EffectiveNoTunnel;
        if (options.IsRelease && !options.NoTunnel)
        {
            warnings.Add("Configuration 'Release' automatically disables the Web diagnostics relay (--no-tunnel) to keep Release WASM bundles production-identical.");
        }

        if (relayEnabled)
        {
            if (options.ExplicitPort is { } explicitPort)
            {
                if (!portProbe.IsPortAvailable(explicitPort))
                {
                    error = $"Diagnostics host port {explicitPort} is already bound on 127.0.0.1. Choose a different --port or stop the conflicting session.";
                    exitCode = 1;
                    return false;
                }

                hostPort = explicitPort;
            }
            else
            {
                int? freePort = portProbe.FindAvailablePort(
                    RaviaDiagnosticsAgent.DefaultPort,
                    RaviaDiagnosticsAgent.DefaultPort + 9);
                if (freePort is null)
                {
                    error = $"No free loopback diagnostics port available in range {RaviaDiagnosticsAgent.DefaultPort}..{RaviaDiagnosticsAgent.DefaultPort + 9}.";
                    exitCode = 1;
                    return false;
                }

                hostPort = freePort.Value;
            }

            tunnelMode = "web-relay";
            devicePort = hostPort;
        }

        launchBrowser = ShouldAutoLaunchWebBrowser(options, env);
        return true;
    }

    private static RunPlannedCommand BuildWebPlannedCommand(
        ResolvedRunProject project,
        RunCommandOptions options,
        string tfm,
        string tunnelMode,
        bool launchBrowser)
    {
        var args = new List<string>();
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        bool isWatch = options.Watch && !options.IsRelease;
        if (isWatch)
        {
            args.AddRange(["watch", "--non-interactive", "run", "--project", project.ProjectPath, "-f", tfm, "-c", options.Configuration]);
            env["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"] = "true";
        }
        else
        {
            args.AddRange(["run", "--project", project.ProjectPath, "-f", tfm, "-c", options.Configuration]);
        }

        if (!string.IsNullOrWhiteSpace(options.WebRenderer))
        {
            args.Add($"-p:RaviaWebRenderer={options.WebRenderer.Trim().ToLowerInvariant()}");
        }

        // Suppress duplicate browser launches from Ravia.Web.DevHost & `dotnet watch` whenever
        // `ravia run` owns the browser launch (web-relay) or browser launch is suppressed.
        bool cliOwnsOrSuppressesBrowser =
            string.Equals(tunnelMode, "web-relay", StringComparison.OrdinalIgnoreCase) ||
            options.NoBrowser ||
            options.NonInteractive ||
            !launchBrowser;

        if (cliOwnsOrSuppressesBrowser)
        {
            args.Add("-p:RaviaLaunchBrowser=false");
            env["RAVIA_NO_BROWSER"] = "1";
            if (isWatch)
            {
                env["DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER"] = "1";
            }
        }

        return new RunPlannedCommand("dotnet", args, env.Count > 0 ? env : null);
    }

    /// <summary>Determines whether <c>ravia run -t web</c> should open the OS browser when the dev server starts listening.</summary>
    internal static bool ShouldAutoLaunchWebBrowser(RunCommandOptions options, IDoctorEnvironment env)
    {
        if (options.NoBrowser || options.NonInteractive)
        {
            return false;
        }

        if (IsTruthyEnv(env.GetEnvironmentVariable("CI")) ||
            IsTruthyEnv(env.GetEnvironmentVariable("RAVIA_NO_BROWSER")))
        {
            return false;
        }

        return true;
    }

    /// <summary>Extracts a validated absolute <c>http://</c> or <c>https://</c> listening URI from <c>WasmAppHost</c>/<c>Ravia.Web.DevHost</c> stdout.</summary>
    internal static bool TryExtractWebListeningUrl(string? line, [NotNullWhen(true)] out Uri? listeningUri)
    {
        listeningUri = null;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = line.AsSpan().Trim();
        ReadOnlySpan<char> candidate;
        if (trimmed.StartsWith(NowListeningPrefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            candidate = trimmed[NowListeningPrefix.Length..].Trim();
        }
        else if (trimmed.StartsWith(AppUrlPrefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            candidate = trimmed[AppUrlPrefix.Length..].Trim();
        }
        else
        {
            return false;
        }

        int spaceIdx = candidate.IndexOfAny(' ', '\t');
        if (spaceIdx > 0)
        {
            candidate = candidate[..spaceIdx];
        }

        if (!Uri.TryCreate(candidate.ToString(), UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        listeningUri = parsed;
        return true;
    }

    /// <summary>
    /// Formats the browser launch URL, appending only the public loopback diagnostics port in the
    /// URL fragment (<c>#ravia-diag-port=&lt;port&gt;</c>, zero secrets in process argv).
    /// </summary>
    internal static string BuildDiagnosticsBrowserUrl(Uri listeningUri, int? relayPort)
    {
        ArgumentNullException.ThrowIfNull(listeningUri);
        string baseUrl = listeningUri.AbsoluteUri;
        if (relayPort is not { } port || port is < 1 or > 65535)
        {
            return baseUrl;
        }

        int hashIdx = baseUrl.IndexOf('#');
        if (hashIdx >= 0)
        {
            baseUrl = baseUrl[..hashIdx];
        }

        return $"{baseUrl}#ravia-diag-port={port.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Builds a shell-injection-safe <see cref="ProcessStartInfo"/> for opening <paramref name="url"/> in the OS browser.</summary>
    internal static ProcessStartInfo? CreateSafeBrowserLaunchStartInfo(string url, IDoctorEnvironment env)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ||
            (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (env.IsMacOS)
        {
            var psi = new ProcessStartInfo("open")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(url);
            return psi;
        }

        if (env.IsWindows)
        {
            return new ProcessStartInfo(url)
            {
                UseShellExecute = true,
            };
        }

        if (env.IsLinux)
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

    [ExcludeFromCodeCoverage]
    internal static void TryLaunchOsBrowser(string url, IDoctorEnvironment env, TextWriter stderr)
    {
        ProcessStartInfo? psi = CreateSafeBrowserLaunchStartInfo(url, env);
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
            stderr.WriteLine($"[ravia run] Could not auto-open browser for {url}: {ex.Message}");
        }
    }

    private static bool IsTruthyEnv(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal) ||
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);

    private static void CollectCngManifestsUnder(string rootDir, string fileName, List<string> output)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        try
        {
            foreach (string path in Directory.EnumerateFiles(rootDir, fileName, SearchOption.AllDirectories))
            {
                string? parentName = Path.GetFileName(Path.GetDirectoryName(path));
                if (string.Equals(parentName, "ravia-cng", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add(path);
                }
            }
        }
        catch (IOException)
        {
            // Ignore transient intermediate directory traversal errors.
        }
    }

    private static bool TryReadAndroidManifestPackage(IReadOnlyList<string> manifestCandidates, out string? packageName)
    {
        for (int i = 0; i < manifestCandidates.Count; i++)
        {
            if (!File.Exists(manifestCandidates[i]))
            {
                continue;
            }

            try
            {
                System.Xml.Linq.XDocument doc = AssetsGenerator.LoadXmlSafe(manifestCandidates[i]);
                string? pkg = (string?)doc.Root?.Attribute("package");
                if (!string.IsNullOrWhiteSpace(pkg))
                {
                    packageName = pkg.Trim();
                    return true;
                }
            }
            catch
            {
                // Ignore malformed manifest and fall back to next candidate or assembly name.
            }
        }

        packageName = null;
        return false;
    }
}
