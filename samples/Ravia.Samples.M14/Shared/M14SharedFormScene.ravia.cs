namespace Ravia.Samples.M14.Shared;

/// <summary>
/// Shared <c>M14</c> <c>SW3</c> benchmark form combining static layout, clipped rounded image,
/// interactive typing, and a 1,000-row virtualized scrolling list.
/// </summary>
public partial class M14SharedFormScene : RaviaComponent
{
    private static readonly int[] s_rows = CreateRows();
    private string _noteText = "Hello M14 CPU fallback";
    private int _submitCount;

    private static int[] CreateRows()
    {
        var rows = new int[1000];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = i + 1;
        }

        return rows;
    }

    private string StatusText => _submitCount == 0 ? "Ready" : "Submitted";

    private void HandleSubmit()
    {
        _submitCount++;
        StateHasChanged();
    }

    private void HandleReset()
    {
        _noteText = string.Empty;
        _submitCount = 0;
        StateHasChanged();
    }
}
