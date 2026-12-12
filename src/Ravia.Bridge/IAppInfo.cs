namespace Ravia.Bridge;

/// <summary>OS-requested visual theme preference reported by <see cref="IAppInfo"/>.</summary>
public enum AppThemePreference : byte
{
    /// <summary>No explicit theme preference reported.</summary>
    Unspecified = 0,

    /// <summary>Light appearance preferred.</summary>
    Light = 1,

    /// <summary>Dark appearance preferred.</summary>
    Dark = 2,
}

/// <summary>OS-requested layout reading direction reported by <see cref="IAppInfo"/>.</summary>
public enum AppLayoutDirection : byte
{
    /// <summary>Left-to-right reading direction.</summary>
    LeftToRight = 0,

    /// <summary>Right-to-left reading direction.</summary>
    RightToLeft = 1,
}

/// <summary>
/// Read-only metadata about the running application bundle and a helper to open OS application settings.
/// </summary>
public interface IAppInfo
{
    /// <summary>True when this host supplies real OS application metadata.</summary>
    bool IsSupported { get; }

    /// <summary>Bundle identifier or package name (e.g., <c>dev.ravia.app</c>).</summary>
    string PackageName { get; }

    /// <summary>Human-readable application display name.</summary>
    string Name { get; }

    /// <summary>Application marketing version string (e.g., <c>1.2.0</c>).</summary>
    string VersionString { get; }

    /// <summary>Application build number string (e.g., <c>42</c>).</summary>
    string BuildString { get; }

    /// <summary>OS-requested appearance theme preference.</summary>
    AppThemePreference RequestedTheme { get; }

    /// <summary>OS-requested UI layout direction.</summary>
    AppLayoutDirection RequestedLayoutDirection { get; }

    /// <summary>Opens the OS settings screen for this application when supported.</summary>
    void ShowSettingsUI();
}
