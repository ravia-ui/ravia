namespace Ravia.Controls;

/// <summary>
/// Immutable navigation destination descriptor rendered by <see cref="AdaptiveScaffold"/> across
/// Compact Bottom Bar, Medium Navigation Rail, and Expanded Sidebar layouts.
/// </summary>
/// <param name="Id">Stable semantic identifier for this destination.</param>
/// <param name="Label">Visible label text.</param>
/// <param name="Icon">Default monochrome icon.</param>
/// <param name="SelectedIcon">Optional alternate icon displayed when selected.</param>
/// <param name="BadgeCount">Optional unread/notification badge count (<c>&lt;= 0</c> hides badge).</param>
public readonly record struct AdaptiveDestination(
    string Id,
    string Label,
    RaviaIcon Icon,
    RaviaIcon? SelectedIcon = null,
    int BadgeCount = 0);
