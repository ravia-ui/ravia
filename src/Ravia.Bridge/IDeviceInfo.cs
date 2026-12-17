namespace Ravia.Bridge;

/// <summary>Operating system family reported by <see cref="IDeviceInfo"/>.</summary>
public enum DevicePlatformKind : byte
{
    /// <summary>Unknown or unspecified platform.</summary>
    Unknown = 0,

    /// <summary>Apple macOS desktop.</summary>
    MacOS = 1,

    /// <summary>Apple iOS / iPadOS.</summary>
    iOS = 2,

    /// <summary>Google Android.</summary>
    Android = 3,

    /// <summary>Microsoft Windows.</summary>
    Windows = 4,

    /// <summary>Linux desktop or embedded.</summary>
    Linux = 5,
}

/// <summary>Hardware form factor reported by <see cref="IDeviceInfo"/>.</summary>
public enum DeviceIdiomKind : byte
{
    /// <summary>Unknown form factor.</summary>
    Unknown = 0,

    /// <summary>Handset phone.</summary>
    Phone = 1,

    /// <summary>Tablet form factor.</summary>
    Tablet = 2,

    /// <summary>Desktop or laptop computer.</summary>
    Desktop = 3,

    /// <summary>Television or set-top box.</summary>
    TV = 4,

    /// <summary>Wearable watch.</summary>
    Watch = 5,
}

/// <summary>Physical vs. virtual/emulator hardware classification.</summary>
public enum DeviceTypeKind : byte
{
    /// <summary>Unknown execution environment.</summary>
    Unknown = 0,

    /// <summary>Physical hardware device.</summary>
    Physical = 1,

    /// <summary>Simulator, emulator, or virtual machine.</summary>
    Virtual = 2,
}

/// <summary>Read-only hardware and OS metadata for the current device.</summary>
public interface IDeviceInfo
{
    /// <summary>True when this host supplies real OS device metadata.</summary>
    bool IsSupported { get; }

    /// <summary>Hardware model identifier (e.g., <c>Mac15,6</c>, <c>iPhone16,1</c>, <c>Pixel 9</c>).</summary>
    string Model { get; }

    /// <summary>Hardware manufacturer name (e.g., <c>Apple</c>, <c>Google</c>).</summary>
    string Manufacturer { get; }

    /// <summary>User-assigned or host device name.</summary>
    string Name { get; }

    /// <summary>OS version string (e.g., <c>15.3</c>, <c>18.2</c>, <c>35</c>).</summary>
    string VersionString { get; }

    /// <summary>Operating system family.</summary>
    DevicePlatformKind Platform { get; }

    /// <summary>Hardware form factor.</summary>
    DeviceIdiomKind Idiom { get; }

    /// <summary>Physical vs. virtual execution environment.</summary>
    DeviceTypeKind DeviceType { get; }

    /// <summary>
    /// True when the OS Low Power Mode / Battery Saver is currently active
    /// (used to freeze or throttle animated GPU visual effects to <c>0.0%</c> idle CPU).
    /// </summary>
    bool IsLowPowerModeEnabled => false;
}
