namespace Ravia.Controls;

/// <summary>
/// Immutable tab descriptor rendered by <see cref="TabBar"/>, <see cref="TabView"/>, and <see cref="Tabs"/>.
/// </summary>
/// <param name="Id">Stable string identifier synchronized with <c>SelectedId</c>.</param>
/// <param name="Label">Visible tab label.</param>
/// <param name="Icon">Optional leading monochrome icon.</param>
/// <param name="BadgeCount">Optional numeric badge formatted with zero GC allocation.</param>
/// <param name="BadgeText">Optional short text badge (used when <paramref name="BadgeCount"/> is <c>null</c>).</param>
/// <param name="IsDisabled">When <c>true</c>, the tab cannot be selected or focused and is skipped by keyboard and swipe navigation.</param>
public readonly record struct TabItem(
    string Id,
    string Label,
    RaviaIcon? Icon = null,
    int? BadgeCount = null,
    string? BadgeText = null,
    bool IsDisabled = false);

/// <summary>Visual indicator style for <see cref="TabBar"/> and <see cref="Tabs"/>.</summary>
public enum TabBarVariant : byte
{
    /// <summary>Bottom accent underline indicator sliding beneath the active tab.</summary>
    Underline = 0,

    /// <summary>Elevated pill surface sliding behind the active tab.</summary>
    Pill = 1,
}

/// <summary>Placement of the <see cref="TabBar"/> relative to <see cref="TabView"/> inside <see cref="Tabs"/>.</summary>
public enum TabPosition : byte
{
    /// <summary>Renders <see cref="TabBar"/> above <see cref="TabView"/> (default).</summary>
    Top = 0,

    /// <summary>Renders <see cref="TabBar"/> below <see cref="TabView"/>.</summary>
    Bottom = 1,
}

/// <summary>
/// Zero-GC internal coordinator linking live finger swipe progress from <see cref="TabView"/> to
/// <see cref="TabBar"/> inside a composite <see cref="Tabs"/> control without delegate allocations.
/// </summary>
internal sealed class TabSwipeLink
{
    private TabBar? _tabBar;

    public float? LiveProgress { get; private set; }

    public void AttachTabBar(TabBar tabBar)
    {
        _tabBar = tabBar;
    }

    public void UpdateProgress(float? progress)
    {
        bool changed = LiveProgress.HasValue != progress.HasValue ||
            (progress.HasValue && MathF.Abs(LiveProgress!.Value - progress.Value) > 0.001f);
        LiveProgress = progress;
        if (changed)
        {
            _tabBar?.NotifySwipeProgressChanged();
        }
    }
}
