namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>Row model for the 10,000-item virtualized DOM list in <see cref="WebDomParityShowcase"/>.</summary>
public readonly record struct ParityRowItem(int Id);

/// <summary>
/// Self-contained Lane B (<c>B6b</c>) showcase exercising responsive <see cref="ViewportInfo"/> cascades,
/// <see cref="AccessibilityPreferences"/> sync, Top-Layer <c>&lt;Popover&gt;</c> / pure-CSS <c>&lt;Tooltip&gt;</c>,
/// clickable <c>&lt;RichText&gt;</c> / <c>&lt;SelectionArea&gt;</c>, 10,000-item windowed DOM <c>&lt;Virtualize&gt;</c>,
/// wheel/contextmenu handlers, and typed HTML5 Drag &amp; Drop with 0 B steady-state GC.
/// </summary>
public partial class WebDomParityShowcase
{
    private readonly ParityRowItem[] _rows = CreateRows(10_000);
    private readonly string _dragItem = "task-1";
    private bool _popoverOpen;
    private int _wheelCount;
    private int _contextMenuCount;
    private int _spanClicks;
    private int _endReachedCount;
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;
    private string _dropStatus = "Drop here";

    [CascadingParameter]
    private ViewportInfo Viewport { get; set; }

    [CascadingParameter]
    private AccessibilityPreferences Prefs { get; set; }

    /// <summary>Current popover open state.</summary>
    public bool IsPopoverOpen => _popoverOpen;

    /// <summary>Number of wheel events observed on the root container.</summary>
    public int WheelCount => _wheelCount;

    /// <summary>Number of contextmenu events observed on the root container.</summary>
    public int ContextMenuCount => _contextMenuCount;

    /// <summary>Number of clicks on the interactive <c>&lt;Span OnClick&gt;</c>.</summary>
    public int SpanClicks => _spanClicks;

    /// <summary>Number of <c>OnEndReached</c> notifications observed on the virtualized scroll container.</summary>
    public int EndReachedCount => _endReachedCount;

    /// <summary>Current drop target status text.</summary>
    public string DropStatus => _dropStatus;

    /// <summary>Requests scrolling the virtualized list to ensure <paramref name="index"/> is visible.</summary>
    public void RequestEnsureVisible(int index)
    {
        _ensureVisibleIndex = index;
        _ensureVisibleKey++;
        StateHasChanged();
    }

    private string SizeClassLabel => Viewport.SizeClass switch
    {
        WindowSizeClass.Compact => "Compact",
        WindowSizeClass.Medium => "Medium",
        _ => "Expanded",
    };

    private string OrientationLabel => Viewport.Orientation == ViewportOrientation.Portrait ? "Portrait" : "Landscape";

    private string ModalityLabel => Viewport.InputModality == InputModality.Touch ? "Touch" : "Pointer";

    private string SchemeLabel => Prefs.SystemColorScheme == SystemColorScheme.Light ? "Light" : "Dark";

    private void TogglePopover()
    {
        _popoverOpen = !_popoverOpen;
        StateHasChanged();
    }

    private void ClosePopover()
    {
        if (_popoverOpen)
        {
            _popoverOpen = false;
            StateHasChanged();
        }
    }

    private void HandleWheel(in UiEvent e)
    {
        _ = e;
        _wheelCount++;
        StateHasChanged();
    }

    private void HandleContextMenu(in UiEvent e)
    {
        _ = e;
        _contextMenuCount++;
        StateHasChanged();
    }

    private void OnSpanClicked()
    {
        _spanClicks++;
        StateHasChanged();
    }

    private void HandleEndReached()
    {
        _endReachedCount++;
        StateHasChanged();
    }

    private bool CanAcceptTask(string payload) =>
        payload.StartsWith("task-", StringComparison.Ordinal);

    private void OnDropTask(string payload)
    {
        _dropStatus = "Dropped: " + payload;
        StateHasChanged();
    }

    private static ParityRowItem[] CreateRows(int count)
    {
        var arr = new ParityRowItem[count];
        for (int i = 0; i < count; i++)
        {
            arr[i] = new ParityRowItem(i);
        }

        return arr;
    }
}
