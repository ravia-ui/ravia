namespace Ravia.Bridge;

/// <summary>
/// NativeAOT-safe desktop application menu bar capability (e.g., macOS <c>NSApplication.mainMenu</c>).
/// </summary>
/// <remarks>
/// On macOS, the host automatically synthesizes the required bold Application menu at index <c>0</c>
/// (including <c>Quit Cmd+Q</c>) ahead of caller-supplied <see cref="MenuSection"/>s.
/// </remarks>
public interface IMenuBar
{
    /// <summary>True when a native application menu bar is supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Raised on the UI thread whenever any action item is activated, carrying its <see cref="MenuItem.Id"/>.</summary>
    event Action<string>? ItemInvoked;

    /// <summary>Replaces the active top-level menu bar sections.</summary>
    /// <param name="sections">Ordered top-level sections (e.g., <c>File</c>, <c>Edit</c>, <c>View</c>).</param>
    void SetMenus(IReadOnlyList<MenuSection> sections);

    /// <summary>Clears caller-supplied menu sections (restoring default platform menus).</summary>
    void Clear();
}
