using System.Reflection;

namespace Ravia;

/// <summary>
/// Marks a parameterless <see cref="RaviaComponent"/> class (via C# or <c>@attribute [RaviaPreview(...)]</c>
/// in a <c>.ravia</c> file) or a <c>static</c> parameterless method returning <see cref="RaviaComponent"/>
/// for reflection-free, compile-time headless preview rendering across viewports and themes.
/// </summary>
/// <remarks>
/// <c>Ravia.Compiler</c> discovers all <c>[RaviaPreview]</c> declarations at build time and emits a
/// reflection-free provider guarded by <c>#if DEBUG || RAVIA_PREVIEW</c> so standard <c>Release</c>
/// NativeAOT builds incur <c>0 B</c> runtime overhead and <c>0 B</c> steady-state GC.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class RaviaPreviewAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaPreviewAttribute"/> with an optional display name.</summary>
    /// <param name="name">Optional preview name; defaults to the declaring component or method name.</param>
    public RaviaPreviewAttribute(string? name = null)
    {
        Name = name;
    }

    /// <summary>Optional display name identifying this preview (must be unique per assembly).</summary>
    public string? Name { get; set; }

    /// <summary>Optional logical group or category (e.g., <c>"Screens"</c>, <c>"Forms"</c>).</summary>
    public string? Group { get; set; }

    /// <summary>
    /// Optional viewport specifications overriding CLI defaults: built-in presets
    /// (<c>"phone"</c>, <c>"tablet"</c>, <c>"desktop"</c>) or custom <c>"WxH[@scale][:touch|pointer]"</c> strings.
    /// </summary>
    public string[]? Viewports { get; set; }

    /// <summary>Optional theme names overriding CLI defaults (<c>"light"</c>, <c>"dark"</c>).</summary>
    public string[]? Themes { get; set; }
}

/// <summary>
/// Immutable, reflection-free descriptor for a single compile-time discovered <see cref="RaviaPreviewAttribute"/>.
/// </summary>
public sealed class RaviaPreviewDescriptor
{
    /// <summary>Creates a <see cref="RaviaPreviewDescriptor"/>.</summary>
    public RaviaPreviewDescriptor(
        string name,
        string? group,
        string sourceTypeName,
        string? sourceMemberName,
        IReadOnlyList<string> viewports,
        IReadOnlyList<string> themes,
        Func<RaviaComponent> factory,
        Assembly? sourceAssembly = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceTypeName);
        ArgumentNullException.ThrowIfNull(viewports);
        ArgumentNullException.ThrowIfNull(themes);
        ArgumentNullException.ThrowIfNull(factory);

        Name = name;
        Group = string.IsNullOrWhiteSpace(group) ? null : group;
        SourceTypeName = sourceTypeName;
        SourceMemberName = string.IsNullOrWhiteSpace(sourceMemberName) ? null : sourceMemberName;
        Viewports = viewports;
        Themes = themes;
        Factory = factory;
        SourceAssembly = sourceAssembly;
    }

    /// <summary>Unique preview display name within its declaring assembly.</summary>
    public string Name { get; }

    /// <summary>Optional logical group name.</summary>
    public string? Group { get; }

    /// <summary>Fully qualified C# type name of the declaring component or preview factory class.</summary>
    public string SourceTypeName { get; }

    /// <summary>Method name when declared on a <c>static</c> factory method; <c>null</c> for class previews.</summary>
    public string? SourceMemberName { get; }

    /// <summary>Configured viewport presets or custom specs; empty means use runner defaults.</summary>
    public IReadOnlyList<string> Viewports { get; }

    /// <summary>Configured theme names (<c>"light"</c>, <c>"dark"</c>); empty means use runner defaults.</summary>
    public IReadOnlyList<string> Themes { get; }

    /// <summary>Direct compile-time generated factory delegate creating the root <see cref="RaviaComponent"/>.</summary>
    public Func<RaviaComponent> Factory { get; }

    /// <summary>Assembly that declared this preview (if known).</summary>
    public Assembly? SourceAssembly { get; }
}

/// <summary>
/// Implemented by compiler-generated assembly preview catalogs so tooling (<c>ravia preview</c>) can collect
/// descriptors from target and referenced assemblies into an isolated list without running arbitrary module initializers.
/// </summary>
public interface IRaviaPreviewProvider
{
    /// <summary>Appends all compile-time discovered <see cref="RaviaPreviewDescriptor"/> instances into <paramref name="target"/>.</summary>
    void Collect(ICollection<RaviaPreviewDescriptor> target);
}

/// <summary>
/// Assembly-level marker emitted by <c>Ravia.Compiler</c> (under <c>#if DEBUG || RAVIA_PREVIEW</c>) pointing to the
/// generated <see cref="IRaviaPreviewProvider"/> implementation for that assembly.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class RaviaPreviewProviderAttribute : Attribute
{
    /// <summary>Creates a <see cref="RaviaPreviewProviderAttribute"/> referencing <paramref name="providerType"/>.</summary>
    public RaviaPreviewProviderAttribute(Type providerType)
    {
        ArgumentNullException.ThrowIfNull(providerType);
        ProviderType = providerType;
    }

    /// <summary>Concrete <see cref="IRaviaPreviewProvider"/> type generated for the assembly.</summary>
    public Type ProviderType { get; }
}

/// <summary>
/// Thread-safe in-process registry of compile-time discovered <see cref="RaviaPreviewDescriptor"/> entries
/// populated by generated <c>[ModuleInitializer]</c> hooks in <c>Debug</c> / <c>RAVIA_PREVIEW</c> builds.
/// </summary>
/// <remarks>
/// Never touched during frame rendering, layout, hit-testing, or animations (<c>0 B</c> hot-path GC).
/// </remarks>
public static class RaviaPreviewRegistry
{
    private static readonly Lock SyncRoot = new();
    private static readonly List<RaviaPreviewDescriptor> Entries = new();

    /// <summary>Registers a compile-time generated <paramref name="descriptor"/> (deduplicated by assembly + name).</summary>
    public static void Register(RaviaPreviewDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        lock (SyncRoot)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                RaviaPreviewDescriptor existing = Entries[i];
                if (ReferenceEquals(existing.SourceAssembly, descriptor.SourceAssembly) &&
                    string.Equals(existing.Name, descriptor.Name, StringComparison.Ordinal))
                {
                    Entries[i] = descriptor;
                    return;
                }
            }

            Entries.Add(descriptor);
        }
    }

    /// <summary>Registers all descriptors exposed by <paramref name="provider"/>.</summary>
    public static void RegisterProvider(IRaviaPreviewProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var buffer = new List<RaviaPreviewDescriptor>();
        provider.Collect(buffer);
        for (int i = 0; i < buffer.Count; i++)
        {
            Register(buffer[i]);
        }
    }

    /// <summary>Returns a deterministic snapshot of all currently registered previews.</summary>
    public static RaviaPreviewDescriptor[] GetAll()
    {
        lock (SyncRoot)
        {
            return Entries.Count == 0 ? [] : [.. Entries];
        }
    }

    /// <summary>Returns all registered previews declared in <paramref name="assembly"/>.</summary>
    public static RaviaPreviewDescriptor[] GetByAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (SyncRoot)
        {
            var result = new List<RaviaPreviewDescriptor>();
            for (int i = 0; i < Entries.Count; i++)
            {
                if (ReferenceEquals(Entries[i].SourceAssembly, assembly))
                {
                    result.Add(Entries[i]);
                }
            }

            return result.Count == 0 ? [] : [.. result];
        }
    }

    /// <summary>Removes all previews associated with <paramref name="assembly"/>.</summary>
    public static int UnregisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (SyncRoot)
        {
            return Entries.RemoveAll(e => ReferenceEquals(e.SourceAssembly, assembly));
        }
    }

    /// <summary>Clears all registered previews (intended for isolated unit tests).</summary>
    public static void ClearForTests()
    {
        lock (SyncRoot)
        {
            Entries.Clear();
        }
    }
}
