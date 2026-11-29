namespace Ravia.Learn.Snippets;

public partial class AccessibilityExample
{
    private string _displayName = "Ada";

    private void HandleNameInput(in UiEvent e)
    {
        _displayName = GetInputText(in e);
        StateHasChanged();
    }

    private void HandleSave()
    {
        StateHasChanged();
    }
}
