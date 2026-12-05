using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Ravia;

/// <summary>
/// Thread-safe, zero-reflection, collectible-<see cref="AssemblyLoadContext"/>-safe custom font
/// registry shared across all <c>Ravia.Gpu</c> contexts.
/// </summary>
/// <remarks>
/// <para>
/// Fonts registered via <c>&lt;RaviaFont&gt;</c> MSBuild items (including transitive font-only NuGet
/// libraries) are automatically bootstrapped by consumer-emitted <c>RaviaFontBootstrap.g.cs</c>
/// initializers at startup, and lazily synchronized into each <c>RaviaGpuContext</c> via an
/// <c>O(1)</c> <c>Volatile.Read</c> epoch check (<c>0 B</c> steady-state GC).
/// </para>
/// <para>
/// Never retains strong references to caller <see cref="Assembly"/> or collectible
/// <see cref="AssemblyLoadContext"/> instances; embedded bytes are copied once on registration and
/// pruned automatically when a collectible load context unloads.
/// </para>
/// </remarks>
public static class RaviaFontRegistry
{
    /// <summary>Reserved family ID (<c>0</c>) meaning inherit parent/default sans-serif font.</summary>
    public const ushort InheritFamilyId = 0;

    /// <summary>Reserved family ID (<c>0xFFFF</c>) forcing default system sans-serif.</summary>
    public const ushort DefaultSansFamilyId = ushort.MaxValue;

    /// <summary>Maximum assignable custom family ID (<c>65534</c>).</summary>
    public const ushort MaxCustomFamilyId = ushort.MaxValue - 1;

    private const int MaxEmbeddedFontBytes = 64 * 1024 * 1024;

    private static readonly Lock s_lock = new();
    private static readonly Dictionary<string, ushort> s_familyNameToId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<FontEntry> s_entries = [];
    private static readonly ConditionalWeakTable<AssemblyLoadContext, AlcTokenBox> s_alcTokens = new();

    private static ushort s_nextFamilyId = 1;
    private static long s_nextSequence;
    private static long s_nextAlcToken;
    private static long s_fontEpoch;
    private static long s_removalEpoch;

    /// <summary>
    /// Snapshot record consumed by <c>Ravia.Gpu.RaviaGpuContext</c> to upload newly registered fonts
    /// into native <c>ravia_native</c> contexts.
    /// </summary>
    public readonly struct RegisteredFontRecord
    {
        internal RegisteredFontRecord(long sequence, ushort familyId, byte[]? bytes, string? filePath)
        {
            Sequence = sequence;
            FamilyId = familyId;
            Bytes = bytes;
            FilePath = filePath;
        }

        /// <summary>Monotonic registration sequence number.</summary>
        public long Sequence { get; }

        /// <summary>Assigned custom font family identifier (<c>1..=65534</c>).</summary>
        public ushort FamilyId { get; }

        /// <summary>Immutable font bytes when registered from memory or an embedded resource, else <c>null</c>.</summary>
        public byte[]? Bytes { get; }

        /// <summary>On-disk file path when registered via <see cref="RegisterFile"/>, else <c>null</c>.</summary>
        public string? FilePath { get; }
    }

    /// <summary>
    /// Monotonic epoch incremented whenever font registrations change. Checked via a single
    /// <c>Volatile.Read</c> before native layout/render calls (<c>0 B</c> GC).
    /// </summary>
    public static long FontEpoch => Volatile.Read(ref s_fontEpoch);

    /// <summary>
    /// Monotonic epoch incremented whenever font entries are removed (for example, when a collectible
    /// <see cref="AssemblyLoadContext"/> unloads), signaling native contexts to purge and resynchronize.
    /// </summary>
    public static long RemovalEpoch => Volatile.Read(ref s_removalEpoch);

    /// <summary>
    /// Resolves or deterministically assigns a custom <c>ushort</c> family ID (<c>1..=65534</c>) for
    /// <paramref name="familyName"/>. Returns <see cref="InheritFamilyId"/> for null/blank names and
    /// <see cref="DefaultSansFamilyId"/> for <c>sans</c>/<c>sans-serif</c>/<c>system</c>.
    /// </summary>
    public static ushort GetOrRegisterId(string? familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return InheritFamilyId;
        }

        if (familyName.Equals("sans", StringComparison.OrdinalIgnoreCase) ||
            familyName.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
            familyName.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultSansFamilyId;
        }

        lock (s_lock)
        {
            if (s_familyNameToId.TryGetValue(familyName, out ushort fastExisting))
            {
                return fastExisting;
            }
        }

        string normalized = NormalizeFamilyName(familyName);
        if (normalized.Length == 0)
        {
            return InheritFamilyId;
        }

        if (normalized.Equals("sans", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultSansFamilyId;
        }

        lock (s_lock)
        {
            if (s_familyNameToId.TryGetValue(normalized, out ushort existing))
            {
                if (familyName.Length <= 128 && !s_familyNameToId.ContainsKey(familyName))
                {
                    s_familyNameToId[familyName] = existing;
                }

                return existing;
            }

            if (s_nextFamilyId > MaxCustomFamilyId)
            {
                return InheritFamilyId;
            }

            ushort assigned = s_nextFamilyId++;
            s_familyNameToId.Add(normalized, assigned);
            if (familyName.Length <= 128 && !s_familyNameToId.ContainsKey(familyName))
            {
                s_familyNameToId[familyName] = assigned;
            }

            return assigned;
        }
    }

    /// <summary>
    /// Returns the registered family ID for <paramref name="familyName"/> if known, or <c>0</c>.
    /// </summary>
    public static ushort TryGetId(string? familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return InheritFamilyId;
        }

        if (familyName.Equals("sans", StringComparison.OrdinalIgnoreCase) ||
            familyName.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
            familyName.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultSansFamilyId;
        }

        lock (s_lock)
        {
            if (s_familyNameToId.TryGetValue(familyName, out ushort fastExisting))
            {
                return fastExisting;
            }
        }

        string normalized = NormalizeFamilyName(familyName);
        if (normalized.Equals("sans", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultSansFamilyId;
        }

        lock (s_lock)
        {
            if (s_familyNameToId.TryGetValue(normalized, out ushort existing))
            {
                if (familyName.Length <= 128 && !s_familyNameToId.ContainsKey(familyName))
                {
                    s_familyNameToId[familyName] = existing;
                }

                return existing;
            }

            return InheritFamilyId;
        }
    }

    /// <summary>
    /// Registers an in-memory TTF/OTF/TTC font buffer under <paramref name="familyName"/>.
    /// Copies <paramref name="fontBytes"/> so no caller memory or assembly reference is pinned.
    /// </summary>
    public static bool RegisterBytes(
        string familyName,
        ReadOnlySpan<byte> fontBytes,
        AssemblyLoadContext? ownerAlc = null)
    {
        if (string.IsNullOrWhiteSpace(familyName) || fontBytes.IsEmpty || fontBytes.Length > MaxEmbeddedFontBytes)
        {
            return false;
        }

        ushort familyId = GetOrRegisterId(familyName);
        if (familyId == InheritFamilyId || familyId == DefaultSansFamilyId)
        {
            return false;
        }

        ulong contentHash = ComputeFnv1a64(fontBytes);
        byte[] copy = fontBytes.ToArray();
        long alcToken = AttachCollectibleAlcTokenIfNeeded(ownerAlc);

        lock (s_lock)
        {
            for (int i = 0; i < s_entries.Count; i++)
            {
                FontEntry existing = s_entries[i];
                if (existing.FamilyId == familyId &&
                    existing.Bytes is not null &&
                    existing.Bytes.Length == copy.Length &&
                    existing.ContentHash == contentHash &&
                    existing.AlcToken == alcToken)
                {
                    return true;
                }
            }

            long seq = ++s_nextSequence;
            s_entries.Add(new FontEntry(seq, familyId, copy, filePath: null, contentHash, alcToken));
            Volatile.Write(ref s_fontEpoch, s_fontEpoch + 1);
            return true;
        }
    }

    /// <summary>
    /// Registers a font embedded inside <paramref name="assembly"/> at <paramref name="logicalName"/>
    /// under <paramref name="familyName"/>. Never retains a strong reference to <paramref name="assembly"/>.
    /// </summary>
    public static bool RegisterEmbedded(string familyName, Assembly assembly, string logicalName)
    {
        if (string.IsNullOrWhiteSpace(familyName) || assembly is null || string.IsNullOrWhiteSpace(logicalName))
        {
            return false;
        }

        string normalized = ImageSource.NormalizeAssetLogicalName(logicalName);
        using Stream? stream = assembly.GetManifestResourceStream(normalized)
            ?? assembly.GetManifestResourceStream(logicalName);
        if (stream is null)
        {
            return false;
        }

        if (stream.CanSeek && stream.Length > MaxEmbeddedFontBytes)
        {
            return false;
        }

        using var ms = new MemoryStream(stream.CanSeek && stream.Length > 0 ? (int)stream.Length : 4096);
        stream.CopyTo(ms);
        if (ms.Length == 0 || ms.Length > MaxEmbeddedFontBytes)
        {
            return false;
        }

        AssemblyLoadContext? alc = AssemblyLoadContext.GetLoadContext(assembly);
        AssemblyLoadContext? collectibleAlc = alc is { IsCollectible: true } ? alc : null;
        return RegisterBytes(familyName, ms.GetBuffer().AsSpan(0, (int)ms.Length), collectibleAlc);
    }

    /// <summary>
    /// Alias of <see cref="RegisterEmbedded"/> for registering a font from an assembly asset resource.
    /// </summary>
    public static bool RegisterFromAsset(string familyName, Assembly anchorAssembly, string assetLogicalName) =>
        RegisterEmbedded(familyName, anchorAssembly, assetLogicalName);

    /// <summary>
    /// Registers an on-disk TTF/OTF/TTC font file under <paramref name="familyName"/> for read-only
    /// native <c>mmap</c> loading (<c>0 B</c> dirty RAM).
    /// </summary>
    public static bool RegisterFile(string familyName, string filePath)
    {
        if (string.IsNullOrWhiteSpace(familyName) || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        ushort familyId = GetOrRegisterId(familyName);
        if (familyId == InheritFamilyId || familyId == DefaultSansFamilyId)
        {
            return false;
        }

        string fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            return false;
        }

        lock (s_lock)
        {
            for (int i = 0; i < s_entries.Count; i++)
            {
                FontEntry existing = s_entries[i];
                if (existing.FamilyId == familyId &&
                    existing.FilePath is not null &&
                    existing.FilePath.Equals(fullPath, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            long seq = ++s_nextSequence;
            s_entries.Add(new FontEntry(seq, familyId, bytes: null, fullPath, contentHash: 0, alcToken: 0));
            Volatile.Write(ref s_fontEpoch, s_fontEpoch + 1);
            return true;
        }
    }

    /// <summary>
    /// Registers every <c>FamilyName|LogicalResourceName</c> entry emitted by <see cref="RaviaFontPackageAttribute"/>
    /// for <paramref name="assembly"/>.
    /// </summary>
    public static int RegisterPackage(Assembly assembly, ReadOnlySpan<string> entries)
    {
        if (assembly is null || entries.IsEmpty)
        {
            return 0;
        }

        int registered = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            string entry = entries[i];
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            int sep = entry.IndexOf('|');
            if (sep <= 0 || sep >= entry.Length - 1)
            {
                continue;
            }

            string family = entry[..sep].Trim();
            string logicalName = entry[(sep + 1)..].Trim();
            if (RegisterEmbedded(family, assembly, logicalName))
            {
                registered++;
            }
        }

        return registered;
    }

    /// <summary>
    /// Copies all font entries registered with <c>Sequence &gt; lastSyncedSequence</c> into
    /// <paramref name="destination"/> and returns the current <see cref="FontEpoch"/>.
    /// </summary>
    public static long CopyEntriesAfter(long lastSyncedSequence, List<RegisteredFontRecord> destination) =>
        CopyEntriesAfter(lastSyncedSequence, destination, out _);

    /// <summary>
    /// Atomically snapshots all font entries with <c>Sequence &gt; lastSyncedSequence</c> into
    /// <paramref name="destination"/>, outputting the current <see cref="RemovalEpoch"/> and returning
    /// the current <see cref="FontEpoch"/>.
    /// </summary>
    public static long CopyEntriesAfter(
        long lastSyncedSequence,
        List<RegisteredFontRecord> destination,
        out long removalEpoch)
    {
        ArgumentNullException.ThrowIfNull(destination);
        destination.Clear();
        lock (s_lock)
        {
            for (int i = 0; i < s_entries.Count; i++)
            {
                FontEntry e = s_entries[i];
                if (e.Sequence > lastSyncedSequence)
                {
                    destination.Add(new RegisteredFontRecord(e.Sequence, e.FamilyId, e.Bytes, e.FilePath));
                }
            }

            removalEpoch = Volatile.Read(ref s_removalEpoch);
            return Volatile.Read(ref s_fontEpoch);
        }
    }

    /// <summary>
    /// Returns the number of currently active registered font entries (diagnostic/testing helper).
    /// </summary>
    public static int ActiveEntryCount
    {
        get
        {
            lock (s_lock)
            {
                return s_entries.Count;
            }
        }
    }

    private static string NormalizeFamilyName(string familyName) =>
        familyName.Trim().Replace('_', ' ');

    private static long AttachCollectibleAlcTokenIfNeeded(AssemblyLoadContext? ownerAlc)
    {
        if (ownerAlc is null || !ownerAlc.IsCollectible)
        {
            return 0;
        }

        AlcTokenBox box = s_alcTokens.GetValue(ownerAlc, static alc =>
        {
            long token = Interlocked.Increment(ref s_nextAlcToken);
            var created = new AlcTokenBox(token);
            // Capture only the integer token (never the ALC itself) so the delegate cannot root the ALC.
            alc.Unloading += _ => RemoveEntriesForAlcToken(token);
            return created;
        });
        return box.Token;
    }

    private static void RemoveEntriesForAlcToken(long alcToken)
    {
        if (alcToken == 0)
        {
            return;
        }

        lock (s_lock)
        {
            bool removed = false;
            for (int i = s_entries.Count - 1; i >= 0; i--)
            {
                if (s_entries[i].AlcToken == alcToken)
                {
                    s_entries.RemoveAt(i);
                    removed = true;
                }
            }

            if (removed)
            {
                Volatile.Write(ref s_removalEpoch, s_removalEpoch + 1);
                Volatile.Write(ref s_fontEpoch, s_fontEpoch + 1);
            }
        }
    }

    private static ulong ComputeFnv1a64(ReadOnlySpan<byte> data)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offsetBasis;
        for (int i = 0; i < data.Length; i++)
        {
            hash ^= data[i];
            hash *= prime;
        }

        return hash;
    }

    private sealed class AlcTokenBox(long token)
    {
        public long Token { get; } = token;
    }

    private readonly struct FontEntry(
        long sequence,
        ushort familyId,
        byte[]? bytes,
        string? filePath,
        ulong contentHash,
        long alcToken)
    {
        public long Sequence { get; } = sequence;
        public ushort FamilyId { get; } = familyId;
        public byte[]? Bytes { get; } = bytes;
        public string? FilePath { get; } = filePath;
        public ulong ContentHash { get; } = contentHash;
        public long AlcToken { get; } = alcToken;
    }
}
