namespace Ravia.Samples.M2a;

/// <summary>Zero-GC value-type sample row model with variable single-line and two-line height.</summary>
public readonly record struct DemoRow(int Id, bool HasNotes)
{
    /// <summary>Generates a deterministic list of variable-height sample rows without per-row heap strings.</summary>
    public static List<DemoRow> CreateSampleRows(int count)
    {
        var list = new List<DemoRow>(count);
        for (int i = 1; i <= count; i++)
        {
            list.Add(new DemoRow(i, i % 3 == 0));
        }

        return list;
    }

    /// <summary>Checks whether this row matches the case-insensitive filter query without allocating strings.</summary>
    public bool MatchesFilter(string filter)
    {
        if (string.IsNullOrEmpty(filter))
        {
            return true;
        }

        Span<char> buf = stackalloc char[48];
        if (!buf.TryWrite($"Item #{Id:D4} — Ravia GPU Control", out int written))
        {
            return false;
        }

        return buf[..written].Contains(filter.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Root showcase component for Milestone 2a interactive controls.</summary>
public partial class App
{
    private const uint _searchKey = 100u;
    private readonly List<DemoRow> _allRows = DemoRow.CreateSampleRows(5_000);
    private readonly List<DemoRow> _visibleRows = new(5_000);
    private string _filter = string.Empty;
    private int _filterVersion;
    private bool _filtersOpen;
    private bool _showBidiShowcase;

    private string HeaderHint => _showBidiShowcase
        ? "M7a.2 Live Showcase: UAX #9 BiDi, RTL Layout & Per-Side Borders"
        : "M2a Interactive Controls (Press T outside input to swap Light/Dark)";

    /// <inheritdoc />
    protected override void OnInitialized() => RebuildVisibleRows();

    private void ShowVirtualList()
    {
        if (!_showBidiShowcase)
        {
            return;
        }

        _showBidiShowcase = false;
        StateHasChanged();
    }

    private void ShowBidiShowcase()
    {
        if (_showBidiShowcase)
        {
            return;
        }

        _showBidiShowcase = true;
        StateHasChanged();
    }

    private void HandleFilterInput(in UiEvent e)
    {
        _filter = GetInputText(in e);
        _filterVersion++;
        RebuildVisibleRows();
        StateHasChanged();
    }

    private void HandleFilterSubmit() => StateHasChanged();

    private void ToggleFilterPopover()
    {
        _filtersOpen = !_filtersOpen;
        StateHasChanged();
    }

    private void CloseFilterPopover()
    {
        _filtersOpen = false;
        StateHasChanged();
    }

    private void ClearFilter()
    {
        _filter = string.Empty;
        _filterVersion++;
        _filtersOpen = false;
        RebuildVisibleRows();
        StateHasChanged();
    }

    private void RebuildVisibleRows()
    {
        _visibleRows.Clear();
        for (int i = 0; i < _allRows.Count; i++)
        {
            if (_allRows[i].MatchesFilter(_filter))
            {
                _visibleRows.Add(_allRows[i]);
            }
        }
    }
}
