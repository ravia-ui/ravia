using Ravia.Controls;

namespace Ravia.Samples.M4b;

/// <summary>Sample city item model used by <c>Autocomplete&lt;M8a2aCity&gt;</c> and <c>ComboBox&lt;M8a2aCity&gt;</c>.</summary>
public readonly record struct M8a2aCity(int Id, string Name, string Country);

/// <summary>Sample hierarchical tree node model used by <c>TreeView&lt;M8a2aTreeNode&gt;</c>.</summary>
public sealed class M8a2aTreeNode
{
    /// <summary>Creates a tree node.</summary>
    public M8a2aTreeNode(string key, string name, bool isFolder, IReadOnlyList<M8a2aTreeNode>? children = null)
    {
        Key = key;
        Name = name;
        IsFolder = isFolder;
        Children = children;
    }

    /// <summary>Stable unique path key.</summary>
    public string Key { get; }

    /// <summary>Display label.</summary>
    public string Name { get; }

    /// <summary>True when this node represents a folder.</summary>
    public bool IsFolder { get; }

    /// <summary>Child nodes (if any).</summary>
    public IReadOnlyList<M8a2aTreeNode>? Children { get; }
}

/// <summary>Deterministic large datasets and fixtures for the M8a.2a Pickers, Trees &amp; Menus showcase.</summary>
public static class M8a2aPickersTreesMenusDemoData
{
    private static readonly string[] s_countries = ["Poland", "Germany", "Japan", "Canada", "Brazil", "Norway", "France", "Spain"];
    private static readonly string[] s_tagSeed = ["gpu", "aot", "zero-gc"];
    private static readonly string[] s_tagSuggestions = ["gpu", "aot", "zero-gc", "rtl", "virtualized", "taffy", "wgpu", "accessibility"];

    private static SelectOption[]? s_tenThousandOptions;
    private static M8a2aCity[]? s_fiveThousandCities;
    private static M8a2aTreeNode[]? s_fiveThousandTreeRoots;

    /// <summary>Returns 10,000 deterministic <see cref="SelectOption"/> entries for virtualized multi-select benchmarking.</summary>
    public static SelectOption[] TenThousandOptions => s_tenThousandOptions ??= BuildOptions(10_000);

    /// <summary>Returns 5,000 deterministic <see cref="M8a2aCity"/> items for <see cref="Autocomplete{TItem}"/> and <see cref="ComboBox{TItem}"/>.</summary>
    public static M8a2aCity[] FiveThousandCities => s_fiveThousandCities ??= BuildCities(5_000);

    /// <summary>Returns a 5,000-node hierarchical forest (50 folders × 99 files each + 50 folders = 5,000 nodes).</summary>
    public static M8a2aTreeNode[] FiveThousandTreeRoots => s_fiveThousandTreeRoots ??= BuildTreeRoots(50, 99);

    /// <summary>Initial tag tokens.</summary>
    public static IReadOnlyList<string> InitialTags => s_tagSeed;

    /// <summary>Tag autocomplete suggestions.</summary>
    public static IReadOnlyList<string> TagSuggestions => s_tagSuggestions;

    /// <summary>Drawer destinations.</summary>
    public static AdaptiveDestination[] DrawerDestinations { get; } =
    [
        new("overview", "Overview", RaviaIcon.Home),
        new("pickers", "Pickers", RaviaIcon.Search),
        new("trees", "Hierarchy", RaviaIcon.Folder),
        new("menus", "Commands", RaviaIcon.Settings),
    ];

    /// <summary>3-level cascading nested <see cref="RaviaMenuItem"/> fixture.</summary>
    public static RaviaMenuItem[] NestedMenuItems { get; } =
    [
        new("new-file", "New File", RaviaIcon.File, Shortcut: "⌘N"),
        new("export", "Export As", RaviaIcon.Share)
        {
            SubItems =
            [
                new("export-png", "PNG Image", RaviaIcon.Image),
                new("export-vector", "Vector Formats", RaviaIcon.Edit)
                {
                    SubItems =
                    [
                        new("export-svg", "SVG 1.1", RaviaIcon.File),
                        new("export-pdf", "PDF Print", RaviaIcon.Download),
                    ],
                },
            ],
        },
        new("sep-1", string.Empty, IsSeparator: true),
        new("archive", "Archive", RaviaIcon.Trash, IsDestructive: true),
    ];

    /// <summary>Asynchronous typeahead provider filtering <see cref="FiveThousandCities"/> with cancellation support.</summary>
    public static async ValueTask<IReadOnlyList<M8a2aCity>> SearchCitiesAsync(string query, CancellationToken ct)
    {
        await Task.Delay(15, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        M8a2aCity[] all = FiveThousandCities;
        var results = new List<M8a2aCity>(32);
        ReadOnlySpan<char> trimmed = query.AsSpan().Trim();
        for (int i = 0; i < all.Length && results.Count < 40; i++)
        {
            M8a2aCity city = all[i];
            if (trimmed.IsEmpty ||
                city.Name.AsSpan().Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                city.Country.AsSpan().Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(city);
            }
        }

        return results;
    }

    private static SelectOption[] BuildOptions(int count)
    {
        var arr = new SelectOption[count];
        for (int i = 0; i < count; i++)
        {
            arr[i] = new SelectOption(
                Value: $"opt-{i:D5}",
                Label: $"Option #{i + 1}",
                Icon: (i & 1) == 0 ? RaviaIcon.Star : RaviaIcon.Bookmark,
                Description: $"Category {(i % 12) + 1}");
        }

        return arr;
    }

    private static M8a2aCity[] BuildCities(int count)
    {
        var arr = new M8a2aCity[count];
        for (int i = 0; i < count; i++)
        {
            string country = s_countries[i % s_countries.Length];
            arr[i] = new M8a2aCity(i + 1, $"City {i + 1:D4}", country);
        }

        return arr;
    }

    private static M8a2aTreeNode[] BuildTreeRoots(int folderCount, int filesPerFolder)
    {
        var roots = new M8a2aTreeNode[folderCount];
        for (int f = 0; f < folderCount; f++)
        {
            var files = new M8a2aTreeNode[filesPerFolder];
            for (int c = 0; c < filesPerFolder; c++)
            {
                files[c] = new M8a2aTreeNode($"folder-{f}/file-{c}", $"Document_{f:D2}_{c:D2}.ravia", isFolder: false);
            }

            roots[f] = new M8a2aTreeNode($"folder-{f}", $"Module {f + 1:D2}", isFolder: true, children: files);
        }

        return roots;
    }
}
