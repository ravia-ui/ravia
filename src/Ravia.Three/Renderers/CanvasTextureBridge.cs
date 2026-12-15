namespace Ravia.Three;

/// <summary>Isolated double-buffered drawing arena for one renderer.</summary>
internal sealed class CanvasTextureBridge : IDisposable
{
    private readonly FrameArena _arena = new();

    internal bool Record(CanvasTexture canvas, out FramePacket packet, out bool paths)
    {
        _arena.SetActivePalette(in canvas.Palette);
        FrameBuilder builder = _arena.BeginFrame(canvas.Width, canvas.Height, 1);
        Style style = Style.Default with { Width = Dimension.Px(canvas.Width), Height = Dimension.Px(canvas.Height) };
        CanvasDrawContext draw = builder.BeginCanvas(in style, out uint node, out _, out _);
        canvas.Draw(ref draw);
        builder.CommitCanvasCommands(node, draw);
        builder.EndCanvas();
        packet = _arena.BuildPacket();
        paths = false;
        foreach (ref readonly CanvasCommand command in _arena.ActiveCanvasCommands)
        {
            if (command.Op == CanvasOp.ImageRect) return false;
            paths |= command.Op == CanvasOp.Path;
        }
        return !builder.Truncated && !canvas.IsDisposed;
    }

    public void Dispose() => _arena.Dispose();
}
