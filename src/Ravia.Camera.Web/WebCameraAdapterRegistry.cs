using Ravia.Web;

namespace Ravia.Camera.Web;

/// <summary>
/// Zero-reflection, zero-GC <see cref="RaviaWebHost"/> adapter registry for <see cref="CameraView"/>,
/// reconciling the live <see cref="BrowserCameraSession"/> into a muted <c>&lt;video&gt;</c> element bound via
/// <c>srcObject</c> (<c>source: null</c>) with deterministic self-re-arming post-prune unmount cleanup.
/// </summary>
public sealed class WebCameraAdapterRegistry : IDisposable
{
    private const uint WrapperStableKey = 0x5743_5752u; // 'WCWR'
    private const uint PreviewVideoKey = 0x5743_5056u;  // 'WCPV'
    private static readonly ReadOnlyMemory<byte> s_defaultWrapperClass = "relative w-full h-[240px] rounded-xl overflow-hidden bg-black"u8.ToArray();
    private static readonly ReadOnlyMemory<byte> s_videoFillClass = "w-full h-full object-cover"u8.ToArray();

    private sealed class CameraMountRecord
    {
        public readonly ComponentId ComponentId;
        public readonly CameraView View;
        public readonly RenderFragment ReconcileFragment;
        public BrowserCameraSession? BoundSession;

        public CameraMountRecord(ComponentId componentId, CameraView view)
        {
            ComponentId = componentId;
            View = view;
            ReconcileFragment = new RenderFragment(
                this,
                componentId,
                static (object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                {
                    var rec = (CameraMountRecord)owner;
                    rec.View.Render(ref fb, ownerId);
                });
        }
    }

    private readonly RaviaWebHost _host;
    private readonly List<CameraMountRecord> _mounts = new(4);
    private readonly RaviaCallback _sweepCallback;
    private ComponentId _armedRootId;
    private bool _sweepArmed;
    private bool _disposed;

    internal WebCameraAdapterRegistry(RaviaWebHost host)
    {
        _host = host;
        _sweepCallback = new RaviaCallback(this, static owner => ((WebCameraAdapterRegistry)owner).SweepUnmountedViews());
    }

    /// <summary>Number of currently mounted <see cref="CameraView"/> instances tracked by this web adapter.</summary>
    public int MountedViewCount => _mounts.Count;

    internal void RenderCameraView(CameraView view, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        if (_disposed)
        {
            return;
        }

        ComponentHost host = b.ComponentHost;
        SweepStaleMounts(host);

        bool isNewMount = false;
        CameraMountRecord mount;
        int existingIndex = FindMountIndex(selfId.Value);
        if (existingIndex >= 0)
        {
            CameraMountRecord existing = _mounts[existingIndex];
            if (ReferenceEquals(existing.View, view))
            {
                mount = existing;
            }
            else
            {
                existing.BoundSession?.UnbindPreviewDom();
                existing.BoundSession = null;
                _mounts.RemoveAt(existingIndex);
                mount = new CameraMountRecord(selfId, view);
                isNewMount = true;
            }
        }
        else
        {
            mount = new CameraMountRecord(selfId, view);
            isNewMount = true;
        }

        try
        {
            // Reconcile CameraView's session lifecycle & pending callbacks at 0 B GC into scratch FrameArena.
            // New mounts are tracked only after scratch reconciliation succeeds so Frame-1 throws leave zero orphans.
            b.RenderFragmentIntoScratch(in mount.ReconcileFragment, out FrameArena? _, out uint _, out uint _);

            if (isNewMount)
            {
                _mounts.Add(mount);
            }

            BrowserCameraSession? browserSession = view.Session as BrowserCameraSession;
            if (!ReferenceEquals(mount.BoundSession, browserSession))
            {
                mount.BoundSession?.UnbindPreviewDom();
                mount.BoundSession = browserSession;
            }

            ReadOnlySpan<byte> wrapperClass = b.CurrentChildClassHint.IsEmpty
                ? s_defaultWrapperClass.Span
                : b.CurrentChildClassHint;

            _ = b.OpenElement(WebNodeKind.Box, selfId.Value, WrapperStableKey, wrapperClass);
            // Critical: source MUST be null so ravia-web.js never sets <video src> and clobbers srcObject.
            b.VideoSurface(
                selfId.Value,
                PreviewVideoKey,
                s_videoFillClass.Span,
                source: null,
                showControls: false,
                autoPlay: true,
                muted: true,
                loop: false);
            b.CloseElement();

            browserSession?.BindPreviewDom(selfId.Value, PreviewVideoKey);
        }
        catch
        {
            mount.BoundSession?.UnbindPreviewDom();
            mount.BoundSession = null;
            throw;
        }
        finally
        {
            if (_mounts.Count > 0)
            {
                ArmPostPruneSweep(host);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _mounts.Count; i++)
        {
            CameraMountRecord mount = _mounts[i];
            mount.BoundSession?.UnbindPreviewDom();
            mount.BoundSession = null;
        }

        _mounts.Clear();
    }

    private int FindMountIndex(uint componentId)
    {
        for (int i = 0; i < _mounts.Count; i++)
        {
            if (_mounts[i].ComponentId.Value == componentId)
            {
                return i;
            }
        }

        return -1;
    }

    private void SweepStaleMounts(ComponentHost host)
    {
        if (_mounts.Count == 0)
        {
            return;
        }

        if (host.RootId != _armedRootId)
        {
            _sweepArmed = false;
        }

        for (int i = _mounts.Count - 1; i >= 0; i--)
        {
            CameraMountRecord mount = _mounts[i];
            if (!host.IsMounted(mount.ComponentId))
            {
                mount.BoundSession?.UnbindPreviewDom();
                mount.BoundSession = null;
                _mounts.RemoveAt(i);
            }
        }
    }

    private void ArmPostPruneSweep(ComponentHost host)
    {
        if (_mounts.Count == 0)
        {
            return;
        }

        if (host.RootId != _armedRootId)
        {
            _sweepArmed = false;
            SweepStaleMounts(host);
        }

        if (!_sweepArmed && _mounts.Count > 0)
        {
            _sweepArmed = true;
            _armedRootId = host.RootId;
            host.EnqueuePostPruneCallback(_sweepCallback);
        }
    }

    private void SweepUnmountedViews()
    {
        _sweepArmed = false;
        if (_disposed || _mounts.Count == 0)
        {
            return;
        }

        for (int i = _mounts.Count - 1; i >= 0; i--)
        {
            CameraMountRecord mount = _mounts[i];
            if (!_host.Components.IsMounted(mount.ComponentId))
            {
                mount.BoundSession?.UnbindPreviewDom();
                mount.BoundSession = null;
                _mounts.RemoveAt(i);
            }
        }

        // Self-re-arm while active camera views remain so future unmount frames are always swept at 0 B GC.
        if (_mounts.Count > 0)
        {
            ArmPostPruneSweep(_host.Components);
        }
    }
}
