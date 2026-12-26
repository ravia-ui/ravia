using System.Globalization;
using System.Text.Json.Serialization;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Target platform selected for <c>ravia run</c>.</summary>
internal enum RunTarget
{
    Auto,
    MacOs,
    Ios,
    Android,
    Web,
}

/// <summary>Concrete iOS launch mechanism chosen by <see cref="RunDeviceSelector"/>.</summary>
internal enum IosLaunchKind
{
    None,
    Simulator,
    PhysicalUsb,
}

/// <summary>Parsed command-line options for <c>ravia run</c>.</summary>
internal sealed class RunCommandOptions
{
    public string? ProjectPath { get; init; }
    public RunTarget Target { get; init; } = RunTarget.Auto;
    public string? DeviceQuery { get; init; }
    public bool Watch { get; init; }
    public string Configuration { get; init; } = "Debug";
    public int? ExplicitPort { get; init; }
    public bool NoTunnel { get; init; }
    public bool NoLogs { get; init; }
    public bool NoHotReload { get; init; }
    public bool NonInteractive { get; init; }
    public bool Lan { get; init; }
    public bool Qr { get; init; }
    public string? LanHost { get; init; }
    public string? WebRenderer { get; init; }
    public string? Renderer { get; init; }
    public string? NativeMode { get; init; }
    public string? NativeModeMsBuild { get; init; }
    public string? Rid { get; init; }
    public bool NoBrowser { get; init; }
    public bool DryRun { get; init; }
    public bool Json { get; init; }
    public bool ShowHelp { get; init; }
    public IReadOnlyList<string> AppArgs { get; init; } = Array.Empty<string>();

    public bool IsRelease => string.Equals(Configuration, "Release", StringComparison.OrdinalIgnoreCase);

    public bool EffectiveNoTunnel => NoTunnel || IsRelease;
}

/// <summary>
/// Single bundled dependency container for <c>ravia run</c> test seams so <see cref="RaviaCliApp"/>
/// stays clean and modular without wide parameter proliferation.
/// </summary>
internal sealed record RunCommandDependencies(
    IStreamingProcessRunner? StreamingRunner = null,
    ILoopbackPortProbe? PortProbe = null,
    IFileChangeWatcherFactory? WatcherFactory = null,
    IInteractiveKeySource? KeySource = null,
    Func<Uri, CancellationToken, Task<IRunDiagnosticsClient>>? DiagnosticsClientFactory = null,
    Func<int, int, string?, IProcessCommandRunner?, CancellationToken, Task<IosUsbTunnelHandle>>? IosUsbTunnelStarter = null,
    TimeSpan? WatchDebounceWindow = null,
    TimeSpan? DiagnosticsConnectTimeout = null,
    string? WorkingDirectory = null,
    ILanAddressProvider? LanAddressProvider = null,
    Action<string>? BrowserLauncher = null,
    Func<int, IWebDiagnosticsRelay>? WebDiagnosticsRelayFactory = null,
    TextReader? InteractiveInput = null);

/// <summary>Planned external subprocess invocation serialized in <see cref="RunExecutionPlanReport"/>.</summary>
internal sealed record RunPlannedCommand(
    string FileName,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string>? Environment = null);

/// <summary>Machine-readable execution plan emitted by <c>ravia run --dry-run --json</c>.</summary>
internal sealed record RunExecutionPlanReport(
    string SchemaVersion,
    string Target,
    string ProjectPath,
    string? TargetFramework,
    string Configuration,
    bool Watch,
    bool HotReloadEnabled,
    string TunnelMode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? DiagnosticsPort,
    int? DeviceDiagnosticsPort,
    string? DeviceId,
    string? DeviceName,
    string? IosLaunchMode,
    string? ApplicationId,
    IReadOnlyList<string> WatchRoots,
    IReadOnlyList<string> AppArgs,
    IReadOnlyList<RunPlannedCommand> Commands,
    IReadOnlyList<string> Warnings,
    bool LanEnabled = false,
    string? LanHost = null,
    string? WebRenderer = null,
    bool LaunchBrowser = false,
    string? Renderer = null,
    string? NativeMode = null,
    string? Rid = null);

/// <summary>Parser and validator for <c>ravia run</c> command-line arguments.</summary>
internal static class RunOptionsParser
{
    private const int MaxDeviceQueryLength = 256;

    public static bool TryParse(
        IReadOnlyList<string> args,
        out RunCommandOptions? options,
        out string? error)
    {
        options = null;
        error = null;

        string? projectPath = null;
        RunTarget target = RunTarget.Auto;
        string? deviceQuery = null;
        bool watch = false;
        string configuration = "Debug";
        int? explicitPort = null;
        bool noTunnel = false;
        bool noLogs = false;
        bool noHotReload = false;
        bool nonInteractive = false;
        bool lan = false;
        bool qr = false;
        string? lanHost = null;
        string? webRenderer = null;
        string? renderer = null;
        string? nativeMode = null;
        string? nativeModeMsBuild = null;
        string? rid = null;
        bool noBrowser = false;
        bool dryRun = false;
        bool json = false;
        bool showHelp = false;
        var appArgs = new List<string>();

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg == "--")
            {
                for (int j = i + 1; j < args.Count; j++)
                {
                    appArgs.Add(args[j]);
                }

                break;
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    break;

                case "-t":
                case "--target":
                    if (!TryReadValue(args, ref i, arg, out string? rawTarget, out error))
                    {
                        return false;
                    }

                    if (!TryParseTarget(rawTarget!, out target))
                    {
                        error = $"Unsupported --target '{rawTarget}'. Expected auto, macos, ios, android, or web.";
                        return false;
                    }

                    break;

                case "-d":
                case "--device":
                    if (!TryReadValue(args, ref i, arg, out string? rawDevice, out error))
                    {
                        return false;
                    }

                    if (!TryValidateDeviceQuery(rawDevice!, out error))
                    {
                        return false;
                    }

                    deviceQuery = rawDevice;
                    break;

                case "--watch":
                    watch = true;
                    break;

                case "--no-watch":
                    watch = false;
                    break;

                case "-c":
                case "--configuration":
                    if (!TryReadValue(args, ref i, arg, out string? rawCfg, out error))
                    {
                        return false;
                    }

                    if (string.Equals(rawCfg, "Debug", StringComparison.OrdinalIgnoreCase))
                    {
                        configuration = "Debug";
                    }
                    else if (string.Equals(rawCfg, "Release", StringComparison.OrdinalIgnoreCase))
                    {
                        configuration = "Release";
                    }
                    else
                    {
                        error = $"Unsupported --configuration '{rawCfg}'. Expected Debug or Release.";
                        return false;
                    }

                    break;

                case "-p":
                case "--port":
                    if (!TryReadValue(args, ref i, arg, out string? rawPort, out error))
                    {
                        return false;
                    }

                    if (!int.TryParse(rawPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ||
                        port is < 1 or > 65535)
                    {
                        error = $"Invalid --port '{rawPort}'. Expected an integer between 1 and 65535.";
                        return false;
                    }

                    explicitPort = port;
                    break;

                case "--no-tunnel":
                    noTunnel = true;
                    break;

                case "--no-logs":
                    noLogs = true;
                    break;

                case "--no-hot-reload":
                    noHotReload = true;
                    break;

                case "--non-interactive":
                    nonInteractive = true;
                    break;

                case "--lan":
                    lan = true;
                    break;

                case "--qr":
                    qr = true;
                    lan = true;
                    break;

                case "--lan-host":
                    if (!TryReadValue(args, ref i, arg, out string? rawLanHost, out error))
                    {
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(rawLanHost) || rawLanHost.Trim().StartsWith('-'))
                    {
                        error = $"Invalid --lan-host '{rawLanHost}'.";
                        return false;
                    }

                    lanHost = rawLanHost.Trim();
                    lan = true;
                    break;

                case "--web-renderer":
                    if (!TryReadValue(args, ref i, arg, out string? rawRenderer, out error))
                    {
                        return false;
                    }

                    string normalizedRenderer = rawRenderer!.Trim().ToLowerInvariant();
                    if (normalizedRenderer is not ("html" or "webgpu" or "both"))
                    {
                        error = $"Unsupported --web-renderer '{rawRenderer}'. Expected html, webgpu, or both.";
                        return false;
                    }

                    webRenderer = normalizedRenderer;
                    break;

                case "--renderer":
                    if (!TryReadValue(args, ref i, arg, out string? rawDesktopRenderer, out error))
                    {
                        return false;
                    }

                    if (!TryNormalizeDesktopRenderer(rawDesktopRenderer!, out string? normalizedDesktopRenderer, out error))
                    {
                        return false;
                    }

                    renderer = normalizedDesktopRenderer;
                    break;

                case "--native-mode":
                    if (!TryReadValue(args, ref i, arg, out string? rawNativeMode, out error))
                    {
                        return false;
                    }

                    if (!DesktopTargetResolver.TryNormalizeNativeMode(rawNativeMode, out nativeModeMsBuild, out nativeMode, out error))
                    {
                        return false;
                    }

                    break;

                case "-r":
                case "--rid":
                    if (!TryReadValue(args, ref i, arg, out string? rawRid, out error))
                    {
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(rawRid) || rawRid.Trim().StartsWith('-'))
                    {
                        error = $"Invalid --rid '{rawRid}'.";
                        return false;
                    }

                    rid = rawRid.Trim().ToLowerInvariant();
                    break;

                case "--no-browser":
                    noBrowser = true;
                    break;

                case "--dry-run":
                    dryRun = true;
                    break;

                case "--json":
                    json = true;
                    break;

                default:
                    if (arg.StartsWith("--renderer=", StringComparison.Ordinal))
                    {
                        string inlineDesktopRenderer = arg["--renderer=".Length..];
                        if (!TryNormalizeDesktopRenderer(inlineDesktopRenderer, out string? normalizedInlineRenderer, out error))
                        {
                            return false;
                        }

                        renderer = normalizedInlineRenderer;
                        break;
                    }

                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{arg}'. Run 'ravia run --help' for usage.";
                        return false;
                    }

                    if (projectPath is not null)
                    {
                        error = $"Unexpected extra positional argument '{arg}'. Pass app arguments after '--'.";
                        return false;
                    }

                    projectPath = arg;
                    break;
            }
        }

        options = new RunCommandOptions
        {
            ProjectPath = projectPath,
            Target = target,
            DeviceQuery = deviceQuery,
            Watch = watch,
            Configuration = configuration,
            ExplicitPort = explicitPort,
            NoTunnel = noTunnel,
            NoLogs = noLogs,
            NoHotReload = noHotReload,
            NonInteractive = nonInteractive,
            Lan = lan,
            Qr = qr,
            LanHost = lanHost,
            WebRenderer = webRenderer,
            Renderer = renderer,
            NativeMode = nativeMode,
            NativeModeMsBuild = nativeModeMsBuild,
            Rid = rid,
            NoBrowser = noBrowser,
            DryRun = dryRun,
            Json = json,
            ShowHelp = showHelp,
            AppArgs = appArgs,
        };
        return true;
    }

    public static string ToTargetToken(RunTarget target) => target switch
    {
        RunTarget.MacOs => "macos",
        RunTarget.Ios => "ios",
        RunTarget.Android => "android",
        RunTarget.Web => "web",
        _ => "auto",
    };

    private static bool TryNormalizeDesktopRenderer(string raw, out string? normalized, out string? error)
    {
        normalized = raw.Trim().ToLowerInvariant();
        if (normalized is "auto" or "hardware" or "software" or "system-software")
        {
            error = null;
            return true;
        }

        normalized = null;
        error = $"Unsupported --renderer '{raw}'. Expected auto, hardware, software, or system-software.";
        return false;
    }

    private static bool TryParseTarget(string raw, out RunTarget target)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "auto":
                target = RunTarget.Auto;
                return true;
            case "macos":
            case "desktop":
            case "osx":
                target = RunTarget.MacOs;
                return true;
            case "ios":
                target = RunTarget.Ios;
                return true;
            case "android":
                target = RunTarget.Android;
                return true;
            case "web":
            case "wasm":
            case "browser":
                target = RunTarget.Web;
                return true;
            default:
                target = RunTarget.Auto;
                return false;
        }
    }

    private static bool TryReadValue(
        IReadOnlyList<string> args,
        ref int index,
        string flag,
        out string? value,
        out string? error)
    {
        value = null;
        error = null;
        if (index + 1 >= args.Count)
        {
            error = $"Missing value for '{flag}'.";
            return false;
        }

        index++;
        value = args[index];
        return true;
    }

    private static bool TryValidateDeviceQuery(string raw, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Device selector '--device' cannot be empty.";
            return false;
        }

        if (raw.Length > MaxDeviceQueryLength)
        {
            error = $"Device selector '--device' exceeds {MaxDeviceQueryLength} characters.";
            return false;
        }

        if (raw[0] == '-')
        {
            error = $"Device selector '{raw}' must not start with '-' (CLI option injection guard).";
            return false;
        }

        for (int i = 0; i < raw.Length; i++)
        {
            if (char.IsControl(raw[i]))
            {
                error = "Device selector '--device' contains disallowed control characters.";
                return false;
            }
        }

        return true;
    }
}
