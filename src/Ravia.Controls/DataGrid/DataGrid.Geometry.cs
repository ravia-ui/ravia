namespace Ravia.Controls;

public sealed partial class DataGrid
{
    private const float EdgeAutoScrollZonePt = 32f;
    private const float MaxEdgeAutoScrollSpeedPtPerSec = 480f;
    private const float MinCellDimensionPt = 16f;

    private float[] _colLefts = new float[17];
    private int _cachedColCount = -1;
    private float _cachedDefaultColWidth = -1f;

    /// <summary>Total scrollable width across all <c>0..ColumnCount-1</c> data columns.</summary>
    private float TotalScrollableWidth =>
        _cachedColCount > 0 ? _colLefts[_cachedColCount] : 0f;

    private float GetColumnLeft(int col) => _colLefts[col];

    private float GetColumnWidth(int col) => _colLefts[col + 1] - _colLefts[col];

    /// <summary>True when row geometry routes through <see cref="DataGridRowLayout"/> (Provided / Measured).</summary>
    private bool UsesRowLayout => _rowLayoutActive;

    /// <summary>Top content offset of display row <paramref name="displayRow"/>.</summary>
    private float RowTop(int displayRow) => UsesRowLayout ? _rowLayout.GetOffset(displayRow) : displayRow * SafeRowHeight;

    /// <summary>Height of display row <paramref name="displayRow"/>.</summary>
    private float RowHeightAt(int displayRow) => UsesRowLayout ? _rowLayout.GetHeight(displayRow) : SafeRowHeight;

    /// <summary>Total content height of <paramref name="rowCount"/> rows.</summary>
    private float TotalRowsHeight(int rowCount) => UsesRowLayout ? _rowLayout.TotalHeight : rowCount * SafeRowHeight;

    /// <summary>Display row containing content offset <paramref name="contentY"/> (clamped).</summary>
    private int RowAtY(float contentY, int rowCount)
    {
        if (rowCount <= 0)
        {
            return 0;
        }

        int row = UsesRowLayout ? _rowLayout.FindRow(contentY) : (int)MathF.Floor(MathF.Max(0f, contentY) / SafeRowHeight);
        return Math.Clamp(row, 0, rowCount - 1);
    }

    private void ComputeVisibleRowRange(
        float scrollY,
        float viewportHeight,
        int rowCount,
        int overscanRows,
        out int firstRow,
        out int lastRow)
    {
        if (rowCount <= 0)
        {
            firstRow = 0;
            lastRow = -1;
            return;
        }

        float vpH = viewportHeight > 0f ? viewportHeight : 600f;
        int rawFirst = RowAtY(MathF.Max(0f, scrollY), rowCount);
        int rawLast = RowAtY(MathF.Max(0f, scrollY + vpH), rowCount);
        firstRow = Math.Clamp(rawFirst - overscanRows, 0, rowCount - 1);
        lastRow = Math.Clamp(rawLast + overscanRows, 0, rowCount - 1);
    }

    private void ComputeVisibleColumnRange(
        float scrollX,
        float viewportWidth,
        int colCount,
        int overscanCols,
        out int firstCol,
        out int lastCol)
    {
        if (colCount <= 0)
        {
            firstCol = 0;
            lastCol = -1;
            return;
        }

        float vpW = viewportWidth > 0f ? viewportWidth : 800f;
        float left = MathF.Max(0f, scrollX);
        float right = left + vpW;
        int rawFirst = FindColumnAtX(left, colCount);
        int rawLast = FindColumnAtX(right, colCount);
        firstCol = Math.Clamp(rawFirst - overscanCols, 0, colCount - 1);
        lastCol = Math.Clamp(rawLast + overscanCols, 0, colCount - 1);
    }

    private int FindColumnAtX(float contentX, int colCount)
    {
        if (colCount <= 1 || contentX <= 0f)
        {
            return 0;
        }

        if (contentX >= _colLefts[colCount])
        {
            return colCount - 1;
        }

        int lo = 0;
        int hi = colCount - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (_colLefts[mid + 1] <= contentX)
            {
                lo = mid + 1;
            }
            else if (_colLefts[mid] > contentX)
            {
                hi = mid - 1;
            }
            else
            {
                return mid;
            }
        }

        return Math.Clamp(lo, 0, colCount - 1);
    }

    private bool TryHitTestBodyCell(
        float pointerX,
        float pointerY,
        in LayoutBox bodyBox,
        float scrollX,
        float scrollY,
        int rowCount,
        int colCount,
        bool clampToBounds,
        out int row,
        out int col)
    {
        if (rowCount <= 0 || colCount <= 0 || bodyBox.Width <= 0f || bodyBox.Height <= 0f)
        {
            row = -1;
            col = -1;
            return false;
        }

        float localX = pointerX - bodyBox.X;
        float localY = pointerY - bodyBox.Y;

        if (clampToBounds)
        {
            localX = Math.Clamp(localX, 0f, MathF.Max(0f, bodyBox.Width - 0.5f));
            localY = Math.Clamp(localY, 0f, MathF.Max(0f, bodyBox.Height - 0.5f));
        }
        else if (localX < 0f || localY < 0f || localX >= bodyBox.Width || localY >= bodyBox.Height)
        {
            row = -1;
            col = -1;
            return false;
        }

        float contentX = MathF.Max(0f, localX + scrollX);
        float contentY = MathF.Max(0f, localY + scrollY);

        if (!clampToBounds && (contentX >= TotalScrollableWidth || contentY >= TotalRowsHeight(rowCount)))
        {
            row = -1;
            col = -1;
            return false;
        }

        row = RowAtY(contentY, rowCount);
        col = FindColumnAtX(contentX, colCount);
        return true;
    }

    private bool TryHitTestColumnHeader(
        float pointerX,
        in LayoutBox bodyBox,
        float scrollX,
        int colCount,
        out int col)
    {
        if (colCount <= 0 || bodyBox.Width <= 0f)
        {
            col = -1;
            return false;
        }

        float localX = pointerX - bodyBox.X;
        if (localX < 0f || localX >= bodyBox.Width)
        {
            col = -1;
            return false;
        }

        float contentX = localX + scrollX;
        if (contentX < 0f || contentX >= TotalScrollableWidth)
        {
            col = -1;
            return false;
        }

        col = FindColumnAtX(contentX, colCount);
        return true;
    }

    private bool TryHitTestRowHeader(
        float pointerY,
        in LayoutBox bodyBox,
        float scrollY,
        int rowCount,
        out int row)
    {
        if (rowCount <= 0 || bodyBox.Height <= 0f)
        {
            row = -1;
            return false;
        }

        float localY = pointerY - bodyBox.Y;
        if (localY < 0f || localY >= bodyBox.Height)
        {
            row = -1;
            return false;
        }

        float contentY = localY + scrollY;
        if (contentY < 0f || contentY >= TotalRowsHeight(rowCount))
        {
            row = -1;
            return false;
        }

        row = RowAtY(contentY, rowCount);
        return true;
    }

    private void ComputeScrollIntoView(
        int row,
        int col,
        float currentScrollX,
        float currentScrollY,
        float viewportWidth,
        float viewportHeight,
        out float nextScrollX,
        out float nextScrollY)
    {
        nextScrollX = currentScrollX;
        nextScrollY = currentScrollY;

        if (viewportWidth > 0f && col >= 0 && col < _cachedColCount)
        {
            float colLeft = _colLefts[col];
            float colRight = _colLefts[col + 1];
            if (colLeft < currentScrollX)
            {
                nextScrollX = colLeft;
            }
            else if (colRight > currentScrollX + viewportWidth)
            {
                nextScrollX = MathF.Max(0f, colRight - viewportWidth);
            }
        }

        if (viewportHeight > 0f && row >= 0)
        {
            float rowTop = RowTop(row);
            float rowBottom = rowTop + RowHeightAt(row);
            if (rowTop < currentScrollY)
            {
                nextScrollY = rowTop;
            }
            else if (rowBottom > currentScrollY + viewportHeight)
            {
                nextScrollY = MathF.Max(0f, rowBottom - viewportHeight);
            }
        }
    }

    private static void ComputeEdgeAutoScrollVelocity(
        float pointerX,
        float pointerY,
        in LayoutBox bodyBox,
        out float velX,
        out float velY)
    {
        velX = 0f;
        velY = 0f;
        if (bodyBox.Width <= 0f || bodyBox.Height <= 0f)
        {
            return;
        }

        float leftEdge = bodyBox.X + EdgeAutoScrollZonePt;
        float rightEdge = (bodyBox.X + bodyBox.Width) - EdgeAutoScrollZonePt;
        float topEdge = bodyBox.Y + EdgeAutoScrollZonePt;
        float bottomEdge = (bodyBox.Y + bodyBox.Height) - EdgeAutoScrollZonePt;

        if (pointerX < leftEdge)
        {
            float t = Math.Clamp((leftEdge - pointerX) / EdgeAutoScrollZonePt, 0f, 1.5f);
            velX = -MathF.Min(MaxEdgeAutoScrollSpeedPtPerSec, MaxEdgeAutoScrollSpeedPtPerSec * t * t);
        }
        else if (pointerX > rightEdge)
        {
            float t = Math.Clamp((pointerX - rightEdge) / EdgeAutoScrollZonePt, 0f, 1.5f);
            velX = MathF.Min(MaxEdgeAutoScrollSpeedPtPerSec, MaxEdgeAutoScrollSpeedPtPerSec * t * t);
        }

        if (pointerY < topEdge)
        {
            float t = Math.Clamp((topEdge - pointerY) / EdgeAutoScrollZonePt, 0f, 1.5f);
            velY = -MathF.Min(MaxEdgeAutoScrollSpeedPtPerSec, MaxEdgeAutoScrollSpeedPtPerSec * t * t);
        }
        else if (pointerY > bottomEdge)
        {
            float t = Math.Clamp((pointerY - bottomEdge) / EdgeAutoScrollZonePt, 0f, 1.5f);
            velY = MathF.Min(MaxEdgeAutoScrollSpeedPtPerSec, MaxEdgeAutoScrollSpeedPtPerSec * t * t);
        }
    }
}
