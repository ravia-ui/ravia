using Ravia.Controls;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets verifying every public Lane C3a (<c>M8a.2a</c>) Generic Picker,
/// Multi-Select <see cref="Select"/>, Chip/TagInput, Disclosure, <see cref="TreeView{TItem}"/>,
/// <see cref="NavigationDrawer"/>, <see cref="AdaptiveScaffold"/> Drawer, and Nested <see cref="Menu"/> API signature.
/// </summary>
public static class LaneCW3aSnippets
{
    public readonly record struct CityItem(int Id, string Name, string Country);

    public sealed record FileTreeNode(string Path, string Name, bool IsFolder, IReadOnlyList<FileTreeNode>? Children = null);

    #region GenericPickersTreesMenusApi
    public static void VerifyWave3aSignatures()
    {
        CityItem[] cities = [new(1, "Krakow", "Poland"), new(2, "Tokyo", "Japan")];
        SelectOption[] options = [new("gpu", "GPU"), new("aot", "NativeAOT")];

        var searchBar = new SearchBar
        {
            Value = "kra",
            Placeholder = "Search cities...",
            DebounceMs = 150,
            IsLoading = false,
            ShowClearButton = true,
        };

        var autocomplete = new Autocomplete<CityItem>
        {
            Value = cities[0],
            HasValue = true,
            Items = cities,
            ItemsProvider = static (q, ct) => ValueTask.FromResult<IReadOnlyList<CityItem>>(Array.Empty<CityItem>()),
            ItemTextSelector = static c => c.Name,
            ItemDescriptionSelector = static c => c.Country,
            Clearable = true,
            DebounceMs = 100,
            MinQueryLength = 1,
        };

        var comboBox = new ComboBox<CityItem>
        {
            Value = cities[0],
            HasValue = true,
            Items = cities,
            ItemTextSelector = static c => c.Name,
            ItemDescriptionSelector = static c => c.Country,
            Searchable = true,
            Clearable = true,
        };

        var multiSelect = new Select
        {
            Options = options,
            MultiSelect = true,
            SelectedValues = ["gpu"],
            MaxVisibleChips = 3,
            Searchable = true,
            Clearable = true,
        };

        var chip = new Chip
        {
            Label = "v1.0",
            Variant = ChipVariant.Tonal,
            Icon = RaviaIcon.Star,
            Removable = true,
            Selected = false,
        };

        var filterChip = new FilterChip
        {
            Label = "Open",
            Selected = true,
        };

        var tagInput = new TagInput
        {
            Tags = ["gpu", "aot"],
            Suggestions = ["gpu", "aot", "rtl"],
            Delimiters = ",;",
            AllowDuplicates = false,
            MaxTags = 8,
        };

        var expander = new Expander
        {
            Header = "Advanced",
            IsExpanded = true,
            KeepContentAlive = true,
        };

        var accordion = new Accordion
        {
            AllowMultiple = false,
            ExpandedKey = "general",
        };
        var accordionItem = new AccordionItem
        {
            Key = "general",
            Header = "General",
        };

        FileTreeNode[] roots = [new("/src", "src", true, [new("/src/App.ravia", "App.ravia", false)])];
        var treeView = new TreeView<FileTreeNode>
        {
            Items = roots,
            ChildrenSelector = static n => n.Children,
            KeySelector = static n => n.Path,
            HasChildrenSelector = static n => n.IsFolder,
            ItemTextSelector = static n => n.Name,
            ItemIconSelector = static n => n.IsFolder ? RaviaIcon.Folder : RaviaIcon.File,
            SelectionMode = TreeSelectionMode.Multi,
            ExpandedKeys = ["/src"],
            SelectedKeys = ["/src/App.ravia"],
            IndentPx = 20f,
        };

        var drawer = new NavigationDrawer
        {
            IsOpen = true,
            Side = DrawerEdge.Start,
            Width = 280f,
            Dismissible = true,
            Destinations = [new("home", "Home", RaviaIcon.Home)],
            SelectedIndex = 0,
        };

        var scaffold = new AdaptiveScaffold
        {
            CompactNavigationMode = CompactNavigationMode.Drawer,
            IsDrawerOpen = false,
            Destinations = [new("home", "Home", RaviaIcon.Home)],
        };

        var nestedMenu = new Menu
        {
            IsOpen = true,
            Items =
            [
                new RaviaMenuItem("export", "Export", RaviaIcon.Share)
                {
                    SubItems =
                    [
                        new RaviaMenuItem("svg", "SVG", RaviaIcon.File),
                        new RaviaMenuItem("pdf", "PDF", RaviaIcon.Download),
                    ],
                },
            ],
        };

        _ = (searchBar, autocomplete, comboBox, multiSelect, chip, filterChip, tagInput, expander, accordion, accordionItem, treeView, drawer, scaffold, nestedMenu);
    }
    #endregion
}
