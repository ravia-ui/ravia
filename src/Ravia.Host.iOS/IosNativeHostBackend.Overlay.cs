using CoreAnimation;
using ObjCRuntime;
using Ravia.Bridge;

namespace Ravia.Host.iOS;

/// <summary>
/// Interactive overlay layer (D10/D25): <see cref="NativeHostLayer.InteractiveOverlay"/> surfaces (e.g. <c>WKWebView</c>)
/// are hosted in a clipping <see cref="UIView"/> above <see cref="IosMetalView"/> so UIKit hit-testing delivers touches,
/// scrolling and the keyboard to them directly. Views are hidden while a Ravia <c>OverlayPortal</c> intersects them.
/// </summary>
internal sealed partial class IosNativeHostBackend : INativeOverlayFrameSink, ISurfaceFailureSink
{
    private struct OverlayEntry
    {
        public uint HostId;
        public UIView? Clip;
        public UIView? Child;
        public UIViewController? ChildViewController;
        public UIViewController? ParentViewController;
        public INativeOverlayOcclusionListener? Listener;
        public NativeHostPlacement Placement;
        public bool HasPlacement;
        public bool Occluded;
        public bool DeferHideForSnapshot;
    }

    private OverlayEntry[] _overlays = new OverlayEntry[2];
    private int _overlayCount;
    private bool _surfaceHidden;
    private bool _lastTransparent;

    public void SetSurfaceHidden(bool hidden)
    {
        _surfaceHidden = hidden;
        ApplyUnderlayMode(!hidden && _lastTransparent && _underlayRequested && VisibleTrueUnderlayCount > 0);
        _underlayContainer.Hidden = hidden || !_lastTransparent;
        for (int i = 0; i < _overlayCount; i++)
        {
            _overlays[i].DeferHideForSnapshot = false;
            ApplyOverlay(ref _overlays[i]);
        }
    }

    /// <inheritdoc />
    public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
    {
        if (_disposed)
        {
            return;
        }

        _lastTransparent = transparentSwapchainActive;
        ApplyUnderlayMode(!_surfaceHidden && _underlayRequested && transparentSwapchainActive && VisibleTrueUnderlayCount > 0);
        _underlayContainer.Hidden = _surfaceHidden || !transparentSwapchainActive;
        if (_overlayCount == 0)
        {
            return;
        }

        Span<OverlayOcclusionEntry> found = stackalloc OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        Span<OverlayRect> blockers = stackalloc OverlayRect[NativeOverlayOcclusion.MaxBlockers];
        int count = NativeOverlayOcclusion.Compute(arena, found, blockers, out _, out _);
        ReadOnlySpan<OverlayOcclusionEntry> entries = found[..count];
        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            if (entry.ChildViewController is not null && entry.ParentViewController is null)
            {
                EnsureChildViewControllerAttached(ref entry);
            }

            int at = NativeOverlayOcclusion.IndexOfHost(entries, entry.HostId);
            bool occluded = at >= 0 && entries[at].Occluded;
            if (occluded != entry.Occluded)
            {
                entry.Occluded = occluded;
                if (occluded)
                {
                    try
                    {
                        entry.Listener?.OnOcclusionChanged(true);
                    }
                    finally
                    {
                        entry.DeferHideForSnapshot = !_surfaceHidden && entry.Listener?.IsOcclusionSnapshotPending == true;
                        ApplyOverlay(ref entry);
                    }
                }
                else
                {
                    entry.DeferHideForSnapshot = false;
                    ApplyOverlay(ref entry);
                    entry.Listener?.OnOcclusionChanged(false);
                }
            }
        }
    }

    public void OnFramePresented()
    {
        for (int i = 0; i < _overlayCount; i++)
        {
            ref OverlayEntry entry = ref _overlays[i];
            if (entry.DeferHideForSnapshot && entry.Listener?.IsOcclusionSnapshotPending != true)
            {
                entry.DeferHideForSnapshot = false;
                ApplyOverlay(ref entry);
            }
        }
    }

    private static bool IsInteractiveOverlay(INativeHostSurface surface, out nint viewHandle, out nint viewControllerHandle)
    {
        if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } layered)
        {
            viewHandle = layered.NativeViewHandle;
            viewControllerHandle = layered.NativeViewControllerHandle;
            return true;
        }

        viewHandle = 0;
        viewControllerHandle = 0;
        return false;
    }

    private UIViewController? FindParentViewController()
    {
        for (UIResponder? responder = _metalView.NextResponder; responder is not null; responder = responder.NextResponder)
        {
            if (responder is UIViewController vc)
            {
                return vc;
            }
        }

        return _metalView.Window?.RootViewController;
    }

    private void EnsureChildViewControllerAttached(ref OverlayEntry entry)
    {
        if (entry.ChildViewController is not { } childVc || entry.ParentViewController is not null)
        {
            return;
        }

        UIViewController? parentVc = FindParentViewController();
        if (parentVc is null)
        {
            return;
        }

        parentVc.AddChildViewController(childVc);
        childVc.DidMoveToParentViewController(parentVc);
        entry.ParentViewController = parentVc;
    }

    private static void DetachOverlayViewsAndController(in OverlayEntry entry)
    {
        if (entry.Clip is { } clip)
        {
            _ = clip.EndEditing(true);
        }

        if (entry.Child is { IsFirstResponder: true } child)
        {
            _ = child.ResignFirstResponder();
        }

        if (entry.ChildViewController is { } childVc && entry.ParentViewController is not null)
        {
            childVc.WillMoveToParentViewController(null);
            entry.Child?.RemoveFromSuperview();
            childVc.RemoveFromParentViewController();
        }
        else
        {
            entry.Child?.RemoveFromSuperview();
        }

        entry.Clip?.RemoveFromSuperview();
        entry.Clip?.Dispose();
    }

    private bool TryAttachOverlay(uint hostId, INativeHostSurface surface)
    {
        if (!IsInteractiveOverlay(surface, out nint viewHandle, out nint viewControllerHandle))
        {
            return false;
        }

        if (FindOverlay(hostId) >= 0)
        {
            return true;
        }

        if (viewHandle == 0 && viewControllerHandle == 0)
        {
            // Deferred creation: consume without falling through to the true-underlay path or firing OnAttached.
            return true;
        }

        UIViewController? childVc = viewControllerHandle != 0
            ? Runtime.GetNSObject<UIViewController>(viewControllerHandle)
            : null;
        UIView? child = viewHandle != 0
            ? Runtime.GetNSObject<UIView>(viewHandle)
            : childVc?.View;
        UIView? root = _metalView.Superview;
        if (child is null || root is null)
        {
            return true;
        }

        UIViewController? parentVc = childVc is not null ? FindParentViewController() : null;
        if (childVc is not null && parentVc is not null)
        {
            parentVc.AddChildViewController(childVc);
        }

        var clip = new UIView { ClipsToBounds = true, Hidden = true, BackgroundColor = UIColor.Clear };
        clip.AddSubview(child);
        root.InsertSubviewAbove(clip, _metalView);

        if (childVc is not null && parentVc is not null)
        {
            childVc.DidMoveToParentViewController(parentVc);
        }

        if (_overlayCount == _overlays.Length)
        {
            Array.Resize(ref _overlays, _overlays.Length * 2);
        }

        _overlays[_overlayCount++] = new OverlayEntry
        {
            HostId = hostId,
            Clip = clip,
            Child = child,
            ChildViewController = childVc,
            ParentViewController = parentVc,
            Listener = surface as INativeOverlayOcclusionListener,
        };
        surface.OnAttached(root.Handle.Handle);
        return true;
    }

    private bool TryUpdateOverlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds)
    {
        int index = FindOverlay(hostId);
        if (index < 0)
        {
            if (!TryAttachOverlay(hostId, surface))
            {
                return false;
            }

            index = FindOverlay(hostId);
            if (index < 0)
            {
                return true;
            }
        }

        ref OverlayEntry entry = ref _overlays[index];
        if (entry.ChildViewController is not null && entry.ParentViewController is null)
        {
            EnsureChildViewControllerAttached(ref entry);
        }

        entry.Placement = bounds;
        entry.HasPlacement = true;
        ApplyOverlay(ref entry);
        return true;
    }

    private bool TryDetachOverlay(uint hostId, INativeHostSurface surface)
    {
        int index = FindOverlay(hostId);
        if (index < 0)
        {
            return surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } && DetachUnknown(surface);
        }

        OverlayEntry entry = _overlays[index];
        int last = --_overlayCount;
        if (index != last)
        {
            _overlays[index] = _overlays[last];
        }

        _overlays[last] = default;
        if (entry.Occluded)
        {
            entry.Listener?.OnOcclusionChanged(false);
        }

        DetachOverlayViewsAndController(in entry);
        surface.OnDetached();
        return true;
    }

    private static bool DetachUnknown(INativeHostSurface surface)
    {
        surface.OnDetached();
        return true;
    }

    private void ApplyOverlay(ref OverlayEntry entry)
    {
        if (entry.Clip is not { } clip || !entry.HasPlacement)
        {
            return;
        }

        if (entry.ChildViewController is not null && entry.ParentViewController is null)
        {
            EnsureChildViewControllerAttached(ref entry);
        }

        float scale = (float)(_metalView.ContentScaleFactor > 0 ? _metalView.ContentScaleFactor : 1);
        float height = (float)_metalView.Bounds.Height;
        NativeOverlayFrameMath.Compute(in entry.Placement, height, containerFlipped: true, scale, out OverlayFrames f);
        bool hidden = _surfaceHidden || f.Hidden || (entry.Occluded && !entry.DeferHideForSnapshot);
        CATransaction.Begin();
        try
        {
            CATransaction.DisableActions = true;
            if (hidden)
            {
                _ = clip.EndEditing(true);
                if (entry.Child is { IsFirstResponder: true } focused)
                {
                    _ = focused.ResignFirstResponder();
                }

                clip.Hidden = true;
                return;
            }

            clip.Frame = new CGRect(f.ClipX, f.ClipY, f.ClipWidth, f.ClipHeight);
            if (entry.Child is not null)
            {
                entry.Child.Frame = new CGRect(f.ChildX, f.ChildY, f.ChildWidth, f.ChildHeight);
            }

            clip.Hidden = false;
        }
        finally
        {
            CATransaction.Commit();
        }
    }

    private void ReleaseOverlays()
    {
        for (int i = 0; i < _overlayCount; i++)
        {
            if (_overlays[i].Occluded)
            {
                _overlays[i].Listener?.OnOcclusionChanged(false);
            }

            DetachOverlayViewsAndController(in _overlays[i]);
            _overlays[i] = default;
        }

        _overlayCount = 0;
    }

    private int FindOverlay(uint hostId)
    {
        for (int i = 0; i < _overlayCount; i++)
        {
            if (_overlays[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }
}
