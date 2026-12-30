//! Built-in curated Apache-2.0 monochrome UI icon paths (`24 × 24` viewBox) matching C# `Ravia.RaviaIcon`.

/// Built-in monochrome icon path specification on a `24 × 24` viewBox.
#[derive(Copy, Clone, Debug)]
pub struct BuiltinIconSpec {
    /// SVG path data string (`M/L/H/V/C/S/Q/T/A/Z`).
    pub path: &'static str,
    /// Canonical stroke width in `24 × 24` viewBox units (`0.0` = filled non-zero rule).
    pub default_stroke: f32,
}

/// Total number of built-in [`BuiltinIconSpec`] entries (`1..=56`, `0` = `RaviaIcon.None`).
pub const BUILTIN_ICON_COUNT: usize = 56;

const BUILTIN_ICONS: [BuiltinIconSpec; BUILTIN_ICON_COUNT] = [
    // 1: ChevronLeft
    BuiltinIconSpec { path: "M15 18L9 12L15 6", default_stroke: 2.0 },
    // 2: ChevronRight
    BuiltinIconSpec { path: "M9 18L15 12L9 6", default_stroke: 2.0 },
    // 3: ChevronUp
    BuiltinIconSpec { path: "M18 15L12 9L6 15", default_stroke: 2.0 },
    // 4: ChevronDown
    BuiltinIconSpec { path: "M6 9L12 15L18 9", default_stroke: 2.0 },
    // 5: ArrowLeft
    BuiltinIconSpec { path: "M19 12H5M12 19L5 12L12 5", default_stroke: 2.0 },
    // 6: ArrowRight
    BuiltinIconSpec { path: "M5 12H19M12 5L19 12L12 19", default_stroke: 2.0 },
    // 7: ArrowUp
    BuiltinIconSpec { path: "M12 19V5M5 12L12 5L19 12", default_stroke: 2.0 },
    // 8: ArrowDown
    BuiltinIconSpec { path: "M12 5V19M19 12L12 19L5 12", default_stroke: 2.0 },
    // 9: Menu
    BuiltinIconSpec { path: "M4 6H20M4 12H20M4 18H20", default_stroke: 2.0 },
    // 10: Close
    BuiltinIconSpec { path: "M18 6L6 18M6 6L18 18", default_stroke: 2.0 },
    // 11: MoreHorizontal
    BuiltinIconSpec { path: "M5 12A1.5 1.5 0 1 0 5.01 12ZM12 12A1.5 1.5 0 1 0 12.01 12ZM19 12A1.5 1.5 0 1 0 19.01 12Z", default_stroke: 2.2 },
    // 12: MoreVertical
    BuiltinIconSpec { path: "M12 5A1.5 1.5 0 1 0 12.01 5ZM12 12A1.5 1.5 0 1 0 12.01 12ZM12 19A1.5 1.5 0 1 0 12.01 19Z", default_stroke: 2.2 },
    // 13: Home
    BuiltinIconSpec { path: "M3 10.5L12 3L21 10.5V20A1 1 0 0 1 20 21H15V14H9V21H4A1 1 0 0 1 3 20Z", default_stroke: 2.0 },
    // 14: Search
    BuiltinIconSpec { path: "M11 4A7 7 0 1 0 11 18A7 7 0 1 0 11 4ZM21 21L16.2 16.2", default_stroke: 2.0 },
    // 15: Filter
    BuiltinIconSpec { path: "M3 5H21L14 13.5V19.5L10 17.5V13.5Z", default_stroke: 2.0 },
    // 16: Sort
    BuiltinIconSpec { path: "M7 5V19M7 19L4 16M7 19L10 16M17 19V5M17 5L14 8M17 5L20 8", default_stroke: 2.0 },
    // 17: ExternalLink
    BuiltinIconSpec { path: "M15 3H21V9M10 14L21 3M18 13V19A2 2 0 0 1 16 21H5A2 2 0 0 1 3 19V8A2 2 0 0 1 5 6H11", default_stroke: 2.0 },
    // 18: Sidebar
    BuiltinIconSpec { path: "M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM9 3V21", default_stroke: 2.0 },
    // 19: Grid
    BuiltinIconSpec { path: "M4 4H10V10H4ZM14 4H20V10H14ZM4 14H10V20H4ZM14 14H20V20H14Z", default_stroke: 2.0 },
    // 20: Plus
    BuiltinIconSpec { path: "M12 5V19M5 12H19", default_stroke: 2.0 },
    // 21: Minus
    BuiltinIconSpec { path: "M5 12H19", default_stroke: 2.0 },
    // 22: Check
    BuiltinIconSpec { path: "M20 6L9 17L4 12", default_stroke: 2.2 },
    // 23: Copy
    BuiltinIconSpec { path: "M9 9H19A2 2 0 0 1 21 11V19A2 2 0 0 1 19 21H11A2 2 0 0 1 9 19V9ZM5 15H4A2 2 0 0 1 2 13V4A2 2 0 0 1 4 2H13A2 2 0 0 1 15 4V5", default_stroke: 2.0 },
    // 24: Trash
    BuiltinIconSpec { path: "M3 6H21M8 6V4A1 1 0 0 1 9 3H15A1 1 0 0 1 16 4V6M19 6L18 20A2 2 0 0 1 16 21H8A2 2 0 0 1 6 20L5 6M10 11V17M14 11V17", default_stroke: 2.0 },
    // 25: Edit
    BuiltinIconSpec { path: "M16.5 3.5A2.1 2.1 0 0 1 19.5 6.5L8 18L3 20L5 15Z", default_stroke: 2.0 },
    // 26: Share
    BuiltinIconSpec { path: "M12 3V15M8 7L12 3L16 7M5 14V19A2 2 0 0 0 7 21H17A2 2 0 0 0 19 19V14", default_stroke: 2.0 },
    // 27: Download
    BuiltinIconSpec { path: "M12 3V15M8 11L12 15L16 11M4 17V19A2 2 0 0 0 6 21H18A2 2 0 0 0 20 19V17", default_stroke: 2.0 },
    // 28: Upload
    BuiltinIconSpec { path: "M12 15V3M8 7L12 3L16 7M4 17V19A2 2 0 0 0 6 21H18A2 2 0 0 0 20 19V17", default_stroke: 2.0 },
    // 29: Refresh
    BuiltinIconSpec { path: "M20 11A8 8 0 1 0 18.3 16.5M20 4V11H13", default_stroke: 2.0 },
    // 30: Undo
    BuiltinIconSpec { path: "M9 7L4 12L9 17M4 12H15A5 5 0 0 1 15 22H12", default_stroke: 2.0 },
    // 31: Redo
    BuiltinIconSpec { path: "M15 7L20 12L15 17M20 12H9A5 5 0 0 0 9 22H12", default_stroke: 2.0 },
    // 32: Save
    BuiltinIconSpec { path: "M5 3H16L21 8V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3ZM7 3V9H15V3M7 21V14H17V21", default_stroke: 2.0 },
    // 33: Sliders
    BuiltinIconSpec { path: "M4 6H20M4 12H20M4 18H20M9 4V8M15 10V14M11 16V20", default_stroke: 2.0 },
    // 34: Settings
    BuiltinIconSpec { path: "M12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9ZM12 2V5M12 19V22M4.9 4.9L7.1 7.1M16.9 16.9L19.1 19.1M2 12H5M19 12H22M4.9 19.1L7.1 16.9M16.9 7.1L19.1 4.9", default_stroke: 2.0 },
    // 35: Lock
    BuiltinIconSpec { path: "M6 11H18A2 2 0 0 1 20 13V19A2 2 0 0 1 18 21H6A2 2 0 0 1 4 19V13A2 2 0 0 1 6 11ZM8 11V7A4 4 0 0 1 16 7V11", default_stroke: 2.0 },
    // 36: Unlock
    BuiltinIconSpec { path: "M6 11H18A2 2 0 0 1 20 13V19A2 2 0 0 1 18 21H6A2 2 0 0 1 4 19V13A2 2 0 0 1 6 11ZM8 11V7A4 4 0 0 1 15.6 5.2", default_stroke: 2.0 },
    // 37: Eye
    BuiltinIconSpec { path: "M2 12C4.5 7 8 5 12 5C16 5 19.5 7 22 12C19.5 17 16 19 12 19C8 19 4.5 17 2 12ZM12 9A3 3 0 1 0 12 15A3 3 0 1 0 12 9Z", default_stroke: 2.0 },
    // 38: EyeOff
    BuiltinIconSpec { path: "M3 3L21 21M10.6 10.6A2.5 2.5 0 0 0 13.4 13.4M6.5 6.8C4.6 8.1 3.1 9.9 2 12C4.5 17 8 19 12 19C14.1 19 16 18.4 17.6 17.3M9.9 5.3C10.6 5.1 11.3 5 12 5C16 5 19.5 7 22 12C21.3 13.4 20.5 14.6 19.5 15.6", default_stroke: 2.0 },
    // 39: Info
    BuiltinIconSpec { path: "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 11V16M12 8H12.01", default_stroke: 2.0 },
    // 40: Warning
    BuiltinIconSpec { path: "M12 3L22 20H2ZM12 9V14M12 17H12.01", default_stroke: 2.0 },
    // 41: Error
    BuiltinIconSpec { path: "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM15 9L9 15M9 9L15 15", default_stroke: 2.0 },
    // 42: CheckCircle
    BuiltinIconSpec { path: "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM8.5 12.5L11 15L15.5 9.5", default_stroke: 2.0 },
    // 43: HelpCircle
    BuiltinIconSpec { path: "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM9.5 9.5A2.5 2.5 0 0 1 14.5 10C14.5 11.8 12 12 12 14M12 17H12.01", default_stroke: 2.0 },
    // 44: Bell
    BuiltinIconSpec { path: "M6 10A6 6 0 0 1 18 10V15L20 17H4L6 15ZM10 20A2 2 0 0 0 14 20", default_stroke: 2.0 },
    // 45: Star
    BuiltinIconSpec { path: "M12 2.5L14.9 8.4L21.4 9.3L16.7 13.9L17.8 20.4L12 17.3L6.2 20.4L7.3 13.9L2.6 9.3L9.1 8.4Z", default_stroke: 2.0 },
    // 46: Heart
    BuiltinIconSpec { path: "M12 20.5L4.4 13.1A5.2 5.2 0 0 1 12 6.2A5.2 5.2 0 0 1 19.6 13.1Z", default_stroke: 2.0 },
    // 47: Bookmark
    BuiltinIconSpec { path: "M6 4A2 2 0 0 1 8 2H16A2 2 0 0 1 18 4V21L12 17L6 21Z", default_stroke: 2.0 },
    // 48: Calendar
    BuiltinIconSpec { path: "M5 5H19A2 2 0 0 1 21 7V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V7A2 2 0 0 1 5 5ZM8 2V6M16 2V6M3 10H21", default_stroke: 2.0 },
    // 49: Clock
    BuiltinIconSpec { path: "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 7V12L15.5 14", default_stroke: 2.0 },
    // 50: Folder
    BuiltinIconSpec { path: "M3 6A2 2 0 0 1 5 4H9.5L11.5 7H19A2 2 0 0 1 21 9V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18Z", default_stroke: 2.0 },
    // 51: File
    BuiltinIconSpec { path: "M6 3H14L19 8V19A2 2 0 0 1 17 21H6A2 2 0 0 1 4 19V5A2 2 0 0 1 6 3ZM14 3V8H19", default_stroke: 2.0 },
    // 52: Image
    BuiltinIconSpec { path: "M5 4H19A2 2 0 0 1 21 6V18A2 2 0 0 1 19 20H5A2 2 0 0 1 3 18V6A2 2 0 0 1 5 4ZM8.5 9A1.5 1.5 0 1 0 8.51 9ZM21 15L16 10L6 20", default_stroke: 2.0 },
    // 53: Camera
    BuiltinIconSpec { path: "M4 8H7L9 5H15L17 8H20A2 2 0 0 1 22 10V18A2 2 0 0 1 20 20H4A2 2 0 0 1 2 18V10A2 2 0 0 1 4 8ZM12 10.5A3.5 3.5 0 1 0 12 17.5A3.5 3.5 0 1 0 12 10.5Z", default_stroke: 2.0 },
    // 54: MapPin
    BuiltinIconSpec { path: "M12 21C12 21 19 14.8 19 9.5A7 7 0 1 0 5 9.5C5 14.8 12 21 12 21ZM12 7A2.5 2.5 0 1 0 12 12A2.5 2.5 0 1 0 12 7Z", default_stroke: 2.0 },
    // 55: Play
    BuiltinIconSpec { path: "M7 4.5L19.5 12L7 19.5Z", default_stroke: 0.0 },
    // 56: Pause
    BuiltinIconSpec { path: "M6 4H10V20H6ZM14 4H18V20H14Z", default_stroke: 0.0 },
];

/// Resolves a 1-based `RaviaIcon` identifier (`1..=56`) to its built-in monochrome SVG path spec.
#[must_use]
pub const fn lookup_builtin_icon(icon_id: u32) -> Option<BuiltinIconSpec> {
    if icon_id == 0 || (icon_id as usize) > BUILTIN_ICON_COUNT {
        return None;
    }
    Some(BUILTIN_ICONS[(icon_id - 1) as usize])
}
