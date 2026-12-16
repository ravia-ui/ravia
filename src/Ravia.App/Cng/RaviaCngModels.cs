using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Ravia.App.Cng;

/// <summary>Represents a user-declared <c>&lt;RaviaPermission&gt;</c> MSBuild item.</summary>
public sealed record RaviaPermissionSpec(
    string Name,
    string? UsageDescription = null,
    string? IosPlistKey = null,
    string? AndroidPermission = null,
    string? IosBackgroundMode = null,
    int? AndroidMaxSdkVersion = null);

/// <summary>Represents a plugin-contributed <c>&lt;RaviaRequiredPermission&gt;</c> MSBuild item.</summary>
public sealed record RaviaRequiredPermissionSpec(
    string Name,
    string? Source = null);

/// <summary>Represents a user-declared <c>&lt;RaviaDeepLink&gt;</c> MSBuild item.</summary>
public sealed record RaviaDeepLinkSpec(
    string Identity,
    string? Scheme = null,
    string? Host = null,
    string? PathPrefix = null,
    string? Path = null,
    bool AutoVerify = false)
{
    /// <summary>Resolves the effective URI scheme (explicit <see cref="Scheme"/> or <see cref="Identity"/>).</summary>
    public string EffectiveScheme =>
        !string.IsNullOrWhiteSpace(Scheme) ? Scheme.Trim() : Identity.Trim();

    /// <summary>True when this deep link uses <c>http</c> or <c>https</c> (Universal Link / Android App Link).</summary>
    public bool IsHttpLink =>
        string.Equals(EffectiveScheme, "http", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(EffectiveScheme, "https", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Severity for CNG validation diagnostics.</summary>
public enum RaviaCngDiagnosticSeverity
{
    /// <summary>Build warning (for example <c>RAV063</c>, <c>RAV064</c>).</summary>
    Warning,

    /// <summary>Build error (for example <c>RAV060</c>, <c>RAV062</c>).</summary>
    Error,
}

/// <summary>Structured CNG diagnostic logged to MSBuild.</summary>
public sealed record RaviaCngDiagnostic(
    string Code,
    RaviaCngDiagnosticSeverity Severity,
    string Message);

/// <summary>Parsed root-level <c>&lt;plist&gt;&lt;dict&gt;</c> contents from an ejected user <c>Info.plist</c>.</summary>
public sealed record ParsedUserInfoPlist(
    IReadOnlyDictionary<string, string> RootScalarKeys,
    IReadOnlyList<string> ExistingBackgroundModes,
    IReadOnlyList<XElement> ExistingUrlTypeDicts)
{
    /// <summary>Empty parsed plist instance used when no user <c>Info.plist</c> exists.</summary>
    public static ParsedUserInfoPlist Empty { get; } = new(
        new Dictionary<string, string>(StringComparer.Ordinal),
        Array.Empty<string>(),
        Array.Empty<XElement>());
}

/// <summary>Validated, deduplicated cross-platform configuration produced by <see cref="RaviaPermissionValidator"/>.</summary>
public sealed record RaviaResolvedConfig(
    string AppleBundleIdentifier,
    string AndroidPackageName,
    IReadOnlyDictionary<string, string> AppleUsageDescriptions,
    IReadOnlyList<string> AppleBackgroundModes,
    IReadOnlyList<string> AppleCustomUrlSchemes,
    IReadOnlyList<string> AppleAssociatedDomains,
    IReadOnlyList<AndroidPermissionEntry> AndroidPermissions,
    IReadOnlyList<RaviaDeepLinkSpec> DeepLinks,
    IReadOnlyList<RaviaCngDiagnostic> Diagnostics)
{
    /// <summary>True when any diagnostic has <see cref="RaviaCngDiagnosticSeverity.Error"/>.</summary>
    public bool HasErrors => Diagnostics.Any(static d => d.Severity == RaviaCngDiagnosticSeverity.Error);
}

/// <summary>Options controlling C# entrypoint synthesis in <see cref="RaviaEntrypointGenerator"/>.</summary>
public sealed record RaviaEntrypointOptions(
    string RootNamespace,
    string AppEntryType,
    string ApplicationTitle,
    string AndroidPackageName,
    bool WireMauiEssentials,
    bool HasDeepLinks,
    string WebRootElementId = "app",
    string WebRenderer = "html",
    string WebCanvasElementId = "ravia-webgpu-canvas",
    bool WebGpuFallbackToHtml = true,
    bool EnableWebDiagnostics = false,
    bool EmitWebJsExports = false);

/// <summary>Options controlling iOS and Android manifest synthesis in <see cref="RaviaManifestGenerator"/>.</summary>
public sealed record RaviaManifestOptions(
    string ApplicationTitle,
    string DisplayVersion,
    string BuildVersion,
    bool HasIosAssetCatalog,
    bool HasIosLaunchStoryboard,
    bool HasAndroidIconResources,
    bool HasAndroidSplashTheme = false,
    string? DeepLinkActivityName = null);

/// <summary>
/// DTD-safe Apple <c>Info.plist</c> parser that strictly inspects direct <c>&lt;key&gt;</c> children
/// of the root <c>&lt;plist&gt;&lt;dict&gt;</c> element (never nested sub-dicts).
/// </summary>
public static class UserInfoPlistReader
{
    /// <summary>
    /// Reads direct root-dictionary keys, <c>UIBackgroundModes</c>, and <c>CFBundleURLTypes</c> from
    /// <paramref name="plistPath"/>. Returns <see cref="ParsedUserInfoPlist.Empty"/> when missing or unreadable.
    /// </summary>
    public static ParsedUserInfoPlist ReadRootDict(string? plistPath)
    {
        if (string.IsNullOrWhiteSpace(plistPath) || !File.Exists(plistPath))
        {
            return ParsedUserInfoPlist.Empty;
        }

        try
        {
            using FileStream stream = File.OpenRead(plistPath);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
            });
            XDocument doc = XDocument.Load(reader);
            return ParseDocument(doc);
        }
        catch
        {
            return ParsedUserInfoPlist.Empty;
        }
    }

    /// <summary>Parses a loaded <see cref="XDocument"/> representing an Apple <c>Info.plist</c>.</summary>
    public static ParsedUserInfoPlist ParseDocument(XDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        XElement? root = doc.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "plist", StringComparison.Ordinal))
        {
            return ParsedUserInfoPlist.Empty;
        }

        XElement? dict = root.Element("dict");
        if (dict is null)
        {
            return ParsedUserInfoPlist.Empty;
        }

        var scalars = new Dictionary<string, string>(StringComparer.Ordinal);
        var bgModes = new List<string>();
        var urlTypeDicts = new List<XElement>();

        List<XElement> children = dict.Elements().ToList();
        for (int i = 0; i < children.Count; i++)
        {
            XElement keyEl = children[i];
            if (!string.Equals(keyEl.Name.LocalName, "key", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= children.Count || string.Equals(children[i + 1].Name.LocalName, "key", StringComparison.Ordinal))
            {
                continue;
            }

            string keyName = keyEl.Value.Trim();
            XElement valEl = children[++i];
            if (string.Equals(valEl.Name.LocalName, "string", StringComparison.Ordinal))
            {
                string val = valEl.Value.Trim();
                if (!string.IsNullOrEmpty(val))
                {
                    scalars[keyName] = val;
                }
            }
            else if (string.Equals(keyName, "UIBackgroundModes", StringComparison.Ordinal) &&
                     string.Equals(valEl.Name.LocalName, "array", StringComparison.Ordinal))
            {
                foreach (XElement item in valEl.Elements("string"))
                {
                    string mode = item.Value.Trim();
                    if (!string.IsNullOrEmpty(mode) && !bgModes.Contains(mode, StringComparer.Ordinal))
                    {
                        bgModes.Add(mode);
                    }
                }
            }
            else if (string.Equals(keyName, "CFBundleURLTypes", StringComparison.Ordinal) &&
                     string.Equals(valEl.Name.LocalName, "array", StringComparison.Ordinal))
            {
                foreach (XElement entry in valEl.Elements("dict"))
                {
                    urlTypeDicts.Add(new XElement(entry));
                }
            }
        }

        return new ParsedUserInfoPlist(scalars, bgModes, urlTypeDicts);
    }
}

/// <summary>
/// Deterministic UTF-8 (no BOM, LF line endings) file writer preserving mtimes on byte-identical
/// writes and pruning stale files from the CNG intermediate directory.
/// </summary>
public static class CngFileWriter
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Writes <paramref name="content"/> (normalized to LF) to <paramref name="path"/> only when the
    /// target file is missing or its UTF-8 bytes differ. Returns true if the file was written.
    /// </summary>
    public static bool WriteIfChanged(string path, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        string normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        byte[] desired = s_utf8NoBom.GetBytes(normalized);

        if (File.Exists(path))
        {
            byte[] existing = File.ReadAllBytes(path);
            if (existing.AsSpan().SequenceEqual(desired))
            {
                return false;
            }
        }

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tempPath, desired);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Deletes any files in <paramref name="directory"/> matching <paramref name="knownManagedFiles"/>
    /// that are NOT present in <paramref name="activeFiles"/>.
    /// </summary>
    public static void PruneStaleFiles(
        string directory,
        IEnumerable<string> knownManagedFiles,
        IEnumerable<string> activeFiles)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        var activeSet = new HashSet<string>(
            activeFiles.Select(Path.GetFullPath),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (string fileName in knownManagedFiles)
        {
            string full = Path.GetFullPath(Path.Combine(directory, fileName));
            if (!activeSet.Contains(full) && File.Exists(full))
            {
                File.Delete(full);
            }
        }
    }
}
