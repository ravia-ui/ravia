namespace Ravia.Samples.M3a;

/// <inheritdoc/>
public partial class App
{
    private readonly ProceduralShaderViewport _shaderViewport = new();
    private bool _isAnimating;
    private bool _dragging;
    private float _lastPointerX;
    private float _lastPointerY;
    private int _modeIndex;
    private int _zoomPercent = 100;
    private string _modeLabel = "Plasma";

    private void ToggleAnimate()
    {
        _isAnimating = !_isAnimating;
        _shaderViewport.SetAnimating(_isAnimating);
        StateHasChanged();
    }

    private void ResetCamera()
    {
        _shaderViewport.ResetCamera();
        _zoomPercent = 100;
        StateHasChanged();
    }

    private void CycleShaderMode()
    {
        _modeIndex = (_modeIndex + 1) % 3;
        _modeLabel = _modeIndex switch
        {
            0 => "Plasma",
            1 => "Rings",
            _ => "Grid",
        };
        _shaderViewport.SetMode(_modeIndex);
        StateHasChanged();
    }

    private void HandleViewportDown(in UiEvent e)
    {
        _dragging = true;
        _lastPointerX = e.PointerX;
        _lastPointerY = e.PointerY;
    }

    private void HandleViewportMove(in UiEvent e)
    {
        if (!_dragging)
        {
            return;
        }

        float dx = (e.PointerX - _lastPointerX) * 0.0025f;
        float dy = (e.PointerY - _lastPointerY) * 0.0025f;
        _lastPointerX = e.PointerX;
        _lastPointerY = e.PointerY;
        _shaderViewport.ApplyPan(-dx, dy);
    }

    private void HandleViewportUp(in UiEvent e)
    {
        _ = e;
        _dragging = false;
    }

    private void HandleViewportScroll(in UiEvent e)
    {
        float nextZoom = _shaderViewport.ApplyZoomDelta(e.ScrollDeltaY);
        int nextPct = (int)MathF.Round(nextZoom * 100f);
        if (nextPct != _zoomPercent)
        {
            _zoomPercent = nextPct;
            StateHasChanged();
        }
    }
}
