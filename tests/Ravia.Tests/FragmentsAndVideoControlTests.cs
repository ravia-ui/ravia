using Ravia.Gpu;
using Ravia.Host;
using Ravia.Video;
using Xunit;

namespace Ravia.Tests;

public sealed class FragmentsAndVideoControlTests
{
    [Fact]
    public void Style_And_StyleOverride_ValueEquality_And_LosslessResets_AllocateZeroBytes()
    {
        Style baseStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            Width = Dimension.Px(300f),
            Height = Dimension.Px(200f),
            Padding = new Edges(10f, 20f, 30f, 40f),
            Margin = new Edges(1f, 2f, 3f, 4f),
            Inset = new Edges(5f, 6f, 7f, 8f),
            BorderRadius = new Corners(8f, 8f, 8f, 8f),
            FlexShrink = 1f,
            Background = ColorToken.FromRgba(10, 20, 30, 255),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            ImageFit = ImageFit.Contain,
            AspectRatio = AspectRatioPreset.Video,
        };

        // 1. Style.Equals via IEquatable<Style> & RaviaParameterComparer must not box (0 B GC).
        Style copy = baseStyle;
        Assert.True(baseStyle.Equals(copy));
        Assert.Equal(baseStyle.GetHashCode(), copy.GetHashCode());
        Assert.False(RaviaParameterComparer.For(baseStyle).HasChanged(copy, out _));

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        bool eq = false;
        for (int i = 0; i < 64; i++)
        {
            eq = RaviaParameterComparer.For(baseStyle).HasChanged(copy, out _);
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(eq);
        Assert.Equal(0L, allocAfter - allocBefore);

        // 2. Partial edge override (px-2 -> left/right only) preserves top/bottom, and resets (p-0, rounded-none, shrink-0, w-auto, flags clear) work losslessly.
        var patchValues = Style.Default with
        {
            Width = Dimension.Auto,
            Padding = new Edges(0f, 8f, 0f, 8f),
            BorderRadius = Corners.Zero,
            FlexShrink = 0f,
            Background = ColorToken.Transparent,
            Flags = StyleFlags.None,
        };
        StyleOverrideMask patchMask =
            StyleOverrideMask.Width |
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.RadiusAll |
            StyleOverrideMask.FlexShrink |
            StyleOverrideMask.Background |
            StyleOverrideMask.TextNoWrap |
            StyleOverrideMask.TextEllipsis;

        var ov = new StyleOverride(in patchValues, patchMask);
        Assert.True(ov.HasAny);
        Assert.True(ov.Has(StyleOverrideMask.PaddingLeft));
        Assert.False(ov.Has(StyleOverrideMask.PaddingTop));

        Style merged = ov.Apply(in baseStyle);
        Assert.Equal(Dimension.Auto, merged.Width);
        Assert.Equal(Dimension.Px(200f), merged.Height); // untouched
        Assert.Equal(10f, merged.Padding.Top);           // untouched!
        Assert.Equal(8f, merged.Padding.Right);          // overridden!
        Assert.Equal(30f, merged.Padding.Bottom);        // untouched!
        Assert.Equal(8f, merged.Padding.Left);           // overridden!
        Assert.Equal(Corners.Zero, merged.BorderRadius); // lossless reset!
        Assert.Equal(0f, merged.FlexShrink);             // lossless reset!
        Assert.Equal(ColorToken.Transparent, merged.Background);
        Assert.Equal(StyleFlags.None, merged.Flags & (StyleFlags.TextNoWrap | StyleFlags.TextEllipsis));
        Assert.Equal(ImageFit.Contain, merged.ImageFit); // untouched flag bits preserved!
        Assert.Equal(AspectRatioPreset.Video, merged.AspectRatio);
    }

    [Fact]
    public void RenderFragment_ForceRender_RerendersParentStateWithoutSpuriousOnParametersSet()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new FragmentParentComponent();
        ComponentId parentId = host.MountRoot(parent);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: initial mount triggers OnParametersSet once and renders parent count = 0.
        RenderPass();
        Assert.NotNull(parent.LastChild);
        Assert.Equal(1, parent.LastChild!.ParametersSetCount);
        Assert.Equal(1, parent.LastChild.RenderCount);
        Assert.Equal(0, parent.LastRenderedFragmentCount);

        // Frame 2: mutate parent state referenced inside the fragment ONLY (child parameters unchanged!).
        parent.IncrementCount();
        RenderPass();
        Assert.Equal(1, parent.LastChild.ParametersSetCount); // NO spurious OnParametersSet()!
        Assert.Equal(2, parent.LastChild.RenderCount);        // Child re-rendered via forceRender: true!
        Assert.Equal(1, parent.LastRenderedFragmentCount);    // Fresh parent state observed!

        // Frame 3: change child's actual parameter -> OnParametersSet fires!
        parent.SetChildTitle("Updated");
        RenderPass();
        Assert.Equal(2, parent.LastChild.ParametersSetCount);
        Assert.Equal(3, parent.LastChild.RenderCount);
    }

    [Fact]
    public void UiCommand_ContextCommandTable_RoutesLoopedEvents_And_PrunesOnUnmount()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var parent = new ContextCommandParentComponent();
        ComponentId parentId = host.MountRoot(parent);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 200f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        RenderPass();
        Assert.Equal(2, host.ContextCommands.ActiveCount);
        Assert.Equal(2, parent.MountedChildren.Count);

        // Click item 0's button -> routes via UiCommand to child 0 ONLY.
        var click0 = new UiEvent(UiEventKind.Click, stableKey: parent.ButtonKeys[0]);
        Assert.True(host.DispatchEvent(parentId, ContextCommandParentComponent.ButtonSlotId, in click0));
        Assert.Equal(1, parent.MountedChildren[0].ToggleCount);
        Assert.Equal(0, parent.MountedChildren[1].ToggleCount);

        // Click item 1's button -> routes via UiCommand to child 1 ONLY.
        var click1 = new UiEvent(UiEventKind.Click, stableKey: parent.ButtonKeys[1]);
        Assert.True(host.DispatchEvent(parentId, ContextCommandParentComponent.ButtonSlotId, in click1));
        Assert.Equal(1, parent.MountedChildren[0].ToggleCount);
        Assert.Equal(1, parent.MountedChildren[1].ToggleCount);

        // Unmount children -> ContextCommandTable prunes both bindings cleanly (no dangling references).
        parent.ShowItems = false;
        parent.MarkDirty();
        RenderPass();
        Assert.Equal(0, host.ContextCommands.ActiveCount);
        Assert.False(host.TryInvokeContextCommand(parentId, ContextCommandParentComponent.ButtonSlotId, in click0));
    }

    [Fact]
    public void VideoController_ImperativeCommands_ComposeLosslesslyUnderBursts_InvokeWakeup_And_ZeroGc()
    {
        var ctrl = new VideoController();
        int wakeups = 0;
        ctrl.AttachCommandWakeup(() => wakeups++);

        // Warmup
        ctrl.Play();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand first));
        Assert.Equal(VideoControlCommand.Play, first);
        Assert.Equal(1, wakeups);

        // Lossless composition across arbitrary bursts (>8 calls) with 0 B GC:
        long before = GC.GetAllocatedBytesForCurrentThread();

        // 1. Pause + TogglePlay -> Play; Mute + Unmute + ToggleMute -> Mute.
        ctrl.Pause();
        ctrl.TogglePlay();
        ctrl.SetMuted(true);
        ctrl.SetMuted(false);
        ctrl.ToggleMute();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c1) && c1 == VideoControlCommand.Play);
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c2) && c2 == VideoControlCommand.Mute);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 2. Odd burst (15 toggles) preserves toggle parity without overflow loss.
        for (int i = 0; i < 15; i++)
        {
            ctrl.TogglePlay();
        }

        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand oddToggle) && oddToggle == VideoControlCommand.TogglePlay);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 3. Even burst (16 toggles) cancels cleanly to None.
        for (int i = 0; i < 16; i++)
        {
            ctrl.ToggleMute();
        }

        Assert.False(ctrl.TryConsumePendingCommand(out _));

        // 4. Play + TogglePlay -> Pause; Mute + ToggleMute -> Unmute.
        ctrl.Play();
        ctrl.TogglePlay();
        ctrl.SetMuted(true);
        ctrl.ToggleMute();
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c3) && c3 == VideoControlCommand.Pause);
        Assert.True(ctrl.TryConsumePendingCommand(out VideoControlCommand c4) && c4 == VideoControlCommand.Unmute);
        Assert.False(ctrl.TryConsumePendingCommand(out _));

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void BuiltInVideo_ArbitraryLayout_SettlesOnFrame1_ResizesGrowAndShrink_And_StaysZeroIdleCpu()
    {
        const uint InitW = 800;
        const uint InitH = 480;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(InitW, InitH);
        headless.SetVideoBudget(32UL * 1024 * 1024);

        byte[] rgba = new byte[1200 * 800 * 4];
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());

        // Sidebar (200px) + Header (60px) -> available stage on 800x480 is 600x420!
        var root = new SidebarVideoLayoutComponent
        {
            Source = "synthetic://nv12",
            AutoPlay = false,
            SidebarWidth = 200f,
            HeaderHeight = 60f,
            AutoHeightMode = false,
        };

        var scene = new ComponentScene<SidebarVideoLayoutComponent>(root);
        scene.AttachVideoManager(videoManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(InitW, InitH, 1f));

        // 1. Frame 1: pre-present settle loop converges stage box (600x420) BEFORE first present!
        FrameStepResult frame1 = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, frame1.Kind);

        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBox1));
        // 600x420 constrained by 16:9 aspect (border 1px -> inner 598x336.375) -> width ~598, height ~336.
        Assert.InRange(videoBox1.Width, 595f, 601f);
        Assert.InRange(videoBox1.Height, 333f, 340f);
        Assert.True(videoBox1.X >= 199f, $"Expected video shifted right of 200px sidebar, got X={videoBox1.X}");
        Assert.True(videoBox1.Y >= 59f, $"Expected video shifted below 60px header, got Y={videoBox1.Y}");

        // 2. Drain initial metadata arrival (Ready + 640x360 + duration from Frame-1 PrepareVideos),
        // then verify strict 0.0% idle CPU: zero active playback and 10 consecutive Idle steps!
        _ = loop.StepIfDirty();
        Assert.False(scene.HasActiveVideoPlayback);
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(FrameStepKind.Idle, loop.StepIfDirty().Kind);
        }

        // 3. Window SHRINK horizontally (800 -> 500 -> stage 300x420): frame MUST shrink cleanly without overflowing!
        FrameStepResult shrinkStep = loop.HandleResize(ViewportMetrics.FromLogical(500f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, shrinkStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxShrink));
        Assert.InRange(videoBoxShrink.Width, 295f, 301f);
        Assert.InRange(videoBoxShrink.Height, 165f, 172f);

        // 4. Window GROW wider (500 -> 1100, height 480 -> stage 900x420, height-limited!):
        // Frame must be height-limited (innerH = 418 -> innerW = 418 * 16/9 = 743.1) and NEVER exceed 16:9!
        FrameStepResult growStep = loop.HandleResize(ViewportMetrics.FromLogical(1100f, 480f, 1f));
        Assert.Equal(FrameStepKind.FullRender, growStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxGrow));
        Assert.InRange(videoBoxGrow.Height, 415f, 421f);
        Assert.InRange(videoBoxGrow.Width, 740f, 748f);

        // 5. Auto-height mode (`Class="w-full"` with Height = Auto): height follows width / aspect.
        root.AutoHeightMode = true;
        root.MarkDirty();
        FrameStepResult autoStep = loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, autoStep.Kind);
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox videoBoxAuto));
        // Stage width = 1100 - 200 = 900 -> auto height ~ 900 / (16/9) = 506!
        Assert.InRange(videoBoxAuto.Width, 895f, 901f);
        Assert.InRange(videoBoxAuto.Height, 502f, 510f);
    }

    [Fact]
    public void BuiltInVideo_ControlledTwoWay_CustomControlsFragment_And_ZeroSteadyStateGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        var parent = new CustomControlsVideoParent(ctrl);
        ComponentId parentId = host.MountRoot(parent);

        void RenderFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, parentId);
            host.PruneUnvisitedChildren();
        }

        // Initial render mounts <Video> with custom <Controls Context="v">
        RenderFrame();
        Assert.True(parent.LastControlsInvoked);
        Assert.False(parent.LastSeenPlaying);

        // 1. Click custom <Button OnClick="@v.TogglePlay"> -> routes via UiCommand -> fires OnPlayingChanged(true)!
        var clickPlay = new UiEvent(UiEventKind.Click, stableKey: CustomControlsVideoParent.PlayBtnKey);
        Assert.True(host.DispatchEvent(parentId, CustomControlsVideoParent.PlayBtnSlot, in clickPlay));
        Assert.True(parent.ControlledPlaying);

        RenderFrame();
        Assert.True(parent.LastSeenPlaying);

        // 2. Imperative Controller.Pause() -> wakes Video -> drains on render -> invokes OnPlayingChanged(false)!
        ctrl.Pause();
        Assert.True(host.HasDirtyComponents);
        RenderFrame();
        Assert.False(parent.ControlledPlaying);

        // 3. Steady-state 0 B GC verification: re-rendering parent + <Video> + custom <Controls> fragment allocates 0 bytes!
        parent.MarkDirty();
        RenderFrame(); // warmup steady state

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            parent.MarkDirty();
            RenderFrame();
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    [Fact]
    public void StyleOverride_CoversAll50MaskBits_And_EqualityOperators()
    {
        // All 50 bits explicitly set on a single override applied onto Style.Default.
        Style rich = Style.Default with
        {
            Direction = FlexDirection.RowReverse,
            JustifyContent = JustifyContent.SpaceBetween,
            AlignItems = AlignItems.FlexEnd,
            FlexWrap = FlexWrap.Wrap,
            Position = PositionMode.Absolute,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Scroll,
            FontWeight = 700,
            Width = Dimension.Px(100f),
            Height = Dimension.Percent(50f),
            MinWidth = Dimension.Px(10f),
            MinHeight = Dimension.Px(20f),
            MaxWidth = Dimension.Px(400f),
            MaxHeight = Dimension.Px(300f),
            Padding = new Edges(1f, 2f, 3f, 4f),
            Margin = new Edges(5f, 6f, 7f, 8f),
            Inset = new Edges(9f, 10f, 11f, 12f),
            FlexGrow = 2f,
            FlexShrink = 0f,
            FlexBasis = Dimension.Px(64f),
            GapRow = 6f,
            GapColumn = 8f,
            BorderRadius = new Corners(2f, 4f, 6f, 8f),
            BorderWidth = 3f,
            FontSize = 18f,
            LineHeight = 24f,
            Background = ColorToken.FromRgba(1, 2, 3, 255),
            BorderColor = ColorToken.FromRgba(4, 5, 6, 255),
            TextColor = ColorToken.FromRgba(7, 8, 9, 255),
            ShadowOffsetX = 1f,
            ShadowOffsetY = 2f,
            ShadowBlur = 10f,
            ShadowSpread = 2f,
            ShadowColor = ColorToken.FromRgba(0, 0, 0, 128),
            ImageFit = ImageFit.Cover,
            AspectRatio = AspectRatioPreset.Square,
        };
        rich.Flags |= StyleFlags.TextNoWrap | StyleFlags.TextEllipsis;

        StyleOverrideMask allMask = (StyleOverrideMask)((1UL << 50) - 1UL);
        var ov1 = new StyleOverride(in rich, allMask);
        var ov2 = new StyleOverride(in rich, allMask);
        Assert.True(ov1 == ov2);
        Assert.False(ov1 != ov2);
        Assert.True(ov1.Equals((object)ov2));
        Assert.False(ov1.Equals("other"));
        Assert.Equal(ov1.GetHashCode(), ov2.GetHashCode());
        Assert.Equal(0, StyleOverride.None.GetHashCode());
        Assert.True(StyleOverride.None.Apply(Style.Default).Equals(Style.Default));

        Style applied = ov1.Apply(Style.Default);
        Assert.True(applied.Equals(rich));
        Assert.True(applied == rich);
        Assert.False(applied != rich);
        Assert.True(applied.Equals((object)rich));
        Assert.False(applied.Equals("other"));

        // Exercise RenderFragment / RenderFragment<T> / UiCommand value semantics & itemKey invocation.
        var host = new ComponentHost();
        using var arena = new FrameArena();
        var dummy = new FragmentChildComponent();
        ComponentId id = host.MountRoot(dummy);
        RenderFragment f1 = new(dummy, id, static (_, scoped ref _, _, _) => { }, 7u);
        RenderFragment f1Copy = f1;
        RenderFragment f2 = new(dummy, id, static (_, scoped ref _, _, _) => { }, 7u);
        Assert.True(f1.HasValue);
        Assert.Equal(id, f1.OwnerId);
        Assert.Equal(7u, f1.ScopeKey);
        Assert.False(f1.Equals((object)"x"));
        _ = f1.GetHashCode();
        Assert.True(f1 == f1Copy);
        Assert.False(f1 != f1Copy);
        Assert.False(f1 == f2);

        RenderFragment<int> gf1 = new(dummy, id, static (_, scoped ref _, _, _, in _) => { }, 9u);
        RenderFragment<int> gf1Copy = gf1;
        Assert.True(gf1.HasValue);
        Assert.Equal(id, gf1.OwnerId);
        Assert.Equal(9u, gf1.ScopeKey);
        Assert.True(gf1 == gf1Copy);
        Assert.False(gf1 != gf1Copy);
        Assert.True(gf1.Equals((object)gf1Copy));
        Assert.False(gf1.Equals("x"));
        _ = gf1.GetHashCode();

        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        f1.Invoke(ref fb, itemKey: 11u);
        int val = 42;
        gf1.Invoke(ref fb, in val, itemKey: 13u);

        var cmd1 = new UiCommand(id, 3);
        var cmd2 = new UiCommand(id, 3);
        Assert.True(cmd1.IsValid);
        Assert.True(cmd1 == cmd2);
        Assert.False(cmd1 != cmd2);
        Assert.True(cmd1.Equals((object)cmd2));
        Assert.False(cmd1.Equals("x"));
        Assert.Equal(cmd1.GetHashCode(), cmd2.GetHashCode());
        Assert.False(UiCommand.None.IsValid);

        // Exercise ContextCommandTable resize (>8 entries) and Clear().
        for (ushort slot = 1; slot <= 12; slot++)
        {
            host.BindContextCommand(id, slot, slot, UiEventKind.Click, new UiCommand(id, slot));
        }

        Assert.Equal(12, host.ContextCommands.ActiveCount);
        host.Clear();
        Assert.Equal(0, host.ContextCommands.ActiveCount);
    }

    [Fact]
    public void BuiltInVideo_FullLifecycle_DefaultOverlay_Events_Commands_And_ScrubberDrag()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        ctrl.UpdateTelemetry(VideoPlaybackState.Playing, 2.5, 10.0, 1280, 720);
        Assert.InRange(ctrl.Progress, 0.24f, 0.26f);
        ctrl.SeekFraction(0.5f);
        Assert.True(ctrl.HasPendingSeek);
        Assert.True(ctrl.TryConsumePendingSeek(out double seekPos));
        Assert.InRange(seekPos, 4.9, 5.1);

        var video = new Ravia.Video.Video
        {
            Source = "clip1.mp4",
            Controller = ctrl,
            Title = "Demo Clip",
            AutoPlay = true,
            Loop = false,
            ShowControls = true,
            ShowHud = true,
        };
        VideoPlaybackState lastState = VideoPlaybackState.Idle;
        double lastPos = -1;
        bool ended = false;
        int lastErr = 0;
        bool? lastMutedCb = null;
        bool? lastPlayingCb = null;
        video.OnStateChanged = s => lastState = s;
        video.OnTimeUpdated = (p, _) => lastPos = p;
        video.OnEnded = () => ended = true;
        video.OnError = code => lastErr = code;
        video.OnMutedChanged = m => lastMutedCb = m;
        video.OnPlayingChanged = p => lastPlayingCb = p;

        ComponentId videoId = host.MountRoot(video);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, videoId);
            host.PruneUnvisitedChildren();
        }

        // Render default HUD + default transport bar + VideoScrubber across all playback states.
        RenderPass();
        foreach (VideoPlaybackState st in new[]
        {
            VideoPlaybackState.Loading,
            VideoPlaybackState.Ready,
            VideoPlaybackState.Playing,
            VideoPlaybackState.Paused,
            VideoPlaybackState.Idle,
        })
        {
            var stEv = new UiEvent(UiEventKind.VideoStateChanged, mediaPositionSeconds: 1.0, mediaDurationSeconds: 10.0, mediaState: st);
            host.DispatchEvent(videoId, 1, in stEv);
            Assert.Equal(st, lastState);
            RenderPass();
        }

        var timeEv = new UiEvent(UiEventKind.VideoTimeUpdated, mediaPositionSeconds: 3.5, mediaDurationSeconds: 10.0);
        host.DispatchEvent(videoId, 1, in timeEv);
        Assert.Equal(3.5, lastPos, 2);

        var endedEv = new UiEvent(UiEventKind.VideoEnded);
        host.DispatchEvent(videoId, 1, in endedEv);
        Assert.True(ended);
        Assert.Equal(false, lastPlayingCb);
        RenderPass();

        var errEv = new UiEvent(UiEventKind.VideoError, mediaErrorCode: -42);
        host.DispatchEvent(videoId, 1, in errEv);
        Assert.Equal(-42, lastErr);
        RenderPass();

        // Exercise imperative Play / Pause / TogglePlay / SetMuted / ToggleMute commands & built-in Play/Mute clicks.
        ctrl.Play();
        ctrl.ToggleMute();
        ctrl.SetMuted(false);
        ctrl.SetMuted(true);
        ctrl.TogglePlay();
        RenderPass();
        Assert.Equal(true, lastMutedCb);

        var muteClick = new UiEvent(UiEventKind.Click);
        host.DispatchEvent(videoId, 3, in muteClick);
        Assert.Equal(false, lastMutedCb);

        // Source switch resets telemetry cleanly.
        video.Source = "clip2.mp4";
        video.ShowHud = false;
        video.ShowControls = false;
        host.MarkComponentDirty(videoId);
        RenderPass();

        // Exercise custom Overlay fragment + controlled Muted.
        bool overlayCalled = false;
        video.Muted = false;
        video.Overlay = new RenderFragment<VideoControlsContext>(video, videoId, (_, scoped ref _, _, _, in _) => overlayCalled = true);
        host.MarkComponentDirty(videoId);
        RenderPass();
        Assert.True(overlayCalled);

        // Clean unmount detaches controller wakeup without throwing.
        host.Clear();

        // Exercise VideoScrubber pointer drag seeking directly.
        var scrubber = new VideoScrubber { Controller = ctrl, Progress = 0.25f };
        ComponentId scrubId = host.MountRoot(scrubber);
        host.BeginRenderFrame();
        FrameBuilder sb = arena.BeginFrame(400f, 40f, 1f);
        InteractionSnapshot sSnap = default;
        sb.AttachContext(in sSnap, host);
        host.RenderRoot(ref sb, scrubId);
        host.PruneUnvisitedChildren();

        var pDown = new UiEvent(UiEventKind.PointerDown, pointerX: 160f, pointerY: 5f);
        var pMove = new UiEvent(UiEventKind.PointerMove, pointerX: 240f, pointerY: 5f);
        var pUp = new UiEvent(UiEventKind.PointerUp, pointerX: 240f, pointerY: 5f);
        host.DispatchEvent(scrubId, 1, in pDown);
        host.DispatchEvent(scrubId, 1, in pMove);
        host.DispatchEvent(scrubId, 1, in pUp);
        Assert.True(ctrl.HasPendingSeek);
        host.Clear();
    }

    [Fact]
    public void Video_SharedControllerSwap_PreservesNewWakeup_And_DrainDoesNotReDirty()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var ctrl = new VideoController();
        var root = new SwappableVideoHostComponent(ctrl);
        ComponentId rootId = host.MountRoot(root);

        void RenderPass()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 450f, 1f);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Mount Video A
        RenderPass();
        ComponentId videoAId = root.LastVideoId;
        Assert.False(host.IsComponentDirty(videoAId));

        // Swap to Video B sharing the SAME VideoController -> Video A unmounts AFTER Video B renders!
        root.UseAlternateBranch = true;
        root.MarkDirty();
        RenderPass();
        ComponentId videoBId = root.LastVideoId;
        Assert.NotEqual(videoAId, videoBId);
        Assert.False(host.IsComponentDirty(videoBId));

        // Imperative ctrl.Pause() MUST still wake Video B (Video A's OnUnmount did NOT clobber wakeup!).
        ctrl.Pause();
        Assert.True(host.IsComponentDirty(videoBId));

        // Draining the queued command during Video B's Render MUST NOT leave Video B spuriously dirty!
        RenderPass();
        Assert.False(host.IsComponentDirty(videoBId));
    }

    [Fact]
    public void BuiltInVideo_AutoHeightWithMaxHeight_GrowsBackAfterNarrowResize()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(800, 600);
        headless.SetVideoBudget(32UL * 1024 * 1024);
        byte[] rgba = new byte[900 * 700 * 4];
        using var videoManager = new VideoManager(headless, RaviaVideo.CreateDefaultFactory());

        var root = new SidebarVideoLayoutComponent
        {
            Source = "synthetic://nv12",
            AutoPlay = false,
            SidebarWidth = 0f,
            HeaderHeight = 0f,
            AutoHeightMode = true,
            MaxHeightPx = 300f,
        };
        var scene = new ComponentScene<SidebarVideoLayoutComponent>(root);
        scene.AttachVideoManager(videoManager);

        var renderer = new RaviaApp.HeadlessFrameRenderer(ctx, headless, rgba);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 1f));
        _ = loop.StepIfDirty();
        _ = loop.StepIfDirty(); // drain metadata

        // Narrow to 320px wide -> 16:9 height ~ 180px (< 300px max-h).
        _ = loop.HandleResize(ViewportMetrics.FromLogical(320f, 600f, 1f));
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox narrowBox));
        Assert.InRange(narrowBox.Height, 176f, 184f);

        // Widen back to 800px wide -> MUST grow back to max-h=300px (NOT stay locked at 180px!).
        _ = loop.HandleResize(ViewportMetrics.FromLogical(800f, 600f, 1f));
        Assert.True(TryFindVideoNodeBox(arena, out LayoutBox wideBox));
        Assert.InRange(wideBox.Height, 295f, 301f);
        Assert.InRange(wideBox.Width, 526f, 536f);
    }

    private static bool TryFindVideoNodeBox(FrameArena arena, out LayoutBox box)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Video && i < boxes.Length)
            {
                box = boxes[i];
                return true;
            }
        }

        box = default;
        return false;
    }

    // ---- Test helper components ----

    private sealed class FragmentChildComponent : RaviaComponent
    {
        public int ParametersSetCount { get; private set; }
        public int RenderCount { get; private set; }

        [Parameter] public string? Title { get; set; }
        [Parameter] public RenderFragment ChildContent { get; set; }

        protected override void OnParametersSet() => ParametersSetCount++;

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            Style s = Style.Default;
            _ = b.OpenCol(in s);
            ChildContent.Invoke(ref b);
            b.CloseCol();
        }
    }

    private sealed class FragmentParentComponent : RaviaComponent
    {
        private int _count;
        private string _childTitle = "Initial";

        public FragmentChildComponent? LastChild { get; private set; }
        public int LastRenderedFragmentCount { get; private set; } = -1;

        public void IncrementCount()
        {
            _count++;
            StateHasChanged();
        }

        public void SetChildTitle(string title)
        {
            _childTitle = title;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild<FragmentChildComponent>(selfId, 1u, 0u, out FragmentChildComponent? child, out ComponentId childId))
            {
                child = new FragmentChildComponent();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            LastChild = child;
            bool changed = false;
            if (RaviaParameterComparer.For(child.Title).HasChanged(_childTitle, out string? nextTitle))
            {
                child.Title = nextTitle;
                changed = true;
            }

            var frag = new RenderFragment(this, selfId, FragThunk, 0u);
            if (RaviaParameterComparer.For(child.ChildContent).HasChanged(frag, out RenderFragment nextFrag))
            {
                child.ChildContent = nextFrag;
                changed = true;
            }

            b.RenderChild(child, childId, changed, forceRender: true);
        }

        private static void FragThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey) =>
            ((FragmentParentComponent)owner).FragBody(ref b, selfId, scopeKey);

        private void FragBody(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey)
        {
            _ = selfId;
            _ = scopeKey;
            LastRenderedFragmentCount = _count;
            Style s = Style.Default;
            _ = b.Text(in s, $"Count={_count}");
        }
    }

    private sealed class ContextCommandChildComponent : RaviaComponent
    {
        private const ushort ToggleSlot = 1;
        public int ToggleCount { get; private set; }

        [Parameter] public RenderFragment<UiCommand> Body { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var cmd = new UiCommand(selfId, ToggleSlot);
            Body.Invoke(ref b, in cmd);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ToggleSlot && e.Kind == UiEventKind.Click)
            {
                ToggleCount++;
            }
        }
    }

    private sealed class ContextCommandParentComponent : RaviaComponent
    {
        public const ushort ButtonSlotId = 1;
        public bool ShowItems { get; set; } = true;
        public List<ContextCommandChildComponent> MountedChildren { get; } = new();
        public List<uint> ButtonKeys { get; } = new();

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            MountedChildren.Clear();
            ButtonKeys.Clear();
            if (!ShowItems)
            {
                return;
            }

            for (uint i = 0; i < 2; i++)
            {
                uint itemKey = RaviaKeys.Combine(10u, i);
                if (!b.TryGetChild<ContextCommandChildComponent>(selfId, 1u, itemKey, out ContextCommandChildComponent? child, out ComponentId childId))
                {
                    child = new ContextCommandChildComponent();
                    childId = b.MountChild(selfId, 1u, itemKey, child);
                }

                MountedChildren.Add(child);
                var frag = new RenderFragment<UiCommand>(this, selfId, BodyThunk, itemKey);
                bool changed = false;
                if (RaviaParameterComparer.For(child.Body).HasChanged(frag, out RenderFragment<UiCommand> nextFrag))
                {
                    child.Body = nextFrag;
                    changed = true;
                }

                b.RenderChild(child, childId, changed, forceRender: true);
            }
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == ButtonSlotId && e.Kind == UiEventKind.Click)
            {
                _ = InvokeContextCommand(slotId, in e);
            }
        }

        private static void BodyThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in UiCommand cmd) =>
            ((ContextCommandParentComponent)owner).BodyImpl(ref b, selfId, scopeKey, in cmd);

        private void BodyImpl(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in UiCommand cmd)
        {
            uint key = RaviaKeys.Combine(1u, scopeKey);
            ButtonKeys.Add(key);
            b.BindContextCommand(selfId, key, ButtonSlotId, UiEventKind.Click, cmd);
            Style s = FrameBuilder.ButtonDefaultStyle;
            _ = b.OpenButton(in s, selfId.Value, key, InteractionFlags.Clickable, ButtonSlotId);
            b.CloseButton();
        }
    }

    private sealed class SidebarVideoLayoutComponent : RaviaComponent
    {
        public string Source { get; set; } = "synthetic://nv12";
        public bool AutoPlay { get; set; }
        public float SidebarWidth { get; set; } = 200f;
        public float HeaderHeight { get; set; } = 60f;
        public bool AutoHeightMode { get; set; }
        public float MaxHeightPx { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootRow = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            Style sidebar = Style.Default with
            {
                Width = Dimension.Px(SidebarWidth),
                Height = Dimension.Percent(100f),
                FlexShrink = 0f,
            };
            Style mainCol = Style.Default with
            {
                Direction = FlexDirection.Column,
                FlexGrow = 1f,
                MinWidth = Dimension.Px(0f),
                MinHeight = Dimension.Px(0f),
                Height = Dimension.Percent(100f),
            };
            Style header = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(HeaderHeight),
                FlexShrink = 0f,
            };

            _ = b.OpenRow(in rootRow);
            _ = b.Box(in sidebar);
            _ = b.OpenCol(in mainCol);
            _ = b.Box(in header);

            if (!b.TryGetChild<Ravia.Video.Video>(selfId, 1u, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, 1u, 0u, video);
            }

            StyleOverride videoOverride = AutoHeightMode
                ? (MaxHeightPx > 0f
                    ? new StyleOverride(
                        Style.Default with { Width = Dimension.Percent(100f), MaxHeight = Dimension.Px(MaxHeightPx) },
                        StyleOverrideMask.Width | StyleOverrideMask.MaxHeight)
                    : new StyleOverride(
                        Style.Default with { Width = Dimension.Percent(100f) },
                        StyleOverrideMask.Width))
                : new StyleOverride(
                    Style.Default with { FlexGrow = 1f, Width = Dimension.Percent(100f) },
                    StyleOverrideMask.FlexGrow | StyleOverrideMask.Width);

            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged(Source, out string? nextSrc))
            {
                video.Source = nextSrc;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.AutoPlay).HasChanged(AutoPlay, out bool nextAuto))
            {
                video.AutoPlay = nextAuto;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Style).HasChanged(videoOverride, out StyleOverride nextStyle))
            {
                video.Style = nextStyle;
                changed = true;
            }

            b.RenderChild(video, videoId, changed);

            b.CloseCol();
            b.CloseRow();
        }
    }

    private sealed class CustomControlsVideoParent : RaviaComponent
    {
        public const uint PlayBtnKey = 77u;
        public const ushort PlayBtnSlot = 1;

        private readonly VideoController _controller;
        private readonly Action<bool> _onPlayingChanged;
        public bool ControlledPlaying;
        public bool LastControlsInvoked;
        public bool LastSeenPlaying;

        public CustomControlsVideoParent(VideoController controller)
        {
            _controller = controller;
            _onPlayingChanged = next =>
            {
                ControlledPlaying = next;
                StateHasChanged();
            };
        }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild<Ravia.Video.Video>(selfId, 1u, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, 1u, 0u, video);
            }

            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged("synthetic://nv12", out string? s))
            {
                video.Source = s;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Controller).HasChanged((IVideoController)_controller, out IVideoController? c))
            {
                video.Controller = c;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Playing).HasChanged((bool?)ControlledPlaying, out bool? p))
            {
                video.Playing = p;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.OnPlayingChanged).HasChanged(_onPlayingChanged, out Action<bool>? cb))
            {
                video.OnPlayingChanged = cb;
                changed = true;
            }

            var controlsFrag = new RenderFragment<VideoControlsContext>(this, selfId, ControlsThunk, 0u);
            if (RaviaParameterComparer.For(video.Controls).HasChanged(controlsFrag, out RenderFragment<VideoControlsContext> nextFrag))
            {
                video.Controls = nextFrag;
                changed = true;
            }

            b.RenderChild(video, videoId, changed, forceRender: true);
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == PlayBtnSlot && e.Kind == UiEventKind.Click)
            {
                _ = InvokeContextCommand(slotId, in e);
            }
        }

        private static void ControlsThunk(object owner, scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in VideoControlsContext v) =>
            ((CustomControlsVideoParent)owner).ControlsBody(ref b, selfId, scopeKey, in v);

        private void ControlsBody(scoped ref FrameBuilder b, ComponentId selfId, uint scopeKey, in VideoControlsContext v)
        {
            _ = scopeKey;
            LastControlsInvoked = true;
            LastSeenPlaying = v.Playing;
            b.BindContextCommand(selfId, PlayBtnKey, PlayBtnSlot, UiEventKind.Click, v.TogglePlay);
            Style btnStyle = FrameBuilder.ButtonDefaultStyle;
            _ = b.OpenButton(in btnStyle, selfId.Value, PlayBtnKey, InteractionFlags.Clickable, PlayBtnSlot);
            Style txtStyle = Style.Default;
            _ = b.Text(in txtStyle, v.Playing ? "Pause"u8 : "Play"u8);
            b.CloseButton();
        }
    }

    private sealed class SwappableVideoHostComponent : RaviaComponent
    {
        private readonly VideoController _controller;
        public bool UseAlternateBranch { get; set; }
        public ComponentId LastVideoId { get; private set; }

        public SwappableVideoHostComponent(VideoController controller) => _controller = controller;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint callSiteId = UseAlternateBranch ? 2u : 1u;
            if (!b.TryGetChild<Ravia.Video.Video>(selfId, callSiteId, 0u, out Ravia.Video.Video? video, out ComponentId videoId))
            {
                video = new Ravia.Video.Video();
                videoId = b.MountChild(selfId, callSiteId, 0u, video);
            }

            LastVideoId = videoId;
            bool changed = false;
            if (RaviaParameterComparer.For(video.Source).HasChanged("synthetic://nv12", out string? s))
            {
                video.Source = s;
                changed = true;
            }

            if (RaviaParameterComparer.For(video.Controller).HasChanged((IVideoController)_controller, out IVideoController? c))
            {
                video.Controller = c;
                changed = true;
            }

            b.RenderChild(video, videoId, changed);
        }
    }
}
