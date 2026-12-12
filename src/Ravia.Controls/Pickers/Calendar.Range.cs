namespace Ravia.Controls;

public sealed partial class Calendar
{
    /// <summary>Optional inclusive start date for range-highlight rendering (normalized automatically against <see cref="RangeEnd"/>).</summary>
    [Parameter]
    public DateOnly? RangeStart { get; set; }

    /// <summary>Optional inclusive end date for range-highlight rendering (normalized automatically against <see cref="RangeStart"/>).</summary>
    [Parameter]
    public DateOnly? RangeEnd { get; set; }

    /// <summary>
    /// Optional anchor start date active after Click 1 in <see cref="DateRangePicker"/>; when combined with
    /// <see cref="RangeMaxSpanDays"/> <c>&gt; 0</c>, disables dates outside <c>[anchor - (maxSpan - 1), anchor + (maxSpan - 1)]</c>.
    /// </summary>
    [Parameter]
    public DateOnly? RangeDisableOutsideStart { get; set; }

    /// <summary>Optional inclusive maximum range length in days (<c>&lt;= 0</c> = unlimited).</summary>
    [Parameter]
    public int RangeMaxSpanDays { get; set; }

    /// <summary>Optional zero-GC callback invoked when a selectable day cell is hovered or unhovered (used for live range previews).</summary>
    [Parameter]
    public RaviaCallback<DateOnly?> DayHovered { get; set; }

    private bool IsAllowedByRangeSpan(DateOnly date)
    {
        if (!RangeDisableOutsideStart.HasValue || RangeMaxSpanDays <= 0)
        {
            return true;
        }

        int maxDelta = RangeMaxSpanDays - 1;
        int delta = Math.Abs(date.DayNumber - RangeDisableOutsideStart.Value.DayNumber);
        return delta <= maxDelta;
    }

    private void ResolveDayCellVisuals(
        DateOnly date,
        bool isSelected,
        bool isToday,
        bool isAllowed,
        bool inMonth,
        bool hovered,
        bool focused,
        out ThemeColorId bg,
        out ThemeColorId fg,
        out float borderW,
        out ColorToken borderColor,
        out bool emphasizeWeight)
    {
        if (RangeStart.HasValue || RangeEnd.HasValue)
        {
            DateOnly lo;
            DateOnly hi;
            bool hasBoth = RangeStart.HasValue && RangeEnd.HasValue;
            if (hasBoth)
            {
                lo = RangeStart!.Value <= RangeEnd!.Value ? RangeStart.Value : RangeEnd.Value;
                hi = RangeStart.Value <= RangeEnd.Value ? RangeEnd.Value : RangeStart.Value;
            }
            else
            {
                lo = hi = RangeStart ?? RangeEnd!.Value;
            }

            bool isEndpoint = date == lo || date == hi;
            bool isInRange = hasBoth && date > lo && date < hi;

            if (isEndpoint)
            {
                // WCAG AA >= 4.5:1 verified endpoint tokens in both Light and Dark themes.
                bg = ThemeColorId.BadgeBackground;
                fg = ThemeColorId.BadgeText;
                borderW = focused ? 2f : 1.5f;
                borderColor = ColorToken.FromTheme(focused ? ThemeColorId.FocusRing : ThemeColorId.BadgeBorder);
                emphasizeWeight = true;
                return;
            }

            if (isInRange)
            {
                bg = ThemeColorId.AccentMuted;
                fg = isAllowed ? ThemeColorId.TextPrimary : ThemeColorId.TextSecondary;
                borderW = focused ? 2f : (isToday ? 1.5f : 0f);
                borderColor = focused
                    ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                    : isToday
                        ? ColorToken.FromTheme(ThemeColorId.Accent)
                        : ColorToken.Transparent;
                emphasizeWeight = isToday;
                return;
            }
        }

        bg = isSelected
            ? ThemeColorId.BadgeBackground
            : hovered
                ? ThemeColorId.SurfaceHover
                : ThemeColorId.Transparent;

        fg = !isAllowed
            ? ThemeColorId.TextSecondary
            : isSelected
                ? ThemeColorId.BadgeText
                : inMonth
                    ? ThemeColorId.TextPrimary
                    : ThemeColorId.TextSecondary;

        borderW = focused
            ? 2f
            : isSelected
                ? 1.5f
                : isToday
                    ? 1.5f
                    : 0f;
        borderColor = focused
            ? ColorToken.FromTheme(ThemeColorId.FocusRing)
            : isSelected
                ? ColorToken.FromTheme(ThemeColorId.BadgeBorder)
                : isToday
                    ? ColorToken.FromTheme(ThemeColorId.Accent)
                    : ColorToken.Transparent;
        emphasizeWeight = isSelected || isToday;
    }
}
