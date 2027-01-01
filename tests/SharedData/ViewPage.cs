using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

internal sealed class ViewPage : RaviaComponent, IViewTarget, IFrameRenderer
{
    internal ViewRoute? Route;
    internal int Moves, Ups, Resets, Pinches;
    internal bool Claim = true;
    internal bool Throw { get; set; }
    internal bool Rotate { get; set; }
    internal float LocalX, LocalY;
    internal FrameLoopController? Nested { get; set; }
    public bool Interactive { get; set; } = true;
    public bool Navigable => true;
    public void ResetInput()
    {
        Resets++;
        if (Throw) throw new InvalidOperationException("reset");
    }
    public RaviaRenderStats RedrawCached() => default;
    public void Resize(uint physicalWidth, uint physicalHeight) { }
    public void SetTheme(in ThemePalette palette) { }
    public unsafe RaviaRenderStats RenderFrame(FrameArena arena)
    {
        arena.GetActiveLayoutBoxesPointer()[0] = new LayoutBox(0, 0, 120, 120, 120, 120);
        return default;
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        var style = Style.Default with { Width = Dimension.Px(100), Height = Dimension.Px(100) };
        if (Rotate) b.AttachVisualEffect(ref style, VisualEffect.Identity with { RotationRadians = MathF.PI / 2, OriginX = .5f, OriginY = .5f });
        uint node = b.Box(in style, selfId.Value, 42, eventSlotId: 1);
        b.RegisterView(Route ??= new(this), selfId, node, 42);
    }

    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        ref var input = ref Route!.Input;
        LocalX = input.X;
        LocalY = input.Y;
        if (input.Action == ViewAction.Wheel) input.WheelUsed = input.Dy / 2;
        if (input.Action == ViewAction.Move) { Moves++; input.Claim = Claim; }
        if (input.Action == ViewAction.Pinch) Pinches++;
        if (input.Action == ViewAction.Down) Nested?.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 20, 20, PointerButton.Primary));
        if (input.Action == ViewAction.Up) Ups++;
    }

    internal FrameLoopController Create(FrameArena arena)
    {
        var loop = new FrameLoopController(new ComponentScene<ViewPage>(this), arena, this, ViewportMetrics.FromLogical(200, 200, 1));
        loop.StepIfDirty();
        return loop;
    }
}
