namespace Ravia.Learn.Snippets;

public sealed class DemoStore : RaviaObservable
{
    private int _selectedId = 1;
    private bool _highlight;

    public int SelectedId
    {
        get => _selectedId;
        set => SetField(ref _selectedId, value);
    }

    public bool Highlight
    {
        get => _highlight;
        set => SetField(ref _highlight, value);
    }
}

public partial class ReactiveResponsiveExample
{
    private static readonly int[] _itemIds = [1, 2, 3];
    private readonly DemoStore _vm = new();
    private DemoStore? _observedStore;
    private string _filter = string.Empty;
    private StyleOverride _dynamicOverride = StyleOverride.Empty.WithBorderWidth(1f);

    [CascadingParameter]
    public ViewportInfo Viewport { get; set; }

    private string SizeClassLabel => Viewport.SizeClass switch
    {
        WindowSizeClass.Compact => "Compact",
        WindowSizeClass.Medium => "Medium",
        _ => "Expanded",
    };

    protected override void OnInitialized()
    {
        Observe(ref _observedStore, _vm);
    }

    private void SelectItem(int id)
    {
        _vm.SelectedId = id;
        _vm.Highlight = (id & 1) == 0;
    }
}
