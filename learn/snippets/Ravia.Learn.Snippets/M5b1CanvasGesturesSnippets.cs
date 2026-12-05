namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M5b.1 Canvas, gestures, Drag-and-Drop, cursors, and ShortcutScope.</summary>
public static class M5b1CanvasGesturesSnippets
{
    public static void PaintCanvasVectorScene(ref CanvasDrawContext ctx, float width, float height)
    {
        ctx.PushClipRoundedRect(8f, 8f, width - 16f, height - 16f, 12f);
        ctx.DrawRoundedRect(20f, 20f, 140f, 80f, Corners.All(8f), fill: ColorToken.FromTheme(ThemeColorId.Accent));
        ctx.DrawDashedRect(
            180f,
            20f,
            120f,
            80f,
            radius: 10f,
            strokeWidth: 2f,
            dashLength: 8f,
            gapLength: 4f,
            phase: 0f,
            color: ColorToken.FromTheme(ThemeColorId.TextPrimary),
            haloColor: ColorToken.FromHexRgba(0x00000080u));

        ReadOnlySpan<CanvasPoint> poly = [new(20f, 140f), new(120f, 110f), new(220f, 150f)];
        ctx.DrawPolyline(poly, strokeWidth: 3f, color: ColorToken.FromHexRgba(0x38BDF8C0u), roundCapsAndJoins: true);
        ctx.DrawCircle(120f, 110f, 7f, fill: ColorToken.FromTheme(ThemeColorId.Accent), stroke: ColorToken.FromHexRgba(0xFFFFFFFFu), strokeWidth: 2f);
        ctx.PopClip();
    }

    public static ShortcutMap BuildEditorShortcuts(Action undo, Action save) =>
        new ShortcutMap()
            .Bind(ShortcutChord.Primary(KeyCode.Z), undo)
            .Bind(ShortcutChord.Primary(KeyCode.S, allowInTextInput: true), save);

    public static StyleOverride BuildCrosshairOverride() =>
        StyleOverride.Empty.WithCursor(CursorStyle.Crosshair);
}
