using Ravia.Video;

namespace Ravia.Learn.Snippets;

public sealed partial class VideoExample : RaviaComponent
{
    private readonly VideoController _controller = new();
    private string _source = "synthetic://nv12";
    private bool _drmProtected;

    private void ToggleDrm()
    {
        _drmProtected = !_drmProtected;
        StateHasChanged();
    }

    private void HandleStateChanged(in UiEvent e)
    {
        _ = e.MediaState;
        StateHasChanged();
    }
}
