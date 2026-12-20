namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private bool _lastCanHandleBack;
    private bool _predictiveStarted;
    private bool _blockedBack;
    internal bool BackBlocked => _isolated || _blockedBack;

    /// <summary>True when a leading-edge pointer press may promote into a directional edge pan.</summary>
    public bool HasPendingEdgePan => !InputBlocked && _scene.HasPendingEdgePan;

    /// <summary>True while a directional leading-edge pan gesture is actively captured.</summary>
    public bool HasActiveEdgePan => !InputBlocked && _scene.HasActiveEdgePan;

    /// <summary>True when a pointer press inside a bidirectional horizontal-pan viewport may promote into a swipe.</summary>
    public bool HasPendingHorizontalPan => !InputBlocked && _scene.HasPendingHorizontalPan;

    /// <summary>True while a bidirectional horizontal pan gesture is actively captured.</summary>
    public bool HasActiveHorizontalPan => !InputBlocked && _scene.HasActiveHorizontalPan;

    /// <summary>True when a platform Back navigation action would currently be handled by the active scene.</summary>
    public bool CanHandleBack => BackBlocked || _scene.CanHandleBack(_arena);

    /// <summary>
    /// Raised whenever <see cref="CanHandleBack"/> flips between <c>true</c> and <c>false</c>
    /// (used by Android API 33+ to register/unregister <c>OnBackInvokedCallback</c> dynamically for predictive back).
    /// </summary>
    public event Action<bool>? CanHandleBackChanged;

    /// <summary>Current zero-GC snapshot of any active Android API 34+ continuous predictive-back gesture.</summary>
    public PredictiveBackState PredictiveBackState => BackBlocked ? default : _scene.PredictiveBackState;

    /// <summary>
    /// Dispatches a platform system Back navigation action into the scene, returning <c>true</c> if
    /// consumed by IME, an open overlay, a mounted <see cref="IBackHandler"/>, or a mounted <see cref="IPredictiveBackHandler"/>.
    /// </summary>
    public bool HandleBack()
    {
        if (BackBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnBack(_arena, ref invalidation);
        MergeInvalidation(in invalidation);
        SyncCanHandleBack();
        return handled;
    }

    /// <summary>
    /// Dispatches an Android API 34+ continuous predictive-back event (<see cref="PredictiveBackEvent"/>)
    /// into the active scene with 0 B GC, synchronizing <see cref="CanHandleBack"/> afterward.
    /// </summary>
    public bool HandlePredictiveBack(in PredictiveBackEvent e)
    {
        bool terminal = e.Phase is PredictiveBackPhase.Committed or PredictiveBackPhase.Cancelled;
        if (e.Phase == PredictiveBackPhase.Started) _predictiveStarted = true;
        if (terminal) _predictiveStarted = false;
        if (BackBlocked)
        {
            _blockedBack = !terminal;
            SyncCanHandleBack(force: terminal);
            return true;
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPredictiveBack(in e, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        SyncCanHandleBack();
        return handled;
    }

    /// <summary>
    /// Returns <c>true</c> when an enabled interactive Ravia element or blocking overlay occupies
    /// (<paramref name="logicalX"/>, <paramref name="logicalY"/>) in the active rendered frame (0 B GC).
    /// </summary>
    public bool HasInteractiveHitAt(float logicalX, float logicalY) =>
        !InputBlocked && _scene.HasInteractiveHitAt(_arena, logicalX, logicalY);

    internal void SyncCanHandleBack(bool force = false)
    {
        bool canHandle = CanHandleBack;
        if (force || canHandle != _lastCanHandleBack)
        {
            _lastCanHandleBack = canHandle;
            CanHandleBackChanged?.Invoke(canHandle);
        }
    }
}
