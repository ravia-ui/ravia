using System.Diagnostics.CodeAnalysis;
using Android.Graphics;
using Android.Runtime;
using Android.Views;

namespace Ravia.Host.Android;

/// <summary>
/// Public extension implemented by Android underlay surfaces (e.g., secure <see cref="SurfaceView"/>
/// for Widevine L1 DRM playback or <c>Ravia.Camera.Android</c> live camera underlays) so
/// <see cref="AndroidNativeHostBackend"/> can attach the managed <see cref="View"/> directly without
/// raw JNI handle wrapping.
/// </summary>
public interface IAndroidNativeHostSurface : INativeHostSurface
{
    /// <summary>Managed Android <see cref="View"/> to mount inside the underlay container.</summary>
    View? NativeView { get; }
}

/// <summary>
/// Additive extension of <see cref="IAndroidNativeHostSurface"/> allowing interactive overlay adapters
/// (such as <see cref="AndroidNativeViewAdapter{TProps}"/>) to lazily create their Android <see cref="View"/>
/// using the host container's <see cref="global::Android.Content.Context"/> — supporting both
/// <see cref="AndroidRaviaActivity"/> and Add-to-App <see cref="RaviaView"/> even when
/// <see cref="IAndroidHostHooks"/> is unavailable.
/// </summary>
public interface IAndroidContextNativeHostSurface : IAndroidNativeHostSurface
{
    /// <summary>Resolves or lazily creates the Android <see cref="View"/> using <paramref name="context"/>.</summary>
    View? ResolveNativeView(global::Android.Content.Context context);
}

/// <summary>
/// Sibling <see cref="FrameLayout"/> underlay backend for Android <c>&lt;NativeHost&gt;</c>
/// and <c>&lt;Video DrmProtected="true"&gt;</c>, plus interactive overlays (always available, D23). True underlays
/// are only mounted when <see cref="AndroidRaviaActivity.EnableNativeHostUnderlay"/> is opted in.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed partial class AndroidNativeHostBackend : INativeHostBackend, IUnderlayPlacementPolicy, IDisposable
{
    private struct AttachedEntry
    {
        public uint HostId;
        public View? View;
        public bool Visible;
    }

    private readonly FrameLayout _rootLayout;
    private readonly FrameLayout? _underlayContainer;
    private readonly Func<float> _getDpiScale;
    private AttachedEntry[] _entries = new AttachedEntry[4];
    private int _entryCount;
    private bool _disposed;
    private bool _underlayRequested;

    public AndroidNativeHostBackend(FrameLayout rootLayout, FrameLayout? underlayContainer, Func<float> getDpiScale)
    {
        ArgumentNullException.ThrowIfNull(rootLayout);
        ArgumentNullException.ThrowIfNull(getDpiScale);
        _rootLayout = rootLayout;
        _underlayContainer = underlayContainer;
        _getDpiScale = getDpiScale;
    }

    internal bool RequiresLowerSurface { get; set; }

    private static bool IsLowerSurface(View? view) =>
        OperatingSystem.IsAndroidVersionAtLeast(36) && view is SurfaceView { CompositionOrder: < -1 };

    public bool SupportsUnderlay(INativeHostSurface surface) =>
        !RequiresLowerSurface || (surface is IAndroidNativeHostSurface android && IsLowerSurface(android.NativeView));

    public void SetUnderlayModeActive(bool active)
    {
        _underlayRequested = active;
        ApplyUnderlayMode(!_surfaceHidden && active && VisibleTrueUnderlayCount > 0);
    }

    // D10b: the underlay container is only shown while a visible true underlay exists (overlays never need it).
    private void ApplyUnderlayMode(bool active)
    {
        if (_disposed || _underlayContainer is null)
        {
            return;
        }

        _underlayContainer.Visibility = active ? ViewStates.Visible : ViewStates.Invisible;
    }

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (_disposed || TryAttachOverlay(hostId, surface) || _underlayContainer is null)
        {
            return;
        }

        View? view = ResolveView(surface);
        if (view is null)
        {
            surface.OnAttached(_underlayContainer.Handle);
            return;
        }

        if (FindIndex(hostId) >= 0)
        {
            DetachUnderlay(hostId, surface);
        }

        if (view.Parent is ViewGroup existingParent)
        {
            existingParent.RemoveView(view);
        }

        view.Visibility = ViewStates.Gone;
        _underlayContainer.AddView(view, new FrameLayout.LayoutParams(1, 1));

        if (_entryCount == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_entryCount++] = new AttachedEntry
        {
            HostId = hostId,
            View = view,
        };
        surface.OnAttached(_underlayContainer.Handle);
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds)
    {
        if (_disposed)
        {
            return;
        }

        if (TryUpdateOverlay(hostId, surface, in bounds) || _underlayContainer is null)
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

        View? view = _entries[index].View;
        _entries[index].Visible = bounds.IsVisible && bounds.ClipWidth > 0f && bounds.ClipHeight > 0f && bounds.Width > 0f && bounds.Height > 0f;
        if (view is null)
        {
            return;
        }

        if (!bounds.IsVisible || bounds.ClipWidth <= 0f || bounds.ClipHeight <= 0f || bounds.Width <= 0f || bounds.Height <= 0f)
        {
            if (view.HasFocus) view.ClearFocus();
            view.Visibility = ViewStates.Gone;
            return;
        }

        float scale = bounds.DpiScale > 0f ? bounds.DpiScale : _getDpiScale();
        int leftPx = (int)MathF.Round(bounds.X * scale);
        int topPx = (int)MathF.Round(bounds.Y * scale);
        int widthPx = Math.Max(1, (int)MathF.Round(bounds.Width * scale));
        int heightPx = Math.Max(1, (int)MathF.Round(bounds.Height * scale));

        if (view.LayoutParameters is FrameLayout.LayoutParams lp)
        {
            if (lp.Width != widthPx || lp.Height != heightPx || lp.LeftMargin != leftPx || lp.TopMargin != topPx)
            {
                lp.Width = widthPx;
                lp.Height = heightPx;
                lp.LeftMargin = leftPx;
                lp.TopMargin = topPx;
                view.LayoutParameters = lp;
            }
        }
        else
        {
            var newLp = new FrameLayout.LayoutParams(widthPx, heightPx)
            {
                LeftMargin = leftPx,
                TopMargin = topPx,
            };
            view.LayoutParameters = newLp;
        }

        int clipLeft = (int)MathF.Floor((bounds.ClipX - bounds.X) * scale);
        int clipTop = (int)MathF.Floor((bounds.ClipY - bounds.Y) * scale);
        int clipRight = (int)MathF.Ceiling(((bounds.ClipX + bounds.ClipWidth) - bounds.X) * scale);
        int clipBottom = (int)MathF.Ceiling(((bounds.ClipY + bounds.ClipHeight) - bounds.Y) * scale);
        bool needsClip = clipLeft > 0 || clipTop > 0 || clipRight < widthPx || clipBottom < heightPx;
        view.ClipBounds = needsClip ? new Rect(clipLeft, clipTop, clipRight, clipBottom) : null;
        view.Visibility = ViewStates.Visible;
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (_disposed || TryDetachOverlay(hostId, surface))
        {
            return;
        }

        int index = FindIndex(hostId);
        if (index < 0)
        {
            surface.OnDetached();
            return;
        }

        View? view = _entries[index].View;
        int last = --_entryCount;
        if (index != last)
        {
            _entries[index] = _entries[last];
        }

        _entries[last] = default;

        if (view is not null && view.Handle != nint.Zero)
        {
            _underlayContainer?.RemoveView(view);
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
            View? view = _entries[i].View;
            if (view is not null && view.Handle != nint.Zero)
            {
                _underlayContainer?.RemoveView(view);
            }

            _entries[i] = default;
        }

        _entryCount = 0;
    }

    private static View? ResolveView(INativeHostSurface surface)
    {
        if (surface is IAndroidNativeHostSurface androidSurface)
        {
            return androidSurface.NativeView;
        }

        if (surface.NativeLayerHandle != 0)
        {
            return Java.Lang.Object.GetObject<View>(surface.NativeLayerHandle, JniHandleOwnership.DoNotTransfer);
        }

        return null;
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
                    if (RequiresLowerSurface && !IsLowerSurface(_entries[i].View)) return 0;
                    count++;
                }
            }

            return count;
        }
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
