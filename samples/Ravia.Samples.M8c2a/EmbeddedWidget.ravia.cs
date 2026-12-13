namespace Ravia.Samples.M8c2a;

/// <summary>Compact interactive widget rendered inside a native AppKit <c>NSWindow</c> via <c>--embedded-view</c>.</summary>
public partial class EmbeddedWidget
{
    private int _count;
    private string _note = string.Empty;

    private void Increment()
    {
        _count++;
        StateHasChanged();
    }

    private void Reset()
    {
        _count = 0;
        _note = string.Empty;
        StateHasChanged();
    }
}
