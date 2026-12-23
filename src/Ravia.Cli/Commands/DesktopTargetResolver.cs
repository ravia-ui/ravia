using System.Runtime.InteropServices;
using Ravia.Cli.Platforms.Linux;
using Ravia.Cli.Platforms.MacOS;
using Ravia.Cli.Platforms.Windows;

namespace Ravia.Cli.Commands;

/// <summary>
/// Resolves <c>RaviaNativeMode</c>, desktop RIDs, <c>RaviaDesktopHost</c> compatibility, and pre-restore
/// <c>RaviaTargets</c> arguments for <c>ravia run</c> and <c>ravia doctor</c>.
/// </summary>
internal static class DesktopTargetResolver
{
    internal static readonly string[] SupportedDesktopRids =
    [
        MacOsCliPlatform.PrimaryRid,
        WindowsCliPlatform.PrimaryRid,
        WindowsCliPlatform.SecondaryRid,
        LinuxCliPlatform.PrimaryRid,
        LinuxCliPlatform.SecondaryRid,
    ];

    /// <summary>
    /// Normalizes a CLI or MSBuild <c>RaviaNativeMode</c> token to canonical MSBuild PascalCase
    /// (<c>ManagedOnly</c>, <c>Prebuilt</c>, <c>Source</c>) and CLI kebab-case (<c>managed-only</c>, <c>prebuilt</c>, <c>source</c>).
    /// </summary>
    public static bool TryNormalizeNativeMode(
        string? raw,
        out string? msbuildValue,
        out string? cliToken,
        out string? error)
    {
        msbuildValue = null;
        cliToken = null;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Native mode value cannot be empty. Expected managed-only, prebuilt, or source.";
            return false;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "managed-only":
            case "managedonly":
                msbuildValue = "ManagedOnly";
                cliToken = "managed-only";
                return true;

            case "prebuilt":
                msbuildValue = "Prebuilt";
                cliToken = "prebuilt";
                return true;

            case "source":
                msbuildValue = "Source";
                cliToken = "source";
                return true;

            default:
                error = $"Unsupported --native-mode '{raw}'. Expected managed-only, prebuilt, or source.";
                return false;
        }
    }

    /// <summary>
    /// Infers the local machine's supported desktop RID from <see cref="IDoctorEnvironment"/>
    /// without assuming <c>osx-x64</c> or <c>android-x64</c>.
    /// </summary>
    public static string? InferLocalDesktopRid(IDoctorEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(env);

        if (env.IsMacOS)
        {
            return env.ProcessArchitecture == Architecture.Arm64
                ? MacOsCliPlatform.PrimaryRid
                : null;
        }

        if (env.IsWindows)
        {
            return env.ProcessArchitecture switch
            {
                Architecture.Arm64 => WindowsCliPlatform.PrimaryRid,
                Architecture.X64 => WindowsCliPlatform.SecondaryRid,
                _ => null,
            };
        }

        if (env.IsLinux)
        {
            return env.ProcessArchitecture switch
            {
                Architecture.Arm64 => LinuxCliPlatform.PrimaryRid,
                Architecture.X64 => LinuxCliPlatform.SecondaryRid,
                _ => null,
            };
        }

        return null;
    }

    /// <summary>
    /// Validates a requested or inferred desktop RID against an optional declared <c>RaviaDesktopHost</c>
    /// (<c>MacOS</c>, <c>Windows</c>, <c>Linux</c>), never substituting the host machine's ABI for an incompatible request.
    /// </summary>
    public static bool TryValidateDesktopRid(
        string? requestedRid,
        string? declaredDesktopHost,
        IDoctorEnvironment env,
        out string? effectiveRid,
        out string? error)
    {
        effectiveRid = null;
        error = null;

        string? normalized = string.IsNullOrWhiteSpace(requestedRid)
            ? InferLocalDesktopRid(env)
            : requestedRid.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(normalized))
        {
            error = $"Could not infer a supported desktop RID for host '{env.OsDisplayName} ({env.ProcessArchitecture})'. Pass --rid explicitly (supported: {string.Join(", ", SupportedDesktopRids)}).";
            return false;
        }

        if (string.Equals(normalized, "osx-x64", StringComparison.Ordinal))
        {
            error = "RuntimeIdentifier 'osx-x64' is not supported by Ravia.Host.MacOS / Ravia.Native.osx-arm64 (Apple Silicon osx-arm64 only).";
            return false;
        }

        if (string.Equals(normalized, "android-x64", StringComparison.Ordinal))
        {
            error = "RuntimeIdentifier 'android-x64' is not a desktop RID and is tracked separately from android-arm64.";
            return false;
        }

        if (!SupportedDesktopRids.Contains(normalized, StringComparer.Ordinal))
        {
            error = $"Unsupported desktop RuntimeIdentifier '{normalized}'. Supported desktop RIDs: {string.Join(", ", SupportedDesktopRids)}.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(declaredDesktopHost))
        {
            string host = declaredDesktopHost.Trim();
            bool match = host.ToLowerInvariant() switch
            {
                "macos" => MacOsCliPlatform.IsSupportedRid(normalized),
                "windows" => normalized is WindowsCliPlatform.PrimaryRid or WindowsCliPlatform.SecondaryRid,
                "linux" => normalized is LinuxCliPlatform.PrimaryRid or LinuxCliPlatform.SecondaryRid,
                "none" => false,
                _ => false,
            };

            if (!match)
            {
                error = $"Requested RuntimeIdentifier '{normalized}' is incompatible with desktop host '{host}'. Pass a matching --rid or select the corresponding OS head.";
                return false;
            }
        }

        effectiveRid = normalized;
        return true;
    }

    /// <summary>Maps a <see cref="RunTarget"/> to its canonical pre-restore <c>RaviaTargets</c> value.</summary>
    public static string? MapRunTargetToRaviaTargets(RunTarget target) => target switch
    {
        RunTarget.MacOs => "desktop",
        RunTarget.Ios => "ios",
        RunTarget.Android => "android",
        _ => null,
    };

    /// <summary>
    /// Appends pre-restore <c>-p:RaviaTargets=...</c>, <c>-p:RaviaNativeMode=...</c>, and desktop <c>-r &lt;rid&gt;</c>
    /// flags onto planned <c>dotnet</c> CLI invocations.
    /// </summary>
    public static void AppendPlannedBuildProperties(
        List<string> args,
        ResolvedRunProject project,
        RunCommandOptions options)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(options);

        if (project.IsMultiTargetSingleProject)
        {
            string? raviaTargets = MapRunTargetToRaviaTargets(project.Target);
            if (!string.IsNullOrEmpty(raviaTargets))
            {
                args.Add($"-p:RaviaTargets={raviaTargets}");
            }
        }

        if (!string.IsNullOrEmpty(options.NativeModeMsBuild))
        {
            args.Add($"-p:RaviaNativeMode={options.NativeModeMsBuild}");
        }

        if (project.Target == RunTarget.MacOs && !string.IsNullOrEmpty(options.Rid))
        {
            args.Add("-r");
            args.Add(options.Rid);
        }
    }
}
