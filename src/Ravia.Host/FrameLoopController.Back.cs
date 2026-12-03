namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private bool _lastCanHandleBack;

    /// <summary>True when a leading-edge pointer press may promote into a directional edge pan.</summary>
    public bool HasPendingEdgePan => _scene.HasPendingEdgePan;

    /// <summary>True while a directional leading-edge pan gesture is actively captured.</summary>
    public bool HasActiveEdgePan => _scene.HasActiveEdgePan;

    /// <summary>True when a pointer press inside a bidirectional horizontal-pan viewport may promote into a swipe.</summary>
    public bool HasPendingHorizontalPan => _scene.HasPendingHorizontalPan;

    /// <summary>True while a bidirectional horizontal pan gesture is actively captured.</summary>
    public bool HasActiveHorizontalPan => _scene.HasActiveHorizontalPan;

    /// <summary>True when a platform Back navigation action would currently be handled by the active scene.</summary>
    public bool CanHandleBack => _scene.CanHandleBack(_arena);

    /// <summary>
    /// Raised whenever <see cref="CanHandleBack"/> flips between <c>true</c> and <c>false</c>
    /// (used by Android API 33+ to register/unregister <c>OnBackInvokedCallback</c> dynamically for predictive back).
    /// </summary>
    public event Action<bool>? CanHandleBackChanged;

    /// <summary>
    /// Dispatches a platform system Back navigation action into the scene, returning <c>true</c> if
    /// consumed by IME, an open overlay, or a mounted <see cref="IBackHandler"/>.
    /// </summary>
    public bool HandleBack()
    {
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnBack(_arena, ref invalidation);
        MergeInvalidation(in invalidation);
        SyncCanHandleBack();
        return handled;
    }

    internal void SyncCanHandleBack()
    {
        bool canHandle = _scene.CanHandleBack(_arena);
        if (canHandle != _lastCanHandleBack)
        {
            _lastCanHandleBack = canHandle;
            CanHandleBackChanged?.Invoke(canHandle);
        }
    }
}
