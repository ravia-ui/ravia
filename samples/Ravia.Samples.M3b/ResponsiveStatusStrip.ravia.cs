namespace Ravia.Samples.M3b;

internal sealed class StatusStripViewModel : RaviaObservable
{
    private int _selectedPreset = 1;

    public int SelectedPreset
    {
        get => _selectedPreset;
        set => SetField(ref _selectedPreset, value);
    }
}

/// <summary>
/// Responsive status strip exercising M4a.1 reactive observables, cascading viewport info,
/// <c>&lt;LayoutBox&gt;</c>, responsive breakpoints, dynamic <c>Style</c>, and captured-key lambdas.
/// </summary>
public partial class ResponsiveStatusStrip
{
    private static readonly int[] _presets = [1, 2];
    private readonly StatusStripViewModel _vm = new();
    private StatusStripViewModel? _observedVm;
    private StyleOverride _accentStyle = StyleOverride.Empty.WithBorderWidth(1f);
    private bool _syncing;
    private bool _showNotes;
    private string _notes = string.Empty;
    private int _notesClosedCount;

    /// <summary>Cascaded adaptive viewport metadata automatically supplied by the host.</summary>
    [CascadingParameter]
    public ViewportInfo Viewport { get; set; }

    /// <summary>Named cascading sample mode label.</summary>
    [CascadingParameter(Name = "SampleMode")]
    public string ModeLabel { get; set; } = string.Empty;

    private string SizeClassLabel => Viewport.SizeClass switch
    {
        WindowSizeClass.Compact => "Compact",
        WindowSizeClass.Medium => "Medium",
        _ => "Expanded",
    };

    private string ModalityLabel => Viewport.InputModality == InputModality.Touch ? "Touch" : "Pointer";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedVm, _vm);
    }

    private void SelectPreset(int preset)
    {
        _vm.SelectedPreset = preset;
    }

    private void ToggleSync()
    {
        _syncing = !_syncing;
        StateHasChanged();
    }

    private void ToggleNotes()
    {
        _showNotes = !_showNotes;
        StateHasChanged();
    }

    private void HandleNotesClosed()
    {
        _notesClosedCount++;
        StateHasChanged();
    }
}
