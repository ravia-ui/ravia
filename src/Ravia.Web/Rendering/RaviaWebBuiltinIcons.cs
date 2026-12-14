namespace Ravia.Web;

/// <summary>
/// Built-in curated Apache-2.0 monochrome UI icon paths (<c>1..56</c>, <c>24 × 24</c> viewBox)
/// matching <c>native/ravia_native/src/icon_paths.rs</c> verbatim with 0 B runtime allocation.
/// Icons <c>1..54</c> default to round-cap strokes (<c>2.0</c>/<c>2.2</c>); <see cref="RaviaIcon.Play"/>
/// (<c>55</c>) and <see cref="RaviaIcon.Pause"/> (<c>56</c>) use filled non-zero winding (<c>0.0</c>).
/// Shared by both <c>Ravia.Web</c> (HTML CSS mask-image) and <c>Ravia.WebGpu</c> (icon shelf atlas).
/// </summary>
public static class RaviaWebBuiltinIcons
{
    /// <summary>Resolves a built-in <see cref="RaviaIcon"/> (<c>1..56</c>) to its UTF-8 SVG path and default stroke width.</summary>
    public static bool TryGetBuiltinIcon(RaviaIcon icon, out ReadOnlySpan<byte> pathUtf8, out float defaultStrokeWidth)
    {
        switch (icon)
        {
            case RaviaIcon.ChevronLeft:
                pathUtf8 = "M15 18L9 12L15 6"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ChevronRight:
                pathUtf8 = "M9 18L15 12L9 6"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ChevronUp:
                pathUtf8 = "M18 15L12 9L6 15"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ChevronDown:
                pathUtf8 = "M6 9L12 15L18 9"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ArrowLeft:
                pathUtf8 = "M19 12H5M12 19L5 12L12 5"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ArrowRight:
                pathUtf8 = "M5 12H19M12 5L19 12L12 19"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ArrowUp:
                pathUtf8 = "M12 19V5M5 12L12 5L19 12"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ArrowDown:
                pathUtf8 = "M12 5V19M19 12L12 19L5 12"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Menu:
                pathUtf8 = "M4 6H20M4 12H20M4 18H20"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Close:
                pathUtf8 = "M18 6L6 18M6 6L18 18"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.MoreHorizontal:
                pathUtf8 = "M5 12A1.5 1.5 0 1 0 5.01 12ZM12 12A1.5 1.5 0 1 0 12.01 12ZM19 12A1.5 1.5 0 1 0 19.01 12Z"u8;
                defaultStrokeWidth = 2.2f;
                return true;
            case RaviaIcon.MoreVertical:
                pathUtf8 = "M12 5A1.5 1.5 0 1 0 12.01 5ZM12 12A1.5 1.5 0 1 0 12.01 12ZM12 19A1.5 1.5 0 1 0 12.01 19Z"u8;
                defaultStrokeWidth = 2.2f;
                return true;
            case RaviaIcon.Home:
                pathUtf8 = "M3 10.5L12 3L21 10.5V20A1 1 0 0 1 20 21H15V14H9V21H4A1 1 0 0 1 3 20Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Search:
                pathUtf8 = "M11 4A7 7 0 1 0 11 18A7 7 0 1 0 11 4ZM21 21L16.2 16.2"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Filter:
                pathUtf8 = "M3 5H21L14 13.5V19.5L10 17.5V13.5Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Sort:
                pathUtf8 = "M7 5V19M7 19L4 16M7 19L10 16M17 19V5M17 5L14 8M17 5L20 8"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.ExternalLink:
                pathUtf8 = "M15 3H21V9M10 14L21 3M18 13V19A2 2 0 0 1 16 21H5A2 2 0 0 1 3 19V8A2 2 0 0 1 5 6H11"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Sidebar:
                pathUtf8 = "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM9 3V21"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Grid:
                pathUtf8 = "M4 4H10V10H4ZM14 4H20V10H14ZM4 14H10V20H4ZM14 14H20V20H14Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Plus:
                pathUtf8 = "M12 5V19M5 12H19"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Minus:
                pathUtf8 = "M5 12H19"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Check:
                pathUtf8 = "M20 6L9 17L4 12"u8;
                defaultStrokeWidth = 2.2f;
                return true;
            case RaviaIcon.Copy:
                pathUtf8 = "M9 9H19A2 2 0 0 1 21 11V19A2 2 0 0 1 19 21H11A2 2 0 0 1 9 19V9ZM5 15H4A2 2 0 0 1 2 13V4A2 2 0 0 1 4 2H13A2 2 0 0 1 15 4V5"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Trash:
                pathUtf8 = "M3 6H21M8 6V4A1 1 0 0 1 9 3H15A1 1 0 0 1 16 4V6M19 6L18 20A2 2 0 0 1 16 21H8A2 2 0 0 1 6 20L5 6M10 11V17M14 11V17"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Edit:
                pathUtf8 = "M16.5 3.5A2.1 2.1 0 0 1 19.5 6.5L8 18L3 20L5 15Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Share:
                pathUtf8 = "M12 3V15M8 7L12 3L16 7M5 14V19A2 2 0 0 0 7 21H17A2 2 0 0 0 19 19V14"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Download:
                pathUtf8 = "M12 3V15M8 11L12 15L16 11M4 17V19A2 2 0 0 0 6 21H18A2 2 0 0 0 20 19V17"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Upload:
                pathUtf8 = "M12 15V3M8 7L12 3L16 7M4 17V19A2 2 0 0 0 6 21H18A2 2 0 0 0 20 19V17"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Refresh:
                pathUtf8 = "M20 11A8 8 0 1 0 18.3 16.5M20 4V11H13"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Undo:
                pathUtf8 = "M9 7L4 12L9 17M4 12H15A5 5 0 0 1 15 22H12"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Redo:
                pathUtf8 = "M15 7L20 12L15 17M20 12H9A5 5 0 0 0 9 22H12"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Save:
                pathUtf8 = "M5 3H16L21 8V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM7 3V9H15V3M7 21V14H17V21"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Sliders:
                pathUtf8 = "M4 6H20M4 12H20M4 18H20M9 4V8M15 10V14M11 16V20"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Settings:
                pathUtf8 = "M12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9ZM12 2V5M12 19V22M4.9 4.9L7.1 7.1M16.9 16.9L19.1 19.1M2 12H5M19 12H22M4.9 19.1L7.1 16.9M16.9 7.1L19.1 4.9"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Lock:
                pathUtf8 = "M6 11H18A2 2 0 0 1 20 13V19A2 2 0 0 1 18 21H6A2 2 0 0 1 4 19V13A2 2 0 0 1 6 11ZM8 11V7A4 4 0 0 1 16 7V11"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Unlock:
                pathUtf8 = "M6 11H18A2 2 0 0 1 20 13V19A2 2 0 0 1 18 21H6A2 2 0 0 1 4 19V13A2 2 0 0 1 6 11ZM8 11V7A4 4 0 0 1 15.6 5.2"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Eye:
                pathUtf8 = "M2 12C4.5 7 8 5 12 5C16 5 19.5 7 22 12C19.5 17 16 19 12 19C8 19 4.5 17 2 12ZM12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.EyeOff:
                pathUtf8 = "M3 3L21 21M10.6 10.6A2.5 2.5 0 0 0 13.4 13.4M6.5 6.8C4.6 8.1 3.1 9.9 2 12C4.5 17 8 19 12 19C14.1 19 16 18.4 17.6 17.3M9.9 5.3C10.6 5.1 11.3 5 12 5C16 5 19.5 7 22 12C21.3 13.4 20.5 14.6 19.5 15.6"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Info:
                pathUtf8 = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 11V16M12 8H12.01"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Warning:
                pathUtf8 = "M12 3L22 20H2ZM12 9V14M12 17H12.01"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Error:
                pathUtf8 = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM15 9L9 15M9 9L15 15"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.CheckCircle:
                pathUtf8 = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM8.5 12.5L11 15L15.5 9.5"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.HelpCircle:
                pathUtf8 = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM9.5 9.5A2.5 2.5 0 0 1 14.5 10C14.5 11.8 12 12 12 14M12 17H12.01"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Bell:
                pathUtf8 = "M6 10A6 6 0 0 1 18 10V15L20 17H4L6 15ZM10 20A2 2 0 0 0 14 20"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Star:
                pathUtf8 = "M12 2.5L14.9 8.4L21.4 9.3L16.7 13.9L17.8 20.4L12 17.3L6.2 20.4L7.3 13.9L2.6 9.3L9.1 8.4Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Heart:
                pathUtf8 = "M12 20.5L4.4 13.1A5.2 5.2 0 0 1 12 6.2A5.2 5.2 0 0 1 19.6 13.1Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Bookmark:
                pathUtf8 = "M6 4A2 2 0 0 1 8 2H16A2 2 0 0 1 18 4V21L12 17L6 21Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Calendar:
                pathUtf8 = "M5 5H19A2 2 0 0 1 21 7V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V7A2 2 0 0 1 5 5ZM8 2V6M16 2V6M3 10H21"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Clock:
                pathUtf8 = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 7V12L15.5 14"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Folder:
                pathUtf8 = "M3 6A2 2 0 0 1 5 4H9.5L11.5 7H19A2 2 0 0 1 21 9V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.File:
                pathUtf8 = "M6 3H14L19 8V19A2 2 0 0 1 17 21H6A2 2 0 0 1 4 19V5A2 2 0 0 1 6 3ZM14 3V8H19"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Image:
                pathUtf8 = "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM8.5 9A1.5 1.5 0 1 0 8.51 9ZM21 15L16 10L6 20"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Camera:
                pathUtf8 = "M4 8H7L9 5H15L17 8H20A2 2 0 0 1 22 10V18A2 2 0 0 1 20 20H4A2 2 0 0 1 2 18V10A2 2 0 0 1 4 8ZM12 10.5A3.5 3.5 0 1 0 12 17.5A3.5 3.5 0 1 0 12 10.5Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.MapPin:
                pathUtf8 = "M12 21C12 21 19 14.8 19 9.5A7 7 0 1 0 5 9.5C5 14.8 12 21 12 21ZM12 7A2.5 2.5 0 1 0 12 12A2.5 2.5 0 1 0 12 7Z"u8;
                defaultStrokeWidth = 2.0f;
                return true;
            case RaviaIcon.Play:
                pathUtf8 = "M7 4.5L19.5 12L7 19.5Z"u8;
                defaultStrokeWidth = 0.0f;
                return true;
            case RaviaIcon.Pause:
                pathUtf8 = "M6 4H10V20H6ZM14 4H18V20H14Z"u8;
                defaultStrokeWidth = 0.0f;
                return true;
            default:
                pathUtf8 = default;
                defaultStrokeWidth = 0.0f;
                return false;
        }
    }
}
