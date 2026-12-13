namespace Ravia.Learn.Snippets;

/// <summary>Code-behind for the compile-checked <c>M11d</c> <c>&lt;Image&gt;</c> placeholder and cross-fade snippet.</summary>
public sealed partial class LaneAW4ImageExample : RaviaComponent
{
    private readonly ImageSource _photoSource = ImageSource.FromUri("https://example.com/alpine-sunset.jpg");
    private readonly string _thumbHash = LaneAW4Snippets.SampleThumbHash;
    private readonly string _fallbackBlurHash = LaneAW4Snippets.SampleBlurHash;
    private string _status = "Showing instant ThumbHash placeholder...";

    private void HandlePhotoLoaded()
    {
        _status = "Decoded & cross-faded (180 ms)";
        StateHasChanged();
    }
}
