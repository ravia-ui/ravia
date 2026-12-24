using System.Xml;
using System.Xml.Linq;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

public sealed partial class LocalAndHttpPluginFeedClient
{
    internal static IReadOnlyList<RaviaPluginFeedSource> ReadConfiguredSources(
        string workspaceRoot,
        IReadOnlyList<string>? explicitSources,
        bool offline,
        IDoctorEnvironment env)
    {
        string fullRoot = Path.GetFullPath(workspaceRoot);
        List<string> configFiles = CollectNuGetConfigHierarchy(fullRoot, env);

        var sourceOrder = new List<string>();
        var sourceLocations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var credentials = new Dictionary<string, (string? User, string? ClearPassword, string? EncryptedError)>(StringComparer.OrdinalIgnoreCase);
        var mappingPatterns = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? configGlobalPackagesFolder = null;

        for (int i = 0; i < configFiles.Count; i++)
        {
            string configPath = configFiles[i];
            string configDir = Path.GetDirectoryName(configPath) ?? fullRoot;
            XDocument doc;
            try
            {
                doc = AssetsGenerator.LoadXmlSafe(configPath);
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            XElement? root = doc.Root;
            if (root is null)
            {
                continue;
            }

            XElement? configSection = root.Element("config");
            if (configSection is not null)
            {
                foreach (XElement add in configSection.Elements("add"))
                {
                    string? key = add.Attribute("key")?.Value;
                    string? val = add.Attribute("value")?.Value;
                    if (string.Equals(key, "globalPackagesFolder", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(val))
                    {
                        configGlobalPackagesFolder = ResolveLocalPath(val, configDir);
                    }
                }
            }

            XElement? sourcesSection = root.Element("packageSources");
            if (sourcesSection is not null)
            {
                foreach (XElement elem in sourcesSection.Elements())
                {
                    string localName = elem.Name.LocalName;
                    if (string.Equals(localName, "clear", StringComparison.OrdinalIgnoreCase))
                    {
                        sourceOrder.Clear();
                        sourceLocations.Clear();
                    }
                    else if (string.Equals(localName, "remove", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            sourceLocations.Remove(key);
                            sourceOrder.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                    else if (string.Equals(localName, "add", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        string? val = elem.Attribute("value")?.Value;
                        if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(val))
                        {
                            string resolved = IsHttpUrl(val) ? val.Trim() : ResolveLocalPath(val, configDir);
                            if (!sourceLocations.ContainsKey(key))
                            {
                                sourceOrder.Add(key);
                            }

                            sourceLocations[key] = resolved;
                        }
                    }
                }
            }

            XElement? disabledSection = root.Element("disabledPackageSources");
            if (disabledSection is not null)
            {
                foreach (XElement elem in disabledSection.Elements())
                {
                    string localName = elem.Name.LocalName;
                    if (string.Equals(localName, "clear", StringComparison.OrdinalIgnoreCase))
                    {
                        disabled.Clear();
                    }
                    else if (string.Equals(localName, "remove", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            disabled.Remove(key);
                        }
                    }
                    else if (string.Equals(localName, "add", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        string? val = elem.Attribute("value")?.Value;
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            if (string.Equals(val, "true", StringComparison.OrdinalIgnoreCase))
                            {
                                disabled.Add(key);
                            }
                            else
                            {
                                disabled.Remove(key);
                            }
                        }
                    }
                }
            }

            XElement? credSection = root.Element("packageSourceCredentials");
            if (credSection is not null)
            {
                foreach (XElement srcElem in credSection.Elements())
                {
                    string decodedName = DecodeXmlSourceName(srcElem.Name.LocalName);
                    string? user = null;
                    string? clearPwd = null;
                    bool hasEncryptedPwd = false;

                    foreach (XElement add in srcElem.Elements("add"))
                    {
                        string? key = add.Attribute("key")?.Value;
                        string? val = add.Attribute("value")?.Value;
                        if (string.Equals(key, "Username", StringComparison.OrdinalIgnoreCase))
                        {
                            user = val;
                        }
                        else if (string.Equals(key, "ClearTextPassword", StringComparison.OrdinalIgnoreCase))
                        {
                            clearPwd = val;
                        }
                        else if (string.Equals(key, "Password", StringComparison.OrdinalIgnoreCase) &&
                                 !string.IsNullOrWhiteSpace(val))
                        {
                            hasEncryptedPwd = true;
                        }
                    }

                    string? encError = null;
                    if (hasEncryptedPwd && string.IsNullOrEmpty(clearPwd) && !env.IsWindows)
                    {
                        encError = $"Feed source '{decodedName}' configures an encrypted <Password> in NuGet.Config which cannot be decrypted on {env.OsDisplayName}. Use ClearTextPassword or an environment-backed credential provider.";
                    }

                    credentials[decodedName] = (user, clearPwd, encError);
                }
            }

            XElement? mappingSection = root.Element("packageSourceMapping");
            if (mappingSection is not null)
            {
                foreach (XElement elem in mappingSection.Elements())
                {
                    if (string.Equals(elem.Name.LocalName, "clear", StringComparison.OrdinalIgnoreCase))
                    {
                        mappingPatterns.Clear();
                    }
                    else if (string.Equals(elem.Name.LocalName, "remove", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        if (!string.IsNullOrWhiteSpace(key))
                        {
                            mappingPatterns.Remove(key);
                        }
                    }
                    else if (string.Equals(elem.Name.LocalName, "packageSource", StringComparison.OrdinalIgnoreCase))
                    {
                        string? key = elem.Attribute("key")?.Value;
                        if (string.IsNullOrWhiteSpace(key))
                        {
                            continue;
                        }

                        if (!mappingPatterns.TryGetValue(key, out List<string>? patterns))
                        {
                            patterns = new List<string>();
                            mappingPatterns[key] = patterns;
                        }

                        foreach (XElement patElem in elem.Elements())
                        {
                            if (string.Equals(patElem.Name.LocalName, "package", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(patElem.Name.LocalName, "pattern", StringComparison.OrdinalIgnoreCase))
                            {
                                string? pat = patElem.Attribute("pattern")?.Value?.Trim();
                                if (!string.IsNullOrWhiteSpace(pat) &&
                                    !patterns.Contains(pat, StringComparer.OrdinalIgnoreCase))
                                {
                                    patterns.Add(pat);
                                }
                            }
                        }
                    }
                }
            }
        }

        var result = new List<RaviaPluginFeedSource>();

        bool configMappingEnabled = false;
        var droppedOfflineMappingPatterns = new List<string>();

        if (explicitSources is { Count: > 0 })
        {
            for (int i = 0; i < explicitSources.Count; i++)
            {
                string raw = explicitSources[i].Trim();
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string name = $"cli-source-{i + 1}";
                string location;
                string? user = null;
                string? pwd = null;
                string? credErr = null;

                if (sourceLocations.TryGetValue(raw, out string? namedLoc))
                {
                    name = raw;
                    location = namedLoc;
                    if (credentials.TryGetValue(raw, out (string? User, string? ClearPassword, string? EncryptedError) cred))
                    {
                        user = cred.User;
                        pwd = cred.ClearPassword;
                        credErr = cred.EncryptedError;
                    }
                }
                else
                {
                    location = IsHttpUrl(raw) ? raw : ResolveLocalPath(raw, fullRoot);
                }

                bool isLocal = !IsHttpUrl(location);
                if (offline && !isLocal)
                {
                    continue;
                }

                result.Add(new RaviaPluginFeedSource(
                    name,
                    location,
                    PluginCredentialRedactor.SanitizeFeedSourceForDisplay(location),
                    isLocal,
                    user,
                    pwd,
                    credErr));
            }
        }
        else
        {
            configMappingEnabled = mappingPatterns.Values.Any(static p => p.Count > 0);
            for (int i = 0; i < sourceOrder.Count; i++)
            {
                string name = sourceOrder[i];
                if (disabled.Contains(name) || !sourceLocations.TryGetValue(name, out string? location))
                {
                    continue;
                }

                mappingPatterns.TryGetValue(name, out List<string>? patterns);
                bool isLocal = !IsHttpUrl(location);
                if (offline && !isLocal)
                {
                    if (patterns is not null)
                    {
                        for (int p = 0; p < patterns.Count; p++)
                        {
                            if (!droppedOfflineMappingPatterns.Contains(patterns[p], StringComparer.OrdinalIgnoreCase))
                            {
                                droppedOfflineMappingPatterns.Add(patterns[p]);
                            }
                        }
                    }

                    continue;
                }

                credentials.TryGetValue(name, out (string? User, string? ClearPassword, string? EncryptedError) cred);

                result.Add(new RaviaPluginFeedSource(
                    name,
                    location,
                    PluginCredentialRedactor.SanitizeFeedSourceForDisplay(location),
                    isLocal,
                    cred.User,
                    cred.ClearPassword,
                    cred.EncryptedError,
                    patterns is null ? null : patterns.ToArray(),
                    configMappingEnabled));
            }
        }

        if (offline)
        {
            string? globalCache = ResolveGlobalPackagesFolder(configGlobalPackagesFolder, env);
            if (!string.IsNullOrWhiteSpace(globalCache) &&
                Directory.Exists(globalCache) &&
                !result.Any(s => s.IsLocal && string.Equals(Path.GetFullPath(s.Location), Path.GetFullPath(globalCache), StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(new RaviaPluginFeedSource(
                    "global-packages-cache",
                    globalCache,
                    PluginCredentialRedactor.SanitizeFeedSourceForDisplay(globalCache),
                    IsLocal: true,
                    SourceMappingPatterns: configMappingEnabled ? droppedOfflineMappingPatterns.ToArray() : null,
                    SourceMappingEnabled: configMappingEnabled));
            }
        }

        return result;
    }

    private static List<string> CollectNuGetConfigHierarchy(string workspaceRoot, IDoctorEnvironment env)
    {
        var chain = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(env.HomeDirectory))
        {
            string userConfig = Path.Combine(env.HomeDirectory, ".nuget", "NuGet", "NuGet.Config");
            if (File.Exists(userConfig) && seen.Add(Path.GetFullPath(userConfig)))
            {
                chain.Add(Path.GetFullPath(userConfig));
            }
        }

        var upward = new List<string>();
        string? current = workspaceRoot;
        while (!string.IsNullOrWhiteSpace(current))
        {
            string upper = Path.Combine(current, "NuGet.Config");
            string lower = Path.Combine(current, "nuget.config");
            if (File.Exists(upper))
            {
                string full = Path.GetFullPath(upper);
                if (seen.Add(full))
                {
                    upward.Add(full);
                }
            }
            else if (File.Exists(lower))
            {
                string full = Path.GetFullPath(lower);
                if (seen.Add(full))
                {
                    upward.Add(full);
                }
            }

            DirectoryInfo? parent = Directory.GetParent(current);
            current = parent?.FullName;
        }

        for (int i = upward.Count - 1; i >= 0; i--)
        {
            chain.Add(upward[i]);
        }

        return chain;
    }

    private static string? ResolveGlobalPackagesFolder(string? fromConfig, IDoctorEnvironment env)
    {
        string? envVar = env.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!string.IsNullOrWhiteSpace(envVar))
        {
            return Path.GetFullPath(envVar.Trim());
        }

        if (!string.IsNullOrWhiteSpace(fromConfig))
        {
            return Path.GetFullPath(fromConfig);
        }

        return string.IsNullOrWhiteSpace(env.HomeDirectory)
            ? null
            : Path.Combine(env.HomeDirectory, ".nuget", "packages");
    }

    private static int MatchPackageSourcePattern(string packageId, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return -1;
        }

        if (string.Equals(pattern, "*", StringComparison.Ordinal))
        {
            return 0;
        }

        if (pattern.EndsWith('*'))
        {
            string prefix = pattern[..^1];
            return packageId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? prefix.Length + 1
                : -1;
        }

        return string.Equals(packageId, pattern, StringComparison.OrdinalIgnoreCase)
            ? int.MaxValue
            : -1;
    }


    private static bool IsHttpUrl(string value) =>
        value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static string ResolveLocalPath(string rawPath, string baseDirectory)
    {
        string trimmed = rawPath.Trim();
        return Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.GetFullPath(Path.Combine(baseDirectory, trimmed));
    }

    private static string DecodeXmlSourceName(string encodedName)
    {
        try
        {
            return XmlConvert.DecodeName(encodedName);
        }
        catch (FormatException)
        {
            return encodedName;
        }
    }

}
