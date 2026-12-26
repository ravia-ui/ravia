using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Exception thrown during host startup when plugin registration encounters a dependency cycle,
/// duplicate generated-vs-manual activation, or two unrelated plugins claiming the same bridge
/// service or <see cref="INativeViewRegistry"/> key (<c>RAVPLG003</c>).
/// </summary>
public sealed class RaviaPluginConflictException : InvalidOperationException
{
    /// <summary>Creates a <see cref="RaviaPluginConflictException"/> with structured conflict metadata.</summary>
    public RaviaPluginConflictException(
        string diagnosticCode,
        string pluginId,
        string? conflictingPluginId,
        string? resourceName,
        string message)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosticCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        DiagnosticCode = diagnosticCode;
        PluginId = pluginId;
        ConflictingPluginId = conflictingPluginId;
        ResourceName = resourceName;
    }

    /// <summary>Canonical Ravia plugin diagnostic code (typically <c>RAVPLG003</c>).</summary>
    public string DiagnosticCode { get; }

    /// <summary>Plugin identifier (or CLR type name for manual registrations) that triggered the conflict.</summary>
    public string PluginId { get; }

    /// <summary>Previously registered conflicting plugin identifier, when applicable.</summary>
    public string? ConflictingPluginId { get; }

    /// <summary>Conflicting CLR type name, service type name, or native view key, when applicable.</summary>
    public string? ResourceName { get; }
}

/// <summary>Indicates whether an <see cref="IRaviaPlugin"/> was registered by CNG codegen or manually in user code.</summary>
public enum RaviaPluginRegistrationOrigin : byte
{
    /// <summary>Registered automatically by CNG-generated <c>RaviaPlugins.g.cs</c> from <c>ravia.plugins.json</c>.</summary>
    Generated = 0,

    /// <summary>Registered explicitly in application or test code via <see cref="RaviaAppBuilder.UsePlugin(IRaviaPlugin)"/>.</summary>
    Manual = 1,
}

/// <summary>
/// Cold-path startup record describing a single activated <see cref="IRaviaPlugin"/> for diagnostics
/// introspection (<c>diagnostics.getPlugins</c> / MCP <c>get_plugins</c>).
/// </summary>
/// <param name="PluginId">Canonical plugin package ID (or CLR type name for anonymous manual plugins).</param>
/// <param name="EntryPointType">Fully-qualified concrete <see cref="IRaviaPlugin"/> CLR type name.</param>
/// <param name="Origin">Whether the plugin was wired by generated CNG code or manual user code.</param>
/// <param name="RegisteredServices">Bridge service CLR type names claimed by this plugin during startup.</param>
/// <param name="RegisteredViewKeys">Logical <see cref="NativeView{TProps}.ViewKey"/> names claimed by this plugin during startup.</param>
public sealed record RaviaRegisteredPluginRecord(
    string PluginId,
    string EntryPointType,
    RaviaPluginRegistrationOrigin Origin,
    IReadOnlyList<string> RegisteredServices,
    IReadOnlyList<string> RegisteredViewKeys);

/// <summary>
/// Cold-path startup snapshot of activated <see cref="IRaviaPlugin"/> registrations attached to
/// <see cref="Ravia.Bridge.RaviaBridgeServices"/> when <c>Ravia.Diagnostics.IsSupported</c> is enabled.
/// Never allocated on steady-state frames and trimmed to <c>0 B</c> in standard Release NativeAOT builds.
/// </summary>
public interface IRaviaPluginDiagnosticsSnapshot
{
    /// <summary>Ordered list of plugins activated during host startup.</summary>
    IReadOnlyList<RaviaRegisteredPluginRecord> Plugins { get; }
}

internal sealed class RaviaPluginDiagnosticsSnapshot(IReadOnlyList<RaviaRegisteredPluginRecord> plugins)
    : IRaviaPluginDiagnosticsSnapshot
{
    public IReadOnlyList<RaviaRegisteredPluginRecord> Plugins { get; } = plugins;
}

/// <summary>
/// Trim-friendly feature switch mirror for <c>Ravia.Diagnostics.IsSupported</c> inside <c>Ravia</c>
/// (constant-folded to <c>false</c> by ILC in standard Release NativeAOT builds).
/// </summary>
internal static class RaviaPluginDiagnosticsSwitch
{
    private static readonly bool s_isSupported =
        !AppContext.TryGetSwitch("Ravia.Diagnostics.IsSupported", out bool isEnabled) || isEnabled;

    [FeatureSwitchDefinition("Ravia.Diagnostics.IsSupported")]
    internal static bool IsSupported => s_isSupported;
}

/// <summary>
/// Internal structured entry capturing a registered <see cref="IRaviaPlugin"/>, its origin, canonical
/// plugin identifier, and declared inter-plugin dependency IDs.
/// </summary>
internal readonly record struct RaviaPluginRegistrationEntry(
    string PluginId,
    IRaviaPlugin Plugin,
    RaviaPluginRegistrationOrigin Origin,
    string[] DependsOnPluginIds,
    bool IsAnonymousManual)
{
    public bool IsGenerated => Origin == RaviaPluginRegistrationOrigin.Generated;
}

/// <summary>
/// Thread-safe, NativeAOT-trim-safe registry populated by the application head's CNG-generated
/// <c>[ModuleInitializer]</c> (<c>RaviaPlugins.g.cs</c>) so single-project CNG, split heads, direct
/// <c>RaviaApp.Run</c>, ejected mobile heads, and <c>RaviaTestHost</c> automatically apply generated
/// static plugin registrations with zero reflection.
/// </summary>
public static class RaviaGeneratedPluginRegistry
{
    private static readonly Lock s_lock = new();
    private static string? s_registrarAssemblyId;
    private static Action<RaviaAppBuilder>? s_defaultRegistrar;

    /// <summary>True when an application head has registered a CNG-generated static plugin registrar.</summary>
    public static bool HasDefaultRegistrar
    {
        get
        {
            lock (s_lock)
            {
                return s_defaultRegistrar is not null;
            }
        }
    }

    /// <summary>
    /// Registers the default head-level generated plugin registrar. Idempotent when invoked again
    /// with the identical <paramref name="assemblyId"/>; throws <see cref="InvalidOperationException"/>
    /// if two distinct executable heads attempt to register conflicting generated plugin tables in one process.
    /// </summary>
    public static void SetDefaultRegistrar(string assemblyId, Action<RaviaAppBuilder> registrar)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyId);
        ArgumentNullException.ThrowIfNull(registrar);

        lock (s_lock)
        {
            if (s_defaultRegistrar is not null)
            {
                if (string.Equals(s_registrarAssemblyId, assemblyId, StringComparison.Ordinal))
                {
                    s_defaultRegistrar = registrar;
                    return;
                }

                throw new InvalidOperationException(
                    $"Conflicting generated plugin registrars in the same process: '{s_registrarAssemblyId}' is already registered and cannot be replaced by '{assemblyId}'. " +
                    "Ensure only the active executable head emits RaviaPlugins.g.cs or set <RaviaDisableAutoPluginRegistration>true</RaviaDisableAutoPluginRegistration>.");
            }

            s_registrarAssemblyId = assemblyId;
            s_defaultRegistrar = registrar;
        }
    }

    /// <summary>Attempts to retrieve the registered head-level generated plugin registrar.</summary>
    public static bool TryGetDefaultRegistrar([NotNullWhen(true)] out Action<RaviaAppBuilder>? registrar)
    {
        lock (s_lock)
        {
            registrar = s_defaultRegistrar;
            return registrar is not null;
        }
    }

    /// <summary>Clears the registered head-level plugin registrar (test-only isolation helper).</summary>
    internal static void ResetForTesting()
    {
        lock (s_lock)
        {
            s_registrarAssemblyId = null;
            s_defaultRegistrar = null;
        }
    }
}
