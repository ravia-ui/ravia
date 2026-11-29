namespace Ravia.Learn.Snippets;

public sealed partial class ImageExamples : RaviaComponent
{
    private readonly ImageSource _badgeSource;
    private string _status = "Loading hero...";

    public ImageExamples(ReadOnlyMemory<byte> embeddedBadgePng)
    {
        // "app://icons/badge" is an arbitrary, caller-chosen cache key used to
        // deduplicate the decoded GPU texture in O(1) with 0 B GC per frame.
        _badgeSource = ImageSource.FromBytes("app://icons/badge", embeddedBadgePng);
    }

    private void HandleLoaded()
    {
        _status = "Hero decoded and uploaded to standalone GPU tier.";
        StateHasChanged();
    }

    private void HandleError()
    {
        _status = "Failed to fetch or decode hero image.";
        StateHasChanged();
    }

    private void ClearGpuImages()
    {
        TrimImageCache(aggressive: true);
        _status = "GPU image cache trimmed to 0 B.";
        StateHasChanged();
    }
}
