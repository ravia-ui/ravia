using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Ravia.App.Cng;

/// <summary>
/// Deterministic <see cref="XDocument"/>-based manifest generators for Apple <c>Info.plist</c>,
/// partial plists, entitlements, and Android <c>AndroidManifest.xml</c> / overlays.
/// </summary>
public static class RaviaManifestGenerator
{
    private static readonly XNamespace s_androidNs = "http://schemas.android.com/apk/res/android";

    /// <summary>
    /// Generates a complete Apple <c>Info.plist</c> for zero-<c>Platforms/</c> iOS builds.
    /// Always emits <c>&lt;key&gt;UILaunchScreen&lt;/key&gt;&lt;dict /&gt;</c> when no storyboard is present.
    /// </summary>
    public static string GenerateIosFullInfoPlist(RaviaManifestOptions options, RaviaResolvedConfig config)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(config);

        string displayName = string.IsNullOrWhiteSpace(options.ApplicationTitle) ? "Ravia App" : options.ApplicationTitle.Trim();
        string shortVersion = string.IsNullOrWhiteSpace(options.DisplayVersion) ? "1.0.0" : options.DisplayVersion.Trim();
        string buildVersion = string.IsNullOrWhiteSpace(options.BuildVersion) ? "1" : options.BuildVersion.Trim();

        var dict = new XElement("dict");
        AddPlistString(dict, "CFBundleDisplayName", displayName);
        AddPlistString(dict, "CFBundleIdentifier", config.AppleBundleIdentifier);
        AddPlistString(dict, "CFBundleShortVersionString", shortVersion);
        AddPlistString(dict, "CFBundleVersion", buildVersion);

        if (options.HasIosAssetCatalog)
        {
            AddPlistString(dict, "XSAppIconAssets", "Assets.xcassets/AppIcon.appiconset");
        }

        if (options.HasIosLaunchStoryboard)
        {
            AddPlistString(dict, "UILaunchStoryboardName", "LaunchScreen");
        }
        else
        {
            dict.Add(new XElement("key", "UILaunchScreen"), new XElement("dict"));
        }

        dict.Add(
            new XElement("key", "UISupportedInterfaceOrientations"),
            new XElement(
                "array",
                new XElement("string", "UIInterfaceOrientationPortrait"),
                new XElement("string", "UIInterfaceOrientationLandscapeLeft"),
                new XElement("string", "UIInterfaceOrientationLandscapeRight")));

        dict.Add(
            new XElement("key", "UIApplicationSceneManifest"),
            new XElement(
                "dict",
                new XElement("key", "UIApplicationSupportsMultipleScenes"),
                new XElement("false"),
                new XElement("key", "UISceneConfigurations"),
                new XElement(
                    "dict",
                    new XElement("key", "UIWindowSceneSessionRoleApplication"),
                    new XElement(
                        "array",
                        new XElement(
                            "dict",
                            new XElement("key", "UISceneConfigurationName"),
                            new XElement("string", "Default Configuration"),
                            new XElement("key", "UISceneDelegateClassName"),
                            new XElement("string", "RaviaSceneDelegate"))))));

        foreach (KeyValuePair<string, string> kv in config.AppleUsageDescriptions.OrderBy(static k => k.Key, StringComparer.Ordinal))
        {
            AddPlistString(dict, kv.Key, kv.Value);
        }

        if (config.AppleBackgroundModes.Count > 0)
        {
            dict.Add(
                new XElement("key", "UIBackgroundModes"),
                new XElement("array", config.AppleBackgroundModes.Select(static m => new XElement("string", m))));
        }

        if (config.AppleCustomUrlSchemes.Count > 0)
        {
            dict.Add(
                new XElement("key", "CFBundleURLTypes"),
                new XElement("array", BuildUrlTypeDict(config.AppleBundleIdentifier, config.AppleCustomUrlSchemes)));
        }

        return FormatApplePlist(dict);
    }

    /// <summary>
    /// Generates split Apple partial plists when a user-ejected <c>Info.plist</c> exists:
    /// <list type="bullet">
    /// <item><description><c>ScalarPartialPlistXml</c> (<c>Overwrite="false"</c>): only scalar usage keys missing from the user's root dict.</description></item>
    /// <item><description><c>UnionedArraysPartialPlistXml</c> (<c>Overwrite="true"</c>): unioned <c>UIBackgroundModes</c> and <c>CFBundleURLTypes</c> entries.</description></item>
    /// </list>
    /// </summary>
    public static (string? ScalarPartialPlistXml, string? UnionedArraysPartialPlistXml) GenerateIosPartialPlists(
        RaviaManifestOptions options,
        RaviaResolvedConfig config,
        ParsedUserInfoPlist userPlist)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(userPlist);

        var scalarDict = new XElement("dict");
        foreach (KeyValuePair<string, string> kv in config.AppleUsageDescriptions.OrderBy(static k => k.Key, StringComparer.Ordinal))
        {
            if (!userPlist.RootScalarKeys.ContainsKey(kv.Key))
            {
                AddPlistString(scalarDict, kv.Key, kv.Value);
            }
        }

        string? scalarXml = scalarDict.HasElements ? FormatApplePlist(scalarDict) : null;

        var arrayDict = new XElement("dict");
        if (config.AppleBackgroundModes.Count > 0)
        {
            var mergedModes = new List<string>(userPlist.ExistingBackgroundModes);
            for (int i = 0; i < config.AppleBackgroundModes.Count; i++)
            {
                string mode = config.AppleBackgroundModes[i];
                if (!mergedModes.Contains(mode, StringComparer.Ordinal))
                {
                    mergedModes.Add(mode);
                }
            }

            arrayDict.Add(
                new XElement("key", "UIBackgroundModes"),
                new XElement("array", mergedModes.Select(static m => new XElement("string", m))));
        }

        if (config.AppleCustomUrlSchemes.Count > 0)
        {
            var existingSchemes = CollectExistingSchemes(userPlist.ExistingUrlTypeDicts);
            var missingSchemes = new List<string>();
            for (int i = 0; i < config.AppleCustomUrlSchemes.Count; i++)
            {
                string scheme = config.AppleCustomUrlSchemes[i];
                if (!existingSchemes.Contains(scheme))
                {
                    missingSchemes.Add(scheme);
                }
            }

            if (missingSchemes.Count > 0)
            {
                var urlArray = new XElement("array");
                for (int i = 0; i < userPlist.ExistingUrlTypeDicts.Count; i++)
                {
                    urlArray.Add(new XElement(userPlist.ExistingUrlTypeDicts[i]));
                }

                urlArray.Add(BuildUrlTypeDict(config.AppleBundleIdentifier, missingSchemes));
                arrayDict.Add(new XElement("key", "CFBundleURLTypes"), urlArray);
            }
        }

        string? arraysXml = arrayDict.HasElements ? FormatApplePlist(arrayDict) : null;
        return (scalarXml, arraysXml);
    }

    /// <summary>
    /// Generates an inspectable Apple entitlements plist containing <c>com.apple.developer.associated-domains</c>
    /// when Universal Link hosts exist, or <c>null</c> when none are configured.
    /// </summary>
    public static string? GenerateIosEntitlementsPlist(RaviaResolvedConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.AppleAssociatedDomains.Count == 0)
        {
            return null;
        }

        var dict = new XElement(
            "dict",
            new XElement("key", "com.apple.developer.associated-domains"),
            new XElement("array", config.AppleAssociatedDomains.Select(static d => new XElement("string", d))));
        return FormatApplePlist(dict);
    }

    /// <summary>Generates a complete Android <c>AndroidManifest.xml</c> for zero-<c>Platforms/</c> builds.</summary>
    public static string GenerateAndroidFullManifest(RaviaManifestOptions options, RaviaResolvedConfig config)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(config);

        string label = string.IsNullOrWhiteSpace(options.ApplicationTitle) ? "Ravia App" : options.ApplicationTitle.Trim();
        var manifest = new XElement(
            "manifest",
            new XAttribute(XNamespace.Xmlns + "android", s_androidNs.NamespaceName),
            new XAttribute("package", config.AndroidPackageName));

        AppendAndroidPermissions(manifest, config.AndroidPermissions);

        var appEl = new XElement(
            "application",
            new XAttribute(s_androidNs + "allowBackup", "false"),
            new XAttribute(s_androidNs + "label", label));

        if (options.HasAndroidIconResources)
        {
            appEl.Add(
                new XAttribute(s_androidNs + "icon", "@mipmap/ic_launcher"),
                new XAttribute(s_androidNs + "roundIcon", "@mipmap/ic_launcher_round"));
        }

        if (options.HasAndroidSplashTheme)
        {
            appEl.Add(new XAttribute(s_androidNs + "theme", "@style/Theme.Ravia.Splash"));
        }

        manifest.Add(appEl);
        return FormatXmlDocument(new XDocument(new XDeclaration("1.0", "utf-8", null), manifest));
    }

    /// <summary>
    /// Generates an Android <c>AndroidManifestOverlay</c> XML document merging CNG permissions (when
    /// <paramref name="includePermissions"/> is true) and optional ejected-activity deep-link intent
    /// filters (when <paramref name="emitDeepLinkIntentFilters"/> is true). Omits the <c>package</c>
    /// attribute as required by <c>manifestmerger.jar</c>. Returns <c>null</c> when there is nothing to merge.
    /// </summary>
    public static string? GenerateAndroidOverlayManifest(
        RaviaManifestOptions options,
        RaviaResolvedConfig config,
        bool emitDeepLinkIntentFilters,
        bool includePermissions = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(config);

        bool includePerms = includePermissions && config.AndroidPermissions.Count > 0;
        bool includeActivityFilters = emitDeepLinkIntentFilters &&
            config.DeepLinks.Count > 0 &&
            !string.IsNullOrWhiteSpace(options.DeepLinkActivityName);

        if (!includePerms && !includeActivityFilters)
        {
            return null;
        }

        var manifest = new XElement(
            "manifest",
            new XAttribute(XNamespace.Xmlns + "android", s_androidNs.NamespaceName));

        if (includePerms)
        {
            AppendAndroidPermissions(manifest, config.AndroidPermissions);
        }

        if (includeActivityFilters)
        {
            var activity = new XElement(
                "activity",
                new XAttribute(s_androidNs + "name", options.DeepLinkActivityName!.Trim()),
                new XAttribute(s_androidNs + "exported", "true"));

            for (int i = 0; i < config.DeepLinks.Count; i++)
            {
                RaviaDeepLinkSpec dl = config.DeepLinks[i];
                var filter = new XElement("intent-filter");
                if (dl.AutoVerify)
                {
                    filter.Add(new XAttribute(s_androidNs + "autoVerify", "true"));
                }

                filter.Add(
                    new XElement("action", new XAttribute(s_androidNs + "name", "android.intent.action.VIEW")),
                    new XElement("category", new XAttribute(s_androidNs + "name", "android.intent.category.DEFAULT")),
                    new XElement("category", new XAttribute(s_androidNs + "name", "android.intent.category.BROWSABLE")));

                var data = new XElement("data", new XAttribute(s_androidNs + "scheme", dl.EffectiveScheme));
                if (!string.IsNullOrWhiteSpace(dl.Host))
                {
                    data.Add(new XAttribute(s_androidNs + "host", dl.Host));
                }

                if (!string.IsNullOrWhiteSpace(dl.PathPrefix))
                {
                    data.Add(new XAttribute(s_androidNs + "pathPrefix", dl.PathPrefix));
                }

                if (!string.IsNullOrWhiteSpace(dl.Path))
                {
                    data.Add(new XAttribute(s_androidNs + "path", dl.Path));
                }

                filter.Add(data);
                activity.Add(filter);
            }

            manifest.Add(new XElement("application", activity));
        }

        return FormatXmlDocument(new XDocument(new XDeclaration("1.0", "utf-8", null), manifest));
    }

    private static void AddPlistString(XElement dict, string key, string value)
    {
        dict.Add(new XElement("key", key), new XElement("string", value));
    }

    private static XElement BuildUrlTypeDict(string bundleId, IReadOnlyList<string> schemes) =>
        new(
            "dict",
            new XElement("key", "CFBundleURLName"),
            new XElement("string", bundleId),
            new XElement("key", "CFBundleURLSchemes"),
            new XElement("array", schemes.Select(static s => new XElement("string", s))));

    private static HashSet<string> CollectExistingSchemes(IReadOnlyList<XElement> urlTypeDicts)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < urlTypeDicts.Count; i++)
        {
            List<XElement> children = urlTypeDicts[i].Elements().ToList();
            for (int c = 0; c < children.Count; c++)
            {
                if (!string.Equals(children[c].Name.LocalName, "key", StringComparison.Ordinal) ||
                    !string.Equals(children[c].Value.Trim(), "CFBundleURLSchemes", StringComparison.Ordinal))
                {
                    continue;
                }

                if (c + 1 < children.Count &&
                    string.Equals(children[c + 1].Name.LocalName, "array", StringComparison.Ordinal))
                {
                    foreach (XElement sEl in children[c + 1].Elements("string"))
                    {
                        string val = sEl.Value.Trim();
                        if (!string.IsNullOrEmpty(val))
                        {
                            set.Add(val);
                        }
                    }
                }
            }
        }

        return set;
    }

    private static void AppendAndroidPermissions(XElement manifest, IReadOnlyList<AndroidPermissionEntry> permissions)
    {
        for (int i = 0; i < permissions.Count; i++)
        {
            AndroidPermissionEntry perm = permissions[i];
            var el = new XElement("uses-permission", new XAttribute(s_androidNs + "name", perm.Name));
            if (perm.MaxSdkVersion is { } maxSdk)
            {
                el.Add(new XAttribute(s_androidNs + "maxSdkVersion", maxSdk.ToString(CultureInfo.InvariantCulture)));
            }

            manifest.Add(el);
        }
    }

    private static string FormatApplePlist(XElement rootDict)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), rootDict));
        return FormatXmlDocument(doc);
    }

    private static string FormatXmlDocument(XDocument doc)
    {
        var sb = new StringBuilder(1024);
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = false,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };

        using (var sw = new Utf8StringWriter(sb))
        using (var writer = XmlWriter.Create(sw, settings))
        {
            doc.Save(writer);
        }

        sb.Append('\n');
        return sb.ToString();
    }

    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }
}
