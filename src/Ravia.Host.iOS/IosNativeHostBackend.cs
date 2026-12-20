using System.Diagnostics.CodeAnalysis;
using CoreAnimation;
using ObjCRuntime;

namespace Ravia.Host.iOS;

/// <summary>
/// Sibling <see cref="UIView"/> / <see cref="CALayer"/> underlay backend for iOS <c>&lt;NativeHost&gt;</c>
/// and <c>&lt;Video DrmProtected="true"&gt;</c>. Hosts native underlays behind <see cref="IosMetalView"/>
/// inside a plain root <see cref="UIView"/> and toggles <c>CAMetalLayer.Opaque</c> dynamically.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed partial class IosNativeHostBackend : INativeHostBackend, IDisposable
{
    private struct AttachedUnderlayEntry
    {
        public uint HostId;
        public CALayer? ClipLayer;
        public CALayer? ChildLayer;
        public bool Visible;
    }

    private readonly UIView _underlayContainer;
    private readonly IosMetalView _metalView;
    private AttachedUnderlayEntry[] _entries = new AttachedUnderlayEntry[4];
    private int _entryCount;
    private bool _disposed;
    private bool _underlayRequested;
    private bool _underlayApplied;

    public IosNativeHostBackend(UIView underlayContainer, IosMetalView metalView)
    {
        ArgumentNullException.ThrowIfNull(underlayContainer);
        ArgumentNullException.ThrowIfNull(metalView);
        _underlayContainer = underlayContainer;
        _metalView = metalView;
    }

    public void SetUnderlayModeActive(bool active)
    {
        _underlayRequested = active;
        ApplyUnderlayMode(!_surfaceHidden && active && VisibleTrueUnderlayCount > 0);
    }

    // Hiding native views during recovery must preserve alpha for the first successful drawable.
    private void ApplyUnderlayMode(bool active)
    {
        active = MetalLayerPolicy.ResolveAlpha(_surfaceHidden, _lastTransparent, active);
        if (_disposed || _metalView.Handle == NativeHandle.Zero || active == _underlayApplied)
        {
            return;
        }

        _underlayApplied = active;

        CATransaction.Begin();
        try
        {
            CATransaction.DisableActions = true;
            _metalView.Opaque = !active;
            _metalView.BackgroundColor = active ? UIColor.Clear : UIColor.Black;
            if (_metalView.Layer is CAMetalLayer metalLayer)
            {
                metalLayer.Opaque = !active;
            }
        }
        finally
        {
            CATransaction.Commit();
        }
    }

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (_disposed)
        {
            return;
        }

        if (TryAttachOverlay(hostId, surface))
        {
            return;
        }

        CALayer? childLayer = surface.NativeLayerHandle == 0 ? null : Runtime.GetNSObject<CALayer>(surface.NativeLayerHandle);
        if (childLayer is null)
        {
            // Callback-managed surface: keep a layer-less entry so visibility is counted and OnAttached runs once.
            if (FindIndex(hostId) < 0)
            {
                AppendEntry(new AttachedUnderlayEntry { HostId = hostId });
                surface.OnAttached(_underlayContainer.Layer.Handle.Handle);
            }

            return;
        }

        if (FindIndex(hostId) >= 0)
        {
            DetachUnderlay(hostId, surface);
        }

        CATransaction.Begin();
        try
        {
            CATransaction.DisableActions = true;
            var clipLayer = new CALayer
            {
                MasksToBounds = true,
                Hidden = true,
            };
            clipLayer.AddSublayer(childLayer);
            _underlayContainer.Layer.AddSublayer(clipLayer);

            AppendEntry(new AttachedUnderlayEntry
            {
                HostId = hostId,
                ClipLayer = clipLayer,
                ChildLayer = childLayer,
            });
        }
        finally
        {
            CATransaction.Commit();
        }

        surface.OnAttached(_underlayContainer.Layer.Handle.Handle);
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds)
    {
        if (_disposed)
        {
            return;
        }

        if (TryUpdateOverlay(hostId, surface, in bounds))
        {
            return;
        }

        int index = FindIndex(hostId);
        if (index < 0)
        {
            AttachUnderlay(hostId, surface);
            index = FindIndex(hostId);
            if (index < 0)
            {
                return;
            }
        }

        ref AttachedUnderlayEntry entry = ref _entries[index];
        entry.Visible = bounds.IsVisible && bounds.ClipWidth > 0f && bounds.ClipHeight > 0f && bounds.Width > 0f && bounds.Height > 0f;
        if (entry.ClipLayer is null)
        {
            return;
        }

        if (surface.NativeLayerHandle != 0 &&
            (entry.ChildLayer is null || entry.ChildLayer.Handle.Handle != surface.NativeLayerHandle))
        {
            CALayer? newChild = Runtime.GetNSObject<CALayer>(surface.NativeLayerHandle);
            if (newChild is not null)
            {
                entry.ChildLayer?.RemoveFromSuperLayer();
                entry.ClipLayer.AddSublayer(newChild);
                entry.ChildLayer = newChild;
            }
        }

        CATransaction.Begin();
        try
        {
            CATransaction.DisableActions = true;
            if (!bounds.IsVisible || bounds.ClipWidth <= 0f || bounds.ClipHeight <= 0f || bounds.Width <= 0f || bounds.Height <= 0f)
            {
                entry.ClipLayer.Hidden = true;
                return;
            }

            // UIKit CALayer uses top-left origin matching Ravia logical coordinates.
            entry.ClipLayer.Hidden = false;
            entry.ClipLayer.Frame = new CGRect(bounds.ClipX, bounds.ClipY, bounds.ClipWidth, bounds.ClipHeight);
            if (entry.ChildLayer is not null)
            {
                entry.ChildLayer.Frame = new CGRect(
                    bounds.X - bounds.ClipX,
                    bounds.Y - bounds.ClipY,
                    bounds.Width,
                    bounds.Height);
            }
        }
        finally
        {
            CATransaction.Commit();
        }
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (_disposed)
        {
            return;
        }

        if (TryDetachOverlay(hostId, surface))
        {
            return;
        }

        int index = FindIndex(hostId);
        if (index < 0)
        {
            surface.OnDetached();
            return;
        }

        AttachedUnderlayEntry entry = _entries[index];
        int last = --_entryCount;
        if (index != last)
        {
            _entries[index] = _entries[last];
        }

        _entries[last] = default;

        CATransaction.Begin();
        try
        {
            CATransaction.DisableActions = true;
            entry.ChildLayer?.RemoveFromSuperLayer();
            entry.ClipLayer?.RemoveFromSuperLayer();
            entry.ClipLayer?.Dispose();
        }
        finally
        {
            CATransaction.Commit();
        }

        surface.OnDetached();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseOverlays();
        for (int i = 0; i < _entryCount; i++)
        {
            _entries[i].ChildLayer?.RemoveFromSuperLayer();
            _entries[i].ClipLayer?.RemoveFromSuperLayer();
            _entries[i].ClipLayer?.Dispose();
            _entries[i] = default;
        }

        _entryCount = 0;
    }

    /// <inheritdoc />
    public int VisibleTrueUnderlayCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _entryCount; i++)
            {
                if (_entries[i].Visible)
                {
                    count++;
                }
            }

            return count;
        }
    }

    private void AppendEntry(in AttachedUnderlayEntry entry)
    {
        if (_entryCount == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_entryCount++] = entry;
    }

    private int FindIndex(uint hostId)
    {
        for (int i = 0; i < _entryCount; i++)
        {
            if (_entries[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }
}
