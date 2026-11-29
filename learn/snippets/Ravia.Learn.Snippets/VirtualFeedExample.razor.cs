namespace Ravia.Learn.Snippets;

public readonly record struct FeedEntry(int Id, bool HasSubtitle);

public sealed partial class VirtualFeedExample : RaviaComponent
{
    private readonly List<FeedEntry> _rows = new(5_000);
    private int _version;

    protected override void OnInitialized()
    {
        for (int i = 1; i <= 5_000; i++)
        {
            _rows.Add(new FeedEntry(i, i % 3 == 0));
        }
    }

    public void Reload()
    {
        _version++;
        StateHasChanged();
    }
}
