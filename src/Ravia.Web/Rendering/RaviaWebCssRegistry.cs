using System.Text;

namespace Ravia.Web;

/// <summary>
/// Thread-safe, zero-reflection, Hot-Reload-aware registry collecting compile-time generated Web CSS
/// stylesheets from the application and all referenced Ravia component libraries.
/// </summary>
/// <remarks>
/// <para>
/// Each Web-enabled assembly emits a <c>[ModuleInitializer]</c> calling <see cref="RegisterProvider"/>
/// with a static property getter (<c>static () =&gt; RaviaWebGeneratedCss.Stylesheet</c>) so Hot Reload
/// updates return fresh CSS without restarting the browser host.
/// </para>
/// <para>
/// Steady-state frame loops inspect <see cref="RegistrationVersion"/> and
/// <see cref="RaviaHotReloadRegistry.UpdateCount"/> via <c>Volatile.Read</c> (<c>0 B</c> GC).
/// </para>
/// </remarks>
public static class RaviaWebCssRegistry
{
    private readonly struct ProviderEntry
    {
        public readonly string AssemblyKey;
        public readonly Func<string> Provider;

        public ProviderEntry(string assemblyKey, Func<string> provider)
        {
            AssemblyKey = assemblyKey;
            Provider = provider;
        }
    }

    private static readonly Lock s_lock = new();
    private static readonly List<ProviderEntry> s_entries = [];
    private static long s_registrationVersion;
    private static int s_hasEntries;
    private static long s_cachedRegVersion = -1;
    private static long s_cachedHotReloadCount = -1;
    private static string s_cachedCombined = string.Empty;

    /// <summary>
    /// Monotonic version incremented whenever a stylesheet provider is registered or updated (<c>0 B</c> GC).
    /// </summary>
    public static long RegistrationVersion => Volatile.Read(ref s_registrationVersion);

    /// <summary>
    /// True when at least one assembly has registered compile-time generated Web CSS (<c>0 B</c> GC).
    /// </summary>
    public static bool HasRegisteredCss => Volatile.Read(ref s_hasEntries) != 0;

    /// <summary>
    /// Registers or replaces the stylesheet provider for <paramref name="assemblyKey"/>.
    /// Safe to invoke from <c>[ModuleInitializer]</c> methods across multiple assemblies in any load order.
    /// </summary>
    public static void RegisterProvider(string assemblyKey, Func<string> stylesheetProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyKey);
        ArgumentNullException.ThrowIfNull(stylesheetProvider);

        lock (s_lock)
        {
            bool updated = false;
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (string.Equals(s_entries[i].AssemblyKey, assemblyKey, StringComparison.Ordinal))
                {
                    s_entries[i] = new ProviderEntry(assemblyKey, stylesheetProvider);
                    updated = true;
                    break;
                }
            }

            if (!updated)
            {
                s_entries.Add(new ProviderEntry(assemblyKey, stylesheetProvider));
                s_entries.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.AssemblyKey, b.AssemblyKey));
            }

            Volatile.Write(ref s_hasEntries, 1);
            s_cachedRegVersion = -1;
            Interlocked.Increment(ref s_registrationVersion);
        }
    }

    /// <summary>
    /// Returns the deterministically ordered combined stylesheet across all registered assemblies,
    /// automatically refreshing when <see cref="RegistrationVersion"/> or
    /// <see cref="RaviaHotReloadRegistry.UpdateCount"/> advances.
    /// </summary>
    public static string GetCombinedStylesheet()
    {
        long regVer = Volatile.Read(ref s_registrationVersion);
        long hotReloadCount = RaviaHotReloadRegistry.UpdateCount;

        lock (s_lock)
        {
            if (s_cachedRegVersion == regVer && s_cachedHotReloadCount == hotReloadCount)
            {
                return s_cachedCombined;
            }

            if (s_entries.Count == 0)
            {
                s_cachedCombined = string.Empty;
                s_cachedRegVersion = regVer;
                s_cachedHotReloadCount = hotReloadCount;
                return string.Empty;
            }

            if (s_entries.Count == 1)
            {
                string single = s_entries[0].Provider() ?? string.Empty;
                s_cachedCombined = single;
                s_cachedRegVersion = regVer;
                s_cachedHotReloadCount = hotReloadCount;
                return single;
            }

            var sb = new StringBuilder(4096);
            sb.AppendLine("@layer ravia-reset, ravia-fallback, ravia-r0, ravia-r1, ravia-r2, ravia-r3, ravia-hover, ravia-focus, ravia-active, ravia-disabled, ravia-sm, ravia-md, ravia-lg, ravia-xl;");
            for (int i = 0; i < s_entries.Count; i++)
            {
                string chunk = s_entries[i].Provider() ?? string.Empty;
                if (chunk.Length == 0)
                {
                    continue;
                }

                if (sb.Length > 0 && sb[sb.Length - 1] != '\n')
                {
                    sb.AppendLine();
                }

                sb.Append(chunk);
            }

            s_cachedCombined = sb.ToString();
            s_cachedRegVersion = regVer;
            s_cachedHotReloadCount = hotReloadCount;
            return s_cachedCombined;
        }
    }

    /// <summary>Clears all registered stylesheet providers (intended for isolated test harnesses).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static void ResetForTests()
    {
        lock (s_lock)
        {
            s_entries.Clear();
            Volatile.Write(ref s_hasEntries, 0);
            s_cachedRegVersion = -1;
            s_cachedHotReloadCount = -1;
            s_cachedCombined = string.Empty;
            Interlocked.Increment(ref s_registrationVersion);
        }
    }
}
