using System.Globalization;

namespace Ravia.Testing;

/// <summary>
/// Pure-C#, zero-dependency annotated redline PNG overlay renderer for <see cref="RaviaPreviewRunner"/>.
/// Clones a rendered <see cref="RgbaImage"/> and draws DPI-scaled bounding boxes, translucent
/// <see cref="VisualLintReport"/> violation highlights, and crisp <c>5×7</c> bitmap labels strictly clamped
/// to physical image bounds.
/// </summary>
public static class PreviewRedlineRenderer
{
    private readonly record struct Rgba32(byte R, byte G, byte B, byte A);

    private static readonly Rgba32 ContainerOutline = new(56, 189, 248, 175);
    private static readonly Rgba32 InteractiveOutline = new(34, 197, 94, 230);
    private static readonly Rgba32 LintErrorOutline = new(239, 68, 68, 255);
    private static readonly Rgba32 LintErrorFill = new(239, 68, 68, 64);
    private static readonly Rgba32 LintWarnOutline = new(245, 158, 11, 255);
    private static readonly Rgba32 LintWarnFill = new(245, 158, 11, 56);
    private static readonly Rgba32 BadgeBg = new(15, 23, 42, 225);
    private static readonly Rgba32 BadgeErrorBg = new(153, 27, 27, 235);
    private static readonly Rgba32 BadgeText = new(248, 250, 252, 255);

    /// <summary>
    /// Renders an annotated redline copy of <paramref name="screenshot"/> highlighting visible interactive and
    /// <c>TestId</c>-annotated elements from <paramref name="tree"/> alongside any <paramref name="lintReport"/> violations.
    /// </summary>
    public static RgbaImage Render(
        RgbaImage screenshot,
        UiTreeSnapshot tree,
        VisualLintReport? lintReport = null)
    {
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(tree);

        byte[] copy = new byte[screenshot.Pixels.Length];
        Buffer.BlockCopy(screenshot.Pixels, 0, copy, 0, screenshot.Pixels.Length);

        int width = screenshot.Width;
        int height = screenshot.Height;
        float dpi = tree.DpiScale > 0f && float.IsFinite(tree.DpiScale) ? tree.DpiScale : 1f;
        int stroke = Math.Clamp((int)MathF.Round(dpi), 1, 3);
        int fontScale = Math.Clamp((int)MathF.Round(dpi), 1, 2);

        // 1. Draw container & interactive outlines + compact labels.
        int labelCount = 0;
        const int maxNodeLabels = 48;
        for (int r = 0; r < tree.Roots.Count; r++)
        {
            DrawNodeTree(copy, width, height, tree.Roots[r], dpi, stroke, fontScale, ref labelCount, maxNodeLabels);
        }

        // 2. Highlight VisualLinter violations on top so defects are unmistakable.
        if (lintReport is not null)
        {
            for (int i = 0; i < lintReport.Violations.Count; i++)
            {
                VisualLintViolation v = lintReport.Violations[i];
                if (v.Bounds.IsEmpty)
                {
                    continue;
                }

                bool isHigh = v.Rule is VisualLintRule.ChildOverflow
                    or VisualLintRule.InteractiveOverlap
                    or VisualLintRule.TextTruncation
                    or VisualLintRule.DuplicateTarget;
                (int x0, int y0, int x1, int y1) = ToPhysicalRect(v.Bounds, dpi, width, height);
                if (x1 <= x0 || y1 <= y0)
                {
                    continue;
                }

                FillRect(copy, width, height, x0, y0, x1, y1, isHigh ? LintErrorFill : LintWarnFill);
                StrokeRect(copy, width, height, x0, y0, x1, y1, Math.Max(2, stroke), isHigh ? LintErrorOutline : LintWarnOutline);

                string badge = FormatLintBadge(v);
                DrawLabelBadge(copy, width, height, x0, Math.Max(0, y0 - ((7 * fontScale) + 4)), badge, fontScale, BadgeErrorBg, BadgeText);
            }
        }

        return new RgbaImage(width, height, copy);
    }

    private static void DrawNodeTree(
        byte[] pixels,
        int width,
        int height,
        UiTreeNode node,
        float dpi,
        int stroke,
        int fontScale,
        ref int labelCount,
        int maxLabels)
    {
        if (!node.IsVisible)
        {
            return;
        }

        UiRect bounds = node.ClippedBounds.IsEmpty ? node.Bounds : node.ClippedBounds;
        bool hasTestId = !string.IsNullOrWhiteSpace(node.TestId);
        if (!bounds.IsEmpty && (node.IsInteractive || hasTestId))
        {
            (int x0, int y0, int x1, int y1) = ToPhysicalRect(bounds, dpi, width, height);
            if (x1 > x0 && y1 > y0)
            {
                Rgba32 color = node.IsInteractive ? InteractiveOutline : ContainerOutline;
                StrokeRect(pixels, width, height, x0, y0, x1, y1, stroke, color);

                if (labelCount < maxLabels && (x1 - x0) >= 24 && (y1 - y0) >= 14)
                {
                    string tag = hasTestId ? "#" + node.TestId : node.Kind.ToString();
                    string label = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{tag} {(int)MathF.Round(node.Bounds.Width)}x{(int)MathF.Round(node.Bounds.Height)}");
                    DrawLabelBadge(pixels, width, height, x0 + stroke, y0 + stroke, label, fontScale, BadgeBg, BadgeText);
                    labelCount++;
                }
            }
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            DrawNodeTree(pixels, width, height, node.Children[i], dpi, stroke, fontScale, ref labelCount, maxLabels);
        }
    }

    private static string FormatLintBadge(VisualLintViolation v)
    {
        string code = v.Rule switch
        {
            VisualLintRule.ChildOverflow => "OVERFLOW",
            VisualLintRule.TextTruncation => "TRUNC",
            VisualLintRule.InteractiveOverlap => "OVERLAP",
            VisualLintRule.TouchTargetSize => "TOUCH<44",
            VisualLintRule.WcagContrast => "CONTRAST",
            VisualLintRule.DuplicateTarget => "DUPKEY",
            _ => "LINT",
        };
        return string.IsNullOrWhiteSpace(v.TestId) ? code : code + ":" + v.TestId;
    }

    private static (int X0, int Y0, int X1, int Y1) ToPhysicalRect(UiRect logical, float dpi, int maxW, int maxH)
    {
        int x0 = Math.Clamp((int)MathF.Round(logical.X * dpi), 0, maxW);
        int y0 = Math.Clamp((int)MathF.Round(logical.Y * dpi), 0, maxH);
        int x1 = Math.Clamp((int)MathF.Round(logical.Right * dpi), 0, maxW);
        int y1 = Math.Clamp((int)MathF.Round(logical.Bottom * dpi), 0, maxH);
        return (x0, y0, x1, y1);
    }

    private static void StrokeRect(byte[] pixels, int width, int height, int x0, int y0, int x1, int y1, int thickness, Rgba32 color)
    {
        int t = Math.Max(1, thickness);
        FillRect(pixels, width, height, x0, y0, x1, Math.Min(y1, y0 + t), color);
        FillRect(pixels, width, height, x0, Math.Max(y0, y1 - t), x1, y1, color);
        FillRect(pixels, width, height, x0, y0, Math.Min(x1, x0 + t), y1, color);
        FillRect(pixels, width, height, Math.Max(x0, x1 - t), y0, x1, y1, color);
    }

    private static void FillRect(byte[] pixels, int width, int height, int x0, int y0, int x1, int y1, Rgba32 color)
    {
        int cx0 = Math.Clamp(x0, 0, width);
        int cy0 = Math.Clamp(y0, 0, height);
        int cx1 = Math.Clamp(x1, 0, width);
        int cy1 = Math.Clamp(y1, 0, height);
        if (cx1 <= cx0 || cy1 <= cy0 || color.A == 0)
        {
            return;
        }

        for (int y = cy0; y < cy1; y++)
        {
            long rowOffset = (long)y * width * 4L;
            for (int x = cx0; x < cx1; x++)
            {
                long idxLong = rowOffset + ((long)x * 4L);
                if (idxLong < 0 || idxLong + 3 >= pixels.Length)
                {
                    continue;
                }

                int idx = (int)idxLong;
                BlendPixel(pixels, idx, color);
            }
        }
    }

    private static void BlendPixel(byte[] pixels, int idx, Rgba32 src)
    {
        if (src.A == 255)
        {
            pixels[idx] = src.R;
            pixels[idx + 1] = src.G;
            pixels[idx + 2] = src.B;
            pixels[idx + 3] = 255;
            return;
        }

        int alpha = src.A;
        int inv = 255 - alpha;
        pixels[idx] = (byte)(((src.R * alpha) + (pixels[idx] * inv) + 127) / 255);
        pixels[idx + 1] = (byte)(((src.G * alpha) + (pixels[idx + 1] * inv) + 127) / 255);
        pixels[idx + 2] = (byte)(((src.B * alpha) + (pixels[idx + 2] * inv) + 127) / 255);
        pixels[idx + 3] = (byte)Math.Min(255, alpha + ((pixels[idx + 3] * inv + 127) / 255));
    }

    private static void DrawLabelBadge(
        byte[] pixels,
        int width,
        int height,
        int x,
        int y,
        string text,
        int scale,
        Rgba32 bg,
        Rgba32 fg)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        string clipped = text.Length > 28 ? text.Substring(0, 28) : text;
        int pad = 2 * scale;
        int glyphH = 7 * scale;
        int advance = 6 * scale;
        int boxW = (clipped.Length * advance) - scale + (pad * 2);
        int boxH = glyphH + (pad * 2);

        int bx = Math.Clamp(x, 0, Math.Max(0, width - boxW));
        int by = Math.Clamp(y, 0, Math.Max(0, height - boxH));
        FillRect(pixels, width, height, bx, by, bx + boxW, by + boxH, bg);

        int curX = bx + pad;
        int curY = by + pad;
        for (int i = 0; i < clipped.Length; i++)
        {
            DrawGlyph5x7(pixels, width, height, curX, curY, clipped[i], scale, fg);
            curX += advance;
        }
    }

    private static void DrawGlyph5x7(byte[] pixels, int width, int height, int x, int y, char c, int scale, Rgba32 fg)
    {
        ReadOnlySpan<byte> rows = GetGlyph5x7(char.ToUpperInvariant(c));
        for (int row = 0; row < 7; row++)
        {
            byte bits = rows[row];
            for (int col = 0; col < 5; col++)
            {
                if ((bits & (1 << (4 - col))) != 0)
                {
                    FillRect(
                        pixels,
                        width,
                        height,
                        x + (col * scale),
                        y + (row * scale),
                        x + ((col + 1) * scale),
                        y + ((row + 1) * scale),
                        fg);
                }
            }
        }
    }

    private static ReadOnlySpan<byte> GetGlyph5x7(char c) => c switch
    {
        '0' => [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
        '1' => [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
        '2' => [0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F],
        '3' => [0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E],
        '4' => [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
        '5' => [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
        '6' => [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
        '7' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
        '8' => [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
        '9' => [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
        'A' => [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'B' => [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
        'C' => [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
        'D' => [0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C],
        'E' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
        'F' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
        'G' => [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F],
        'H' => [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
        'I' => [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
        'J' => [0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C],
        'K' => [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
        'L' => [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
        'M' => [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
        'N' => [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
        'O' => [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'P' => [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
        'Q' => [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
        'R' => [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
        'S' => [0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E],
        'T' => [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
        'U' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
        'V' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
        'W' => [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
        'X' => [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
        'Y' => [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
        'Z' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
        '#' => [0x0A, 0x1F, 0x0A, 0x0A, 0x1F, 0x0A, 0x00],
        '-' => [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
        '_' => [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F],
        ':' => [0x00, 0x04, 0x00, 0x00, 0x04, 0x00, 0x00],
        '.' => [0x00, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00],
        '<' => [0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02],
        '/' => [0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10],
        ' ' => [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        _ => [0x0E, 0x11, 0x02, 0x04, 0x04, 0x00, 0x04],
    };
}
