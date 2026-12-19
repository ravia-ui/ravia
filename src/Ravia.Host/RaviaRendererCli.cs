namespace Ravia.Host;

/// <summary>
/// Zero-GC result of parsing a <c>--renderer=&lt;mode&gt;</c> CLI argument from a command-line span (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <param name="Found">True when at least one <c>--renderer=</c> argument was present in the input span.</param>
/// <param name="IsValid">True when the last <c>--renderer=</c> argument matched a recognized renderer token.</param>
/// <param name="Mode">Parsed <see cref="RaviaRendererMode"/> when <paramref name="IsValid"/> is <c>true</c>; otherwise <see cref="RaviaRendererMode.Auto"/>.</param>
/// <param name="ForceSystemSoftwareAdapter">True when <c>--renderer=system-software</c> was requested.</param>
/// <param name="RawValue">Raw matching CLI argument element (e.g., <c>--renderer=software</c>) with 0 B allocation, or <c>null</c> when not found.</param>
public readonly record struct RaviaRendererCliParseResult(
    bool Found,
    bool IsValid,
    RaviaRendererMode Mode,
    bool ForceSystemSoftwareAdapter,
    string? RawValue);

/// <summary>
/// Pure, deterministic, zero-GC CLI argument parser and policy resolver for desktop/smoke-check
/// <c>--renderer=auto|hardware|software|system-software</c> overrides (<c>M14</c> <c>SW1</c>).
/// </summary>
public static class RaviaRendererCli
{
    /// <summary>CLI option prefix recognized by <see cref="TryParseArgs"/>.</summary>
    public const string FlagPrefix = "--renderer=";

    /// <summary>
    /// Scans <paramref name="args"/> for <c>--renderer=&lt;value&gt;</c> with <c>0 B</c> managed GC allocation.
    /// When multiple <c>--renderer=</c> flags are present, the last flag wins.
    /// </summary>
    public static RaviaRendererCliParseResult TryParseArgs(ReadOnlySpan<string> args)
    {
        bool found = false;
        bool isValid = false;
        RaviaRendererMode mode = RaviaRendererMode.Auto;
        bool forceSystemSoftware = false;
        string? rawValue = null;

        ReadOnlySpan<char> prefix = FlagPrefix.AsSpan();
        for (int i = 0; i < args.Length; i++)
        {
            string? arg = args[i];
            if (string.IsNullOrEmpty(arg))
            {
                continue;
            }

            ReadOnlySpan<char> span = arg.AsSpan();
            if (!span.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            found = true;
            rawValue = arg;
            ReadOnlySpan<char> value = span.Slice(prefix.Length).Trim();

            if (value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                isValid = true;
                mode = RaviaRendererMode.Auto;
                forceSystemSoftware = false;
            }
            else if (value.Equals("hardware", StringComparison.OrdinalIgnoreCase))
            {
                isValid = true;
                mode = RaviaRendererMode.HardwareOnly;
                forceSystemSoftware = false;
            }
            else if (value.Equals("software", StringComparison.OrdinalIgnoreCase))
            {
                isValid = true;
                mode = RaviaRendererMode.SoftwareOnly;
                forceSystemSoftware = false;
            }
            else if (value.Equals("system-software", StringComparison.OrdinalIgnoreCase))
            {
                isValid = true;
                mode = RaviaRendererMode.Auto;
                forceSystemSoftware = true;
            }
            else
            {
                isValid = false;
                mode = RaviaRendererMode.Auto;
                forceSystemSoftware = false;
            }
        }

        return new RaviaRendererCliParseResult(
            Found: found,
            IsValid: isValid,
            Mode: mode,
            ForceSystemSoftwareAdapter: forceSystemSoftware,
            RawValue: rawValue);
    }

    /// <summary>
    /// Resolves effective startup renderer policy across explicit app policy, test override,
    /// CLI <c>--renderer=</c> arguments, and <c>RAVIA_RENDERER</c> environment variable with <c>0 B</c> managed GC (<c>M14</c> <c>SW1</c>).
    /// </summary>
    /// <remarks>
    /// Explicit <see cref="RaviaRendererMode.HardwareOnly"/> and <see cref="RaviaRendererMode.SoftwareOnly"/> app policies
    /// never downgrade. Under <see cref="RaviaRendererMode.Auto"/>, <paramref name="forceSystemSoftwareAdapter"/> takes
    /// precedence, followed by a valid CLI <c>--renderer=</c> flag, followed by <c>RAVIA_RENDERER</c>.
    /// </remarks>
    public static RaviaRendererResolution ResolvePolicy(
        RaviaRendererMode appRequestedMode,
        ReadOnlySpan<string> commandLineArgs,
        string? environmentValue,
        bool forceSystemSoftwareAdapter = false)
    {
        if (appRequestedMode != RaviaRendererMode.Auto)
        {
            return RaviaRendererPolicyResolver.Resolve(appRequestedMode, environmentValue, forceSystemSoftwareAdapter);
        }

        if (forceSystemSoftwareAdapter)
        {
            return RaviaRendererPolicyResolver.Resolve(
                RaviaRendererMode.Auto,
                environmentValue,
                forceSystemSoftwareAdapter: true);
        }

        RaviaRendererCliParseResult parsed = TryParseArgs(commandLineArgs);
        if (parsed.Found && parsed.IsValid)
        {
            RaviaRendererResolution envRes = RaviaRendererPolicyResolver.Resolve(
                RaviaRendererMode.Auto,
                environmentValue,
                forceSystemSoftwareAdapter: false);

            bool envSpecified = !string.IsNullOrWhiteSpace(environmentValue) && envRes.IsEnvironmentValueValid;
            bool ignoredEnv = envSpecified &&
                (envRes.EffectiveMode != parsed.Mode ||
                 envRes.PreferSystemSoftwareAdapter != parsed.ForceSystemSoftwareAdapter);

            RaviaRendererPreferenceSource source = parsed.Mode == RaviaRendererMode.Auto && !parsed.ForceSystemSoftwareAdapter
                ? RaviaRendererPreferenceSource.Default
                : RaviaRendererPreferenceSource.EnvironmentOverride;

            return new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: parsed.Mode,
                Source: source,
                PreferSystemSoftwareAdapter: parsed.ForceSystemSoftwareAdapter,
                IgnoredEnvironmentOverride: ignoredEnv,
                IsEnvironmentValueValid: envRes.IsEnvironmentValueValid);
        }

        return RaviaRendererPolicyResolver.Resolve(
            RaviaRendererMode.Auto,
            environmentValue,
            forceSystemSoftwareAdapter: false);
    }
}
