namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M5a.1 custom fonts, RichText, and SelectionArea APIs.</summary>
public static class M5a1TypographySnippets
{
    public static void RegisterCustomFontFromMemory(ReadOnlySpan<byte> ttfBytes)
    {
        // Register custom TTF/OTF/TTC bytes once; RaviaGpuContext syncs lazily via O(1) epoch check (0 B GC).
        _ = RaviaFontRegistry.RegisterBytes("Inter", ttfBytes);
    }

    public static void RenderRichTextAndSelectionArea(ref FrameBuilder b, ComponentId selfId, int count)
    {
        Style root = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f };
        _ = b.BeginSelectionArea(in root, selfId.Value, 100u);

        NodeExt headingExt = new()
        {
            FontFamilyId = RaviaFontRegistry.GetOrRegisterId("Inter"),
            LetterSpacingPx = 0.4f,
            IsItalic = true,
            TextAlign = TextAlign.Center,
            IgnoreTextScale = true,
        };
        Style headingStyle = Style.Default with { FontSize = 24f, FontWeight = 600 };
        _ = b.Text(in headingStyle, in headingExt, "Autumn in Kyoto ✨"u8, selfId.Value, 101u);

        Style bodyStyle = Style.Default with { FontSize = 14f };
        b.BeginRichText(in bodyStyle, default, selfId.Value, 102u);
        _ = b.AddRichTextSpan("Published "u8);
        RichTextSpan boldNum = new()
        {
            FontWeight = 700,
            LetterSpacingPx = float.NaN,
        };
        boldNum.SetTabularNums(true);
        _ = b.AddRichTextSpan($"{count:D4}", in boldNum);
        _ = b.AddRichTextSpan(" photos 📸"u8);
        _ = b.EndRichText();

        b.EndSelectionArea();
    }
}
