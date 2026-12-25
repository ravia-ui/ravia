using System.Buffers;
using System.Diagnostics;
using System.Text.Unicode;
using Ravia.Three.Interop;

namespace Ravia.Three.SdfText;

/// <summary>Why a text still shows its previous content.</summary>
internal enum SdfTextError
{
    None,
    NoTextService,
    InvalidFontSize,
    InvalidUtf16,
    TooLong,
    GlyphTooLarge,
    NoRoom,
    Native,
}

internal sealed partial class SdfTextStore
{
    internal const int MaxUtf8Bytes = 4096;
    internal const int MaxGlyphs = 1024;
    internal const int MaxRetries = 8;

    private readonly List<SdfTextObject> _texts = [];
    private readonly byte[] _utf8 = new byte[MaxUtf8Bytes];
    private readonly int[] _newSlots = new int[MaxGlyphs];
    private RaviaThreeTextGlyph[] _glyphs = new RaviaThreeTextGlyph[64];
    private long _fontEpoch = -1;
    private ulong _generation;
    private long _frame;
    private long _freed;

    /// <summary>Runs shaped so far (tests).</summary>
    internal int Runs { get; private set; }

    internal void Add(SdfTextObject text) => _texts.Add(text);

    /// <summary>Removes a text that has given back its slots. The last one takes the pages with it.</summary>
    internal void Remove(SdfTextObject text)
    {
        if (_texts.Remove(text) && _texts.Count == 0)
        {
            bool freed = _pages.Count > 0;
            ReleasePages();
            if (freed && !IsDisposed)
            {
                // The text itself may have held no slot, and texts in other canvases wait for this room.
                NotifyReleased();
            }
        }
    }

    /// <summary>
    /// Brings every text up to date just before the canvas renders. Returns true when a text needs another frame.
    /// </summary>
    internal bool Update()
    {
        _frame++;
        long fontEpoch = RaviaFontRegistry.FontEpoch;
        bool fontsChanged = fontEpoch != _fontEpoch;
        _fontEpoch = fontEpoch;
        bool again = false;
        byte[]? pixels = null;
        try
        {
            for (int i = 0; i < _texts.Count; i++)
            {
                SdfTextObject text = _texts[i];
                if (fontsChanged || ShouldRetry(text))
                {
                    text.Invalidate();
                }

                if (text.IsDirty)
                {
                    again |= Update(text, i, ref pixels);
                }

                text.SyncMeshes();
            }
        }
        finally
        {
            if (pixels is not null)
            {
                ArrayPool<byte>.Shared.Return(pixels);
            }
        }

        // A text later in the list may have made room for an earlier one. A failed attempt never does.
        for (int i = 0; i < _texts.Count && !again; i++)
        {
            again = _texts[i].Error == SdfTextError.NoRoom && _texts[i].WaitingSince != ReleasedCount;
        }

        for (int i = 0; i < _pages.Count; i++)
        {
            if (_pages[i].Changed)
            {
                _pages[i].Changed = false;
                _pages[i].Texture.NeedsUpdate = true;
            }
        }

        return again;
    }

    /// <summary>
    /// A text without room tries again when another text went away or got shorter. Slots that a changing text of the
    /// same length gives back are tried only now and then, or a counter would make it shape on every frame.
    /// </summary>
    private bool ShouldRetry(SdfTextObject text) => text.Error == SdfTextError.NoRoom &&
        (text.WaitingSince != ReleasedCount || (text.FreedBefore != _freed && _frame - text.FailedFrame >= IdleFrames));

    /// <summary>Shapes and builds the text at <paramref name="index"/>; true when another frame is needed.</summary>
    private bool Update(SdfTextObject text, int index, ref byte[]? pixels)
    {
        nint context = text.Owner.TextMetrics is INativeTextContext service ? service.AcquireTextContext() : 0;
        SdfTextError error = context == 0 ? SdfTextError.NoTextService : OpenSource();
        if (error == SdfTextError.NoTextService)
        {
            // Stays dirty without asking for frames: a service attached later is used by the next canvas frame.
            Report(text, error);
            return false;
        }

        RaviaThreeTextHeader header = default;
        if (error == SdfTextError.None)
        {
            error = Build(text, context, ref pixels, out header);
        }

        text.IsDirty = false;
        if (error != SdfTextError.None)
        {
            text.WaitingSince = ReleasedCount;
            text.FreedBefore = _freed;
            text.FailedFrame = _frame;
            Report(text, error);
            return false;
        }

        text.Error = SdfTextError.None;
        text.HasMissingGlyphs = (header.Flags & RaviaThreeTextHeader.MissingGlyphs) != 0;
        bool again = false;
        if (header.Generation != 0 && header.Generation != _generation)
        {
            // A fallback font was added by this run or by the UI: it may have what another text lacks. Texts later in
            // the list are updated in this frame.
            _generation = header.Generation;
            for (int i = 0; i < _texts.Count; i++)
            {
                if (i != index && _texts[i].HasMissingGlyphs)
                {
                    _texts[i].Invalidate();
                    again |= i < index;
                }
            }
        }

        if ((header.Flags & RaviaThreeTextHeader.Incomplete) != 0 && text.Retries < MaxRetries)
        {
            text.Retries++;
            text.IsDirty = true;
            again = true;
        }

        return again;
    }

    private unsafe SdfTextError Build(SdfTextObject text, nint context, ref byte[]? pixels, out RaviaThreeTextHeader header)
    {
        header = default;
        if (!float.IsFinite(text.FontSize) || text.FontSize <= 0)
        {
            return SdfTextError.InvalidFontSize;
        }

        int length = 0;
        if (!string.IsNullOrWhiteSpace(text.Value))
        {
            switch (Utf8.FromUtf16(text.Value, _utf8, out _, out length, replaceInvalidSequences: false))
            {
                case OperationStatus.Done:
                    break;
                case OperationStatus.DestinationTooSmall:
                    return SdfTextError.TooLong;
                default:
                    return SdfTextError.InvalidUtf16;
            }
        }

        if (length > 0)
        {
            SdfTextError failure = Run(length, RaviaFontRegistry.TryGetId(text.FontFamily), context, out header);
            if (failure != SdfTextError.None)
            {
                return failure;
            }
        }

        // Take the new tiles before giving back the old ones, so that shared glyphs stay.
        int count = (int)header.Glyphs;
        for (int i = 0; i < count; i++)
        {
            SdfTextError failure = Acquire(in _glyphs[i].Key, context, ref pixels, out _newSlots[i]);
            if (failure != SdfTextError.None)
            {
                // This makes no room, so it must not wake other waiting texts.
                long freed = _freed;
                while (--i >= 0)
                {
                    Release(_newSlots[i]);
                }

                _freed = freed;
                return failure;
            }
        }

        text.Rebuild(_newSlots.AsSpan(0, count), _glyphs, header.FirstBaseline);
        return SdfTextError.None;
    }

    private unsafe SdfTextError Run(int length, ushort family, nint context, out RaviaThreeTextHeader header)
    {
        // A byte is at most one glyph in practice; the engine reports it when a font makes more of them.
        int wanted = Math.Min(length, MaxGlyphs);
        while (true)
        {
            if (_glyphs.Length < wanted)
            {
                _glyphs = new RaviaThreeTextGlyph[Math.Min(MaxGlyphs, Math.Max(wanted, _glyphs.Length * 2))];
            }

            ThreeNativeStatus status;
            Runs++;
            fixed (byte* utf8 = _utf8)
            fixed (RaviaThreeTextGlyph* glyphs = _glyphs)
            {
                status = ThreeNative.RunText(_source, context, utf8, (uint)length, family, glyphs, (uint)_glyphs.Length, out header);
            }

            if (status == ThreeNativeStatus.BudgetExceeded && _glyphs.Length < MaxGlyphs)
            {
                wanted = MaxGlyphs;
                continue;
            }

            return status switch
            {
                ThreeNativeStatus.Ok => SdfTextError.None,
                ThreeNativeStatus.BudgetExceeded => SdfTextError.TooLong,
                _ => SdfTextError.Native,
            };
        }
    }

    private static void Report(SdfTextObject text, SdfTextError error)
    {
        if (text.Error == error)
        {
            return;
        }

        text.Error = error;
        Debug.WriteLine(error switch
        {
            SdfTextError.NoTextService => "THREE.Text: this host has no native text service; the text stays empty.",
            SdfTextError.InvalidFontSize => "THREE.Text: FontSize must be finite and greater than zero; the previous text stays.",
            SdfTextError.InvalidUtf16 => "THREE.Text: Value has an unpaired surrogate; the previous text stays.",
            SdfTextError.TooLong => "THREE.Text: Value is longer than 4,096 UTF-8 bytes or 1,024 glyphs; the previous text stays.",
            SdfTextError.GlyphTooLarge => "THREE.Text: a glyph is larger than a texture page; the previous text stays.",
            SdfTextError.NoRoom => "THREE.Text: the glyph store is full; the text is tried again when other 3D text is removed.",
            _ => "THREE.Text: the engine could not shape the text; the previous text stays.",
        });
    }
}
