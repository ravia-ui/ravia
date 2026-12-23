namespace Ravia.Cli.Platforms.MacOS;

/// <summary>
/// macOS CLI platform metadata and RID validation helpers (<c>M9.0</c> <c>D5</c>; populated in <c>M9.1E</c>).
/// </summary>
public static class MacOsCliPlatform
{
    /// <summary>Canonical desktop platform identifier.</summary>
    public const string PlatformId = "macos";

    /// <summary>Primary supported Apple Silicon runtime identifier.</summary>
    public const string PrimaryRid = "osx-arm64";

    /// <summary>Managed desktop host package identifier.</summary>
    public const string HostPackageId = "Ravia.Host.MacOS";

    /// <summary>Default native GPU/layout engine package identifier for Apple Silicon.</summary>
    public const string NativePackageId = "Ravia.Native.osx-arm64";

    /// <summary>Supported macOS runtime identifiers (explicitly excludes <c>osx-x64</c>).</summary>
    public static IReadOnlyList<string> SupportedRids { get; } = [PrimaryRid];

    /// <summary>Returns <see langword="true"/> when <paramref name="rid"/> is a supported macOS runtime identifier.</summary>
    public static bool IsSupportedRid(string? rid) =>
        !string.IsNullOrWhiteSpace(rid) &&
        string.Equals(rid.Trim(), PrimaryRid, StringComparison.OrdinalIgnoreCase);
}
