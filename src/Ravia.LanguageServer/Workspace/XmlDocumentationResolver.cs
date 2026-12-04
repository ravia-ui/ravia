using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Thread-safe resolver attaching sibling <c>.xml</c> documentation providers to Roslyn
/// <see cref="MetadataReference"/>s (both local build outputs and NuGet packages discovered via
/// <c>obj/project.assets.json</c> or <c>MSBuildWorkspace</c>).
/// </summary>
internal static class XmlDocumentationResolver
{
    private static readonly ConcurrentDictionary<string, (long LastWriteTicks, XmlDocumentationProvider? Provider)> ProviderCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static MetadataReference CreateReferenceWithXml(string assemblyPath)
    {
        DocumentationProvider? docProvider = TryGetXmlProviderForAssembly(assemblyPath);
        return docProvider is not null
            ? MetadataReference.CreateFromFile(assemblyPath, documentation: docProvider)
            : MetadataReference.CreateFromFile(assemblyPath);
    }

    public static XmlDocumentationProvider? TryGetXmlProviderForAssembly(string? assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            return null;
        }

        string? xmlPath = FindSiblingXmlPath(assemblyPath!);
        if (xmlPath is null)
        {
            return null;
        }

        long lastWriteTicks;
        try
        {
            if (!File.Exists(xmlPath))
            {
                return null;
            }

            lastWriteTicks = File.GetLastWriteTimeUtc(xmlPath).Ticks;
        }
        catch
        {
            return null;
        }

        if (ProviderCache.TryGetValue(xmlPath, out (long CachedTicks, XmlDocumentationProvider? Provider) cached) &&
            cached.CachedTicks == lastWriteTicks)
        {
            return cached.Provider;
        }

        XmlDocumentationProvider? created;
        try
        {
            created = XmlDocumentationProvider.CreateFromFile(xmlPath);
        }
        catch
        {
            created = null;
        }

        ProviderCache[xmlPath] = (lastWriteTicks, created);
        return created;
    }

    public static Project EnsureProjectReferencesHaveXmlDocs(Project project)
    {
        var replacements = new List<(PortableExecutableReference OldRef, MetadataReference NewRef)>();
        foreach (MetadataReference reference in project.MetadataReferences)
        {
            if (reference is not PortableExecutableReference peRef ||
                string.IsNullOrWhiteSpace(peRef.FilePath))
            {
                continue;
            }

            XmlDocumentationProvider? docProvider = TryGetXmlProviderForAssembly(peRef.FilePath);
            if (docProvider is null)
            {
                continue;
            }

            try
            {
                MetadataReference upgraded = MetadataReference.CreateFromFile(
                    peRef.FilePath!,
                    peRef.Properties,
                    docProvider);
                replacements.Add((peRef, upgraded));
            }
            catch
            {
                // Ignore unreadable metadata references.
            }
        }

        Project updated = project;
        for (int i = 0; i < replacements.Count; i++)
        {
            updated = updated
                .RemoveMetadataReference(replacements[i].OldRef)
                .AddMetadataReference(replacements[i].NewRef);
        }

        return updated;
    }

    /// <summary>
    /// Reads <c>obj/project.assets.json</c> (zero MSBuild required) to discover NuGet package compile
    /// assemblies and attach their sibling <c>.xml</c> documentation files for <see cref="DirectCompilationWorkspace"/>.
    /// </summary>
    public static List<string> DiscoverNuGetCompileAssemblies(string projectDirectory, string? preferredTfm)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return results;
        }

        string assetsPath = Path.Combine(projectDirectory, "obj", "project.assets.json");
        if (!File.Exists(assetsPath))
        {
            return results;
        }

        try
        {
            using FileStream stream = File.OpenRead(assetsPath);
            using JsonDocument doc = JsonDocument.Parse(stream);
            JsonElement root = doc.RootElement;

            var packageFolders = new List<string>(2);
            if (root.TryGetProperty("packageFolders", out JsonElement foldersEl) &&
                foldersEl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in foldersEl.EnumerateObject())
                {
                    if (!string.IsNullOrWhiteSpace(prop.Name) && Directory.Exists(prop.Name))
                    {
                        packageFolders.Add(prop.Name);
                    }
                }
            }

            if (packageFolders.Count == 0 ||
                !root.TryGetProperty("libraries", out JsonElement librariesEl) ||
                librariesEl.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("targets", out JsonElement targetsEl) ||
                targetsEl.ValueKind != JsonValueKind.Object)
            {
                return results;
            }

            JsonElement? chosenTarget = SelectTargetObject(targetsEl, preferredTfm);
            if (!chosenTarget.HasValue)
            {
                return results;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty pkgProp in chosenTarget.Value.EnumerateObject())
            {
                if (pkgProp.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!librariesEl.TryGetProperty(pkgProp.Name, out JsonElement libEl) ||
                    libEl.ValueKind != JsonValueKind.Object ||
                    !libEl.TryGetProperty("type", out JsonElement typeEl) ||
                    !string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase) ||
                    !libEl.TryGetProperty("path", out JsonElement pathEl))
                {
                    continue;
                }

                string? relPkgPath = pathEl.GetString();
                if (string.IsNullOrWhiteSpace(relPkgPath))
                {
                    continue;
                }

                JsonElement compileEl;
                if (!pkgProp.Value.TryGetProperty("compile", out compileEl) ||
                    compileEl.ValueKind != JsonValueKind.Object)
                {
                    if (!pkgProp.Value.TryGetProperty("runtime", out compileEl) ||
                        compileEl.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                }

                foreach (JsonProperty dllProp in compileEl.EnumerateObject())
                {
                    string relDll = dllProp.Name;
                    if (!relDll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                        relDll.EndsWith("/_._", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    for (int f = 0; f < packageFolders.Count; f++)
                    {
                        string candidate = Path.Combine(
                            packageFolders[f],
                            relPkgPath!.Replace('/', Path.DirectorySeparatorChar),
                            relDll.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(candidate) && seen.Add(candidate))
                        {
                            results.Add(candidate);
                            break;
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore transient partial/locked writes to obj/project.assets.json.
        }

        return results;
    }

    public static void InvalidateCache() => ProviderCache.Clear();

    private static string? FindSiblingXmlPath(string assemblyPath)
    {
        try
        {
            string xmlPath = Path.ChangeExtension(assemblyPath, ".xml");
            if (File.Exists(xmlPath))
            {
                return xmlPath;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static JsonElement? SelectTargetObject(JsonElement targetsEl, string? preferredTfm)
    {
        JsonElement? firstNonRid = null;
        JsonElement? firstAny = null;

        foreach (JsonProperty prop in targetsEl.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            firstAny ??= prop.Value;
            if (!string.IsNullOrWhiteSpace(preferredTfm) &&
                string.Equals(prop.Name, preferredTfm, StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value;
            }

            if (prop.Name.IndexOf('/') < 0)
            {
                firstNonRid ??= prop.Value;
                if (string.Equals(prop.Name, "net11.0", StringComparison.OrdinalIgnoreCase))
                {
                    return prop.Value;
                }
            }
        }

        return firstNonRid ?? firstAny;
    }
}
