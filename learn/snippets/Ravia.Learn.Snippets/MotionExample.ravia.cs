namespace Ravia.Learn.Snippets;

public partial class MotionExample
{
    private bool _loading;
    private bool _expanded = true;

    private void ToggleLoading()
    {
        _loading = !_loading;
        _expanded = !_expanded;
        StateHasChanged();
    }
}
