namespace Ravia.Navigation;

public sealed partial class NavHost
{
    private const float EdgeZoneWidthPt = 20f;
    private const float SwipeCommitProgressThreshold = 0.35f;
    private const float SwipeCommitVelocityPtPerSec = 420f;

    private bool _swipeActive;
    private bool _swipeCancelling;
    private bool _swipeCancelJustReleased;
    private float _swipeProgress;
    private float _swipeVelocity;

    /// <inheritdoc />
    public bool CanBeginEdgePan(float logicalX, float logicalY)
    {
        if (!EnableSwipeBack ||
            Controller is not { CanPop: true } ||
            ResolvePlatformStyle() != NavigationPlatformStyle.Cupertino)
        {
            return false;
        }

        if (_hasHostBox)
        {
            return logicalX >= _cachedHostBox.X &&
                   logicalX <= _cachedHostBox.X + EdgeZoneWidthPt &&
                   logicalY >= _cachedHostBox.Y &&
                   logicalY <= _cachedHostBox.Y + _cachedHostBox.Height;
        }

        return logicalX >= 0f && logicalX <= EdgeZoneWidthPt;
    }

    /// <inheritdoc />
    public void OnEdgePanUpdate(float deltaX, float velocityX)
    {
        if (Controller is not { CanPop: true })
        {
            _swipeActive = false;
            return;
        }

        float paneW = _cachedPaneWidth > 1f ? _cachedPaneWidth : 390f;
        _swipeActive = true;
        _swipeCancelling = false;
        _swipeCancelJustReleased = false;
        _swipeProgress = Math.Clamp(deltaX / paneW, 0f, 1f);
        _swipeVelocity = float.IsFinite(velocityX) ? velocityX / paneW : 0f;
        StateHasChanged();
    }

    /// <inheritdoc />
    public void OnEdgePanEnd(float deltaX, float velocityX, bool cancelled)
    {
        if (!_swipeActive)
        {
            return;
        }

        float paneW = _cachedPaneWidth > 1f ? _cachedPaneWidth : 390f;
        float progress = Math.Clamp(deltaX / paneW, 0f, 1f);
        float normalizedVel = float.IsFinite(velocityX) ? velocityX / paneW : 0f;
        _swipeActive = false;
        _swipeProgress = progress;
        _swipeVelocity = normalizedVel;

        bool shouldPop = !cancelled &&
            Controller is { CanPop: true } &&
            (progress >= SwipeCommitProgressThreshold || velocityX >= SwipeCommitVelocityPtPerSec);

        if (shouldPop && Controller is not null)
        {
            _isSwipeCompletingPop = true;
            _swipeCancelling = false;
            _ = Controller.CommitInteractiveSwipePop(out _);
        }
        else
        {
            _swipeCancelling = progress > 0.005f;
            _swipeCancelJustReleased = _swipeCancelling;
            StateHasChanged();
        }
    }
}
