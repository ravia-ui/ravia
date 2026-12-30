using Android.Runtime;
using Android.Views;
using Ravia.Bridge;

namespace Ravia.Host.Android;

/// <summary>
/// Interactive overlays (D10/D23/D25): <see cref="NativeHostLayer.InteractiveOverlay"/> surfaces (e.g.
/// <c>android.webkit.WebView</c>) are mounted in a clipping <see cref="FrameLayout"/> added to the activity root
/// <b>after</b> the Vulkan <see cref="SurfaceView"/>, so Android's normal view hit-testing and IME target them directly.
/// Frames are integer device pixels from <see cref="NativeOverlayFrameMath.ComputePixels"/>; views become
/// <see cref="ViewStates.Invisible"/> (state kept) while a Ravia <c>OverlayPortal</c> intersects them.
/// </summary>
internal sealed partial class AndroidNativeHostBackend : INativeOverlayFrameSink, ISurfaceFailureSink
{
    private struct OverlayEntry
    {
        public uint HostId;
        public FrameLayout? Clip;
        public View? Child;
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

    private View? ResolveOverlayView(INativeHostSurface surface)
    {
        if (surface is not INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } layered)
        {
            return null;
        }

        if (surface is IAndroidContextNativeHostSurface contextSurface &&
            _rootLayout.Context is { } rootContext &&
            contextSurface.ResolveNativeView(rootContext) is { } resolvedView)
        {
            return resolvedView;
        }

        if (surface is IAndroidNativeHostSurface { NativeView: { } view })
        {
            return view;
        }

        return layered.NativeViewHandle != 0
            ? Java.Lang.Object.GetObject<View>(layered.NativeViewHandle, JniHandleOwnership.DoNotTransfer)
            : null;
    }

    private bool TryAttachOverlay(uint hostId, INativeHostSurface surface)
    {
        if (surface is not INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })
        {
            return false;
        }

        if (FindOverlay(hostId) >= 0)
        {
            return true;
        }

        View? child = ResolveOverlayView(surface);
        if (child is null)
        {
            return true;
        }

        if (child.Parent is ViewGroup existingParent)
        {
            existingParent.RemoveView(child);
        }

        var clip = new FrameLayout(_rootLayout.Context!) { Visibility = ViewStates.Invisible };
        clip.SetClipChildren(true);
        clip.AddView(child, new FrameLayout.LayoutParams(1, 1));
        _rootLayout.AddView(clip, new FrameLayout.LayoutParams(1, 1));
        if (_overlayCount == _overlays.Length)
        {
            Array.Resize(ref _overlays, _overlays.Length * 2);
        }

        _overlays[_overlayCount++] = new OverlayEntry
        {
            HostId = hostId,
            Clip = clip,
            Child = child,
            Listener = surface as INativeOverlayOcclusionListener,
        };
        surface.OnAttached(_rootLayout.Handle);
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
            if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })
            {
                surface.OnDetached();
                return true;
            }

            return false;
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

        RemoveOverlayViews(in entry);
        surface.OnDetached();
        return true;
    }

    private void ApplyOverlay(ref OverlayEntry entry)
    {
        if (entry.Clip is null || !entry.HasPlacement)
        {
            return;
        }

        float scale = entry.Placement.DpiScale > 0f ? entry.Placement.DpiScale : _getDpiScale();
        NativeOverlayFrameMath.ComputePixels(in entry.Placement, scale, out OverlayPixelFrames f);
        if (_surfaceHidden || f.Hidden || (entry.Occluded && !entry.DeferHideForSnapshot))
        {
            if (entry.Child is { HasFocus: true } focused)
            {
                focused.ClearFocus();
            }

            entry.Clip.Visibility = ViewStates.Invisible;
            return;
        }

        SetFrame(entry.Clip, f.ClipLeft, f.ClipTop, f.ClipWidth, f.ClipHeight);
        if (entry.Child is not null)
        {
            SetFrame(entry.Child, f.ChildLeft, f.ChildTop, f.ChildWidth, f.ChildHeight);
        }

        entry.Clip.Visibility = ViewStates.Visible;
    }

    private static void SetFrame(View view, int left, int top, int width, int height)
    {
        if (view.LayoutParameters is FrameLayout.LayoutParams lp)
        {
            if (lp.Width == width && lp.Height == height && lp.LeftMargin == left && lp.TopMargin == top)
            {
                return;
            }

            lp.Width = width;
            lp.Height = height;
            lp.LeftMargin = left;
            lp.TopMargin = top;
            view.LayoutParameters = lp;
            return;
        }

        view.LayoutParameters = new FrameLayout.LayoutParams(width, height) { LeftMargin = left, TopMargin = top };
    }

    private void RemoveOverlayViews(in OverlayEntry entry)
    {
        if (entry.Clip is { } clip && clip.Handle != nint.Zero)
        {
            if (entry.Child is { } child && child.Handle != nint.Zero)
            {
                clip.RemoveView(child);
            }

            _rootLayout.RemoveView(clip);
            clip.Dispose();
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

            RemoveOverlayViews(in _overlays[i]);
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
