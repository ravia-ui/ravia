using System.Diagnostics.CodeAnalysis;
using System.Text;

#if RAVIA_CLI_EMBEDDED_CATALOG
namespace Ravia.Cli.Cng;
#else
namespace Ravia.App.Cng;
#endif

/// <summary>
/// Represents a single Android <c>&lt;uses-permission&gt;</c> entry contributed by a Ravia permission.
/// </summary>
/// <param name="Name">Fully qualified Android permission name (for example <c>android.permission.CAMERA</c>).</param>
/// <param name="MaxSdkVersion">Optional <c>android:maxSdkVersion</c> bound for legacy storage/Bluetooth permissions.</param>
#if RAVIA_CLI_EMBEDDED_CATALOG
internal sealed record AndroidPermissionEntry(string Name, int? MaxSdkVersion = null);
#else
public sealed record AndroidPermissionEntry(string Name, int? MaxSdkVersion = null);
#endif

/// <summary>
/// Describes a built-in cross-platform Ravia permission mapping across Apple and Android manifests.
/// </summary>
/// <param name="Name">Canonical permission name (for example <c>Camera</c> or <c>BackgroundAudio</c>).</param>
/// <param name="ApplePlistKeys">Apple <c>Info.plist</c> usage-description keys mapped to this permission.</param>
/// <param name="RequiresAppleUsageDescription">True when Apple TCC requires a non-empty usage description string.</param>
/// <param name="AndroidPermissions">Android manifest <c>&lt;uses-permission&gt;</c> entries mapped to this permission.</param>
/// <param name="AppleBackgroundMode">Optional Apple <c>UIBackgroundModes</c> value (for example <c>audio</c> or <c>remote-notification</c>).</param>
#if RAVIA_CLI_EMBEDDED_CATALOG
internal sealed record RaviaPermissionDefinition(
#else
public sealed record RaviaPermissionDefinition(
#endif
    string Name,
    IReadOnlyList<string> ApplePlistKeys,
    bool RequiresAppleUsageDescription,
    IReadOnlyList<AndroidPermissionEntry> AndroidPermissions,
    string? AppleBackgroundMode = null);

/// <summary>
/// Pure BCL immutable permission catalog and identifier validators shared between <c>Ravia.App.Tasks</c>
/// and <c>Ravia.Cli</c> (source-linked under <c>RAVIA_CLI_EMBEDDED_CATALOG</c>).
/// </summary>
#if RAVIA_CLI_EMBEDDED_CATALOG
internal static class RaviaPermissionCatalog
#else
public static class RaviaPermissionCatalog
#endif
{
    private static readonly RaviaPermissionDefinition[] s_definitions =
    [
        new("Camera", ["NSCameraUsageDescription"], true, [new("android.permission.CAMERA")]),
        new("Microphone", ["NSMicrophoneUsageDescription"], true, [new("android.permission.RECORD_AUDIO")]),
        new("PhotoLibrary", ["NSPhotoLibraryUsageDescription"], true,
        [
            new("android.permission.READ_MEDIA_IMAGES"),
            new("android.permission.READ_MEDIA_VIDEO"),
            new("android.permission.READ_EXTERNAL_STORAGE", MaxSdkVersion: 32),
        ]),
        new("PhotoLibraryAdd", ["NSPhotoLibraryAddUsageDescription"], true,
        [
            new("android.permission.WRITE_EXTERNAL_STORAGE", MaxSdkVersion: 28),
        ]),
        new("LocationWhenInUse", ["NSLocationWhenInUseUsageDescription"], true,
        [
            new("android.permission.ACCESS_COARSE_LOCATION"),
            new("android.permission.ACCESS_FINE_LOCATION"),
        ]),
        new("LocationAlways", ["NSLocationAlwaysAndWhenInUseUsageDescription", "NSLocationWhenInUseUsageDescription"], true,
        [
            new("android.permission.ACCESS_COARSE_LOCATION"),
            new("android.permission.ACCESS_FINE_LOCATION"),
            new("android.permission.ACCESS_BACKGROUND_LOCATION"),
        ]),
        new("FaceId", ["NSFaceIDUsageDescription"], true, [new("android.permission.USE_BIOMETRIC")]),
        new("Contacts", ["NSContactsUsageDescription"], true, [new("android.permission.READ_CONTACTS")]),
        new("Calendars", ["NSCalendarsUsageDescription"], true,
        [
            new("android.permission.READ_CALENDAR"),
            new("android.permission.WRITE_CALENDAR"),
        ]),
        new("Bluetooth", ["NSBluetoothAlwaysUsageDescription"], true,
        [
            new("android.permission.BLUETOOTH_SCAN"),
            new("android.permission.BLUETOOTH_CONNECT"),
            new("android.permission.BLUETOOTH", MaxSdkVersion: 30),
        ]),
        new("Motion", ["NSMotionUsageDescription"], true, [new("android.permission.ACTIVITY_RECOGNITION")]),
        new("SpeechRecognition", ["NSSpeechRecognitionUsageDescription"], true, [new("android.permission.RECORD_AUDIO")]),
        new("LocalNetwork", ["NSLocalNetworkUsageDescription"], true,
        [
            new("android.permission.ACCESS_WIFI_STATE"),
            new("android.permission.CHANGE_WIFI_MULTICAST_STATE"),
        ]),
        new("Tracking", ["NSUserTrackingUsageDescription"], true, []),
        new("Notifications", [], false, [new("android.permission.POST_NOTIFICATIONS")]),
        new("Internet", [], false, [new("android.permission.INTERNET")]),
        new("NetworkState", [], false, [new("android.permission.ACCESS_NETWORK_STATE")]),
        new("Vibrate", [], false, [new("android.permission.VIBRATE")]),
        new("WakeLock", [], false, [new("android.permission.WAKE_LOCK")]),
        new("BackgroundAudio", [], false,
        [
            new("android.permission.FOREGROUND_SERVICE"),
            new("android.permission.FOREGROUND_SERVICE_MEDIA_PLAYBACK"),
        ], AppleBackgroundMode: "audio"),
        new("BackgroundLocation", [], false,
        [
            new("android.permission.FOREGROUND_SERVICE"),
            new("android.permission.FOREGROUND_SERVICE_LOCATION"),
        ], AppleBackgroundMode: "location"),
        new("BackgroundFetch", [], false, [], AppleBackgroundMode: "fetch"),
        new("BackgroundProcessing", [], false, [], AppleBackgroundMode: "processing"),
        new("BackgroundRemoteNotifications", [], false, [], AppleBackgroundMode: "remote-notification"),
    ];

    private static readonly Dictionary<string, RaviaPermissionDefinition> s_byName = BuildLookup();

    private static readonly HashSet<string> s_javaKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "assert", "boolean", "break", "byte", "case", "catch", "char", "class", "const",
        "continue", "default", "do", "double", "else", "enum", "extends", "false", "final", "finally",
        "float", "for", "goto", "if", "implements", "import", "instanceof", "int", "interface", "long",
        "native", "new", "null", "package", "private", "protected", "public", "return", "short", "static",
        "strictfp", "super", "switch", "synchronized", "this", "throw", "throws", "transient", "true",
        "try", "void", "volatile", "while", "_",
    };

    /// <summary>Gets all built-in Ravia permission definitions.</summary>
    public static IReadOnlyList<RaviaPermissionDefinition> StandardDefinitions => s_definitions;

    /// <summary>
    /// Looks up a built-in permission by canonical name or alias (case-insensitive; <c>Biometrics</c> aliases <c>FaceId</c>).
    /// </summary>
    public static bool TryGetStandard(string? name, [NotNullWhen(true)] out RaviaPermissionDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            definition = null;
            return false;
        }

        return s_byName.TryGetValue(name.Trim(), out definition);
    }

    /// <summary>Returns true when <paramref name="key"/> is a valid Apple <c>Info.plist</c> key identifier.</summary>
    public static bool IsValidApplePlistKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        ReadOnlySpan<char> span = key.AsSpan().Trim();
        if (span.Length == 0 || (!char.IsAsciiLetter(span[0]) && span[0] != '_'))
        {
            return false;
        }

        for (int i = 1; i < span.Length; i++)
        {
            char c = span[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns true when <paramref name="permission"/> is a valid dotted Android permission identifier.</summary>
    public static bool IsValidAndroidPermission(string? permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        string trimmed = permission.Trim();
        string[] segments = trimmed.Split('.');
        if (segments.Length < 2)
        {
            return false;
        }

        for (int i = 0; i < segments.Length; i++)
        {
            string seg = segments[i];
            if (seg.Length == 0 || (!char.IsAsciiLetter(seg[0]) && seg[0] != '_'))
            {
                return false;
            }

            for (int j = 1; j < seg.Length; j++)
            {
                char c = seg[j];
                if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Returns true when <paramref name="scheme"/> conforms to RFC 3986 URI scheme syntax.</summary>
    public static bool IsValidUrlScheme(string? scheme)
    {
        if (string.IsNullOrWhiteSpace(scheme))
        {
            return false;
        }

        ReadOnlySpan<char> span = scheme.AsSpan().Trim();
        if (span.Length == 0 || !char.IsAsciiLetter(span[0]))
        {
            return false;
        }

        for (int i = 1; i < span.Length; i++)
        {
            char c = span[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns true when <paramref name="host"/> is a valid deep-link host or wildcard host.</summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        string trimmed = host.Trim();
        if (trimmed.StartsWith("*.", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
            if (trimmed.Length == 0)
            {
                return false;
            }
        }

        string[] labels = trimmed.Split('.');
        for (int i = 0; i < labels.Length; i++)
        {
            string label = labels[i];
            if (label.Length == 0 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }

            for (int j = 0; j < label.Length; j++)
            {
                char c = label[j];
                if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Returns true when <paramref name="typeName"/> is a valid dotted C# type name.</summary>
    public static bool IsValidCSharpTypeName(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return false;
        }

        string trimmed = typeName.Trim();
        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
        {
            trimmed = trimmed["global::".Length..];
        }

        string[] parts = trimmed.Split('.');
        if (parts.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part.Length == 0 || (!char.IsAsciiLetter(part[0]) && part[0] != '_'))
            {
                return false;
            }

            for (int j = 1; j < part.Length; j++)
            {
                char c = part[j];
                if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Synthesizes a deterministic reverse-DNS fallback <c>ApplicationId</c>
    /// (<c>com.companyname.&lt;lower-alnum-assembly&gt;</c>) when <c>ApplicationId</c> is unset.
    /// </summary>
    public static string ResolveFallbackApplicationId(string? assemblyName)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(assemblyName))
        {
            foreach (char c in assemblyName)
            {
                if (char.IsAsciiLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
        }

        string slug = sb.Length > 0 ? sb.ToString() : "app";
        if (char.IsAsciiDigit(slug[0]) || s_javaKeywords.Contains(slug))
        {
            slug = "app" + slug;
        }

        return "com.companyname." + slug;
    }

    /// <summary>
    /// Normalizes a reverse-DNS <paramref name="applicationId"/> into a Java/Android-safe package identifier
    /// (replacing <c>-</c> with <c>_</c> in each segment and rejecting Java keywords or invalid identifiers).
    /// </summary>
    public static bool TryNormalizeAndroidPackageName(
        string? applicationId,
        out string normalized,
        out string? errorReason)
    {
        normalized = string.Empty;
        errorReason = null;

        if (string.IsNullOrWhiteSpace(applicationId))
        {
            errorReason = "ApplicationId cannot be empty.";
            return false;
        }

        string trimmed = applicationId.Trim();
        string[] rawSegments = trimmed.Split('.');
        if (rawSegments.Length < 2)
        {
            errorReason = $"Android package name '{trimmed}' must contain at least two dot-separated segments (for example 'com.companyname.app').";
            return false;
        }

        string[] normalizedSegments = new string[rawSegments.Length];
        for (int i = 0; i < rawSegments.Length; i++)
        {
            string seg = rawSegments[i].Replace('-', '_');
            if (seg.Length == 0)
            {
                errorReason = $"Android package name '{trimmed}' contains an empty segment.";
                return false;
            }

            if (!char.IsAsciiLetter(seg[0]) && seg[0] != '_')
            {
                errorReason = $"Android package segment '{rawSegments[i]}' in '{trimmed}' must start with an ASCII letter or underscore.";
                return false;
            }

            for (int j = 1; j < seg.Length; j++)
            {
                char c = seg[j];
                if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                {
                    errorReason = $"Android package segment '{rawSegments[i]}' in '{trimmed}' contains invalid character '{c}'.";
                    return false;
                }
            }

            if (s_javaKeywords.Contains(seg))
            {
                errorReason = $"Android package segment '{seg}' in '{trimmed}' is a reserved Java keyword.";
                return false;
            }

            normalizedSegments[i] = seg;
        }

        normalized = string.Join('.', normalizedSegments);
        return true;
    }

    private static Dictionary<string, RaviaPermissionDefinition> BuildLookup()
    {
        var map = new Dictionary<string, RaviaPermissionDefinition>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < s_definitions.Length; i++)
        {
            RaviaPermissionDefinition def = s_definitions[i];
            map[def.Name] = def;
        }

        // Alias Biometrics -> FaceId.
        map["Biometrics"] = map["FaceId"];
        return map;
    }
}
