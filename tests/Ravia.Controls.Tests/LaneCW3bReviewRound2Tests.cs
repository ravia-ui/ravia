using Xunit;

namespace Ravia.Controls.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3bReviewRound2Tests
{
    // B-M2: header equality includes the independent sort state; display indices stay excluded everywhere.
    [Fact]
    public void DataGridContexts_EqualitySemantics()
    {
        var header = new DataGridHeaderContext(-1, 2, DataGridRegion.ColumnHeader, false) { DisplayIndex = 2 };
        Assert.Equal(header, header with { DisplayIndex = 5 });
        Assert.Equal(header.GetHashCode(), (header with { DisplayIndex = 5 }).GetHashCode());
        Assert.NotEqual(header, header with { SortDirection = DataGridSortDirection.Ascending });
        Assert.NotEqual(header, header with { SortPriority = 1 });
        Assert.NotEqual(
            header with { SortDirection = DataGridSortDirection.Ascending, SortPriority = 1 },
            header with { SortDirection = DataGridSortDirection.Descending, SortPriority = 1 });
        Assert.NotEqual(header, header with { IsHighlighted = true });

        var cell = new DataGridCellContext(3, 1, true, false) { DisplayRowIndex = 3, DisplayColumnIndex = 1 };
        Assert.Equal(cell, cell with { DisplayRowIndex = 9, DisplayColumnIndex = 0 });
        Assert.Equal(cell.GetHashCode(), (cell with { DisplayRowIndex = 9 }).GetHashCode());
        Assert.NotEqual(cell, cell with { IsActiveCell = true });

        var evt = new DataGridCellEvent(3, 1, KeyModifiers.None) { DisplayRowIndex = 3, DisplayColumnIndex = 1 };
        Assert.Equal(evt, evt with { DisplayRowIndex = 7, DisplayColumnIndex = 4 });
        Assert.Equal(evt.GetHashCode(), (evt with { DisplayColumnIndex = 4 }).GetHashCode());
        Assert.NotEqual(evt, evt with { Modifiers = KeyModifiers.Shift });
    }
}
