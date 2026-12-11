using System.Globalization;
using System.Runtime.CompilerServices;

namespace Ravia.Localization;

/// <summary>
/// Base class for compile-time generated Ravia localization catalogs. Implements <see cref="ILocalization"/>
/// directly (without inheriting non-virtual <see cref="RaviaObservable"/>) so both standalone catalogs and
/// linked adapters (<c>new AppStrings(existingLocalization)</c>) deliver zero-GC lookups, atomic epoch caching,
/// lazy per-locale ICU warmup, and leak-free observer passthrough.
/// </summary>
public abstract class RaviaCompiledLocalizationBase : ILocalization
{
    private sealed class OwnedObservable : RaviaObservable
    {
        public void RaiseChanged() => NotifyChanged();
    }

    private static readonly Lock s_cultureWarmLock = new();

    private readonly string[] _supportedLocales;
    private readonly CultureInfo?[] _cultureCache;
    private readonly ILocalization? _shared;
    private readonly OwnedObservable? _owned;
    private readonly Lock? _stateLock;

    private readonly string _defaultCulture;
    private string _currentCulture;
    private uint _cultureEpoch;
    private bool _isRtl;
    private int _activeLocaleIndex;
    private ulong _linkedLocaleCache;

    /// <summary>Initializes a standalone compiled localization catalog starting at <paramref name="defaultCulture"/>.</summary>
    /// <param name="defaultCulture">Initial BCP-47 culture tag.</param>
    /// <param name="supportedLocales">Static table of compiled BCP-47 locale tags (index 0 is the template locale).</param>
    /// <param name="cultureCache">Per-catalog static <see cref="CultureInfo"/> cache shared with <c>For(ILocalization?)</c> views.</param>
    protected RaviaCompiledLocalizationBase(
        string defaultCulture,
        string[] supportedLocales,
        CultureInfo?[] cultureCache)
    {
        ArgumentNullException.ThrowIfNull(supportedLocales);
        ArgumentNullException.ThrowIfNull(cultureCache);
        if (supportedLocales.Length == 0)
        {
            throw new ArgumentException("At least one compiled locale is required.", nameof(supportedLocales));
        }

        if (cultureCache.Length < supportedLocales.Length)
        {
            throw new ArgumentException("Culture cache length must match supportedLocales length.", nameof(cultureCache));
        }

        string normalized = NormalizeCultureTagFast(defaultCulture);
        _supportedLocales = supportedLocales;
        _cultureCache = cultureCache;
        _owned = new OwnedObservable();
        _stateLock = new Lock();
        _defaultCulture = normalized;
        _currentCulture = normalized;
        _cultureEpoch = 1u;
        _isRtl = LocalizationCultureHelper.IsRtlCulture(normalized);
        int initialIndex = MatchLocaleIndex(normalized.AsSpan(), supportedLocales);
        _activeLocaleIndex = initialIndex;
        _ = GetOrWarmCulture(cultureCache, supportedLocales, initialIndex);
    }

    /// <summary>
    /// Initializes a linked compiled localization catalog delegating <see cref="CurrentCulture"/>,
    /// <see cref="CultureEpoch"/>, <see cref="SetCulture"/>, and observer subscriptions directly to
    /// <paramref name="shared"/> with zero self-subscription and zero memory leaks.
    /// </summary>
    /// <param name="shared">Shared <see cref="ILocalization"/> instance owned by the host.</param>
    /// <param name="supportedLocales">Static table of compiled BCP-47 locale tags (index 0 is the template locale).</param>
    /// <param name="cultureCache">Per-catalog static <see cref="CultureInfo"/> cache shared with <c>For(ILocalization?)</c> views.</param>
    protected RaviaCompiledLocalizationBase(
        ILocalization shared,
        string[] supportedLocales,
        CultureInfo?[] cultureCache)
    {
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(supportedLocales);
        ArgumentNullException.ThrowIfNull(cultureCache);
        if (supportedLocales.Length == 0)
        {
            throw new ArgumentException("At least one compiled locale is required.", nameof(supportedLocales));
        }

        if (cultureCache.Length < supportedLocales.Length)
        {
            throw new ArgumentException("Culture cache length must match supportedLocales length.", nameof(cultureCache));
        }

        _supportedLocales = supportedLocales;
        _cultureCache = cultureCache;
        _shared = shared;
        _defaultCulture = supportedLocales[0];
        _currentCulture = _defaultCulture;
        uint epoch = shared.CultureEpoch;
        int idx = MatchLocaleIndex(shared.CurrentCulture.AsSpan(), supportedLocales);
        _ = GetOrWarmCulture(cultureCache, supportedLocales, idx);
        Volatile.Write(ref _linkedLocaleCache, PackEpochAndIndex(epoch, idx));
    }

    /// <summary>Default/template BCP-47 culture tag for this catalog.</summary>
    public string DefaultCulture => _defaultCulture;

    /// <inheritdoc />
    public string CurrentCulture =>
        _shared is not null ? _shared.CurrentCulture : Volatile.Read(ref _currentCulture);

    /// <inheritdoc />
    public uint CultureEpoch =>
        _shared is not null ? _shared.CultureEpoch : Volatile.Read(ref _cultureEpoch);

    /// <inheritdoc />
    public bool IsRtl =>
        _shared is not null ? _shared.IsRtl : Volatile.Read(ref _isRtl);

    /// <summary>Number of currently subscribed live observers (standalone mode, or forwarded when backed by <see cref="RaviaObservable"/>).</summary>
    public int ObserverCount =>
        _owned is not null
            ? _owned.ObserverCount
            : (_shared is RaviaObservable ro
                ? ro.ObserverCount
                : (_shared is RaviaCompiledLocalizationBase cb ? cb.ObserverCount : 0));

    /// <inheritdoc />
    public void Subscribe(IRaviaObserver observer)
    {
        if (_shared is not null)
        {
            _shared.Subscribe(observer);
        }
        else
        {
            _owned!.Subscribe(observer);
        }
    }

    /// <inheritdoc />
    public void Unsubscribe(IRaviaObserver observer)
    {
        if (_shared is not null)
        {
            _shared.Unsubscribe(observer);
        }
        else
        {
            _owned!.Unsubscribe(observer);
        }
    }

    /// <inheritdoc />
    public bool SetCulture(string cultureTag)
    {
        if (_shared is not null)
        {
            bool changed = _shared.SetCulture(cultureTag);
            if (changed)
            {
                _ = ResolveActiveLocaleIndex();
            }

            return changed;
        }

        string normalized = NormalizeCultureTagFast(cultureTag);
        lock (_stateLock!)
        {
            if (string.Equals(_currentCulture, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            int nextIndex = MatchLocaleIndex(normalized.AsSpan(), _supportedLocales);
            _ = GetOrWarmCulture(_cultureCache, _supportedLocales, nextIndex);
            Volatile.Write(ref _currentCulture, normalized);
            Volatile.Write(ref _isRtl, LocalizationCultureHelper.IsRtlCulture(normalized));
            Volatile.Write(ref _activeLocaleIndex, nextIndex);
            unchecked
            {
                uint nextEpoch = _cultureEpoch + 1u;
                if (nextEpoch == 0u)
                {
                    nextEpoch = 1u;
                }

                Volatile.Write(ref _cultureEpoch, nextEpoch);
            }
        }

        _owned!.RaiseChanged();
        return true;
    }

    /// <summary>
    /// Pre-warms <see cref="CultureInfo"/> UTF-8 formatting tables for every compiled locale in this catalog
    /// so subsequent locale switches and frames allocate <c>0 B</c> GC.
    /// </summary>
    public void WarmAllCultures() => WarmAllCultures(_cultureCache, _supportedLocales);

    /// <summary>Pre-warms <see cref="CultureInfo"/> caches for all <paramref name="tags"/> into <paramref name="cache"/>.</summary>
    public static void WarmAllCultures(CultureInfo?[] cache, string[] tags)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(tags);
        for (int i = 0; i < tags.Length; i++)
        {
            _ = GetOrWarmCulture(cache, tags, i);
        }
    }

    /// <inheritdoc />
    public string this[string key] =>
        TryGetString(key, out string value) ? value : (key ?? string.Empty);

    /// <inheritdoc />
    public bool TryGetString(string key, out string value)
    {
        if (!string.IsNullOrEmpty(key))
        {
            int idx = ResolveActiveLocaleIndex();
            if (TryGetStaticString(idx, key, out value))
            {
                return true;
            }

            if (_shared is not null)
            {
                return _shared.TryGetString(key, out value);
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
            int idx = ResolveActiveLocaleIndex();
            if (TryGetStaticUtf8(idx, key, out utf8))
            {
                return true;
            }

            if (_shared is not null)
            {
                return _shared.TryGetUtf8(key, out utf8);
            }
        }

        utf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }

    /// <summary>Resolves the active compiled locale index with <c>0 B</c> GC and atomic epoch caching.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected int ResolveActiveLocaleIndex()
    {
        if (_shared is null)
        {
            return Volatile.Read(ref _activeLocaleIndex);
        }

        uint epoch = _shared.CultureEpoch;
        ulong packed = Volatile.Read(ref _linkedLocaleCache);
        if ((uint)(packed >> 32) == epoch)
        {
            return (int)(uint)packed;
        }

        return RefreshLinkedLocaleIndex(epoch);
    }

    /// <summary>Returns the pre-warmed read-only <see cref="CultureInfo"/> for <paramref name="localeIndex"/> (0 B GC after warmup).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected CultureInfo GetCulture(int localeIndex) =>
        GetOrWarmCulture(_cultureCache, _supportedLocales, localeIndex);

    /// <summary>Resolves a 0-argument static UTF-8 entry by raw catalog key (returns <c>false</c> for parameterized or unknown keys).</summary>
    protected abstract bool TryGetStaticUtf8(int localeIndex, string key, out ReadOnlySpan<byte> utf8);

    /// <summary>Resolves a 0-argument static string entry by raw catalog key (returns <c>false</c> for parameterized or unknown keys).</summary>
    protected abstract bool TryGetStaticString(int localeIndex, string key, out string value);

    /// <summary>
    /// Resolves the best matching locale index in <paramref name="supportedLocales"/> for BCP-47 <paramref name="tag"/>
    /// using progressive parent-subtag fallback strictly over <see cref="ReadOnlySpan{T}"/> (<c>0 B</c> GC).
    /// Falls back to index <c>0</c> (template locale) when no tag matches.
    /// </summary>
    public static int MatchLocaleIndex(ReadOnlySpan<char> tag, ReadOnlySpan<string> supportedLocales)
    {
        if (supportedLocales.IsEmpty)
        {
            return 0;
        }

        ReadOnlySpan<char> cursor = tag.Trim();
        while (!cursor.IsEmpty)
        {
            for (int i = 0; i < supportedLocales.Length; i++)
            {
                if (EqualsNormalizedBcp47(cursor, supportedLocales[i].AsSpan()))
                {
                    return i;
                }
            }

            int lastSep = cursor.LastIndexOfAny('-', '_');
            if (lastSep <= 0)
            {
                break;
            }

            cursor = cursor[..lastSep];
        }

        return 0;
    }

    /// <summary>
    /// Returns the lazily initialized, pre-warmed read-only <see cref="CultureInfo"/> for <paramref name="localeIndex"/>
    /// from a per-catalog static <paramref name="cache"/> (<c>0 B</c> GC on steady-state reads; safe under <c>InvariantGlobalization=true</c>).
    /// </summary>
    public static CultureInfo GetOrWarmCulture(CultureInfo?[] cache, string[] tags, int localeIndex)
    {
        if ((uint)localeIndex >= (uint)cache.Length || (uint)localeIndex >= (uint)tags.Length)
        {
            return CultureInfo.InvariantCulture;
        }

        CultureInfo? existing = Volatile.Read(ref cache[localeIndex]);
        if (existing is not null)
        {
            return existing;
        }

        lock (s_cultureWarmLock)
        {
            existing = Volatile.Read(ref cache[localeIndex]);
            if (existing is not null)
            {
                return existing;
            }

            CultureInfo warmed = CreateAndWarmCultureSafe(tags[localeIndex]);
            Volatile.Write(ref cache[localeIndex], warmed);
            return warmed;
        }
    }

    private int RefreshLinkedLocaleIndex(uint epoch)
    {
        int resolved = MatchLocaleIndex(_shared!.CurrentCulture.AsSpan(), _supportedLocales);
        _ = GetOrWarmCulture(_cultureCache, _supportedLocales, resolved);
        Volatile.Write(ref _linkedLocaleCache, PackEpochAndIndex(epoch, resolved));
        return resolved;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong PackEpochAndIndex(uint epoch, int localeIndex) =>
        ((ulong)epoch << 32) | (uint)localeIndex;

    private static string NormalizeCultureTagFast(string cultureTag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cultureTag);
        ReadOnlySpan<char> span = cultureTag.AsSpan();
        bool needsTrim = char.IsWhiteSpace(span[0]) || char.IsWhiteSpace(span[^1]);
        bool hasUnderscore = span.IndexOf('_') >= 0;
        if (!needsTrim && !hasUnderscore)
        {
            return cultureTag;
        }

        ReadOnlySpan<char> trimmed = span.Trim();
        return string.Create(trimmed.Length, trimmed, static (dest, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                dest[i] = c == '_' ? '-' : c;
            }
        });
    }

    private static bool EqualsNormalizedBcp47(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            char ca = a[i] == '_' ? '-' : a[i];
            char cb = b[i] == '_' ? '-' : b[i];
            if (ca == cb)
            {
                continue;
            }

            if (char.ToLowerInvariant(ca) != char.ToLowerInvariant(cb))
            {
                return false;
            }
        }

        return true;
    }

    private static CultureInfo CreateAndWarmCultureSafe(string bcp47Tag)
    {
        if (AppContext.TryGetSwitch("System.Globalization.Invariant", out bool invariant) && invariant)
        {
            return CultureInfo.InvariantCulture;
        }

        CultureInfo ci;
        try
        {
            ci = new CultureInfo(bcp47Tag, useUserOverride: false);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }

        // Warm UTF-8 formatting caches on the mutable instance before freezing with CultureInfo.ReadOnly.
        Span<byte> warmup = stackalloc byte[128];
        _ = 1234.56m.TryFormat(warmup, out _, "N2", ci);
        _ = 1234.56m.TryFormat(warmup, out _, "C", ci);
        _ = 0.75m.TryFormat(warmup, out _, "P0", ci);
        _ = 12345.TryFormat(warmup, out _, "N0", ci);
        var dt = new DateTime(2026, 12, 11, 14, 30, 0, DateTimeKind.Utc);
        _ = dt.TryFormat(warmup, out _, "d", ci);
        _ = dt.TryFormat(warmup, out _, "D", ci);
        _ = dt.TryFormat(warmup, out _, "g", ci);
        _ = dt.TryFormat(warmup, out _, "t", ci);
        _ = dt.TryFormat(warmup, out _, "T", ci);
        _ = new DateOnly(2026, 12, 11).TryFormat(warmup, out _, "d", ci);
        _ = new TimeOnly(14, 30, 0).TryFormat(warmup, out _, "t", ci);

        return CultureInfo.ReadOnly(ci);
    }
}
