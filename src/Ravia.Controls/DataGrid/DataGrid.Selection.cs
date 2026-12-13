using System.Text;

namespace Ravia.Controls;

/// <summary>
/// D10 index contract for selection: the two corners are stored as <b>data</b>-cell identities (they follow records
/// through sorting, column reordering and <see cref="SortVersion"/> bumps) and the selected set is always the
/// <b>display</b>-space rectangle spanned by the corners' current display positions. Selections spanning every row
/// (column select) or every column (row select / select-all) are re-expanded after each permutation change.
/// </summary>
public sealed partial class DataGrid
{
    private bool _selectionSpansAllRows;
    private bool _selectionSpansAllCols;
    private int _selectionRowOrderVersion;
    private int _selectionColOrderVersion;

    /// <summary>
    /// Returns <c>true</c> when data cell (<paramref name="dataRow"/>, <paramref name="dataColumn"/>) lies inside the
    /// display-space selection rectangle (correct under any sort / column order).
    /// </summary>
    public bool IsCellSelected(int dataRow, int dataColumn)
    {
        if (_selection.IsEmpty)
        {
            return false;
        }

        EnsurePermutationsForQuery();
        GetDisplaySelectionRect(out int minR, out int maxR, out int minC, out int maxC);
        int r = DisplayRowOf(dataRow);
        int c = DisplayColOf(dataColumn);
        return r >= minR && r <= maxR && c >= minC && c <= maxC;
    }

    /// <summary>Formats the display-space selection rectangle as tab-separated values (<c>\t</c> columns, <c>\n</c> rows) of data cells.</summary>
    public string FormatSelectionAsTsv()
    {
        if (_selection.IsEmpty || CellTextProvider is not { } provider)
        {
            return string.Empty;
        }

        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        if (rows == 0 || cols == 0)
        {
            return string.Empty;
        }

        EnsurePermutationsForQuery();
        GetDisplaySelectionRect(out int minR, out int maxR, out int minC, out int maxC);
        _tsvBuilder ??= new StringBuilder(256);
        _tsvBuilder.Clear();
        for (int r = minR; r <= maxR; r++)
        {
            if (r > minR)
            {
                _tsvBuilder.Append('\n');
            }

            int dataRow = DataRowAt(r);
            for (int c = minC; c <= maxC; c++)
            {
                if (c > minC)
                {
                    _tsvBuilder.Append('\t');
                }

                string? raw = provider.GetCellText(dataRow, DataColAt(c));
                if (!string.IsNullOrEmpty(raw))
                {
                    AppendSanitizedTsvCell(_tsvBuilder, raw);
                }
            }
        }

        return _tsvBuilder.ToString();
    }

    /// <summary>Display-space rectangle spanned by the selection corners (clamped; requires a non-empty selection).</summary>
    private void GetDisplaySelectionRect(out int minR, out int maxR, out int minC, out int maxC)
    {
        int rows = Math.Max(1, SafeRowCount);
        int cols = Math.Max(1, SafeColumnCount);
        int ar = Math.Clamp(DisplayRowOf(_selection.Anchor.RowIndex), 0, rows - 1);
        int br = Math.Clamp(DisplayRowOf(_selection.Active.RowIndex), 0, rows - 1);
        int ac = Math.Clamp(DisplayColOf(_selection.Anchor.ColumnIndex), 0, cols - 1);
        int bc = Math.Clamp(DisplayColOf(_selection.Active.ColumnIndex), 0, cols - 1);
        minR = Math.Min(ar, br);
        maxR = Math.Max(ar, br);
        minC = Math.Min(ac, bc);
        maxC = Math.Max(ac, bc);
    }

    /// <summary>Display position of the active (cursor) corner, or (0, 0) when empty.</summary>
    private void GetActiveDisplayCell(out int row, out int col)
    {
        if (_selection.IsEmpty)
        {
            row = 0;
            col = 0;
            return;
        }

        row = DisplayRowOf(_selection.Active.RowIndex);
        col = DisplayColOf(_selection.Active.ColumnIndex);
    }

    /// <summary>Converts a display-space (anchor, active) pair to data identities.</summary>
    private DataGridCellRange FromDisplay(int anchorRow, int anchorCol, int activeRow, int activeCol) =>
        new(new DataGridCell(DataRowAt(anchorRow), DataColAt(anchorCol)), new DataGridCell(DataRowAt(activeRow), DataColAt(activeCol)));

    private void UpdateSelectionExtentFlags()
    {
        if (_selection.IsEmpty)
        {
            _selectionSpansAllRows = false;
            _selectionSpansAllCols = false;
            return;
        }

        GetDisplaySelectionRect(out int minR, out int maxR, out int minC, out int maxC);
        _selectionSpansAllRows = minR == 0 && maxR == SafeRowCount - 1 && SafeRowCount > 1;
        _selectionSpansAllCols = minC == 0 && maxC == SafeColumnCount - 1 && SafeColumnCount > 1;
        _selectionRowOrderVersion = _rowOrderVersion;
        _selectionColOrderVersion = _colOrderVersion;
    }

    /// <summary>After a permutation change, re-expands full-row / full-column selections to the full display extent.</summary>
    private void ReexpandSelectionAfterPermutation()
    {
        if (_selection.IsEmpty ||
            (_selectionRowOrderVersion == _rowOrderVersion && _selectionColOrderVersion == _colOrderVersion))
        {
            return;
        }

        _selectionRowOrderVersion = _rowOrderVersion;
        _selectionColOrderVersion = _colOrderVersion;
        if (!_selectionSpansAllRows && !_selectionSpansAllCols)
        {
            return;
        }

        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        if (rows == 0 || cols == 0)
        {
            return;
        }

        int ar = DisplayRowOf(_selection.Anchor.RowIndex);
        int br = DisplayRowOf(_selection.Active.RowIndex);
        int ac = DisplayColOf(_selection.Anchor.ColumnIndex);
        int bc = DisplayColOf(_selection.Active.ColumnIndex);
        if (_selectionSpansAllRows)
        {
            bool anchorTop = ar <= br;
            ar = anchorTop ? 0 : rows - 1;
            br = anchorTop ? rows - 1 : 0;
        }

        if (_selectionSpansAllCols)
        {
            bool anchorLeft = ac <= bc;
            ac = anchorLeft ? 0 : cols - 1;
            bc = anchorLeft ? cols - 1 : 0;
        }

        DataGridCellRange next = FromDisplay(ar, ac, br, bc);
        if (next != _selection)
        {
            _selection = next;
            if (_inRender)
            {
                // Raised from the post-frame drain: SelectionChanged never runs re-entrantly mid-render.
                _deferredSelectionChanged = true;
            }
            else
            {
                SelectionChanged.Invoke(next);
            }
        }
    }

    private void EnsurePermutationsForQuery()
    {
        int cols = SafeColumnCount;
        if (cols > 0)
        {
            EnsureColumnOrder(cols);
        }

        if (EnsureRowOrder())
        {
            OnRowOrderChanged();
        }
    }
}
