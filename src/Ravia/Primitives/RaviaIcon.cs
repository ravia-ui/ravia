namespace Ravia;

/// <summary>
/// Built-in curated Apache-2.0 monochrome UI icon identifiers (<c>1..56</c>, <c>24 × 24</c> viewBox)
/// rasterized on demand into the GPU <c>R8Unorm</c> glyph atlas and tinted in O(1) via <see cref="Style.TextColor"/>.
/// </summary>
public enum RaviaIcon : ushort
{
    /// <summary>No icon.</summary>
    None = 0,

    // Navigation & chrome (1..19)
    /// <summary>Left-pointing chevron.</summary>
    ChevronLeft = 1,

    /// <summary>Right-pointing chevron.</summary>
    ChevronRight = 2,

    /// <summary>Up-pointing chevron.</summary>
    ChevronUp = 3,

    /// <summary>Down-pointing chevron.</summary>
    ChevronDown = 4,

    /// <summary>Left arrow.</summary>
    ArrowLeft = 5,

    /// <summary>Right arrow.</summary>
    ArrowRight = 6,

    /// <summary>Up arrow.</summary>
    ArrowUp = 7,

    /// <summary>Down arrow.</summary>
    ArrowDown = 8,

    /// <summary>Three-line hamburger menu.</summary>
    Menu = 9,

    /// <summary>Close / dismiss cross.</summary>
    Close = 10,

    /// <summary>Horizontal ellipsis (more options).</summary>
    MoreHorizontal = 11,

    /// <summary>Vertical ellipsis (more options).</summary>
    MoreVertical = 12,

    /// <summary>Home house outline.</summary>
    Home = 13,

    /// <summary>Magnifying glass search.</summary>
    Search = 14,

    /// <summary>Funnel filter.</summary>
    Filter = 15,

    /// <summary>Bidirectional sort arrows.</summary>
    Sort = 16,

    /// <summary>External link arrow.</summary>
    ExternalLink = 17,

    /// <summary>Split sidebar toggle.</summary>
    Sidebar = 18,

    /// <summary>Four-cell grid layout.</summary>
    Grid = 19,

    // Actions & editing (20..38)
    /// <summary>Plus / add symbol.</summary>
    Plus = 20,

    /// <summary>Minus / subtract symbol.</summary>
    Minus = 21,

    /// <summary>Checkmark.</summary>
    Check = 22,

    /// <summary>Copy / duplicate overlapping squares.</summary>
    Copy = 23,

    /// <summary>Trash can delete.</summary>
    Trash = 24,

    /// <summary>Pencil edit.</summary>
    Edit = 25,

    /// <summary>Share export arrow.</summary>
    Share = 26,

    /// <summary>Download tray arrow.</summary>
    Download = 27,

    /// <summary>Upload tray arrow.</summary>
    Upload = 28,

    /// <summary>Circular refresh arrow.</summary>
    Refresh = 29,

    /// <summary>Curved undo arrow.</summary>
    Undo = 30,

    /// <summary>Curved redo arrow.</summary>
    Redo = 31,

    /// <summary>Floppy disk save.</summary>
    Save = 32,

    /// <summary>Horizontal adjustment sliders.</summary>
    Sliders = 33,

    /// <summary>Gear / settings wheel.</summary>
    Settings = 34,

    /// <summary>Closed padlock.</summary>
    Lock = 35,

    /// <summary>Open padlock.</summary>
    Unlock = 36,

    /// <summary>Visible eye.</summary>
    Eye = 37,

    /// <summary>Hidden / slashed eye.</summary>
    EyeOff = 38,

    // Status, content & feedback (39..50)
    /// <summary>Circled info indicator.</summary>
    Info = 39,

    /// <summary>Triangular warning indicator.</summary>
    Warning = 40,

    /// <summary>Circled error cross.</summary>
    Error = 41,

    /// <summary>Circled checkmark.</summary>
    CheckCircle = 42,

    /// <summary>Circled question mark.</summary>
    HelpCircle = 43,

    /// <summary>Notification bell.</summary>
    Bell = 44,

    /// <summary>Five-point star.</summary>
    Star = 45,

    /// <summary>Heart favorite.</summary>
    Heart = 46,

    /// <summary>Bookmark ribbon.</summary>
    Bookmark = 47,

    /// <summary>Calendar grid.</summary>
    Calendar = 48,

    /// <summary>Clock face.</summary>
    Clock = 49,

    /// <summary>Folder container.</summary>
    Folder = 50,

    // Files & media (51..56)
    /// <summary>Document file page.</summary>
    File = 51,

    /// <summary>Picture / image frame.</summary>
    Image = 52,

    /// <summary>Camera lens.</summary>
    Camera = 53,

    /// <summary>Geographic map pin.</summary>
    MapPin = 54,

    /// <summary>Filled media play triangle.</summary>
    Play = 55,

    /// <summary>Filled media pause bars.</summary>
    Pause = 56,
}
