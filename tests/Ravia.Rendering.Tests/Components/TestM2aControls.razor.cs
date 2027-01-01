namespace Ravia.Rendering.Tests.Components;

/// <summary>Code-behind for compiled M2a controls integration test component.</summary>
public partial class TestM2aControls
{
    private readonly int[] _rows = Enumerable.Range(0, 500).ToArray();
    private readonly uint _searchKey = 101u;
    private bool _menuOpen;
    private int _resetKey;

    public int InputEvents { get; private set; }
    public int SubmitEvents { get; private set; }
    public int OptionClicks { get; private set; }
    public int CloseEvents { get; private set; }
    public bool IsMenuOpen => _menuOpen;

    public string CurrentSearchText => GetInputText(_searchKey);

    private void HandleInput(in UiEvent e)
    {
        _ = e;
        InputEvents++;
        _resetKey++;
        StateHasChanged();
    }

    private void HandleSubmit()
    {
        SubmitEvents++;
        StateHasChanged();
    }

    private void TogglePopover()
    {
        _menuOpen = !_menuOpen;
        StateHasChanged();
    }

    private void ClosePopover()
    {
        _menuOpen = false;
        CloseEvents++;
        StateHasChanged();
    }

    private void PickOption()
    {
        OptionClicks++;
        _menuOpen = false;
        StateHasChanged();
    }
}
