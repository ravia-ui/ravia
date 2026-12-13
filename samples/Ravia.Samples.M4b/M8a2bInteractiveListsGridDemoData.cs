using System.Globalization;
using Ravia.Controls;

namespace Ravia.Samples.M4b;

/// <summary>Task row shown in the M8a.2b <c>ReorderableList&lt;T&gt;</c> demo.</summary>
/// <param name="Id">Stable identity used as the reorder key.</param>
/// <param name="Title">Row title.</param>
/// <param name="Detail">Secondary text (some rows wrap to exercise variable heights).</param>
public sealed record M8a2bTask(string Id, string Title, string Detail);

/// <summary>Deterministic demo data for <see cref="M8a2bInteractiveListsGridPage"/>.</summary>
public static class M8a2bInteractiveListsGridDemoData
{
    /// <summary>Creates 200 deterministic reorderable tasks (fresh mutable list per page instance).</summary>
    public static List<M8a2bTask> CreateTasks()
    {
        var list = new List<M8a2bTask>(200);
        for (int i = 0; i < 200; i++)
        {
            string id = "task-" + i.ToString("D3", CultureInfo.InvariantCulture);
            string title = "Task " + (i + 1).ToString(CultureInfo.InvariantCulture);
            string detail = (i % 4) switch
            {
                0 => "Design review",
                1 => "Ship the NativeAOT build and verify zero trim warnings across hosts",
                2 => "QA",
                _ => "Write release notes",
            };
            list.Add(new M8a2bTask(id, title, detail));
        }

        return list;
    }

    /// <summary>Trailing swipe actions for mail-style rows.</summary>
    public static readonly IReadOnlyList<SwipeAction> MailTrailingActions =
    [
        new("archive", "Archive", RaviaIcon.Folder, SwipeActionTone.Primary),
        new("delete", "Delete", RaviaIcon.Trash, SwipeActionTone.Destructive),
    ];

    /// <summary>Leading swipe actions for mail-style rows.</summary>
    public static readonly IReadOnlyList<SwipeAction> MailLeadingActions =
    [
        new("pin", "Pin", RaviaIcon.Star, SwipeActionTone.Neutral),
    ];

    /// <summary>Creates the 10,000-row people table for the grid demo.</summary>
    public static M8a2bPeopleTable CreatePeople(int count = 10_000) => new(count);

    /// <summary>Editable data columns of the grid demo (Name, Salary, Notes).</summary>
    public static readonly Func<int, int, bool> IsEditable = static (_, col) => col is 0 or 3 or 7;

    /// <summary>Validator: Salary must be a whole number.</summary>
    public static readonly Func<DataGridCellEditEvent, string?> ValidateEdit = static e =>
        e.ColumnIndex == 3 && !int.TryParse(e.NewText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            ? "Salary must be a number"
            : null;

    /// <summary>Viewer floor-plan room labels (12 rooms, 4 × 3).</summary>
    public static readonly string[] Rooms =
    [
        "Lobby", "Studio A", "Studio B", "Kitchen",
        "Lab", "Server room", "Library", "Lounge",
        "Workshop", "Office 1", "Office 2", "Terrace",
    ];

    /// <summary>Self-check sort descriptors (Salary ascending / descending), bound as foreign lists.</summary>
    public static readonly IReadOnlyList<DataGridSortDescriptor> SalaryAscending = [new(3, DataGridSortDirection.Ascending)];

    /// <summary>Self-check sort descriptors (Salary descending).</summary>
    public static readonly IReadOnlyList<DataGridSortDescriptor> SalaryDescending = [new(3, DataGridSortDirection.Descending)];

    /// <summary>Preset color swatches.</summary>
    public static readonly IReadOnlyList<RgbaColor> Swatches =
    [
        new(0xEF, 0x44, 0x44),
        new(0xF5, 0x9E, 0x0B),
        new(0x10, 0xB9, 0x81),
        new(0x25, 0x63, 0xEB),
        new(0x8B, 0x5C, 0xF6),
        new(0x11, 0x18, 0x27),
        new(0xFF, 0xFF, 0xFF),
        new(0x25, 0x63, 0xEB, 0x80),
    ];
}

/// <summary>
/// 10,000-row deterministic people table backing the M8a.2b <c>&lt;DataGrid&gt;</c> v2 demo: zero-GC row comparer
/// (DATA row indices) and TSV / editor text provider. Columns: 0 Name, 1 Team, 2 City, 3 Salary, 4 Start, 5 Level,
/// 6 Status, 7 Notes (wrapping, Measured row heights).
/// </summary>
public sealed class M8a2bPeopleTable : IDataGridRowComparer, IDataGridCellTextProvider
{
    /// <summary>Column titles.</summary>
    public static readonly string[] ColumnTitles = ["Name", "Team", "City", "Salary", "Start", "Level", "Status", "Notes"];

    /// <summary>Initial column widths (data-indexed).</summary>
    public static readonly IReadOnlyList<float> ColumnWidths = [180f, 120f, 120f, 110f, 90f, 90f, 110f, 260f];

    private static readonly string[] s_first = ["Ada", "Grace", "Alan", "Edsger", "Barbara", "Donald", "Frances", "Ken", "Margaret", "Niklaus", "Radia", "Tim", "Adele", "John", "Hedy", "Dennis"];
    private static readonly string[] s_last = ["Lovelace", "Hopper", "Turing", "Dijkstra", "Liskov", "Knuth", "Allen", "Thompson", "Hamilton", "Wirth", "Perlman", "Berners-Lee", "Goldberg", "Backus", "Lamarr", "Ritchie"];
    private static readonly string[] s_teams = ["Platform", "Rendering", "Mobile", "Compiler", "Tooling", "Design"];
    private static readonly string[] s_cities = ["Warsaw", "Berlin", "Lisbon", "Austin", "Kyoto", "Toronto", "Oslo"];
    private static readonly string[] s_levels = ["L1", "L2", "L3", "L4", "L5"];
    private static readonly string[] s_statuses = ["Active", "On leave", "Contract", "Remote"];
    private static readonly string[] s_notes =
    [
        "—",
        "Owns the glyph atlas.",
        "Mentors two new hires and leads the weekly rendering sync with the mobile team.",
        "On call this week.",
        "Drafting the RTL layout proposal; needs review from compiler and design before the next milestone cut.",
    ];

    private static readonly string[] s_years = Enumerable.Range(2010, 16).Select(y => y.ToString(CultureInfo.InvariantCulture)).ToArray();

    private readonly string[] _names;
    private readonly byte[] _team;
    private readonly byte[] _city;
    private readonly byte[] _level;
    private readonly byte[] _status;
    private readonly int[] _salary;
    private readonly short[] _start;
    private readonly byte[] _note;
    private readonly string?[] _salaryText;
    private readonly Dictionary<int, string> _noteOverrides = [];

    /// <summary>Creates <paramref name="count"/> deterministic rows.</summary>
    public M8a2bPeopleTable(int count)
    {
        Count = count;
        _names = new string[count];
        _team = new byte[count];
        _city = new byte[count];
        _level = new byte[count];
        _status = new byte[count];
        _salary = new int[count];
        _start = new short[count];
        _note = new byte[count];
        _salaryText = new string?[count];
        for (int i = 0; i < count; i++)
        {
            uint h = (uint)(i + 1) * 2654435761u;
            _names[i] = s_first[(int)(h % 16u)] + " " + s_last[(int)((h >> 8) % 16u)] + " #" + (i + 1).ToString(CultureInfo.InvariantCulture);
            _team[i] = (byte)((h >> 4) % (uint)s_teams.Length);
            _city[i] = (byte)((h >> 12) % (uint)s_cities.Length);
            _level[i] = (byte)((h >> 16) % (uint)s_levels.Length);
            _status[i] = (byte)((h >> 20) % (uint)s_statuses.Length);
            _salary[i] = 40_000 + (int)((h >> 3) % 160_000u);
            _start[i] = (short)(2010 + (int)((h >> 24) % 16u));
            _note[i] = (byte)((h >> 6) % (uint)s_notes.Length);
        }
    }

    /// <summary>Number of rows.</summary>
    public int Count { get; }

    /// <summary>Salary of data row <paramref name="row"/>.</summary>
    public int Salary(int row) => _salary[row];

    /// <summary>Start year of data row <paramref name="row"/>.</summary>
    public int Start(int row) => _start[row];

    /// <summary>Notes text of data row <paramref name="row"/> (cached strings, 0 B).</summary>
    public string Notes(int row) => _noteOverrides.TryGetValue(row, out string? s) ? s : s_notes[_note[row]];

    /// <summary>Cached text for string columns (0 B).</summary>
    public string Text(int row, int col) => col switch
    {
        0 => _names[row],
        1 => s_teams[_team[row]],
        2 => s_cities[_city[row]],
        5 => s_levels[_level[row]],
        6 => s_statuses[_status[row]],
        7 => Notes(row),
        _ => string.Empty,
    };

    /// <inheritdoc />
    public string? GetCellText(int rowIndex, int columnIndex) => columnIndex switch
    {
        3 => _salaryText[rowIndex] ??= _salary[rowIndex].ToString(CultureInfo.InvariantCulture),
        4 => s_years[_start[rowIndex] - 2010],
        _ => Text(rowIndex, columnIndex),
    };

    /// <inheritdoc />
    public int Compare(int dataRowA, int dataRowB, int dataColumnIndex) => dataColumnIndex switch
    {
        3 => _salary[dataRowA].CompareTo(_salary[dataRowB]),
        4 => _start[dataRowA].CompareTo(_start[dataRowB]),
        _ => string.CompareOrdinal(Text(dataRowA, dataColumnIndex), Text(dataRowB, dataColumnIndex)),
    };

    /// <summary>Applies a committed edit (columns 0 Name, 3 Salary, 7 Notes). Returns <c>true</c> when the data changed.</summary>
    public bool Apply(int row, int col, string text)
    {
        switch (col)
        {
            case 0 when text.Length > 0:
                _names[row] = text;
                return true;
            case 3 when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int salary):
                _salary[row] = salary;
                _salaryText[row] = null;
                return true;
            case 7:
                _noteOverrides[row] = text;
                return true;
            default:
                return false;
        }
    }
}
