using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW3WebGpuTests
{
    private sealed class WebGpuRichSceneComponent : RaviaComponent
    {
        public int Clicks { get; private set; }
        public bool ShowOverlay { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(rootStyle, selfId.Value, 1u);

            // Hidden DisplayNone subtree (must emit 0 instances and 0x0 layout box).
            Style hiddenStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.Danger),
                Flags = StyleFlags.DisplayNone,
            };
            b.Box(hiddenStyle, selfId.Value, 2u);

            // Clickable button with gradient + shadow.
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(44f),
                BorderWidth = 1f,
                BorderRadius = Corners.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
                ShadowBlur = 8f,
                ShadowOffsetY = 2f,
            };
            uint btnNode = b.OpenButton(btnStyle, selfId.Value, 3u, InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
            GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromTheme(ThemeColorId.AccentHover));
            _ = b.TryAttachGradient(btnNode, in grad);
            b.Text(Style.Default, $"Clicks:{Clicks}", selfId.Value, 4u);

            if (ShowOverlay)
            {
                Style overlayStyle = Style.Default with
                {
                    Width = Dimension.Px(200f),
                    Height = Dimension.Px(40f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                    BorderRadius = Corners.All(6f),
                };
                b.OpenOverlay(overlayStyle, OverlayPlacement.BottomStart, 6, false, false, true, selfId.Value, 5u);
                b.Text(Style.Default, "Overlay"u8, selfId.Value, 6u);
                b.CloseOverlay();
            }

            b.CloseButton();

            // <Canvas> draw-list (Rect, Oval, Line, PushClipRoundedRect, PopClip).
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(300f),
                Height = Dimension.Px(180f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            CanvasDrawContext canvas = b.BeginCanvas(canvasStyle, out uint canvasNode, out _, out _, selfId.Value, 7u, InteractionFlags.None, 0);
            canvas.PushClipRoundedRect(0f, 0f, 300f, 180f, Corners.All(8f));
            canvas.FillRect(10f, 10f, 120f, 60f, ColorToken.FromTheme(ThemeColorId.Accent));
            canvas.DrawOval(160f, 20f, 40f, 40f, fill: ColorToken.FromTheme(ThemeColorId.StatusSuccess));
            canvas.DrawLine(10f, 90f, 280f, 140f, 2f, ColorToken.FromTheme(ThemeColorId.TextPrimary));
            canvas.PopClip();
            b.CommitCanvasCommands(canvasNode, canvas);
            b.EndCanvas();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                Clicks++;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public async Task WebGpu_InstanceAbi80B_10Bindings_OverlayCanvas_ThemeSwap_ZeroGc()
    {
        // 1. Exact binary ABI struct sizes matching native/ravia_native/src/shaders/primitives.wgsl.
        Assert.Equal(80, Unsafe.SizeOf<WebGpuPrimitiveInstance>());
        Assert.Equal(80, Marshal.SizeOf<WebGpuPrimitiveInstance>());
        Assert.Equal(16, Unsafe.SizeOf<ViewportUniform>());
        Assert.Equal(1024, Unsafe.SizeOf<ThemePaletteUniform>());
        Assert.Equal(48, Unsafe.SizeOf<GpuGradientEntry>());
        Assert.Equal(16320, Unsafe.SizeOf<FrameExtrasUniform>());
        Assert.Equal(64, Unsafe.SizeOf<GpuRoundedClip>());
        Assert.Equal(4032, Unsafe.SizeOf<CanvasClipUniform>());

        // 2. Global-edge HiDPI pixel snapping verification (1.25x fractional scale -> zero 1px seams).
        WebGpuInstanceEmitter.SnapBox(10.2f, 20.4f, 100.2f, 50.2f, 1.25f, snap: true, out float px, out float py, out float pw, out float ph);
        Assert.Equal(MathF.Round(10.2f * 1.25f), px);
        Assert.Equal(MathF.Round((10.2f + 100.2f) * 1.25f) - px, pw);
        Assert.Equal(MathF.Round(20.4f * 1.25f), py);
        Assert.Equal(MathF.Round((20.4f + 50.2f) * 1.25f) - py, ph);

        // 3. Full WebGPU host frame, 10 bindings, OverlayPortal Z-pass, CanvasCommand draw list, hit-testing, and O(1) theme swap.
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", width: 960f, height: 640f, dpiScale: 2f));
        Assert.Equal(10, backend.BindGroupBindingCount);
        Assert.Equal(1920, backend.PhysicalWidth);
        Assert.Equal(1280, backend.PhysicalHeight);

        var scene = new WebGpuRichSceneComponent();
        ComponentId rootId = host.MountRoot(scene);

        Assert.Equal(1, backend.SubmittedFrameCount);
        Assert.Equal(16, backend.LastViewportBytes);
        Assert.Equal(1024, backend.LastThemeBytes);
        Assert.Equal(16320, backend.LastExtrasBytes);
        Assert.Equal(4032, backend.LastClipsBytes);
        Assert.True(host.Emitter.InstanceCount >= 6);
        Assert.True(host.Emitter.OverlayInstanceCount >= 1);
        Assert.Equal(3, host.Emitter.CanvasCommandInstanceCount); // FillRect + FillOval + DrawLine

        // Hit-test click inside button at (40, 30) triggers DispatchEvent -> Clicks == 1.
        Assert.True(host.DispatchPointerClick(40f, 30f));
        Assert.Equal(1, scene.Clicks);
        Assert.True(host.RenderFrame());

        // O(1) ThemePalette swap uploads ONLY ThemePaletteUniform with 0 relayouts!
        int layoutsBeforeSwap = host.LayoutPassCount;
        int framesBeforeSwap = backend.SubmittedFrameCount;
        host.SetThemePalette(ThemePalettes.Light);
        Assert.True(host.RenderFrame());
        Assert.Equal(layoutsBeforeSwap, host.LayoutPassCount);
        Assert.Equal(framesBeforeSwap, backend.SubmittedFrameCount);
        Assert.Equal(1, backend.ThemeOnlyUploadCount);

        // Steady-state 0 B GC across 60 consecutive frames!
        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
    }

    [Fact]
    public async Task WebGpu_ResizeObserver_UpdatesPhysicalStore_And_TriggersRelayout()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        await host.InitializeAsync("ravia-canvas", 800f, 600f, 1.5f);
        host.MountRoot(new WebGpuRichSceneComponent());

        Assert.Equal(1200, backend.PhysicalWidth);
        Assert.Equal(900, backend.PhysicalHeight);

        host.Resize(1000f, 700f, 2f);
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame());
        Assert.Equal(2000, backend.PhysicalWidth);
        Assert.Equal(1400, backend.PhysicalHeight);
    }

    private sealed class HitTestOverlayAndHiddenComponent : RaviaComponent
    {
        public int HiddenClicks { get; private set; }
        public int BgClicks { get; private set; }
        public int OverlayChildClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, selfId.Value, 1u);

            // Hidden DisplayNone parent with a clickable child button inside (must NEVER be hit).
            b.OpenCol(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f), Flags = StyleFlags.DisplayNone }, selfId.Value, 2u);
            b.OpenButton(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) }, selfId.Value, 3u, InteractionFlags.Clickable, eventSlotId: 1);
            b.CloseButton();
            b.CloseCol();

            // Background clickable button at (0, 0, 200, 60).
            b.OpenButton(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) }, selfId.Value, 4u, InteractionFlags.Clickable, eventSlotId: 2);

            // OverlayPortal anchored overlapping at (0, 0) with a child button inside!
            b.OpenOverlay(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) },
                OverlayPlacement.TopStart,
                0,
                false,
                false,
                true,
                selfId.Value,
                5u);
            b.OpenButton(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) }, selfId.Value, 6u, InteractionFlags.Clickable, eventSlotId: 3);
            b.CloseButton();
            b.CloseOverlay();

            b.CloseButton();
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click) return;
            if (slotId == 1) HiddenClicks++;
            else if (slotId == 2) BgClicks++;
            else if (slotId == 3) OverlayChildClicks++;
            StateHasChanged();
        }
    }

    [Fact]
    public async Task WebGpu_HitTest_SkipsDisplayNoneSubtree_And_PrioritizesOverlayChild()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        int wakeups = 0;
        host.SetWakeupCallback(() => wakeups++);
        await host.InitializeAsync("canvas", 400f, 300f, 1f);
        var comp = new HitTestOverlayAndHiddenComponent();
        host.MountRoot(comp);

        // Point (50, 20) overlaps hidden child, bg button, AND overlay child button -> overlay child MUST win!
        int wakeupsBefore = wakeups;
        Assert.True(host.DispatchPointerClick(50f, 20f));
        Assert.Equal(0, comp.HiddenClicks);
        Assert.Equal(0, comp.BgClicks);
        Assert.Equal(1, comp.OverlayChildClicks);
        Assert.True(wakeups > wakeupsBefore);
    }

    private sealed class LargeFlexAndClipComponent : RaviaComponent
    {
        public uint FlexGrowNodeIndex { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(800f) }, selfId.Value, 1u);

            // Row with a FlexGrow=1 auto-sized child (must retain grown width = 500px, not shrink to intrinsic).
            b.OpenRow(Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(40f) }, selfId.Value, 2u);
            b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) }, selfId.Value, 3u);
            FlexGrowNodeIndex = b.OpenBox(Style.Default with { FlexGrow = 1f, Height = Dimension.Px(40f) }, selfId.Value, 4u);
            b.Text(Style.Default, "G"u8, selfId.Value, 5u);
            b.CloseBox();
            b.CloseRow();

            // 80 sibling flow children (> 64 threshold, must lay out at 0 B steady-state GC).
            b.OpenCol(Style.Default with { Width = Dimension.Px(600f) }, selfId.Value, 6u);
            for (uint i = 0; i < 80; i++)
            {
                b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(4f) }, selfId.Value, 100u + i);
            }

            b.CloseCol();

            // Canvas with nested PushClipRoundedRect -> outer slot 1, inner slot 2 (ParentSlot=1), Param3 == 2.0f!
            CanvasDrawContext canvas = b.BeginCanvas(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) }, out uint cNode, out _, out _, selfId.Value, 300u, InteractionFlags.None, 0);
            canvas.PushClipRoundedRect(0f, 0f, 200f, 100f, Corners.All(12f));
            canvas.PushClipRoundedRect(5f, 5f, 190f, 90f, Corners.All(8f));
            canvas.FillRect(10f, 10f, 80f, 40f, ColorToken.FromTheme(ThemeColorId.Accent));
            canvas.PopClip();
            canvas.PopClip();
            b.CommitCanvasCommands(cNode, canvas);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    /// <summary>
    /// Background GC makes the per-thread allocation counter report bytes that nobody allocated
    /// (dotnet/runtime#134724), so the 0-byte tests need it off (see Directory.Build.props).
    /// </summary>
    [Fact]
    public void ZeroGcTests_RunWithoutBackgroundGc() =>
        Assert.Equal(System.Runtime.GCLatencyMode.Batch, System.Runtime.GCSettings.LatencyMode);

    [Fact]
    public async Task WebGpu_Layout_Over64Children_FlexGrow_And_CanvasRoundedClip_ZeroGc()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        await host.InitializeAsync("canvas", 600f, 800f, 1f);
        var comp = new LargeFlexAndClipComponent();
        ComponentId rootId = host.MountRoot(comp);

        // FlexGrow=1 auto-sized child retains grown width (~500px).
        LayoutBox growBox = host.Arena.ActiveLayoutBoxes[(int)comp.FlexGrowNodeIndex];
        Assert.InRange(growBox.Width, 499f, 501f);

        // Emitted canvas rect carries exact flat float slot 2.0f in Param3 (nested under slot 1 with ParentSlot=1).
        bool foundClippedCanvasInstance = false;
        ReadOnlySpan<WebGpuPrimitiveInstance> instances = backend.LastInstances;
        for (int i = 0; i < instances.Length; i++)
        {
            if (MathF.Abs(instances[i].Param3 - 2f) < 0.001f)
            {
                foundClippedCanvasInstance = true;
                break;
            }
        }

        Assert.True(foundClippedCanvasInstance);

        // Warmup then measure 0 B GC across 30 frames with 80 children!
        for (int i = 0; i < 4; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);
    }

    [Fact]
    public void WebGpu_WgslShader_UsesUniformitySafeTextureSampleLevel()
    {
        string wgslPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "Ravia.WebGpu", "wwwroot", "ravia-primitives.wgsl"));
        Assert.True(File.Exists(wgslPath), $"Missing WGSL shader at {wgslPath}");
        string wgsl = File.ReadAllText(wgslPath);
        Assert.Contains("textureSampleLevel(", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("textureSample(", wgsl, StringComparison.Ordinal);
        Assert.Contains("@location(4) @interpolate(flat) params: vec4<f32>,", wgsl, StringComparison.Ordinal);
        Assert.Contains("u32(round(in.params.w))", wgsl, StringComparison.Ordinal);
        Assert.Contains("clamp(raw_r, 0.0, min(half_size.x, half_size.y))", wgsl, StringComparison.Ordinal);
    }

    private sealed class NestedOverlayAndHoverOnlyComponent : RaviaComponent
    {
        public uint OuterOverlayNode { get; private set; }
        public uint NestedOverlayNode { get; private set; }
        public uint SecondTopOverlayNode { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, selfId.Value, 1u);

            // Hover-only element with EventSlotId == 0 (e.g. tooltip trigger / hover: utility).
            b.OpenBox(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) }, selfId.Value, 2u, InteractionFlags.Hoverable, eventSlotId: 0);
            OuterOverlayNode = b.OpenOverlay(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(30f) }, OverlayPlacement.BottomStart, 4, false, false, true, selfId.Value, 3u);
            NestedOverlayNode = b.OpenOverlay(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(20f) }, OverlayPlacement.BottomStart, 2, false, false, true, selfId.Value, 4u);
            b.CloseOverlay();
            b.CloseOverlay();
            b.CloseBox();

            // Second top-level overlay must NOT be overwritten by nested overlay in _overlayQueue!
            b.OpenBox(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) }, selfId.Value, 5u);
            SecondTopOverlayNode = b.OpenOverlay(Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(25f) }, OverlayPlacement.BottomStart, 4, false, false, true, selfId.Value, 6u);
            b.CloseOverlay();
            b.CloseBox();

            b.CloseCol();
        }
    }

    [Fact]
    public async Task WebGpu_NestedOverlayDoesNotClobberQueue_And_HoverOnlySlotZeroHits()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        await host.InitializeAsync("canvas", 400f, 300f, 1f);
        var comp = new NestedOverlayAndHoverOnlyComponent();
        host.MountRoot(comp);

        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        Assert.Equal(100f, boxes[(int)comp.OuterOverlayNode].Width);
        Assert.Equal(80f, boxes[(int)comp.NestedOverlayNode].Width);
        Assert.Equal(90f, boxes[(int)comp.SecondTopOverlayNode].Width);

        // Hover-only box (EventSlotId == 0) at (20, 20) triggers hover state, while click does not crash/match.
        Assert.True(host.DispatchPointerMove(20f, 20f));
        Assert.False(host.DispatchPointerClick(20f, 20f));
    }
}
