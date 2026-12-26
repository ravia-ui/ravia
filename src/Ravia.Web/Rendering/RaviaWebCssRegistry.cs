using System.Text;

namespace Ravia.Web;

/// <summary>
/// Thread-safe, zero-reflection, Hot-Reload-aware registry collecting compile-time generated Web CSS
/// stylesheets, custom <c>@theme</c> color slot CSS variable names, and M16 <c>@scope</c>/<c>.variant</c>
/// UTF-8 name mappings from the application and all referenced Ravia component libraries.
/// </summary>
/// <remarks>
/// <para>
/// Each Web-enabled assembly emits a <c>[ModuleInitializer]</c> calling <see cref="RegisterProvider"/>
/// with a static property getter (<c>static () =&gt; RaviaWebGeneratedCss.Stylesheet</c>) so Hot Reload
/// updates return fresh CSS without restarting the browser host.
/// </para>
/// <para>
/// Steady-state frame loops inspect <see cref="RegistrationVersion"/>,
/// <see cref="RaviaHotReloadRegistry.UpdateCount"/>, and name/slot lookup tables via <c>Volatile.Read</c>
/// (<c>0 B</c> GC).
/// </para>
/// </remarks>
public static class RaviaWebCssRegistry
{
    /// <summary>
    /// Canonical top-level <c>@layer</c> preamble shared across <c>ravia-web.css</c>,
    /// <c>RaviaWebGeneratedCss</c>, <c>RaviaWebDesignSystemCss</c>, and combined multi-assembly output.
    /// </summary>
    public const string M16LayerOrderDeclaration =
        "@layer ravia-reset, ravia-fallback, " +
        "ravia-orig-default, ravia-orig-global, ravia-orig-scope, ravia-orig-variant, ravia-orig-class, " +
        "ravia-r0, ravia-r1, ravia-r2, ravia-r3, ravia-orig-local, " +
        "ravia-sm, ravia-md, ravia-lg, ravia-xl, " +
        "ravia-hover, ravia-focus, ravia-active, ravia-disabled, " +
        "ravia-a11y;";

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

    private readonly struct Utf8NameEntry
    {
        public readonly ulong Hash;
        public readonly byte[] Utf8;

        public Utf8NameEntry(ulong hash, byte[] utf8)
        {
            Hash = hash;
            Utf8 = utf8;
        }
    }

    private static readonly Lock s_lock = new();
    private static readonly List<ProviderEntry> s_entries = [];
    private static readonly byte[]?[] s_customColorVars = new byte[64][];
    private static Utf8NameEntry[] s_scopeNames = [];
    private static Utf8NameEntry[] s_variantNames = [];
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
    /// Registers a custom <c>@theme</c> color palette slot (<c>&gt;= 24</c>) to its CSS custom property name
    /// (for example <c>"--ravia-custom-brand"</c>) for zero-GC Tier-3 <see cref="ColorToken"/> resolution.
    /// </summary>
    public static void RegisterCustomColorSlot(byte slotIndex, string cssVarName)
    {
        if (slotIndex >= s_customColorVars.Length || string.IsNullOrWhiteSpace(cssVarName))
        {
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(cssVarName.Trim());
        Volatile.Write(ref s_customColorVars[slotIndex], utf8);
    }

    /// <summary>
    /// Resolves a registered custom <c>@theme</c> color slot to its UTF-8 CSS variable name (<c>0 B</c> GC).
    /// </summary>
    public static bool TryGetCustomColorVarUtf8(byte slotIndex, out ReadOnlySpan<byte> cssVarNameUtf8)
    {
        if (slotIndex < s_customColorVars.Length)
        {
            byte[]? entry = Volatile.Read(ref s_customColorVars[slotIndex]);
            if (entry is not null)
            {
                cssVarNameUtf8 = entry;
                return true;
            }
        }

        cssVarNameUtf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }

    /// <summary>
    /// Registers a hashed <see cref="StyleScopeId"/> to its canonical UTF-8 <c>@scope</c> identifier
    /// so <see cref="WebTreeBuilder.PushStyleScope(StyleScopeId)"/> emits <c>data-ravia-s*</c> with <c>0 B</c> GC.
    /// </summary>
    public static void RegisterStyleScopeName(StyleScopeId scopeId, string name)
    {
        if (!scopeId.IsValid || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        RegisterUtf8Name(ref s_scopeNames, scopeId.Value, name.Trim());
    }

    /// <summary>
    /// Looks up the UTF-8 <c>@scope</c> name registered for <paramref name="scopeId"/> (<c>0 B</c> GC).
    /// </summary>
    public static bool TryGetStyleScopeNameUtf8(StyleScopeId scopeId, out ReadOnlySpan<byte> nameUtf8) =>
        TryLookupUtf8Name(Volatile.Read(ref s_scopeNames), scopeId.Value, out nameUtf8);

    /// <summary>
    /// Registers a hashed <see cref="StyleVariantId"/> to its canonical UTF-8 variant identifier
    /// so <see cref="WebTreeBuilder.SetNodeStyleMetadata(int, ReadOnlySpan{byte}, StyleVariantId, bool)"/>
    /// emits <c>data-ravia-variant</c> with <c>0 B</c> GC.
    /// </summary>
    public static void RegisterStyleVariantName(StyleVariantId variantId, string name)
    {
        if (!variantId.IsValid || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        RegisterUtf8Name(ref s_variantNames, variantId.Value, name.Trim());
    }

    /// <summary>
    /// Looks up the UTF-8 variant name registered for <paramref name="variantId"/> (<c>0 B</c> GC).
    /// </summary>
    public static bool TryGetStyleVariantNameUtf8(StyleVariantId variantId, out ReadOnlySpan<byte> nameUtf8) =>
        TryLookupUtf8Name(Volatile.Read(ref s_variantNames), variantId.Value, out nameUtf8);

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
                if (single.Length > 0 &&
                    !single.AsSpan().TrimStart().StartsWith(M16LayerOrderDeclaration.AsSpan(), StringComparison.Ordinal))
                {
                    single = M16LayerOrderDeclaration + "\n" + single;
                }

                s_cachedCombined = single;
                s_cachedRegVersion = regVer;
                s_cachedHotReloadCount = hotReloadCount;
                return single;
            }

            var sb = new StringBuilder(4096);
            sb.AppendLine(M16LayerOrderDeclaration);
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

    /// <summary>Clears all registered stylesheet providers and metadata tables (intended for isolated test harnesses).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static void ResetForTests()
    {
        lock (s_lock)
        {
            s_entries.Clear();
            Array.Clear(s_customColorVars);
            Volatile.Write(ref s_scopeNames, []);
            Volatile.Write(ref s_variantNames, []);
            Volatile.Write(ref s_hasEntries, 0);
            s_cachedRegVersion = -1;
            s_cachedHotReloadCount = -1;
            s_cachedCombined = string.Empty;
            Interlocked.Increment(ref s_registrationVersion);
        }
    }

    private static void RegisterUtf8Name(ref Utf8NameEntry[] table, ulong hash, string name)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        lock (s_lock)
        {
            Utf8NameEntry[] cur = table;
            int lo = 0;
            int hi = cur.Length - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                ulong midHash = cur[mid].Hash;
                if (midHash == hash)
                {
                    if (cur[mid].Utf8.AsSpan().SequenceEqual(utf8))
                    {
                        return;
                    }

                    var replaced = new Utf8NameEntry[cur.Length];
                    Array.Copy(cur, replaced, cur.Length);
                    replaced[mid] = new Utf8NameEntry(hash, utf8);
                    Volatile.Write(ref table, replaced);
                    return;
                }

                if (midHash < hash) lo = mid + 1;
                else hi = mid - 1;
            }

            var next = new Utf8NameEntry[cur.Length + 1];
            if (lo > 0) Array.Copy(cur, 0, next, 0, lo);
            next[lo] = new Utf8NameEntry(hash, utf8);
            if (lo < cur.Length) Array.Copy(cur, lo, next, lo + 1, cur.Length - lo);
            Volatile.Write(ref table, next);
        }
    }

    private static bool TryLookupUtf8Name(Utf8NameEntry[] table, ulong hash, out ReadOnlySpan<byte> nameUtf8)
    {
        int lo = 0;
        int hi = table.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            ulong midHash = table[mid].Hash;
            if (midHash == hash)
            {
                nameUtf8 = table[mid].Utf8;
                return true;
            }

            if (midHash < hash) lo = mid + 1;
            else hi = mid - 1;
        }

        nameUtf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }
}
