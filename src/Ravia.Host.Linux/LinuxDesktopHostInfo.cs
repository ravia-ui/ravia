namespace Ravia.Host.Linux;

/// <summary>
/// Package identity and platform metadata for <c>Ravia.Host.Linux</c> (<c>M9.0</c> <c>D3</c> stub;
/// populated with Wayland/X11, IBus/Fcitx IME, and CPU presentation by <c>Lane H</c> <c>H2</c>).
/// </summary>
public static class LinuxDesktopHostInfo
{
    /// <summary>Canonical desktop platform identifier.</summary>
    public const string PlatformId = "linux";

    /// <summary>Owning NuGet package identifier.</summary>
    public const string PackageId = "Ravia.Host.Linux";

    /// <summary>ARM64-first runtime identifier lead.</summary>
    public const string PrimaryRid = "linux-arm64";

    /// <summary>Secondary x64 runtime identifier.</summary>
    public const string SecondaryRid = "linux-x64";
}
