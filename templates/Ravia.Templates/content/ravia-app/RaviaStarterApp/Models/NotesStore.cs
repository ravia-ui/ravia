using Ravia;

namespace RaviaStarterApp.Models;

/// <summary>Single field note item displayed in the starter list and edited in the inspector form.</summary>
public sealed class NoteItem
{
    private string? _rowTestId;

    public required string Id { get; init; }
    public required string Title { get; set; }
    public required string Category { get; set; }
    public required string Body { get; set; }
    public bool IsPinned { get; set; }

    /// <summary>Cached zero-GC <c>TestId</c> key for list rows.</summary>
    public string RowTestId => _rowTestId ??= "note-row-" + Id;
}

/// <summary>Zero-GC reactive ViewModel store notifying subscribed Ravia components via <see cref="RaviaObservable"/>.</summary>
public sealed class NotesStore : RaviaObservable
{
    private readonly List<NoteItem> _items =
    [
        new() { Id = "1", Title = "Metal 120 Hz Swapchain", Category = "GPU", Body = "Verify single-pass SDF shaders stay under 45 MB RAM.", IsPinned = true },
        new() { Id = "2", Title = "Adaptive Tablet Shell", Category = "UX", Body = "Check Compact bottom bar, Medium rail, and Expanded sidebar.", IsPinned = false },
        new() { Id = "3", Title = "Zero-GC Frame Gate", Category = "CI", Body = "Confirm steady-state renders allocate 0 B on the managed heap.", IsPinned = true },
    ];

    /// <summary>Exposes the backing <see cref="List{T}"/> directly so <c>@foreach</c> uses the zero-GC struct enumerator.</summary>
    public List<NoteItem> Items => _items;

    public NoteItem? FindById(string id)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (string.Equals(_items[i].Id, id, StringComparison.Ordinal))
            {
                return _items[i];
            }
        }

        return null;
    }

    public NoteItem AddNote(string title, string category, string body)
    {
        string id = (_items.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var created = new NoteItem
        {
            Id = id,
            Title = title.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
            Body = body.Trim(),
        };
        _items.Insert(0, created);
        NotifyChanged();
        return created;
    }

    public void UpdateNote(string id, string title, string body, bool isPinned)
    {
        NoteItem? item = FindById(id);
        if (item is null)
        {
            return;
        }

        item.Title = title.Trim();
        item.Body = body.Trim();
        item.IsPinned = isPinned;
        NotifyChanged();
    }
}
