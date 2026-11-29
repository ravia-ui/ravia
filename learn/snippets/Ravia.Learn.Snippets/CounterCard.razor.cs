namespace Ravia.Learn.Snippets;

public sealed partial class CounterCard : RaviaComponent
{
    private int _count;

    private void Increment()
    {
        _count++;
        StateHasChanged();
    }

    private void Reset()
    {
        _count = 0;
        StateHasChanged();
    }
}
