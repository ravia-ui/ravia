using System.Reflection;
using System.Runtime.Loader;

namespace Ravia.Cli.Commands;

/// <summary>
/// Collectible <see cref="AssemblyLoadContext"/> isolating user preview assemblies and their private
/// dependencies while delegating Ravia framework assemblies to <see cref="AssemblyLoadContext.Default"/>
/// so <see cref="RaviaComponent"/> and <see cref="IRaviaPreviewProvider"/> share exact runtime type identity.
/// </summary>
internal sealed class PreviewAssemblyLoadContext : AssemblyLoadContext
{
    private static readonly HashSet<string> SharedFrameworkAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ravia",
        "Ravia.Bridge",
        "Ravia.Gpu",
        "Ravia.Host",
        "Ravia.Navigation",
        "Ravia.Controls",
        "Ravia.Video",
        "Ravia.Testing",
        "Ravia.Diagnostics",
    };

    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _baseDirectory;

    public PreviewAssemblyLoadContext(string targetAssemblyPath)
        : base(name: "RaviaPreviewAlc-" + Path.GetFileNameWithoutExtension(targetAssemblyPath), isCollectible: true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetAssemblyPath);
        _resolver = new AssemblyDependencyResolver(targetAssemblyPath);
        _baseDirectory = Path.GetDirectoryName(Path.GetFullPath(targetAssemblyPath)) ?? string.Empty;
    }

    public string BaseDirectory => _baseDirectory;

    public static bool IsSharedFrameworkAssembly(string? simpleName) =>
        !string.IsNullOrEmpty(simpleName) && SharedFrameworkAssemblies.Contains(simpleName);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (IsSharedFrameworkAssembly(assemblyName.Name))
        {
            return null;
        }

        string? resolvedPath = _resolver.ResolveAssemblyToPath(assemblyName);
        if (!string.IsNullOrEmpty(resolvedPath) && File.Exists(resolvedPath))
        {
            return LoadFromAssemblyPath(resolvedPath);
        }

        if (!string.IsNullOrEmpty(assemblyName.Name) && !string.IsNullOrEmpty(_baseDirectory))
        {
            string sibling = Path.Combine(_baseDirectory, assemblyName.Name + ".dll");
            if (File.Exists(sibling))
            {
                return LoadFromAssemblyPath(sibling);
            }
        }

        return null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (!string.IsNullOrEmpty(libraryPath) && File.Exists(libraryPath))
        {
            return LoadUnmanagedDllFromPath(libraryPath);
        }

        return nint.Zero;
    }

    /// <summary>
    /// Collects all <see cref="RaviaPreviewDescriptor"/> instances from <paramref name="targetAssembly"/>
    /// and its referenced local non-Ravia project assemblies (enabling <c>--split</c> Exe heads to discover
    /// previews in <c>MyApp.Shared.dll</c>) without executing arbitrary <c>[ModuleInitializer]</c>s.
    /// </summary>
    public List<RaviaPreviewDescriptor> CollectProviders(Assembly targetAssembly, List<Assembly>? visitedAssemblies = null)
    {
        var results = new List<RaviaPreviewDescriptor>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>();
        queue.Enqueue(targetAssembly);

        while (queue.Count > 0)
        {
            Assembly current = queue.Dequeue();
            string key = current.FullName ?? current.GetName().Name ?? string.Empty;
            if (!visited.Add(key))
            {
                continue;
            }

            visitedAssemblies?.Add(current);

            foreach (RaviaPreviewProviderAttribute attr in current.GetCustomAttributes<RaviaPreviewProviderAttribute>())
            {
                if (Activator.CreateInstance(attr.ProviderType) is IRaviaPreviewProvider provider)
                {
                    provider.Collect(results);
                }
            }

            foreach (RaviaFontPackageAttribute fontAttr in current.GetCustomAttributes<RaviaFontPackageAttribute>())
            {
                _ = RaviaFontRegistry.RegisterPackage(current, fontAttr.Entries);
            }

            foreach (AssemblyName refName in current.GetReferencedAssemblies())
            {
                string? simple = refName.Name;
                if (string.IsNullOrEmpty(simple) ||
                    IsSharedFrameworkAssembly(simple) ||
                    simple.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(simple, "System", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(simple, "netstandard", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(simple, "mscorlib", StringComparison.OrdinalIgnoreCase) ||
                    simple.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? candidatePath = _resolver.ResolveAssemblyToPath(refName);
                if (string.IsNullOrEmpty(candidatePath) && !string.IsNullOrEmpty(_baseDirectory))
                {
                    string sibling = Path.Combine(_baseDirectory, simple + ".dll");
                    if (File.Exists(sibling))
                    {
                        candidatePath = sibling;
                    }
                }

                if (string.IsNullOrEmpty(candidatePath) || !File.Exists(candidatePath))
                {
                    continue;
                }

                try
                {
                    Assembly loaded = LoadFromAssemblyName(refName);
                    queue.Enqueue(loaded);
                }
                catch
                {
                    // Skip non-loadable optional references without aborting discovery.
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Resolves custom <see cref="ThemePalette"/> definitions (<c>Light</c>/<c>Dark</c>) from
    /// <paramref name="visitedAssemblies"/> (ordered target-assembly first), honoring an explicit
    /// <paramref name="explicitTypeName"/> override first, then <see cref="RaviaThemeTokensAttribute"/>,
    /// then a fallback scan for a public static <c>RaviaThemeTokens</c> class.
    /// </summary>
    public static bool TryResolveThemeTokens(
        IReadOnlyList<Assembly> visitedAssemblies,
        string? explicitTypeName,
        out ThemePalette? lightPalette,
        out ThemePalette? darkPalette,
        out string? resolvedTypeName,
        out string? errorMessage)
    {
        lightPalette = null;
        darkPalette = null;
        resolvedTypeName = null;
        errorMessage = null;

        if (!string.IsNullOrWhiteSpace(explicitTypeName))
        {
            string requested = explicitTypeName.Trim();
            for (int i = 0; i < visitedAssemblies.Count; i++)
            {
                Type? explicitType = FindTypeByName(visitedAssemblies[i], requested);
                if (explicitType is not null)
                {
                    if (TryExtractPalettes(explicitType, out lightPalette, out darkPalette))
                    {
                        resolvedTypeName = explicitType.FullName ?? explicitType.Name;
                        return true;
                    }

                    errorMessage =
                        $"Theme type '{explicitType.FullName}' does not expose public static 'Light' and/or 'Dark' properties of type Ravia.ThemePalette.";
                    return false;
                }
            }

            errorMessage =
                $"Theme type '{requested}' was not found in the target preview assembly or its referenced local project assemblies.";
            return false;
        }

        // Priority 2: [assembly: RaviaThemeTokensAttribute(typeof(...))] (target assembly first).
        for (int i = 0; i < visitedAssemblies.Count; i++)
        {
            foreach (RaviaThemeTokensAttribute attr in visitedAssemblies[i].GetCustomAttributes<RaviaThemeTokensAttribute>())
            {
                if (TryExtractPalettes(attr.TokensType, out lightPalette, out darkPalette))
                {
                    resolvedTypeName = attr.TokensType.FullName ?? attr.TokensType.Name;
                    return true;
                }
            }
        }

        // Priority 3: Fallback scan for assemblies compiled prior to RaviaThemeTokensAttribute (e.g. 0.1.0-alpha.1).
        for (int i = 0; i < visitedAssemblies.Count; i++)
        {
            foreach (Type candidate in SafeGetExportedTypes(visitedAssemblies[i]))
            {
                if (string.Equals(candidate.Name, "RaviaThemeTokens", StringComparison.Ordinal) &&
                    TryExtractPalettes(candidate, out lightPalette, out darkPalette))
                {
                    resolvedTypeName = candidate.FullName ?? candidate.Name;
                    return true;
                }
            }
        }

        return true;
    }

    private static Type? FindTypeByName(Assembly assembly, string requestedName)
    {
        Type? direct = assembly.GetType(requestedName, throwOnError: false, ignoreCase: false);
        if (direct is not null)
        {
            return direct;
        }

        foreach (Type candidate in SafeGetExportedTypes(assembly))
        {
            if (string.Equals(candidate.FullName, requestedName, StringComparison.Ordinal) ||
                string.Equals(candidate.Name, requestedName, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IReadOnlyList<Type> SafeGetExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            var loaded = new List<Type>(ex.Types.Length);
            for (int i = 0; i < ex.Types.Length; i++)
            {
                if (ex.Types[i] is { IsPublic: true } t)
                {
                    loaded.Add(t);
                }
            }

            return loaded;
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }

    private static bool TryExtractPalettes(Type type, out ThemePalette? lightPalette, out ThemePalette? darkPalette)
    {
        lightPalette = ReadStaticPaletteProperty(type, "Light");
        darkPalette = ReadStaticPaletteProperty(type, "Dark");
        return lightPalette.HasValue || darkPalette.HasValue;
    }

    private static ThemePalette? ReadStaticPaletteProperty(Type type, string propertyName)
    {
        PropertyInfo? prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
        if (prop is null || prop.PropertyType != typeof(ThemePalette) || !prop.CanRead)
        {
            return null;
        }

        return prop.GetValue(null) is ThemePalette palette ? palette : null;
    }
}
