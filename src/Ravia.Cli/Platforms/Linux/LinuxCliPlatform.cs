namespace Ravia.Cli.Platforms.Linux;

/// <summary>
/// Reserved Linux CLI platform metadata constants (<c>M9.0</c> <c>D5</c>; owned by <c>Lane H</c> <c>H4</c>).
/// </summary>
public static class LinuxCliPlatform
{
    /// <summary>Canonical desktop platform identifier.</summary>
    public const string PlatformId = "linux";

    /// <summary>ARM64-first runtime identifier lead.</summary>
    public const string PrimaryRid = "linux-arm64";

    /// <summary>Secondary x64 runtime identifier.</summary>
    public const string SecondaryRid = "linux-x64";

    /// <summary>Managed desktop host package identifier.</summary>
    public const string HostPackageId = "Ravia.Host.Linux";
}
