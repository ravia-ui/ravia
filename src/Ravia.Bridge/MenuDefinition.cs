namespace Ravia.Bridge;

/// <summary>Modifier key bitflags for native menu keyboard shortcuts.</summary>
[Flags]
public enum MenuModifiers : byte
{
    /// <summary>No modifier keys.</summary>
    None = 0,

    /// <summary>Shift modifier.</summary>
    Shift = 1 << 0,

    /// <summary>Control modifier.</summary>
    Control = 1 << 1,

    /// <summary>Alt / Option modifier.</summary>
    Alt = 1 << 2,

    /// <summary>Command (macOS) / Primary shortcut modifier.</summary>
    Command = 1 << 3,
}

/// <summary>
/// Keyboard shortcut assigned to a native menu action item (e.g., <c>Cmd+O</c>).
/// </summary>
/// <param name="Key">Lowercase single key string (e.g., <c>"o"</c>, <c>"s"</c>, <c>","</c>).</param>
/// <param name="Modifiers">Modifier bitflags (defaults to <see cref="MenuModifiers.Command"/>).</param>
public readonly record struct MenuKeyEquivalent(string Key, MenuModifiers Modifiers = MenuModifiers.Command);

/// <summary>Discriminant identifying a <see cref="MenuItem"/> kind.</summary>
public enum MenuItemKind : byte
{
    /// <summary>Clickable action menu item.</summary>
    Action = 0,

    /// <summary>Horizontal menu separator line.</summary>
    Separator = 1,

    /// <summary>Nested submenu containing child items.</summary>
    Submenu = 2,
}

/// <summary>
/// Immutable declarative descriptor for a native menu item shared by <see cref="IMenuBar"/> and <see cref="ITrayIcon"/>.
/// </summary>
public sealed class MenuItem
{
    private MenuItem(
        MenuItemKind kind,
        string id,
        string title,
        Action? onClick,
        MenuKeyEquivalent? shortcut,
        bool isEnabled,
        bool isChecked,
        IReadOnlyList<MenuItem> children)
    {
        Kind = kind;
        Id = id;
        Title = title;
        OnClick = onClick;
        Shortcut = shortcut;
        IsEnabled = isEnabled;
        IsChecked = isChecked;
        Children = children;
    }

    /// <summary>Item kind (action, separator, or submenu).</summary>
    public MenuItemKind Kind { get; }

    /// <summary>Stable application-defined identifier emitted on invocation.</summary>
    public string Id { get; }

    /// <summary>Localized display title shown in the native OS menu.</summary>
    public string Title { get; }

    /// <summary>Optional direct UI-thread callback invoked when the item is activated.</summary>
    public Action? OnClick { get; }

    /// <summary>Optional keyboard shortcut displayed and bound by the OS menu.</summary>
    public MenuKeyEquivalent? Shortcut { get; }

    /// <summary>Whether the menu item is interactive.</summary>
    public bool IsEnabled { get; }

    /// <summary>Whether the menu item displays a checkmark state.</summary>
    public bool IsChecked { get; }

    /// <summary>Child menu items when <see cref="Kind"/> is <see cref="MenuItemKind.Submenu"/>.</summary>
    public IReadOnlyList<MenuItem> Children { get; }

    /// <summary>Creates a clickable action menu item.</summary>
    public static MenuItem Action(
        string id,
        string title,
        Action? onClick = null,
        MenuKeyEquivalent? shortcut = null,
        bool isEnabled = true,
        bool isChecked = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(title);
        return new MenuItem(
            MenuItemKind.Action,
            id,
            title,
            onClick,
            shortcut,
            isEnabled,
            isChecked,
            Array.Empty<MenuItem>());
    }

    /// <summary>Creates a native horizontal menu separator.</summary>
    public static MenuItem Separator() =>
        new(MenuItemKind.Separator, string.Empty, string.Empty, null, null, false, false, Array.Empty<MenuItem>());

    /// <summary>Creates a nested submenu containing <paramref name="items"/>.</summary>
    public static MenuItem Submenu(string title, params MenuItem[] items)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(items);
        return new MenuItem(
            MenuItemKind.Submenu,
            string.Empty,
            title,
            null,
            null,
            true,
            false,
            items);
    }
}

/// <summary>
/// Top-level native menu bar section (e.g., <c>File</c>, <c>Edit</c>, <c>View</c>).
/// </summary>
public sealed class MenuSection
{
    /// <summary>Creates a top-level menu bar section.</summary>
    /// <param name="title">Display title shown in the native OS menu bar.</param>
    /// <param name="items">Child menu items inside this section.</param>
    public MenuSection(string title, IReadOnlyList<MenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(items);
        Title = title;
        Items = items;
    }

    /// <summary>Top-level section title.</summary>
    public string Title { get; }

    /// <summary>Items inside this top-level section.</summary>
    public IReadOnlyList<MenuItem> Items { get; }
}
