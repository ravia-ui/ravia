using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    internal interface IMacOsUnderlayViewSurface : INativeHostSurface
    {
        nint NativeViewHandle { get; }
        bool IsMaterialUnderlay { get; }
        void ApplyMaterialCornerRadius(in Corners radii, nint clipLayer);
    }

    private const double RegionMaterialZPosition = -1.0;

    private struct AttachedUnderlayEntry
    {
        public uint HostId;
        public nint ClipLayer;
        public nint ChildLayer;
        public nint ClipView;
        public nint ChildView;
        public bool IsViewBacked;
        public bool IsMaterialUnderlay;
    }

    private nint _clsCATransaction;
    private nint _clsCALayer;
    private nint _selBegin;
    private nint _selCommit;
    private nint _selSetDisableActions;
    private nint _selSetFrame;
    private nint _selSetHidden;
    private nint _selSetMasksToBounds;
    private nint _selSetOpaque;
    private nint _selAddSublayer;
    private nint _selRemoveFromSuperlayer;
    private nint _selLayer;
    private nint _selRetain;
    private nint _selRelease;

    private MacOsNativeHostBackend? _nativeHostBackend;
    private AttachedUnderlayEntry[] _attachedUnderlays = new AttachedUnderlayEntry[4];
    private int _attachedUnderlayCount;

    private void InitializeNativeHostSelectors()
    {
        _clsCATransaction = ObjCRuntime.GetClass("CATransaction");
        _clsCALayer = ObjCRuntime.GetClass("CALayer");
        _selBegin = ObjCRuntime.RegisterSelector("begin");
        _selCommit = ObjCRuntime.RegisterSelector("commit");
        _selSetDisableActions = ObjCRuntime.RegisterSelector("setDisableActions:");
        _selSetFrame = ObjCRuntime.RegisterSelector("setFrame:");
        _selSetHidden = ObjCRuntime.RegisterSelector("setHidden:");
        _selSetMasksToBounds = ObjCRuntime.RegisterSelector("setMasksToBounds:");
        _selSetOpaque = ObjCRuntime.RegisterSelector("setOpaque:");
        _selAddSublayer = ObjCRuntime.RegisterSelector("addSublayer:");
        _selRemoveFromSuperlayer = ObjCRuntime.RegisterSelector("removeFromSuperlayer");
        _selLayer = ObjCRuntime.RegisterSelector("layer");
        _selRetain = ObjCRuntime.RegisterSelector("retain");
        _selRelease = ObjCRuntime.RegisterSelector("release");
        InitializeNativeOverlaySelectors();
    }

    private void SyncSiblingLayerFrames(ObjCRuntime.CGRect bounds, double scale)
    {
        if (_underlayLayer == 0 || (_metalLayer == 0 && _cpuPresentationLayer == 0))
        {
            return;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            SyncWindowMaterialViewFrameInTransaction(bounds);
            ObjCRuntime.MsgSend_Void_CGRect(_underlayLayer, _selSetFrame, bounds);
            if (_metalLayer != 0)
            {
                ObjCRuntime.MsgSend_Void_CGRect(_metalLayer, _selSetFrame, bounds);
                ObjCRuntime.MsgSend_Void_Double(_metalLayer, _selSetContentsScale, scale);
            }

            SyncCpuPresentationLayerInTransaction(bounds, scale);
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void ReleaseNativeHostResources()
    {
        for (int i = 0; i < _attachedUnderlayCount; i++)
        {
            ref AttachedUnderlayEntry entry = ref _attachedUnderlays[i];
            if (entry.IsViewBacked)
            {
                if (entry.ChildView != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ChildView, _selRemoveFromSuperview);
                    ObjCRuntime.MsgSend_Void(entry.ChildView, _selRelease);
                }

                if (entry.ClipView != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ClipView, _selRemoveFromSuperview);
                    ObjCRuntime.MsgSend_Void(entry.ClipView, _selRelease);
                }
            }
            else
            {
                if (entry.ChildLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRemoveFromSuperlayer);
                    ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRelease);
                }

                if (entry.ClipLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRemoveFromSuperlayer);
                    ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRelease);
                }
            }

            entry = default;
        }

        _attachedUnderlayCount = 0;
        ReleaseNativeOverlayResources();
    }

    private void SetUnderlayModeActiveInternal(bool active)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _metalLayer == 0)
        {
            return;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            ObjCRuntime.MsgSend_Void_Bool(_metalLayer, _selSetOpaque, !active);
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void AttachUnderlayInternal(uint hostId, INativeHostSurface surface)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _underlayLayer == 0)
        {
            return;
        }

        if (IsInteractiveOverlay(surface, out nint overlayView))
        {
            // Consume all InteractiveOverlay surfaces (including deferred 0-handle creation) without
            // falling through to the true-underlay path or breaking D10b opaque swapchain mode.
            if (overlayView != 0)
            {
                AttachOverlay(hostId, overlayView, surface as INativeOverlayOcclusionListener);
                surface.OnAttached(_view);
            }

            return;
        }

        if (surface is IMacOsUnderlayViewSurface viewSurface)
        {
            nint childView = viewSurface.NativeViewHandle;
            if (childView == 0)
            {
                return;
            }

            if (FindAttachedUnderlayIndex(hostId) >= 0)
            {
                RemoveAttachedUnderlayEntry(hostId);
            }

            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
            try
            {
                ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                nint clipCls = _clsRaviaMaterialClipView != 0 ? _clsRaviaMaterialClipView : _clsNSView;
                nint clipView = ObjCRuntime.MsgSend_IntPtr_CGRect(
                    ObjCRuntime.MsgSend_IntPtr(clipCls, _selOverlayAlloc),
                    _selInitWithFrame,
                    new ObjCRuntime.CGRect(0, 0, 1, 1));
                ObjCRuntime.MsgSend_Void_Bool(clipView, _selSetWantsLayer, true);
                ObjCRuntime.MsgSend_Void_Bool(clipView, _selSetHidden, true);
                nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childView, _selRetain);
                ObjCRuntime.MsgSend_Void_IntPtr(clipView, _selAddSubview, retainedChild);
                ObjCRuntime.MsgSend_Void_IntPtr(_view, _selAddSubview, clipView);

                // Query [clipView layer] after addSubview: so lazily materialized backing layers
                // always receive masksToBounds and zPosition (-1.0 behind _metalLayer).
                nint clipLayer = ObjCRuntime.MsgSend_IntPtr(clipView, _selLayer);
                if (clipLayer != 0)
                {
                    ConfigureMaterialClipLayer(clipLayer, RegionMaterialZPosition);
                }

                AppendAttachedUnderlay(new AttachedUnderlayEntry
                {
                    HostId = hostId,
                    ClipView = clipView,
                    ChildView = retainedChild,
                    ClipLayer = clipLayer,
                    IsViewBacked = true,
                    IsMaterialUnderlay = viewSurface.IsMaterialUnderlay,
                });
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
            }

            surface.OnAttached(_view);
            return;
        }

        nint childLayer = surface.NativeLayerHandle;
        if (FindAttachedUnderlayIndex(hostId) >= 0)
        {
            RemoveAttachedUnderlayEntry(hostId);
        }

        if (childLayer == 0)
        {
            // Callback-managed surface: record a layer-less entry so later updates never re-run OnAttached.
            AppendAttachedUnderlay(new AttachedUnderlayEntry { HostId = hostId });
            surface.OnAttached(_underlayLayer);
            return;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            nint clipLayer = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(_clsCALayer, _selLayer),
                _selRetain);
            ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetMasksToBounds, true);
            ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetHidden, true);
            nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childLayer, _selRetain);
            ObjCRuntime.MsgSend_Void_IntPtr(clipLayer, _selAddSublayer, retainedChild);
            ObjCRuntime.MsgSend_Void_IntPtr(_underlayLayer, _selAddSublayer, clipLayer);

            AppendAttachedUnderlay(new AttachedUnderlayEntry
            {
                HostId = hostId,
                ClipLayer = clipLayer,
                ChildLayer = retainedChild,
            });
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }

        surface.OnAttached(_underlayLayer);
    }

    private void UpdateUnderlayInternal(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _underlayLayer == 0)
        {
            return;
        }

        if (TryUpdateOverlay(hostId, in bounds))
        {
            return;
        }

        if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })
        {
            AttachUnderlayInternal(hostId, surface);
            _ = TryUpdateOverlay(hostId, in bounds);
            return;
        }

        bool visible = bounds.IsVisible && bounds.ClipWidth > 0f && bounds.ClipHeight > 0f && bounds.Width > 0f && bounds.Height > 0f;
        int index = FindAttachedUnderlayIndex(hostId);
        if (index < 0)
        {
            AttachUnderlayInternal(hostId, surface);
            if (TryUpdateOverlay(hostId, in bounds))
            {
                return;
            }

            index = FindAttachedUnderlayIndex(hostId);
            if (index < 0)
            {
                return;
            }
        }

        NoteUnderlayVisibility(hostId, visible);
        ref AttachedUnderlayEntry entry = ref _attachedUnderlays[index];
        if (entry.IsViewBacked)
        {
            if (entry.ClipView == 0)
            {
                return;
            }

            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
            try
            {
                ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
                if (!visible)
                {
                    ObjCRuntime.MsgSend_Void_Bool(entry.ClipView, _selSetHidden, true);
                    return;
                }

                double viewHeight = _metrics.LogicalHeight;
                double clipCaY = viewHeight - (bounds.ClipY + bounds.ClipHeight);
                var clipFrame = new ObjCRuntime.CGRect(bounds.ClipX, clipCaY, bounds.ClipWidth, bounds.ClipHeight);

                double relX = bounds.X - bounds.ClipX;
                double relBottom = (bounds.ClipY + bounds.ClipHeight) - (bounds.Y + bounds.Height);
                var childFrame = new ObjCRuntime.CGRect(relX, relBottom, bounds.Width, bounds.Height);

                ObjCRuntime.MsgSend_Void_Bool(entry.ClipView, _selSetHidden, _surfaceHidden);
                ObjCRuntime.MsgSend_Void_CGRect(entry.ClipView, _selSetFrame, clipFrame);
                if (entry.ChildView != 0)
                {
                    ObjCRuntime.MsgSend_Void_CGRect(entry.ChildView, _selSetFrame, childFrame);
                }

                if (surface is IMacOsUnderlayViewSurface viewSurface)
                {
                    nint clipLayer = entry.ClipLayer;
                    if (clipLayer == 0)
                    {
                        clipLayer = ObjCRuntime.MsgSend_IntPtr(entry.ClipView, _selLayer);
                        if (clipLayer != 0)
                        {
                            ConfigureMaterialClipLayer(clipLayer, RegionMaterialZPosition);
                            entry.ClipLayer = clipLayer;
                        }
                    }

                    viewSurface.ApplyMaterialCornerRadius(in bounds.CornerRadii, clipLayer);
                }
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
            }

            return;
        }

        if (entry.ClipLayer == 0)
        {
            return;
        }

        nint childLayer = surface.NativeLayerHandle;
        if (childLayer != 0 && childLayer != entry.ChildLayer)
        {
            if (entry.ChildLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRemoveFromSuperlayer);
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRelease);
            }

            nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childLayer, _selRetain);
            ObjCRuntime.MsgSend_Void_IntPtr(entry.ClipLayer, _selAddSublayer, retainedChild);
            entry.ChildLayer = retainedChild;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);

            if (!visible)
            {
                ObjCRuntime.MsgSend_Void_Bool(entry.ClipLayer, _selSetHidden, true);
                return;
            }

            double viewHeight = _metrics.LogicalHeight;
            double clipCaY = viewHeight - (bounds.ClipY + bounds.ClipHeight);
            var clipFrame = new ObjCRuntime.CGRect(bounds.ClipX, clipCaY, bounds.ClipWidth, bounds.ClipHeight);

            double relX = bounds.X - bounds.ClipX;
            double relBottom = (bounds.ClipY + bounds.ClipHeight) - (bounds.Y + bounds.Height);
            var childFrame = new ObjCRuntime.CGRect(relX, relBottom, bounds.Width, bounds.Height);

            ObjCRuntime.MsgSend_Void_Bool(entry.ClipLayer, _selSetHidden, _surfaceHidden);
            ObjCRuntime.MsgSend_Void_CGRect(entry.ClipLayer, _selSetFrame, clipFrame);
            if (entry.ChildLayer != 0)
            {
                ObjCRuntime.MsgSend_Void_CGRect(entry.ChildLayer, _selSetFrame, childFrame);
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void DetachUnderlayInternal(uint hostId, INativeHostSurface surface)
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        if (DetachOverlay(hostId))
        {
            surface.OnDetached();
            return;
        }

        RemoveAttachedUnderlayEntry(hostId);
        surface.OnDetached();
    }

    private void RemoveAttachedUnderlayEntry(uint hostId)
    {
        ForgetUnderlay(hostId);
        int index = FindAttachedUnderlayIndex(hostId);
        if (index < 0)
        {
            return;
        }

        AttachedUnderlayEntry entry = _attachedUnderlays[index];
        int last = --_attachedUnderlayCount;
        if (index != last)
        {
            _attachedUnderlays[index] = _attachedUnderlays[last];
        }

        _attachedUnderlays[last] = default;

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            if (entry.IsViewBacked)
            {
                if (entry.ChildView != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ChildView, _selRemoveFromSuperview);
                    ObjCRuntime.MsgSend_Void(entry.ChildView, _selRelease);
                }

                if (entry.ClipView != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ClipView, _selRemoveFromSuperview);
                    ObjCRuntime.MsgSend_Void(entry.ClipView, _selRelease);
                }
            }
            else
            {
                if (entry.ChildLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRemoveFromSuperlayer);
                    ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRelease);
                }

                if (entry.ClipLayer != 0)
                {
                    ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRemoveFromSuperlayer);
                    ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRelease);
                }
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void AppendAttachedUnderlay(in AttachedUnderlayEntry entry)
    {
        if (_attachedUnderlayCount == _attachedUnderlays.Length)
        {
            Array.Resize(ref _attachedUnderlays, _attachedUnderlays.Length * 2);
        }

        _attachedUnderlays[_attachedUnderlayCount++] = entry;
    }

    private int FindAttachedUnderlayIndex(uint hostId)
    {
        for (int i = 0; i < _attachedUnderlayCount; i++)
        {
            if (_attachedUnderlays[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }

    [ExcludeFromCodeCoverage]
    private sealed class MacOsNativeHostBackend(MacOsWindowBackend owner) : INativeHostBackend, INativeOverlayFrameSink, ISurfaceFailureSink
    {
        public void SetSurfaceHidden(bool hidden) => owner.SetSurfaceHidden(hidden);
        public int VisibleTrueUnderlayCount => owner._visibleTrueUnderlays;

        public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive) =>
            owner.OnNativeHostsSyncedInternal(arena, transparentSwapchainActive);

        public void OnFramePresented() => owner.OnOverlayFramePresentedInternal();

        public void SetUnderlayModeActive(bool active) => owner.RequestUnderlayMode(active);

        public void AttachUnderlay(uint hostId, INativeHostSurface surface) => owner.AttachUnderlayInternal(hostId, surface);

        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds) =>
            owner.UpdateUnderlayInternal(hostId, surface, in bounds);

        public void DetachUnderlay(uint hostId, INativeHostSurface surface) => owner.DetachUnderlayInternal(hostId, surface);
    }
}
