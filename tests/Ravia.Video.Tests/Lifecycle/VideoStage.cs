using Xunit;

namespace Ravia.Video.Tests.Lifecycle;

internal enum StageStep
{
    Idle,
    CachedRedraw,
    FullRender,
}

/// <summary>The places where the runtime hands a pending controller seek to a player.</summary>
public enum SeekSite
{
    Render,
    Tick,
    Prepare,
    CachedRedraw,
}

/// <summary>
/// Drives one <see cref="ComponentHost"/> with the calls and the order of <c>FrameLoopController</c>, without the
/// host assembly or an engine. Uses public API only.
/// </summary>
internal sealed class VideoStage : IDisposable
{
    private readonly FrameArena _arena = new();
    private readonly NativeHostManager _underlays;
    private bool _rendered;
    private bool _layoutDirty;

    public VideoStage(IVideoSurfaceBackend? backend, IVideoPlayerFactory? factory, VideoRoot root)
    {
        Root = root;
        Manager = new VideoManager(backend, factory);
        _underlays = new NativeHostManager(Underlays);
        Host.AttachVideoManager(Manager);
        Host.AttachNativeHostManager(_underlays);
        Host.SetCrossThreadWakeup(() => Wakeups++);
        _ = Host.MountRoot(root);
    }

    public ComponentHost Host { get; } = new();
    public VideoManager Manager { get; }
    public VideoRoot Root { get; }
    public RecordingUnderlayBackend Underlays { get; } = new();
    public int Wakeups { get; private set; }

    public bool IsDirty => !_rendered || _layoutDirty || Host.HasDirtyComponents || Host.HasPendingVideoRedraws;

    /// <summary>Handle of the first clear video node in the current frame.</summary>
    public VideoHandle NodeHandle
    {
        get
        {
            foreach (ref readonly ElementNode node in _arena.ActiveNodes)
            {
                if (node.Kind == ElementKind.Video)
                {
                    return node.VideoHandle;
                }
            }

            return VideoHandle.None;
        }
    }

    public int CountNodes(ElementKind kind)
    {
        int count = 0;
        foreach (ref readonly ElementNode node in _arena.ActiveNodes)
        {
            count += node.Kind == kind ? 1 : 0;
        }

        return count;
    }

    /// <summary>First half of a full frame: component render, slot reconciliation and pruning.</summary>
    public void Render()
    {
        InteractionSnapshot interaction = default;
        Host.BeginRenderFrame();
        FrameBuilder builder = _arena.BeginFrame(320, 180, 1, in interaction, Host);
        Host.RenderRoot(ref builder, Host.RootId);
        Host.PruneUnvisitedChildren();
    }

    /// <summary>Second half of a full frame: native handles, frame submission and underlays.</summary>
    public void Prepare()
    {
        if (Host.HasVideos)
        {
            Host.PrepareVideos(_arena);
        }

        _ = Host.SyncNativeHosts(_arena);
        _rendered = true;
        _layoutDirty = false;
    }

    public StageStep Step()
    {
        if (!_rendered || _layoutDirty || Host.HasDirtyComponents)
        {
            return StepFull();
        }

        if (!Host.HasPendingVideoRedraws)
        {
            return StageStep.Idle;
        }

        if (Host.SubmitDirtyVideosOnly())
        {
            return StageStep.CachedRedraw;
        }

        return Host.HasVideosNeedingPrepare ? StepFull() : StageStep.Idle;
    }

    public bool Tick(float seconds = 1f / 30f) => Host.TickVideos(seconds);

    /// <summary>Renders until nothing is pending. Fails if the loop does not settle.</summary>
    public void Settle()
    {
        for (int i = 0; i < 8; i++)
        {
            if (!IsDirty)
            {
                return;
            }

            _ = Step();
        }

        throw new InvalidOperationException("The frame loop did not settle within 8 steps.");
    }

    /// <summary>
    /// Runs rounds of a tick and a step that must find nothing to do. The dirty flag is read around each call, because a
    /// step is also idle after a requested redraw that gave no frame.
    /// </summary>
    public void AssertSilent(int rounds)
    {
        int wakeups = Wakeups;
        for (int i = 0; i < rounds; i++)
        {
            Assert.False(IsDirty, $"Work was pending before tick {i}.");
            Assert.False(Tick(), $"Tick {i} asked for a frame.");
            Assert.False(IsDirty, $"Tick {i} left work pending.");
            Assert.Equal(StageStep.Idle, Step());
            Assert.False(IsDirty, $"Step {i} left work pending.");
        }

        Assert.Equal(wakeups, Wakeups);
        Assert.False(Host.HasActiveVideoPlayback);
    }

    /// <summary>Seeks through the controller so that exactly the given site applies it.</summary>
    public void SeekAt(SeekSite site, IVideoController controller, double seconds)
    {
        switch (site)
        {
            case SeekSite.Render:
                controller.Seek(seconds);
                Render();
                break;
            case SeekSite.Tick:
                controller.Seek(seconds);
                _ = Tick();
                break;
            case SeekSite.Prepare:
                Render();
                controller.Seek(seconds);
                Prepare();
                break;
            default:
                controller.Seek(seconds);
                _ = Host.SubmitDirtyVideosOnly();
                break;
        }
    }

    /// <summary>Completes the frame that <see cref="SeekAt"/> left open.</summary>
    public void FinishFrame(SeekSite site)
    {
        if (site == SeekSite.Render)
        {
            Prepare();
        }
    }

    public void Resize() => _layoutDirty = true;

    public void Dispose()
    {
        Host.AttachNativeHostManager(null);
        Host.AttachVideoManager(null);
        _underlays.Dispose();
        Manager.Dispose();
        _arena.Dispose();
    }

    private StageStep StepFull()
    {
        Render();
        Prepare();
        return StageStep.FullRender;
    }
}

/// <summary>Props and received events of one video element.</summary>
internal sealed class VideoItem
{
    public string? Source { get; set; } = "third://a";
    public IVideoController? Controller { get; set; }
    public bool Playing { get; set; }
    public bool Loop { get; set; }
    public bool Drm { get; set; }
    public bool Visible { get; set; } = true;
    public uint Key { get; set; } = 1;

    public int StateEvents { get; private set; }
    public int TimeEvents { get; private set; }
    public int EndedEvents { get; private set; }
    public int ErrorEvents { get; private set; }
    public int LastErrorCode { get; private set; }

    public void Render(scoped ref FrameBuilder b, ushort eventSlot)
    {
        if (!Visible)
        {
            return;
        }

        var style = Style.Default with { Width = Dimension.Px(64), Height = Dimension.Px(36) };
        var props = new VideoProps(Source, Controller, Playing, muted: true, Loop, drmProtected: Drm);
        _ = b.OpenVideo(in style, in props, b.OwnerId.Value, Key, InteractionFlags.None, eventSlot);
        b.CloseVideo();
    }

    public void Receive(in UiEvent e)
    {
        switch (e.Kind)
        {
            case UiEventKind.VideoStateChanged:
                StateEvents++;
                break;
            case UiEventKind.VideoTimeUpdated:
                TimeEvents++;
                break;
            case UiEventKind.VideoEnded:
                EndedEvents++;
                break;
            case UiEventKind.VideoError:
                ErrorEvents++;
                LastErrorCode = e.MediaErrorCode;
                break;
        }
    }
}

/// <summary>Root with one or two videos, either in its own body or inside a child that the runtime can memoize.</summary>
internal sealed class VideoRoot(VideoItem first, VideoItem? second = null, bool inChild = false) : RaviaComponent
{
    private Leaf? _leaf;
    private ComponentId _leafId;

    public int LeafRenders => _leaf?.Renders ?? 0;

    public void Changed() => StateHasChanged();

    public override void Render(scoped ref FrameBuilder b)
    {
        Style style = Style.Default;
        _ = b.OpenCol(in style);
        if (inChild)
        {
            if (_leaf is null)
            {
                _leaf = new Leaf(first, second);
                _leafId = b.MountChild(b.OwnerId, 1, 1, _leaf);
            }

            b.RenderChild(_leaf, _leafId, paramsChanged: false);
        }
        else
        {
            first.Render(ref b, 1);
            second?.Render(ref b, 2);
        }

        b.CloseCol();
    }

    public override void DispatchEvent(int slotId, in UiEvent e) => (slotId == 1 ? first : second)?.Receive(in e);

    private sealed class Leaf(VideoItem first, VideoItem? second) : RaviaComponent
    {
        public int Renders { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Renders++;
            first.Render(ref b, 1);
            second?.Render(ref b, 2);
        }

        public override void DispatchEvent(int slotId, in UiEvent e) => (slotId == 1 ? first : second)?.Receive(in e);
    }
}
