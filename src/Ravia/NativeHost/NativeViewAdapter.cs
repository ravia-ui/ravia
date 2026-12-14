using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Internal zero-GC callback interface linking a <see cref="NativeViewAdapter{TProps}"/> to its
/// mounting <see cref="NativeView{TProps}"/> component without per-instance delegate closures.
/// </summary>
internal interface INativeViewHostCallbacks
{
    void OnAdapterAttached();

    void OnAdapterDetached();

    void OnAdapterOcclusionChanged(bool occluded);

    void NotifyNativeStateChanged();
}

/// <summary>
/// Typed, zero-GC declarative adapter base class for hosting OS-native controls and brownfield views
/// (SwiftUI <c>UIHostingController</c> / <c>NSHostingView</c>, AppKit <c>NSView</c>, UIKit <c>UIView</c>,
/// Jetpack Compose <c>ComposeView</c>, Android <c>View</c>) over Ravia's
/// <see cref="NativeHostLayer.InteractiveOverlay"/> pipeline.
/// </summary>
/// <typeparam name="TProps">
/// Value-equatable props type diffed on the UI thread with <see cref="EqualityComparer{T}.Default"/>
/// (zero boxing, 0 B steady-state GC).
/// </typeparam>
public abstract class NativeViewAdapter<TProps> :
    INativeHostSurface,
    INativeHostLayerSurface,
    INativeOverlayOcclusionListener,
    IDisposable
    where TProps : IEquatable<TProps>
{
    private INativeViewHostCallbacks? _hostCallbacks;
    private TProps _pendingProps = default!;
    private TProps _appliedProps = default!;
    private NativeHostPlacement _lastPlacement;
    private nint _parentContainerHandle;
    private ulong _nodeKey;
    private bool _hasPendingProps;
    private bool _hasAppliedProps;
    private bool _isCreated;
    private bool _isAttached;
    private bool _isOccluded;
    private bool _disposeOnDetach;
    private bool _isDisposed;

    /// <inheritdoc />
    public NativeHostLayer Layer => NativeHostLayer.InteractiveOverlay;

    /// <inheritdoc />
    public nint NativeViewHandle => EnsureCreated() ? GetNativeViewHandle() : 0;

    /// <inheritdoc />
    public nint NativeViewControllerHandle => EnsureCreated() ? GetNativeViewControllerHandle() : 0;

    /// <inheritdoc />
    public ulong NodeKey
    {
        get => _nodeKey;
        internal set => _nodeKey = value;
    }

    /// <summary>
    /// Optional 1-shot occlusion snapshot pending flag; defaults to <c>false</c> (immediate hide with
    /// <see cref="NativeView{TProps}.OccludedFallback"/> rendered while occluded). Subclasses may opt in.
    /// </summary>
    public virtual bool IsOcclusionSnapshotPending => false;

    /// <summary><c>true</c> once <see cref="TryEnsureNativeViewCreated"/> has succeeded.</summary>
    public bool IsCreated => _isCreated;

    /// <summary><c>true</c> while this adapter is attached to an active platform overlay host.</summary>
    public bool IsAttached => _isAttached;

    /// <summary><c>true</c> while an intersecting Ravia <c>OverlayPortal</c> occludes this overlay.</summary>
    public bool IsOccluded => _isOccluded;

    /// <summary><c>true</c> once <see cref="Dispose"/> has executed.</summary>
    public bool IsDisposed => _isDisposed;

    /// <summary>Platform container handle passed to the latest attach, or <c>0</c> while detached.</summary>
    public nint ParentContainerHandle => _parentContainerHandle;

    /// <summary>Latest post-layout placement synchronized by <see cref="NativeHostManager"/>.</summary>
    public NativeHostPlacement LastPlacement => _lastPlacement;

    /// <summary>
    /// Idempotently creates the underlying native view if not yet created and not disposed.
    /// Latches <see cref="IsCreated"/> strictly when <see cref="TryEnsureNativeViewCreated"/> returns <c>true</c>
    /// so platform adapters that depend on an attach-time host context can defer safely.
    /// </summary>
    /// <returns><c>true</c> if the native view exists and is ready for handle reads; otherwise <c>false</c>.</returns>
    public bool EnsureCreated()
    {
        if (_isDisposed)
        {
            return false;
        }

        if (_isCreated)
        {
            return true;
        }

        if (TryEnsureNativeViewCreated())
        {
            _isCreated = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Requests a demand-driven re-render of the owning <see cref="NativeView{TProps}"/> component
    /// (0.0% idle CPU; safe to invoke from both OS UI-thread native widget callbacks and background threads).
    /// </summary>
    public void NotifyStateChanged()
    {
        if (_isDisposed)
        {
            return;
        }

        _hostCallbacks?.NotifyNativeStateChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _disposeOnDetach = false;
        _hostCallbacks = null;
        _isAttached = false;
        _isOccluded = false;
        _parentContainerHandle = 0;

        OnBeforeDisposeNativeView();
        try
        {
            DisposeNativeView();
        }
        finally
        {
            OnAfterDisposeNativeView();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Creates the underlying OS native view or view controller. Return <c>true</c> once creation
    /// has succeeded, or <c>false</c> to defer until the platform backend supplies a host context.
    /// </summary>
    protected abstract bool TryEnsureNativeViewCreated();

    /// <summary>
    /// Returns the raw native view handle (<c>NSView*</c> on macOS, <c>UIView*</c> on iOS), or <c>0</c>
    /// when mounted via <see cref="GetNativeViewControllerHandle"/> or a platform-specific interface.
    /// </summary>
    protected virtual nint GetNativeViewHandle() => 0;

    /// <summary>
    /// Returns the optional native view-controller handle (<c>UIViewController*</c> /
    /// <c>UIHostingController*</c> on iOS), or <c>0</c>.
    /// </summary>
    protected virtual nint GetNativeViewControllerHandle() => 0;

    /// <summary>
    /// Invoked on the UI thread on initial attach (<paramref name="isInitial"/> == <c>true</c>) and
    /// whenever <typeparamref name="TProps"/> changes according to <see cref="EqualityComparer{T}.Default"/>
    /// (<paramref name="isInitial"/> == <c>false</c>, 0 B steady-state GC when unchanged).
    /// </summary>
    protected abstract void OnPropsUpdated(in TProps previous, in TProps next, bool isInitial);

    /// <summary>Invoked on the UI thread when this adapter attaches to a platform overlay container.</summary>
    protected virtual void OnNativeAttached(nint parentContainerHandle)
    {
        _ = parentContainerHandle;
    }

    /// <summary>Invoked on the UI thread whenever layout bounds, ancestor clip, or visibility change.</summary>
    protected virtual void OnNativePlacementUpdated(in NativeHostPlacement placement)
    {
        _ = placement;
    }

    /// <summary>Invoked on the UI thread when Ravia <c>OverlayPortal</c> occlusion state transitions.</summary>
    protected virtual void OnNativeOcclusionChanged(bool occluded)
    {
        _ = occluded;
    }

    /// <summary>Invoked on the UI thread when this adapter detaches from its platform overlay container.</summary>
    protected virtual void OnNativeDetached()
    {
    }

    /// <summary>
    /// Platform-adapter hook executed on <see cref="Dispose"/> immediately before
    /// <see cref="DisposeNativeView"/> (for example, delivering terminal Android lifecycle events while the
    /// native view peer is still live).
    /// </summary>
    protected virtual void OnBeforeDisposeNativeView()
    {
    }

    /// <summary>Releases native OS view/controller resources owned by this adapter (called at most once).</summary>
    protected abstract void DisposeNativeView();

    /// <summary>
    /// Platform-adapter hook executed on <see cref="Dispose"/> immediately after
    /// <see cref="DisposeNativeView"/> (for example, releasing retained Objective-C references).
    /// </summary>
    protected virtual void OnAfterDisposeNativeView()
    {
    }

    internal void AttachHostCallbacks(INativeViewHostCallbacks callbacks)
    {
        _hostCallbacks = callbacks;
    }

    internal void DetachHostCallbacks(INativeViewHostCallbacks callbacks)
    {
        if (ReferenceEquals(_hostCallbacks, callbacks))
        {
            _hostCallbacks = null;
        }
    }

    internal void ApplyProps(in TProps next)
    {
        if (_isDisposed)
        {
            return;
        }

        _pendingProps = next;
        _hasPendingProps = true;
        if (!_isAttached)
        {
            return;
        }

        if (!_hasAppliedProps)
        {
            _appliedProps = next;
            _hasAppliedProps = true;
            OnPropsUpdated(default!, in _appliedProps, isInitial: true);
            return;
        }

        if (!EqualityComparer<TProps>.Default.Equals(_appliedProps, next))
        {
            TProps previous = _appliedProps;
            _appliedProps = next;
            OnPropsUpdated(in previous, in _appliedProps, isInitial: false);
        }
    }

    internal void DisposeOrDeferOnDetach()
    {
        _hostCallbacks = null;
        if (_isDisposed)
        {
            return;
        }

        if (_isAttached)
        {
            _disposeOnDetach = true;
            return;
        }

        Dispose();
    }

    void INativeHostSurface.OnAttached(nint parentContainerHandle)
    {
        if (_isDisposed)
        {
            return;
        }

        _isAttached = true;
        _parentContainerHandle = parentContainerHandle;
        OnNativeAttached(parentContainerHandle);

        if (_hasPendingProps)
        {
            if (!_hasAppliedProps)
            {
                _appliedProps = _pendingProps;
                _hasAppliedProps = true;
                OnPropsUpdated(default!, in _appliedProps, isInitial: true);
            }
            else if (!EqualityComparer<TProps>.Default.Equals(_appliedProps, _pendingProps))
            {
                TProps previous = _appliedProps;
                _appliedProps = _pendingProps;
                OnPropsUpdated(in previous, in _appliedProps, isInitial: false);
            }
        }

        _hostCallbacks?.OnAdapterAttached();
    }

    void INativeHostSurface.OnPlacementUpdated(in NativeHostPlacement placement)
    {
        if (_isDisposed)
        {
            return;
        }

        _lastPlacement = placement;
        OnNativePlacementUpdated(in placement);
    }

    void INativeHostSurface.OnDetached()
    {
        bool wasAttached = _isAttached;
        _isAttached = false;
        _parentContainerHandle = 0;

        try
        {
            if (wasAttached && !_isDisposed)
            {
                OnNativeDetached();
            }

            INativeViewHostCallbacks? callbacks = _hostCallbacks;
            callbacks?.OnAdapterDetached();
        }
        finally
        {
            if (_disposeOnDetach)
            {
                _disposeOnDetach = false;
                _hostCallbacks = null;
                Dispose();
            }
        }
    }

    void INativeOverlayOcclusionListener.OnOcclusionChanged(bool occluded)
    {
        if (_isDisposed || _isOccluded == occluded)
        {
            return;
        }

        _isOccluded = occluded;
        OnNativeOcclusionChanged(occluded);
        _hostCallbacks?.OnAdapterOcclusionChanged(occluded);
    }
}
