namespace Ravia.Bridge;

/// <summary>
/// Visual and visibility configuration for a desktop system tray / status bar icon.
/// </summary>
/// <param name="Title">Optional short text label displayed alongside or instead of the icon.</param>
/// <param name="Tooltip">Optional hover tooltip text.</param>
/// <param name="IconPngBytes">Optional PNG-encoded icon bytes (rendered at 18×18 pt on macOS status bar).</param>
/// <param name="IsTemplateImage">When <c>true</c> (default), marks the macOS icon as an adaptive light/dark template image.</param>
/// <param name="IsVisible">When <c>true</c> (default), shows the tray icon; when <c>false</c>, hides it.</param>
public readonly record struct TrayIconState(
    string? Title = null,
    string? Tooltip = null,
    ReadOnlyMemory<byte> IconPngBytes = default,
    bool IsTemplateImage = true,
    bool IsVisible = true);

/// <summary>
/// NativeAOT-safe desktop system tray / menu-bar status item capability (e.g., macOS <c>NSStatusItem</c>).
/// </summary>
/// <remarks>
/// Implementations allocate OS status bar resources strictly lazily on the first call to
/// <see cref="SetState"/> (with <see cref="TrayIconState.IsVisible"/> set) or <see cref="SetMenu"/>.
/// </remarks>
public interface ITrayIcon : IDisposable
{
    /// <summary>True when desktop tray icons are supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>True while the tray icon is currently visible in the OS status bar.</summary>
    bool IsVisible { get; }

    /// <summary>Raised on the UI thread when the tray icon is clicked without an attached menu.</summary>
    event Action? Clicked;

    /// <summary>Raised on the UI thread when an item in the tray icon's menu is activated.</summary>
    event Action<string>? MenuItemInvoked;

    /// <summary>Updates the tray icon's title, tooltip, icon image, and visibility.</summary>
    void SetState(in TrayIconState state);

    /// <summary>Attaches or clears (<c>null</c>) the dropdown menu shown when clicking the tray icon.</summary>
    void SetMenu(IReadOnlyList<MenuItem>? items);

    /// <summary>Hides and releases the active OS tray icon.</summary>
    void Hide();
}
