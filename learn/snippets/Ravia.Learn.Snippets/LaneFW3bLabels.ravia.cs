using Ravia.Three;

namespace Ravia.Learn.Snippets;

#region LabelCode
public partial class LaneFW3bLabels
{
    private bool _pumpOpen = true;

    private void TogglePump(ThreePointerEvent e)
    {
        e.StopPropagation();
        _pumpOpen = !_pumpOpen;
        StateHasChanged();
    }

    private void HidePump()
    {
        _pumpOpen = false;
        StateHasChanged();
    }
}
#endregion
