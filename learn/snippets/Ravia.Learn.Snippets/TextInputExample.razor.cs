namespace Ravia.Learn.Snippets;

public sealed partial class TextInputExample : RaviaComponent
{
    private const uint _searchKey = 100u;
    private const uint _passwordKey = 101u;

    private string _query = string.Empty;
    private int _passwordByteLength;

    private void HandleSearchInput(in UiEvent e)
    {
        // Fires on committed text / IME commit (never on intermediate IME preedit syllables).
        _query = GetInputText(in e);
        StateHasChanged();
    }

    private void HandlePasswordChange(in UiEvent e)
    {
        // Zero-GC read directly from the unmanaged UTF-8 editing buffer.
        if (TryGetInputUtf8(in e, out ReadOnlySpan<byte> utf8))
        {
            _passwordByteLength = utf8.Length;
            StateHasChanged();
        }
    }

    private void HandleSubmit() => StateHasChanged();
}
