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
    public List<RaviaPreviewDescriptor> CollectProviders(Assembly targetAssembly)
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
}
