using System.Text.Json;

namespace Ravia.Web.DevHost;

/// <summary>Requested browser launch mode parsed from CLI options or MSBuild properties.</summary>
public enum BrowserLaunchMode : byte
{
    /// <summary>Auto-open browser on direct <c>dotnet run</c>; yield to <c>dotnet watch</c>, IDEs, and CI.</summary>
    Auto = 0,

    /// <summary>Always open the default OS browser when the server reports a listening URL.</summary>
    Always = 1,

    /// <summary>Never open a browser automatically.</summary>
    Never = 2,
}

/// <summary>Parsed configuration for <see cref="WebDevHostRunner"/>.</summary>
public sealed class WebDevHostOptions
{
    /// <summary>Full path to the .NET SDK's <c>WasmAppHost.dll</c>.</summary>
    public required string WasmAppHostPath { get; init; }

    /// <summary>Path to the <c>dotnet</c> executable used to launch <c>WasmAppHost.dll</c>.</summary>
    public required string DotnetHostPath { get; init; }

    /// <summary>Optional consumer project directory containing <c>Properties/launchSettings.json</c>.</summary>
    public string? ProjectDirectory { get; init; }

    /// <summary>Browser auto-launch policy.</summary>
    public BrowserLaunchMode LaunchBrowserMode { get; init; } = BrowserLaunchMode.Auto;

    /// <summary>Verbatim arguments forwarded to <c>WasmAppHost.dll</c>.</summary>
    public required IReadOnlyList<string> ForwardedArguments { get; init; }

    /// <summary>
    /// Parses CLI arguments of the form:
    /// <c>--wasm-app-host &lt;path&gt; [--dotnet-host &lt;path&gt;] [--project-dir &lt;dir&gt;] [--launch-browser auto|true|false] -- &lt;WasmAppHost args...&gt;</c>.
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> args,
        Func<string, string?> getEnv,
        out WebDevHostOptions? options,
        out string? error)
    {
        options = null;
        error = null;

        string? wasmAppHost = null;
        string? dotnetHost = null;
        string? projectDir = null;
        BrowserLaunchMode mode = BrowserLaunchMode.Auto;
        var forwarded = new List<string>();

        int i = 0;
        while (i < args.Count)
        {
            string arg = args[i];
            if (string.Equals(arg, "--", StringComparison.Ordinal))
            {
                for (int j = i + 1; j < args.Count; j++)
                {
                    forwarded.Add(args[j]);
                }

                break;
            }

            if (string.Equals(arg, "--wasm-app-host", StringComparison.Ordinal) && i + 1 < args.Count)
            {
                wasmAppHost = args[++i];
            }
            else if (string.Equals(arg, "--dotnet-host", StringComparison.Ordinal) && i + 1 < args.Count)
            {
                dotnetHost = args[++i];
            }
            else if (string.Equals(arg, "--project-dir", StringComparison.Ordinal) && i + 1 < args.Count)
            {
                projectDir = args[++i];
            }
            else if (string.Equals(arg, "--launch-browser", StringComparison.Ordinal) && i + 1 < args.Count)
            {
                string rawMode = args[++i];
                if (!TryParseLaunchMode(rawMode, out mode))
                {
                    error = $"Invalid --launch-browser value '{rawMode}'. Expected auto, true, or false.";
                    return false;
                }
            }
            else
            {
                // Unrecognized extra args (e.g., passed by `dotnet run -- ...`) are forwarded to WasmAppHost.
                forwarded.Add(arg);
            }

            i++;
        }

        if (string.IsNullOrWhiteSpace(wasmAppHost))
        {
            error = "Missing required argument --wasm-app-host <path-to-WasmAppHost.dll>.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(dotnetHost))
        {
            string? envHost = getEnv("DOTNET_HOST_PATH");
            dotnetHost = !string.IsNullOrWhiteSpace(envHost) ? envHost : "dotnet";
        }

        options = new WebDevHostOptions
        {
            WasmAppHostPath = wasmAppHost,
            DotnetHostPath = dotnetHost,
            ProjectDirectory = string.IsNullOrWhiteSpace(projectDir) ? null : projectDir,
            LaunchBrowserMode = mode,
            ForwardedArguments = forwarded,
        };
        return true;
    }

    /// <summary>
    /// Resolves whether <see cref="WebDevHostRunner"/> itself should open the OS browser once
    /// <c>WasmAppHost</c> prints its URL. Yields cleanly to <c>dotnet watch</c>, Rider/VS, CI,
    /// <c>RAVIA_NO_BROWSER=1</c>, and explicit <c>"launchBrowser": false</c> in <c>launchSettings.json</c>.
    /// </summary>
    public static bool ShouldAutoLaunchBrowser(
        BrowserLaunchMode mode,
        string? projectDirectory,
        Func<string, string?> getEnv,
        Func<string, string?>? readFileText = null)
    {
        if (mode == BrowserLaunchMode.Never)
        {
            return false;
        }

        if (IsTruthy(getEnv("RAVIA_NO_BROWSER")))
        {
            return false;
        }

        if (mode == BrowserLaunchMode.Always)
        {
            return true;
        }

        // Yield to dotnet watch, CI pipelines, and IDEs that handle launchSettings.json themselves.
        if (IsTruthy(getEnv("DOTNET_WATCH")) ||
            IsTruthy(getEnv("CI")) ||
            !string.IsNullOrWhiteSpace(getEnv("ASPNETCORE_AUTO_RELOAD_WS_ENDPOINT")) ||
            !string.IsNullOrWhiteSpace(getEnv("VSAPPIDNAME")) ||
            !string.IsNullOrWhiteSpace(getEnv("RIDER_ORIGINAL_ASPNETCORE_URLS")) ||
            !string.IsNullOrWhiteSpace(getEnv("RESHARPER_HOST_PID")))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(projectDirectory))
        {
            string launchSettingsPath = Path.Combine(projectDirectory, "Properties", "launchSettings.json");
            string? json = readFileText is not null
                ? readFileText(launchSettingsPath)
                : (File.Exists(launchSettingsPath) ? TryReadFileSafe(launchSettingsPath) : null);

            if (!string.IsNullOrWhiteSpace(json) &&
                TryReadLaunchBrowserSetting(json, getEnv("DOTNET_LAUNCH_PROFILE"), out bool launchBrowser) &&
                !launchBrowser)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads <c>profiles.&lt;activeProfile&gt;.launchBrowser</c> from a <c>launchSettings.json</c> payload
    /// using zero-reflection <see cref="JsonDocument"/>.
    /// </summary>
    public static bool TryReadLaunchBrowserSetting(string json, string? profileName, out bool launchBrowser)
    {
        launchBrowser = true;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("profiles", out JsonElement profiles) ||
                profiles.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(profileName))
            {
                foreach (JsonProperty prop in profiles.EnumerateObject())
                {
                    if (string.Equals(prop.Name, profileName, StringComparison.OrdinalIgnoreCase))
                    {
                        return TryExtractLaunchBrowserBool(prop.Value, out launchBrowser);
                    }
                }
            }

            foreach (JsonProperty prop in profiles.EnumerateObject())
            {
                if (TryExtractLaunchBrowserBool(prop.Value, out launchBrowser))
                {
                    return true;
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryExtractLaunchBrowserBool(JsonElement profile, out bool value)
    {
        value = true;
        if (profile.ValueKind == JsonValueKind.Object &&
            profile.TryGetProperty("launchBrowser", out JsonElement flag) &&
            (flag.ValueKind == JsonValueKind.True || flag.ValueKind == JsonValueKind.False))
        {
            value = flag.GetBoolean();
            return true;
        }

        return false;
    }

    private static bool TryParseLaunchMode(string raw, out BrowserLaunchMode mode)
    {
        if (string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase))
        {
            mode = BrowserLaunchMode.Auto;
            return true;
        }

        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "always", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "1", StringComparison.Ordinal))
        {
            mode = BrowserLaunchMode.Always;
            return true;
        }

        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "never", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "0", StringComparison.Ordinal))
        {
            mode = BrowserLaunchMode.Never;
            return true;
        }

        mode = BrowserLaunchMode.Auto;
        return false;
    }

    private static bool IsTruthy(string? value) =>
        string.Equals(value, "1", StringComparison.Ordinal) ||
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);

    private static string? TryReadFileSafe(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
