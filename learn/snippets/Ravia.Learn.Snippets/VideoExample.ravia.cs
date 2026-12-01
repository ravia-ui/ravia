using Ravia.Video;

namespace Ravia.Learn.Snippets;

public sealed partial class VideoExample : RaviaComponent
{
    private readonly VideoController _controller = new();
    private string _source = "synthetic://nv12";
    private bool _playing = true;
    private bool _muted = true;
    private bool _drmProtected;
    private double _positionSeconds;
    private double _durationSeconds;

    private void TogglePlay()
    {
        _playing = !_playing;
        StateHasChanged();
    }

    private void ToggleDrm()
    {
        _drmProtected = !_drmProtected;
        StateHasChanged();
    }

    private void HandleStateChanged(in UiEvent e)
    {
        _positionSeconds = e.MediaPositionSeconds;
        _durationSeconds = e.MediaDurationSeconds;
        StateHasChanged();
    }

    private void HandleTimeUpdated(in UiEvent e)
    {
        _positionSeconds = e.MediaPositionSeconds;
        _durationSeconds = e.MediaDurationSeconds;
        StateHasChanged();
    }

    private void HandleEnded()
    {
        _playing = false;
        StateHasChanged();
    }

    private void HandleError(in UiEvent e)
    {
        _ = e.MediaErrorCode;
        _playing = false;
        StateHasChanged();
    }
}
