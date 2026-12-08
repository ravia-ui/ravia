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
/// Sibling <see cref="FrameLayout"/> underlay backend for Android <c>&lt;NativeHost&gt;</c>
/// and <c>&lt;Video DrmProtected="true"&gt;</c>. Only activated when
/// <see cref="AndroidRaviaActivity.EnableNativeHostUnderlay"/> is opted in.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidNativeHostBackend : INativeHostBackend, IDisposable
{
    private struct AttachedEntry
    {
        public uint HostId;
        public View? View;
    }

    private readonly FrameLayout _underlayContainer;
    private readonly Func<float> _getDpiScale;
    private AttachedEntry[] _entries = new AttachedEntry[4];
    private int _entryCount;
    private bool _disposed;

    public AndroidNativeHostBackend(FrameLayout underlayContainer, Func<float> getDpiScale)
    {
        ArgumentNullException.ThrowIfNull(underlayContainer);
        ArgumentNullException.ThrowIfNull(getDpiScale);
        _underlayContainer = underlayContainer;
        _getDpiScale = getDpiScale;
    }

    public void SetUnderlayModeActive(bool active)
    {
        if (_disposed)
        {
            return;
        }

        _underlayContainer.Visibility = active ? ViewStates.Visible : ViewStates.Invisible;
    }

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (_disposed)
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
        if (view is null)
        {
            return;
        }

        if (!bounds.IsVisible || bounds.ClipWidth <= 0f || bounds.ClipHeight <= 0f || bounds.Width <= 0f || bounds.Height <= 0f)
        {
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
        if (_disposed)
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
            _underlayContainer.RemoveView(view);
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
        for (int i = 0; i < _entryCount; i++)
        {
            View? view = _entries[i].View;
            if (view is not null && view.Handle != nint.Zero)
            {
                _underlayContainer.RemoveView(view);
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
