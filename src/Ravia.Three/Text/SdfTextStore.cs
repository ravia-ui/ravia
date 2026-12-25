using System.Buffers;
using System.Diagnostics;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three.SdfText;

/// <summary>
/// The glyph tiles of one canvas. Texts hold slots; a slot nobody holds keeps its tile until the room is needed.
/// UI thread only.
/// </summary>
internal sealed partial class SdfTextStore : IDisposable
{
    /// <summary>A slot must be unused for this many canvas frames before it is taken while pages may still be added.</summary>
    internal const int IdleFrames = 120;

    /// <summary><see cref="Slot.Page"/> of an entry without a tile.</summary>
    private const int RetiredPage = -2;

    private const int BlankPage = -1;

    private static long s_usedBytes;
    private static long s_released;

    private readonly Dictionary<RaviaThreeGlyphKey, int> _slotOf = [];
    private readonly List<SdfTextPage> _pages = [];
    private readonly Stack<int> _retired = [];
    private Slot[] _slots = new Slot[64];
    private int _slotCount;
    private ulong _source;
    private bool _unavailable;

    /// <summary>Bytes of all pages in the process, once per side (CPU copy and texture).</summary>
    internal static long UsedBytes => Volatile.Read(ref s_usedBytes);

    /// <summary>Most <see cref="UsedBytes"/>: 2 MiB on phones, 8 MiB elsewhere.</summary>
    internal static long LimitBytes { get; } = (WebGPURenderer.IsMobilePlatform ? 2 : 8) * 1024L * 1024;

    /// <summary>Goes up when a text goes away or gets shorter, and when a canvas with text closes.</summary>
    internal static long ReleasedCount => Volatile.Read(ref s_released);

    /// <summary>Test hook: replaces <see cref="LimitBytes"/> when positive.</summary>
    internal long LimitOverride { get; set; }

    internal bool IsDisposed { get; private set; }

    internal int PageCount => _pages.Count;

    /// <summary>Slots handed out so far (tests).</summary>
    internal int SlotCount => _slotCount;

    /// <summary>Tiles rasterized so far (tests).</summary>
    internal int TilesDrawn { get; private set; }

    internal SdfTextPage Page(int index) => _pages[index];

    internal ref readonly Slot this[int slot] => ref _slots[slot];

    /// <summary>Releases one use of a slot. Does nothing after the store is gone.</summary>
    internal void Release(int slot)
    {
        if (!IsDisposed && --_slots[slot].Uses == 0)
        {
            _slots[slot].LastUsed = _frame;
            _freed++;
        }
    }

    /// <summary>Tells waiting texts of every canvas that there may be room again.</summary>
    internal static void NotifyReleased() => Interlocked.Increment(ref s_released);

    /// <inheritdoc />
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        ReleasePages();
        _texts.Clear();
        if (_source != 0)
        {
            _ = ThreeNative.ReleaseText(_source);
            _source = 0;
        }

        NotifyReleased();
    }

    /// <summary>Finds or draws the tile of <paramref name="key"/> and takes one use of its slot.</summary>
    private unsafe SdfTextError Acquire(in RaviaThreeGlyphKey key, nint context, ref byte[]? pixels, out int slot)
    {
        if (_slotOf.TryGetValue(key, out slot))
        {
            _slots[slot].Uses++;
            return SdfTextError.None;
        }

        pixels ??= ArrayPool<byte>.Shared.Rent(SdfTextPage.Bytes);
        RaviaThreeTextTile tile;
        fixed (byte* target = pixels)
        {
            ThreeNativeStatus status = ThreeNative.DrawTextTile(_source, context, in key, target, SdfTextPage.Bytes, out tile);
            if (status != ThreeNativeStatus.Ok)
            {
                return status == ThreeNativeStatus.ImageTooLarge ? SdfTextError.GlyphTooLarge : SdfTextError.Native;
            }
        }

        TilesDrawn++;
        if (tile.Kind == RaviaThreeTextTile.Blank)
        {
            slot = AddSlot();
            _slots[slot] = new Slot { Page = BlankPage };
        }
        else if (!TryPlace(tile.Kind == RaviaThreeTextTile.Color, (int)tile.Width, (int)tile.Height, out slot))
        {
            return SdfTextError.NoRoom;
        }

        ref Slot s = ref _slots[slot];
        s.Key = key;
        s.Width = (int)tile.Width;
        s.Height = (int)tile.Height;
        s.Left = tile.Left;
        s.Top = tile.Top;
        s.Uses = 1;
        _slotOf.Add(key, slot);
        if (s.Page >= 0)
        {
            _pages[s.Page].Write(s.X, s.Y, s.SlotWidth, s.SlotHeight, pixels.AsSpan(0, (int)tile.Bytes), s.Width, s.Height);
        }

        return SdfTextError.None;
    }

    /// <summary>Gives every page back. No text may hold a slot.</summary>
    private void ReleasePages()
    {
        foreach (SdfTextPage page in _pages)
        {
            page.Texture.Dispose();
        }

        ReleaseBytes((long)_pages.Count * SdfTextPage.Bytes);
        _pages.Clear();
        _slotOf.Clear();
        _retired.Clear();
        _slotCount = 0;
    }

    /// <summary>
    /// Free space on a page, else a slot that is idle for a while, else a new page, else any unused slot, else a
    /// page without any used slot, which starts again empty.
    /// </summary>
    private bool TryPlace(bool color, int width, int height, out int slot)
    {
        if (TryPlaceOnPage(color, width, height, out slot) || TryReuse(color, width, height, _frame - IdleFrames, out slot))
        {
            return true;
        }

        if (TryReserveBytes())
        {
            _pages.Add(new SdfTextPage(color));
            return TryPlaceOnPage(color, width, height, out slot);
        }

        return TryReuse(color, width, height, _frame, out slot) ||
            (TryRestartPage(color) && TryPlaceOnPage(color, width, height, out slot));
    }

    private bool TryPlaceOnPage(bool color, int width, int height, out int slot)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            if (_pages[i].Color == color && _pages[i].TryPlace(width, height, out int x, out int y))
            {
                slot = AddSlot();
                _slots[slot] = new Slot { Page = i, X = x, Y = y, SlotWidth = width, SlotHeight = height };
                return true;
            }
        }

        slot = -1;
        return false;
    }

    private bool TryRestartPage(bool color)
    {
        for (int page = 0; page < _pages.Count; page++)
        {
            bool used = false;
            for (int i = 0; i < _slotCount && !used; i++)
            {
                used = _slots[i].Page == page && _slots[i].Uses > 0;
            }

            if (used)
            {
                continue;
            }

            for (int i = 0; i < _slotCount; i++)
            {
                if (_slots[i].Page == page)
                {
                    _ = _slotOf.Remove(_slots[i].Key);
                    _slots[i].Page = RetiredPage;
                    _retired.Push(i);
                }
            }

            _pages[page].Texture.Dispose();
            _pages[page] = new SdfTextPage(color);
            return true;
        }

        return false;
    }

    private bool TryReuse(bool color, int width, int height, long lastUsed, out int slot)
    {
        slot = -1;
        for (int i = 0; i < _slotCount; i++)
        {
            ref Slot s = ref _slots[i];
            if (s.Uses == 0 && s.Page >= 0 && s.LastUsed <= lastUsed && _pages[s.Page].Color == color &&
                s.SlotWidth >= width && s.SlotHeight >= height && (slot < 0 || s.LastUsed < _slots[slot].LastUsed))
            {
                slot = i;
            }
        }

        return slot >= 0 && _slotOf.Remove(_slots[slot].Key);
    }

    private int AddSlot()
    {
        if (_retired.TryPop(out int retired))
        {
            return retired;
        }

        if (_slotCount == _slots.Length)
        {
            Array.Resize(ref _slots, _slotCount * 2);
        }

        return _slotCount++;
    }

    private bool TryReserveBytes()
    {
        long limit = LimitOverride > 0 ? LimitOverride : LimitBytes;
        if (Interlocked.Add(ref s_usedBytes, SdfTextPage.Bytes) <= limit)
        {
            if (F3Admission.Interaction.TryReserve(SdfTextPage.Bytes))
            {
                return true;
            }
        }

        _ = Interlocked.Add(ref s_usedBytes, -SdfTextPage.Bytes);
        return false;
    }

    private static void ReleaseBytes(long bytes)
    {
        if (bytes > 0)
        {
            F3Admission.Interaction.Release(bytes);
            _ = Interlocked.Add(ref s_usedBytes, -bytes);
        }
    }

    /// <summary>The native text source, created by the first run. Too many canvases with text are a lack of room.</summary>
    private SdfTextError OpenSource()
    {
        if (_source == 0 && !_unavailable)
        {
            try
            {
                if (ThreeNative.CreateText(out _source) != ThreeNativeStatus.Ok)
                {
                    return SdfTextError.NoRoom;
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
                _unavailable = true;
                Debug.WriteLine($"THREE.Text: this engine build has no 3D text: {ex.Message}");
            }
        }

        return _source != 0 ? SdfTextError.None : SdfTextError.NoTextService;
    }

    /// <summary>A place on a page and the tile in it. Blank glyphs have no page.</summary>
    internal struct Slot
    {
        internal RaviaThreeGlyphKey Key;
        internal int Page;
        internal int X;
        internal int Y;
        internal int SlotWidth;
        internal int SlotHeight;
        internal int Width;
        internal int Height;
        internal int Left;
        internal int Top;
        internal int Uses;
        internal long LastUsed;
    }
}
