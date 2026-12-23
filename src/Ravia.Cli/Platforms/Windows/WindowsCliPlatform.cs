namespace Ravia.Cli.Platforms.Windows;

/// <summary>
/// Reserved Windows CLI platform metadata constants (<c>M9.0</c> <c>D5</c>; owned by <c>Lane G</c> <c>G4</c>).
/// </summary>
public static class WindowsCliPlatform
{
    /// <summary>Canonical desktop platform identifier.</summary>
    public const string PlatformId = "windows";

    /// <summary>ARM64-first runtime identifier lead.</summary>
    public const string PrimaryRid = "win-arm64";

    /// <summary>Secondary x64 runtime identifier.</summary>
    public const string SecondaryRid = "win-x64";

    /// <summary>Managed desktop host package identifier.</summary>
    public const string HostPackageId = "Ravia.Host.Windows";
}
