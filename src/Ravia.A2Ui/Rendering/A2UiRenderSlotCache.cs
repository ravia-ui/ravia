using System.Text;
using Ravia.Controls;

namespace Ravia.A2Ui;

/// <summary>
/// Pooled mutable relay object acting as the <c>owner</c> target for zero-GC <see cref="RaviaCallback{T}"/>
/// bindings on mounted child controls (<see cref="Checkbox"/>, <see cref="Slider"/>, <see cref="DatePicker"/>,
/// <see cref="Select"/>, and source-generated custom <c>[A2UiCatalogComponent]</c> widgets).
/// Reused across frames in <see cref="A2UiSlotEntry"/> so steady-state renders allocate 0 B.
/// </summary>
internal sealed class A2UiSlotRelay
{
    private static readonly RaviaCallbackDelegate<bool> s_boolThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteBool(v);
    private static readonly RaviaCallbackDelegate<double> s_doubleThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteDouble(v);
    private static readonly RaviaCallbackDelegate<string> s_stringThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteString(v);
    private static readonly RaviaCallbackDelegate<string?> s_nullableStringThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteNullableString(v);
    private static readonly RaviaCallbackDelegate<int> s_intThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteDouble(v);
    private static readonly RaviaCallbackDelegate<long> s_longThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteDouble(v);
    private static readonly RaviaCallbackDelegate<float> s_floatThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteDouble(v);
    private static readonly RaviaCallbackDelegate<DateOnly?> s_dateThunk = static (owner, v) =>
        ((A2UiSlotRelay)owner).WriteDate(v);

    public A2UiSurface Surface = null!;
    public int ComponentSlot;
    public string? ScopePrefix;
    public string TargetPath = string.Empty;
    public ulong SlotKey;

    public readonly RaviaCallback<bool> BoolCallback;
    public readonly RaviaCallback<double> DoubleCallback;
    public readonly RaviaCallback<string> StringCallback;
    public readonly RaviaCallback<string?> NullableStringCallback;
    public readonly RaviaCallback<int> IntCallback;
    public readonly RaviaCallback<long> LongCallback;
    public readonly RaviaCallback<float> FloatCallback;
    public readonly RaviaCallback<DateOnly?> DateCallback;

    public A2UiSlotRelay()
    {
        BoolCallback = new RaviaCallback<bool>(this, s_boolThunk);
        DoubleCallback = new RaviaCallback<double>(this, s_doubleThunk);
        StringCallback = new RaviaCallback<string>(this, s_stringThunk);
        NullableStringCallback = new RaviaCallback<string?>(this, s_nullableStringThunk);
        IntCallback = new RaviaCallback<int>(this, s_intThunk);
        LongCallback = new RaviaCallback<long>(this, s_longThunk);
        FloatCallback = new RaviaCallback<float>(this, s_floatThunk);
        DateCallback = new RaviaCallback<DateOnly?>(this, s_dateThunk);
    }

    public void Bind(A2UiSurface surface, int componentSlot, string? scopePrefix, string targetPath, ulong slotKey = 0UL)
    {
        Surface = surface;
        ComponentSlot = componentSlot;
        ScopePrefix = scopePrefix;
        TargetPath = targetPath;
        SlotKey = slotKey;
    }

    private void WriteBool(bool value) =>
        Surface.WriteDataScalarFromUi(TargetPath, A2UiValue.FromBool(value), ScopePrefix);

    private void WriteDouble(double value) =>
        Surface.WriteDataScalarFromUi(TargetPath, A2UiValue.FromNumber(value), ScopePrefix);

    private void WriteString(string value) =>
        Surface.WriteDataScalarFromUi(TargetPath, A2UiValue.FromString(value), ScopePrefix);

    private void WriteNullableString(string? value) =>
        Surface.WriteDataScalarFromUi(TargetPath, value is null ? A2UiValue.EmptyString : A2UiValue.FromString(value), ScopePrefix);

    private void WriteDate(DateOnly? date) =>
        Surface.WriteDateOnlyFromUi(SlotKey, ComponentSlot, TargetPath, date, ScopePrefix);
}

/// <summary>
/// Reusable per-slot render cache holding pre-encoded UTF-8 buffers, parsed Markdown spans,
/// pooled two-way relays, validation status, and transient UI state (active tab, modal open, audio toggle)
/// so steady-state frames allocate 0 B on the managed GC heap.
/// </summary>
internal sealed class A2UiSlotEntry
{
    public uint CachedSurfaceVersion;
    public uint CachedComponentVersion;
    public string? ScopePrefix;

    // Text / Markdown cache
    public string? CachedPrimaryString;
    public byte[]? CachedPrimaryUtf8;
    public int CachedPrimaryUtf8Length;
    public A2UiMarkdownSpan[]? CachedMarkdownSpans;

    // Secondary label / placeholder / media URL caches
    public string? CachedLabelString;
    public byte[]? CachedLabelUtf8;
    public int CachedLabelUtf8Length;
    public string? CachedPlaceholderString;
    public byte[]? CachedPlaceholderUtf8;
    public int CachedPlaceholderUtf8Length;
    public string? CachedUrlString;
    public ImageSource CachedImageSource;
    public bool CachedImageUrlValid;

    // Accessibility & TestId caches
    public string? CachedA11yLabel;
    public string? CachedTestId;

    // @checks cache
    public bool CachedChecksValid = true;
    public string? CachedCheckError;
    public byte[]? CachedCheckErrorUtf8;
    public int CachedCheckErrorUtf8Length;

    // TextField / TextArea / TimeInput / CheckBox / Slider / Icon sync state
    public uint LastSyncedDataVersion;
    public string? CachedTextAreaValue;
    public byte[]? CachedTimeUtf8;
    public int CachedTimeUtf8Length;
    public DateOnly? CachedDateOnly;
    public DateOnly? CachedMinDate;
    public DateOnly? CachedMaxDate;
    public bool HasSyncedOnce;
    public bool CachedBoolValue;
    public double CachedNumberValue;
    public RaviaIcon CachedIcon = RaviaIcon.Info;

    // ChoicePicker / StringList caches
    public SelectOption[]? CachedSelectOptions;
    public byte[][]? CachedOptionLabelUtf8;
    public string? CachedSingleChoiceValue;
    public bool[]? CachedOptionSelected;
    public string ChoiceFilterText = string.Empty;

    internal struct StringListCacheSlot
    {
        public string[]? Items;
        public int Handle;
        public uint Version;
    }

    private StringListCacheSlot[]? _stringListSlots;

    // Tabs cache
    public byte[][]? CachedTabTitleUtf8;

    // Template scope cache (0 B steady-state scrolling/re-renders)
    public string? CachedTemplatePath;
    public string? CachedTemplateScopePrefix;
    public string? CachedTemplateBase;
    public string[]? CachedTemplateScopes;

    public ref StringListCacheSlot GetOrCreateStringListSlot(int listSlotIndex)
    {
        if (_stringListSlots is null)
        {
            _stringListSlots = new StringListCacheSlot[Math.Max(2, listSlotIndex + 1)];
            for (int i = 0; i < _stringListSlots.Length; i++) _stringListSlots[i].Handle = -1;
        }
        else if (listSlotIndex >= _stringListSlots.Length)
        {
            int oldLen = _stringListSlots.Length;
            Array.Resize(ref _stringListSlots, listSlotIndex + 2);
            for (int i = oldLen; i < _stringListSlots.Length; i++) _stringListSlots[i].Handle = -1;
        }

        return ref _stringListSlots[listSlotIndex];
    }

    // Transient interactive UI state
    public int ActiveTabIndex;
    public bool IsModalOpen;
    public bool AudioIsPlaying;

    // Pooled relays for child RaviaCallback<T> bindings
    private A2UiSlotRelay[]? _relays;

    public A2UiSlotRelay GetOrCreateRelay(
        int propIndex,
        A2UiSurface surface,
        int componentSlot,
        string? scopePrefix,
        string targetPath,
        ulong slotKey = 0UL)
    {
        if (_relays is null)
        {
            _relays = new A2UiSlotRelay[Math.Max(2, propIndex + 1)];
        }
        else if (propIndex >= _relays.Length)
        {
            Array.Resize(ref _relays, propIndex + 2);
        }

        A2UiSlotRelay? relay = _relays[propIndex];
        if (relay is null)
        {
            relay = new A2UiSlotRelay();
            _relays[propIndex] = relay;
        }

        relay.Bind(surface, componentSlot, scopePrefix, targetPath, slotKey);
        return relay;
    }

    public static void WriteUtf8(string? text, ref byte[]? buffer, ref int length)
    {
        if (string.IsNullOrEmpty(text))
        {
            length = 0;
            return;
        }

        int needed = Encoding.UTF8.GetByteCount(text);
        if (buffer is null || buffer.Length < needed)
        {
            buffer = new byte[Math.Max(64, needed)];
        }

        length = Encoding.UTF8.GetBytes(text, 0, text.Length, buffer, 0);
    }

    public ReadOnlySpan<byte> PrimaryUtf8Span =>
        CachedPrimaryUtf8 is not null && CachedPrimaryUtf8Length > 0
            ? CachedPrimaryUtf8.AsSpan(0, CachedPrimaryUtf8Length)
            : ReadOnlySpan<byte>.Empty;

    public ReadOnlySpan<byte> LabelUtf8Span =>
        CachedLabelUtf8 is not null && CachedLabelUtf8Length > 0
            ? CachedLabelUtf8.AsSpan(0, CachedLabelUtf8Length)
            : ReadOnlySpan<byte>.Empty;

    public ReadOnlySpan<byte> PlaceholderUtf8Span =>
        CachedPlaceholderUtf8 is not null && CachedPlaceholderUtf8Length > 0
            ? CachedPlaceholderUtf8.AsSpan(0, CachedPlaceholderUtf8Length)
            : ReadOnlySpan<byte>.Empty;

    public ReadOnlySpan<byte> CheckErrorUtf8Span =>
        CachedCheckErrorUtf8 is not null && CachedCheckErrorUtf8Length > 0
            ? CachedCheckErrorUtf8.AsSpan(0, CachedCheckErrorUtf8Length)
            : ReadOnlySpan<byte>.Empty;

    public ReadOnlySpan<byte> TimeUtf8Span =>
        CachedTimeUtf8 is not null && CachedTimeUtf8Length > 0
            ? CachedTimeUtf8.AsSpan(0, CachedTimeUtf8Length)
            : ReadOnlySpan<byte>.Empty;
}

/// <summary>
/// Flat per-<see cref="A2UiSurface"/> cache of <see cref="A2UiSlotEntry"/> records keyed by
/// <c>((ulong)componentSlot &lt;&lt; 32) | scopeStableHash</c>. Cleared automatically on <c>deleteSurface</c>
/// or surface recreation.
/// </summary>
internal sealed class A2UiRenderSlotCache
{
    private ulong[] _keys = new ulong[32];
    private A2UiSlotEntry?[] _entries = new A2UiSlotEntry?[32];
    private int _count;

    public A2UiSlotEntry GetOrCreate(ulong slotKey)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_keys[i] == slotKey)
            {
                return _entries[i]!;
            }
        }

        if (_count == _keys.Length)
        {
            int nextCap = _keys.Length * 2;
            Array.Resize(ref _keys, nextCap);
            Array.Resize(ref _entries, nextCap);
        }

        var entry = new A2UiSlotEntry();
        _keys[_count] = slotKey;
        _entries[_count] = entry;
        _count++;
        return entry;
    }

    public bool TryGet(ulong slotKey, out A2UiSlotEntry? entry)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_keys[i] == slotKey)
            {
                entry = _entries[i];
                return entry is not null;
            }
        }

        entry = null;
        return false;
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }
}
