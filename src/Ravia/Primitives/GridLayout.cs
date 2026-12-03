namespace Ravia;

public partial struct Style
{
    /// <summary>Sentinel value for <see cref="GridColSpan"/> representing CSS <c>grid-column: 1 / -1</c> (<c>col-span-full</c>).</summary>
    public const byte GridColSpanFull = 255;

    /// <summary>Maximum supported explicit fixed grid column count or span (<c>24</c>).</summary>
    public const byte MaxGridTracks = 24;

    /// <summary>Gets or sets whether this container uses CSS Grid layout (<see cref="StyleFlags.DisplayGrid"/>).</summary>
    public bool IsGrid
    {
        readonly get => (Flags & StyleFlags.DisplayGrid) != 0;
        set
        {
            if (value)
            {
                Flags |= StyleFlags.DisplayGrid;
            }
            else
            {
                Flags &= ~(StyleFlags.DisplayGrid | StyleFlags.GridAutoFit);
            }
        }
    }

    /// <summary>
    /// Gets or sets whether this CSS Grid container uses <c>repeat(auto-fit, minmax(minPx, 1fr))</c>
    /// column tracks (<see cref="StyleFlags.GridAutoFit"/>).
    /// </summary>
    public bool IsGridAutoFit
    {
        readonly get => (Flags & (StyleFlags.DisplayGrid | StyleFlags.GridAutoFit)) ==
            (StyleFlags.DisplayGrid | StyleFlags.GridAutoFit);
        set
        {
            if (value)
            {
                Flags |= StyleFlags.DisplayGrid | StyleFlags.GridAutoFit;
            }
            else
            {
                Flags &= ~StyleFlags.GridAutoFit;
            }
        }
    }

    /// <summary>
    /// Gets or sets the fixed equal-width column count (<c>1..24</c>) for CSS Grid containers
    /// (enables <see cref="StyleFlags.DisplayGrid"/> and clears <see cref="StyleFlags.GridAutoFit"/>).
    /// </summary>
    public byte GridColumns
    {
        readonly get
        {
            if (!IsGrid || IsGridAutoFit)
            {
                return 0;
            }

            byte raw = (byte)Direction;
            return raw == 0 ? (byte)1 : Math.Min(raw, MaxGridTracks);
        }
        set
        {
            byte clamped = value == 0 ? (byte)1 : Math.Min(value, MaxGridTracks);
            Flags = (Flags | StyleFlags.DisplayGrid) & ~StyleFlags.GridAutoFit;
            Direction = (FlexDirection)clamped;
            FlexWrap = FlexWrap.NoWrap;
        }
    }

    /// <summary>
    /// Gets or sets the minimum track width in logical points (<c>1..65535</c>) for auto-fit CSS Grid
    /// containers (<c>repeat(auto-fit, minmax(minPx, 1fr))</c>; enables <see cref="StyleFlags.DisplayGrid"/>
    /// and <see cref="StyleFlags.GridAutoFit"/>).
    /// </summary>
    public ushort GridAutoFitMinPx
    {
        readonly get
        {
            if (!IsGridAutoFit)
            {
                return 0;
            }

            ushort raw = (ushort)((byte)Direction | ((byte)FlexWrap << 8));
            return raw == 0 ? (ushort)1 : raw;
        }
        set
        {
            ushort clamped = value == 0 ? (ushort)1 : value;
            Flags |= StyleFlags.DisplayGrid | StyleFlags.GridAutoFit;
            Direction = (FlexDirection)(byte)(clamped & 0xFF);
            FlexWrap = (FlexWrap)(byte)(clamped >> 8);
        }
    }

    /// <summary>
    /// Gets or sets the grid item column span (<c>0</c> = auto, <c>1..24</c> = span N columns,
    /// <see cref="GridColSpanFull"/> = <c>col-span-full</c>), preserving <see cref="GridRowSpan"/>.
    /// </summary>
    public byte GridColSpan
    {
        readonly get => (Flags & StyleFlags.GridItemSpan) != 0 ? (byte)((uint)FlexBasis.Unit & 0xFFu) : (byte)0;
        set
        {
            byte existingRow = GridRowSpan;
            byte col = value == GridColSpanFull ? GridColSpanFull : Math.Min(value, MaxGridTracks);
            WriteGridItemSpans(col, existingRow);
        }
    }

    /// <summary>
    /// Gets or sets the grid item row span (<c>0</c> = auto, <c>1..24</c> = span N rows),
    /// preserving <see cref="GridColSpan"/>.
    /// </summary>
    public byte GridRowSpan
    {
        readonly get => (Flags & StyleFlags.GridItemSpan) != 0 ? (byte)(((uint)FlexBasis.Unit >> 8) & 0xFFu) : (byte)0;
        set
        {
            byte existingCol = GridColSpan;
            byte row = Math.Min(value, MaxGridTracks);
            WriteGridItemSpans(existingCol, row);
        }
    }

    /// <summary>Clears CSS Grid container flags and restores Flexbox defaults (<see cref="FlexDirection.Row"/>, <see cref="FlexWrap.NoWrap"/>).</summary>
    public void ClearGridLayout()
    {
        Flags &= ~(StyleFlags.DisplayGrid | StyleFlags.GridAutoFit);
        Direction = FlexDirection.Row;
        FlexWrap = FlexWrap.NoWrap;
    }

    /// <summary>Clears grid item span flags and restores <see cref="FlexBasis"/> to <see cref="Dimension.Auto"/>.</summary>
    public void ClearGridItemSpan()
    {
        if ((Flags & StyleFlags.GridItemSpan) != 0)
        {
            Flags &= ~StyleFlags.GridItemSpan;
            FlexBasis = Dimension.Auto;
        }
    }

    private void WriteGridItemSpans(byte col, byte row)
    {
        if (col == 0 && row == 0)
        {
            Flags &= ~StyleFlags.GridItemSpan;
            FlexBasis = Dimension.Auto;
            return;
        }

        uint packed = col | ((uint)row << 8);
        Flags |= StyleFlags.GridItemSpan;
        FlexBasis = new Dimension((DimensionUnit)packed, 0f);
    }
}
