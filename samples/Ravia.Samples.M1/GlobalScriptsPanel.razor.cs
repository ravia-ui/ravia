namespace Ravia.Samples.M1;

/// <summary>
/// Interactive global-scripts showcase panel mounted on demand in <see cref="App"/> so default
/// <c>M1 --smoke-check</c> startup emits pure ASCII (<c>0</c> OS fallback queries, <c>&lt; 35 MiB</c>
/// idle <c>phys_footprint</c>), while toggling it on renders CJK, Arabic, Hebrew, Cyrillic,
/// Devanagari, and Thai live with zero tofu.
/// </summary>
public partial class GlobalScriptsPanel
{
    private enum ScriptVariant
    {
        Regular = 0,
        Bold = 1,
        Italic = 2,
    }

    private ScriptVariant _variant = ScriptVariant.Regular;

    private void SelectRegular() => SetVariant(ScriptVariant.Regular);

    private void SelectBold() => SetVariant(ScriptVariant.Bold);

    private void SelectItalic() => SetVariant(ScriptVariant.Italic);

    private void SetVariant(ScriptVariant variant)
    {
        if (_variant == variant)
        {
            return;
        }

        _variant = variant;
        StateHasChanged();
    }
}
