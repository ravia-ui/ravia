namespace Ravia.Learn.Snippets;

public sealed partial class OverlaysExample : RaviaComponent
{
    private bool _menuOpen;

    private void ToggleMenu()
    {
        _menuOpen = !_menuOpen;
        StateHasChanged();
    }

    private void CloseMenu()
    {
        _menuOpen = false;
        StateHasChanged();
    }
}
