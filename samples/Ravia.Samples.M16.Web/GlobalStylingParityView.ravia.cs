namespace Ravia.Samples.M16.Web;

/// <summary>
/// One page that uses every kind of <c>M16</c> styling input: global rules, local classes, variants, scopes,
/// opt-out, explicit clears, public classes, parts, and controls from a separately compiled library.
/// </summary>
public sealed partial class GlobalStylingParityView : RaviaComponent
{
    private double _level = 64.0;

    /// <summary>Raised when the local <c>Button</c> or the local <c>Acme/Button</c> is clicked.</summary>
    [Parameter]
    public RaviaCallback OnIncrement { get; set; }

    /// <summary>Current slider value.</summary>
    public double Level => _level;

    private void NotifyIncrement() => OnIncrement.Invoke();

    private void OnLevelChanged(double value)
    {
        _level = value;
        StateHasChanged();
    }
}
