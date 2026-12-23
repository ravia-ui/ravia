namespace Ravia.Cli.Platforms.MacOS;

/// <summary>
/// Reserved macOS CLI platform metadata constants (<c>M9.0</c> <c>D5</c>; populated by <c>M9.1E</c>).
/// </summary>
public static class MacOsCliPlatform
{
    /// <summary>Canonical desktop platform identifier.</summary>
    public const string PlatformId = "macos";

    /// <summary>Primary supported Apple Silicon runtime identifier.</summary>
    public const string PrimaryRid = "osx-arm64";

    /// <summary>Managed desktop host package identifier.</summary>
    public const string HostPackageId = "Ravia.Host.MacOS";
}
