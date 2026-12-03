namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn example exercising CSS Grid, monochrome <c>&lt;Icon&gt;</c>,
/// SDF <c>ripple</c>, <c>&lt;AnimatedPresence&gt;</c>, and multi-line <c>&lt;TextArea&gt;</c>.
/// </summary>
public partial class M4b1PrimitivesExample
{
    private bool _showComposer = true;
    private string _notes = string.Empty;
    private int _closedCount;

    private void ToggleComposer()
    {
        _showComposer = !_showComposer;
        StateHasChanged();
    }

    private void HandleComposerClosed()
    {
        _closedCount++;
        StateHasChanged();
    }

    private void HandleSubmit()
    {
        _showComposer = false;
        StateHasChanged();
    }
}
