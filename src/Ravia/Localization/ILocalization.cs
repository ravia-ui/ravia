using System.Text;

namespace Ravia;

/// <summary>
/// Reactive, <c>InvariantGlobalization</c>-safe runtime localization contract keyed by BCP-47 culture tags
/// (e.g. <c>"en"</c>, <c>"pl-PL"</c>, <c>"de-DE"</c>). Extends <see cref="IRaviaObservable"/> so runtime
/// language switches invalidate observing/reading subtrees in a single demand-driven frame with <c>0 B</c>
/// steady-state GC and <c>0.0%</c> idle CPU.
/// </summary>
public interface ILocalization : IRaviaObservable
{
    /// <summary>Active normalized BCP-47 culture tag (e.g. <c>"en"</c> or <c>"pl-PL"</c>).</summary>
    string CurrentCulture { get; }

    /// <summary>Monotonic counter incremented on every successful <see cref="SetCulture"/> transition.</summary>
    uint CultureEpoch { get; }

    /// <summary>True when <see cref="CurrentCulture"/> uses a Right-to-Left (RTL) writing system (0 B GC).</summary>
    bool IsRtl => LocalizationCultureHelper.IsRtlCulture(CurrentCulture);

    /// <summary>
    /// Switches the active culture to <paramref name="cultureTag"/>. Returns <c>true</c> if the active
    /// culture changed (incrementing <see cref="CultureEpoch"/> and notifying observers); <c>false</c>
    /// if unchanged.
    /// </summary>
    bool SetCulture(string cultureTag);

    /// <summary>
    /// Returns the localized string for <paramref name="key"/> in <see cref="CurrentCulture"/>
    /// (falling back to parent language tag, default culture, and finally <paramref name="key"/> itself).
    /// </summary>
    string this[string key] { get; }

    /// <summary>Attempts to resolve a localized managed <see cref="string"/> for <paramref name="key"/> with 0 B GC.</summary>
    bool TryGetString(string key, out string value);

    /// <summary>
    /// Attempts to resolve pre-encoded UTF-8 bytes for <paramref name="key"/> directly for
    /// <see cref="FrameArena"/> text emission with <c>0 B</c> GC.
    /// </summary>
    bool TryGetUtf8(string key, out ReadOnlySpan<byte> utf8);
}

/// <summary>
/// Built-in, reflection-free, NativeAOT-compatible <see cref="ILocalization"/> implementation backed by
/// pre-encoded string and UTF-8 byte tables with BCP-47 parent-tag fallback (<c>"pl-PL"</c> -&gt; <c>"pl"</c>
/// -&gt; <see cref="DefaultCulture"/> -&gt; key) and <c>0 B</c> steady-state lookup allocations.
/// </summary>
public sealed class RaviaLocalization : RaviaObservable, ILocalization
{
    private readonly struct LocalizedEntry
    {
        public readonly string Text;
        public readonly byte[] Utf8;

        public LocalizedEntry(string text)
        {
            Text = text;
            Utf8 = Encoding.UTF8.GetBytes(text);
        }
    }

    private readonly Lock _dataLock = new();
    private readonly Dictionary<string, Dictionary<string, LocalizedEntry>> _tables = new(StringComparer.OrdinalIgnoreCase);

    private string _defaultCulture;
    private string _currentCulture;
    private uint _cultureEpoch = 1u;
    private bool _isRtl;

    // Pre-resolved immutable lookup chain for lock-free 0 B GC reads on steady-state frames.
    private volatile Dictionary<string, LocalizedEntry>[] _activeFallbackChain = Array.Empty<Dictionary<string, LocalizedEntry>>();

    /// <summary>Creates a new <see cref="RaviaLocalization"/> with <paramref name="defaultCulture"/> as initial active and fallback culture.</summary>
    public RaviaLocalization(string defaultCulture = "en")
    {
        string normalized = NormalizeCultureTag(defaultCulture);
        _defaultCulture = normalized;
        _currentCulture = normalized;
        _isRtl = LocalizationCultureHelper.IsRtlCulture(normalized);
    }

    /// <summary>Fallback culture tag used when neither the active culture nor its parent language defines a key.</summary>
    public string DefaultCulture => Volatile.Read(ref _defaultCulture);

    /// <inheritdoc />
    public string CurrentCulture => Volatile.Read(ref _currentCulture);

    /// <inheritdoc />
    public uint CultureEpoch => Volatile.Read(ref _cultureEpoch);

    /// <inheritdoc />
    public bool IsRtl => Volatile.Read(ref _isRtl);

    /// <summary>Registers or replaces a batch of key/value entries for <paramref name="cultureTag"/> (fluent).</summary>
    public RaviaLocalization AddCulture(string cultureTag, Dictionary<string, string> entries) =>
        AddCulture(cultureTag, (IReadOnlyDictionary<string, string>)entries);

    /// <summary>Registers or replaces a batch of key/value entries for <paramref name="cultureTag"/> (fluent).</summary>
    public RaviaLocalization AddCulture(string cultureTag, IReadOnlyDictionary<string, string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        string normalized = NormalizeCultureTag(cultureTag);
        bool affectsActive;

        lock (_dataLock)
        {
            // Copy-on-write clone so lock-free readers iterating _activeFallbackChain never observe in-place mutation.
            Dictionary<string, LocalizedEntry> updated =
                _tables.TryGetValue(normalized, out Dictionary<string, LocalizedEntry>? existing) && existing is not null
                    ? new Dictionary<string, LocalizedEntry>(existing, StringComparer.Ordinal)
                    : new Dictionary<string, LocalizedEntry>(entries.Count, StringComparer.Ordinal);

            foreach (KeyValuePair<string, string> kv in entries)
            {
                if (!string.IsNullOrEmpty(kv.Key))
                {
                    updated[kv.Key] = new LocalizedEntry(kv.Value ?? string.Empty);
                }
            }

            _tables[normalized] = updated;
            RebuildActiveChainLocked();
            affectsActive = IsInActiveFallbackChainLocked(normalized);
            if (affectsActive)
            {
                BumpEpochLocked();
            }
        }

        if (affectsActive)
        {
            NotifyChanged();
        }

        return this;
    }

    /// <summary>Registers or updates a single localized <paramref name="key"/>/<paramref name="value"/> entry for <paramref name="cultureTag"/> (fluent).</summary>
    public RaviaLocalization Register(string cultureTag, string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        string normalized = NormalizeCultureTag(cultureTag);
        bool affectsActive;

        lock (_dataLock)
        {
            // Copy-on-write clone so lock-free readers iterating _activeFallbackChain never observe in-place mutation.
            Dictionary<string, LocalizedEntry> updated =
                _tables.TryGetValue(normalized, out Dictionary<string, LocalizedEntry>? existing) && existing is not null
                    ? new Dictionary<string, LocalizedEntry>(existing, StringComparer.Ordinal)
                    : new Dictionary<string, LocalizedEntry>(8, StringComparer.Ordinal);

            updated[key] = new LocalizedEntry(value ?? string.Empty);
            _tables[normalized] = updated;
            RebuildActiveChainLocked();
            affectsActive = IsInActiveFallbackChainLocked(normalized);
            if (affectsActive)
            {
                BumpEpochLocked();
            }
        }

        if (affectsActive)
        {
            NotifyChanged();
        }

        return this;
    }

    /// <inheritdoc />
    public bool SetCulture(string cultureTag)
    {
        string normalized = NormalizeCultureTag(cultureTag);
        lock (_dataLock)
        {
            if (string.Equals(_currentCulture, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Volatile.Write(ref _currentCulture, normalized);
            Volatile.Write(ref _isRtl, LocalizationCultureHelper.IsRtlCulture(normalized));
            RebuildActiveChainLocked();
            BumpEpochLocked();
        }

        NotifyChanged();
        return true;
    }

    /// <inheritdoc />
    public string this[string key] =>
        TryGetString(key, out string value) ? value : (key ?? string.Empty);

    /// <inheritdoc />
    public bool TryGetString(string key, out string value)
    {
        if (!string.IsNullOrEmpty(key))
        {
            Dictionary<string, LocalizedEntry>[] chain = _activeFallbackChain;
            for (int i = 0; i < chain.Length; i++)
            {
                if (chain[i].TryGetValue(key, out LocalizedEntry entry))
                {
                    value = entry.Text;
                    return true;
                }
            }
        }

        value = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetUtf8(string key, out ReadOnlySpan<byte> utf8)
    {
        if (!string.IsNullOrEmpty(key))
        {
            Dictionary<string, LocalizedEntry>[] chain = _activeFallbackChain;
            for (int i = 0; i < chain.Length; i++)
            {
                if (chain[i].TryGetValue(key, out LocalizedEntry entry))
                {
                    utf8 = entry.Utf8;
                    return true;
                }
            }
        }

        utf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }

    internal static string NormalizeCultureTag(string cultureTag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cultureTag);
        return cultureTag.Trim().Replace('_', '-');
    }

    internal static string? GetParentCultureTag(string cultureTag)
    {
        int dash = cultureTag.LastIndexOf('-');
        return dash > 0 ? cultureTag[..dash] : null;
    }

    private void BumpEpochLocked()
    {
        unchecked
        {
            uint next = _cultureEpoch + 1u;
            if (next == 0u)
            {
                next = 1u;
            }

            Volatile.Write(ref _cultureEpoch, next);
        }
    }

    private void RebuildActiveChainLocked()
    {
        var chain = new List<Dictionary<string, LocalizedEntry>>(3);
        string? cursor = _currentCulture;
        while (!string.IsNullOrEmpty(cursor))
        {
            if (_tables.TryGetValue(cursor!, out Dictionary<string, LocalizedEntry>? t) &&
                t is not null &&
                !chain.Contains(t))
            {
                chain.Add(t);
            }

            cursor = GetParentCultureTag(cursor!);
        }

        if (_tables.TryGetValue(_defaultCulture, out Dictionary<string, LocalizedEntry>? defTable) &&
            defTable is not null &&
            !chain.Contains(defTable))
        {
            chain.Add(defTable);
        }

        _activeFallbackChain = chain.Count == 0 ? Array.Empty<Dictionary<string, LocalizedEntry>>() : chain.ToArray();
    }

    private bool IsInActiveFallbackChainLocked(string cultureTag)
    {
        if (string.Equals(cultureTag, _defaultCulture, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string? cursor = _currentCulture;
        while (!string.IsNullOrEmpty(cursor))
        {
            if (string.Equals(cursor, cultureTag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            cursor = GetParentCultureTag(cursor!);
        }

        return false;
    }
}
