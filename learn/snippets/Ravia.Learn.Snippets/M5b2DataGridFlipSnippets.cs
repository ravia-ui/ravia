using Ravia.Controls;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M5b.2 2D virtualized DataGrid and FLIP transition-layout motion.</summary>
public sealed class M5b2DataGridFlipSnippets : IDataGridCellTextProvider
{
    public string? GetCellText(int rowIndex, int columnIndex) =>
        $"R{rowIndex + 1}C{columnIndex + 1}";

    public static DataGridCellRange SelectHeaderRange(int rowCount, int columnIndex) =>
        new(new DataGridCell(0, columnIndex), new DataGridCell(rowCount - 1, columnIndex));

    public static FlipLayoutSpec BuildTimedFlipSpec() =>
        new(durationSeconds: 0.2f, curve: EasingCurve.EaseOut, useSpring: false);

    public static FlipLayoutSpec BuildDefaultSpringFlipSpec() =>
        FlipLayoutSpec.Default;
}
