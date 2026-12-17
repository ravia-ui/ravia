namespace Ravia;

/// <summary>OS-reported light or dark appearance preference.</summary>
public enum SystemColorScheme : byte
{
    /// <summary>Light system appearance.</summary>
    Light = 0,

    /// <summary>Dark system appearance.</summary>
    Dark = 1,
}

/// <summary>
/// Controls whether a host's active GPU <see cref="ThemePalette"/> follows OS appearance changes
/// automatically or remains explicitly controlled by the application.
/// </summary>
public enum ThemeFollowMode : byte
{
    /// <summary>Application manages Light/Dark palettes explicitly (default backwards-compatible mode).</summary>
    Explicit = 0,

    /// <summary>
    /// Host automatically follows <see cref="AccessibilityPreferences.SystemColorScheme"/> in O(1)
    /// (manual toggles such as <see cref="KeyCode.T"/> override until the next OS appearance change).
    /// </summary>
    System = 1,
}

/// <summary>
/// Zero-GC cascaded snapshot of OS accessibility and system appearance preferences automatically
/// provided at the root of every <see cref="ComponentHost"/> render pass (slot key <c>2</c>).
/// </summary>
public readonly struct AccessibilityPreferences : IEquatable<AccessibilityPreferences>
{
    /// <summary>Default preferences (all accessibility overrides off, dark system scheme, 1.0x text scale).</summary>
    public static readonly AccessibilityPreferences Default = new(
        prefersReducedMotion: false,
        prefersReducedTransparency: false,
        prefersHighContrast: false,
        invertColors: false,
        systemColorScheme: SystemColorScheme.Dark,
        osTextScale: 1f);

    /// <summary>True when the OS requests reduced motion (springs/tweens/route transitions snap; functional spinners continue).</summary>
    public readonly bool PrefersReducedMotion;

    /// <summary>True when the OS requests reduced transparency (auto-degrades <c>BackdropFilter</c> frosted glass to solid fills).</summary>
    public readonly bool PrefersReducedTransparency;

    /// <summary>True when the OS requests increased contrast.</summary>
    public readonly bool PrefersHighContrast;

    /// <summary>True when OS color inversion is active.</summary>
    public readonly bool InvertColors;

    /// <summary>Current OS Light/Dark color scheme.</summary>
    public readonly SystemColorScheme SystemColorScheme;

    /// <summary>Sanitized OS accessibility text scale multiplier (<c>[0.5, 4.0]</c>).</summary>
    public readonly float OsTextScale;

    /// <summary>True when OS Low Power Mode / Battery Saver is active (freezes or throttles animated GPU FX to <c>0.0%</c> idle CPU).</summary>
    public readonly bool LowPowerMode;

    /// <summary>Creates a sanitized <see cref="AccessibilityPreferences"/> snapshot (0 B GC).</summary>
    public AccessibilityPreferences(
        bool prefersReducedMotion = false,
        bool prefersReducedTransparency = false,
        bool prefersHighContrast = false,
        bool invertColors = false,
        SystemColorScheme systemColorScheme = SystemColorScheme.Dark,
        float osTextScale = 1f,
        bool lowPowerMode = false)
    {
        PrefersReducedMotion = prefersReducedMotion;
        PrefersReducedTransparency = prefersReducedTransparency;
        PrefersHighContrast = prefersHighContrast;
        InvertColors = invertColors;
        SystemColorScheme = systemColorScheme;
        OsTextScale = SanitizeTextScale(osTextScale);
        LowPowerMode = lowPowerMode;
    }

    /// <summary>
    /// True when frosted-glass <c>BackdropFilter</c> surfaces should automatically degrade to crisp
    /// solid fills (<see cref="PrefersReducedTransparency"/>, <see cref="PrefersHighContrast"/>, or
    /// <see cref="InvertColors"/>).
    /// </summary>
    public bool ShouldDegradeGlass => PrefersReducedTransparency || PrefersHighContrast || InvertColors;

    /// <summary>Packs accessibility rendering flags for <see cref="FramePacket.FrameFlags"/>.</summary>
    public FramePacketFlags ToFramePacketFlags()
    {
        FramePacketFlags flags = FramePacketFlags.None;
        if (ShouldDegradeGlass)
        {
            flags |= FramePacketFlags.ReducedTransparency;
        }

        if (PrefersHighContrast || InvertColors)
        {
            flags |= FramePacketFlags.HighContrast;
        }

        if (PrefersReducedMotion)
        {
            flags |= FramePacketFlags.ReducedMotion;
        }

        if (LowPowerMode)
        {
            flags |= FramePacketFlags.LowPowerMode;
        }

        return flags;
    }

    /// <summary>Returns a copy with <see cref="OsTextScale"/> updated and sanitized.</summary>
    public AccessibilityPreferences WithOsTextScale(float osTextScale) =>
        new(
            PrefersReducedMotion,
            PrefersReducedTransparency,
            PrefersHighContrast,
            InvertColors,
            SystemColorScheme,
            osTextScale,
            LowPowerMode);

    /// <summary>Returns a copy with <see cref="SystemColorScheme"/> updated.</summary>
    public AccessibilityPreferences WithSystemColorScheme(SystemColorScheme scheme) =>
        new(
            PrefersReducedMotion,
            PrefersReducedTransparency,
            PrefersHighContrast,
            InvertColors,
            scheme,
            OsTextScale,
            LowPowerMode);

    /// <summary>Returns a copy with <see cref="LowPowerMode"/> updated.</summary>
    public AccessibilityPreferences WithLowPowerMode(bool lowPowerMode) =>
        new(
            PrefersReducedMotion,
            PrefersReducedTransparency,
            PrefersHighContrast,
            InvertColors,
            SystemColorScheme,
            OsTextScale,
            lowPowerMode);

    /// <summary>Sanitizes an OS text scale factor into <c>[0.5, 4.0]</c> (<c>&lt;= 0</c> or non-finite defaults to <c>1.0</c>).</summary>
    public static float SanitizeTextScale(float value)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            return 1f;
        }

        return Math.Clamp(value, 0.5f, 4f);
    }

    /// <inheritdoc />
    public bool Equals(AccessibilityPreferences other) =>
        PrefersReducedMotion == other.PrefersReducedMotion &&
        PrefersReducedTransparency == other.PrefersReducedTransparency &&
        PrefersHighContrast == other.PrefersHighContrast &&
        InvertColors == other.InvertColors &&
        SystemColorScheme == other.SystemColorScheme &&
        MathF.Round(OsTextScale * 1000f).Equals(MathF.Round(other.OsTextScale * 1000f)) &&
        LowPowerMode == other.LowPowerMode;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AccessibilityPreferences other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(
            PrefersReducedMotion,
            PrefersReducedTransparency,
            PrefersHighContrast,
            InvertColors,
            SystemColorScheme,
            MathF.Round(OsTextScale * 1000f),
            LowPowerMode);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(AccessibilityPreferences left, AccessibilityPreferences right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(AccessibilityPreferences left, AccessibilityPreferences right) => !left.Equals(right);
}
