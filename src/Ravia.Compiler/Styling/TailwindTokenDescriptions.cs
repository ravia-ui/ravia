namespace Ravia.Compiler.Styling;

internal readonly struct RaviaPrimitiveMetadata
{
    public readonly string Name;
    public readonly string Summary;
    public readonly string[] Attributes;

    public RaviaPrimitiveMetadata(string name, string summary, string[] attributes)
    {
        Name = name;
        Summary = summary;
        Attributes = attributes;
    }
}

internal static class TailwindTokenDescriptions
{
    private static readonly string[] CommonAttrs =
    {
        "Class", "@key", "AriaLabel", "OnClick", "OnPointerEnter", "OnPointerLeave",
        "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnFocus", "OnBlur", "OnKeyDown",
    };

    public static readonly RaviaPrimitiveMetadata[] Primitives =
    {
        new("Row", "Horizontal Flexbox container (`FlexDirection.Row`, honors `flex-row-reverse`).", CommonAttrs),
        new("Col", "Vertical Flexbox container (`FlexDirection.Column`, honors `flex-col-reverse`).", CommonAttrs),
        new("Column", "Alias for `<Col>` — vertical Flexbox container (`FlexDirection.Column`).", CommonAttrs),
        new("Box", "Generic Flexbox/visual primitive for cards, dividers, badges, and spacers.", CommonAttrs),
        new("Text", "OS-shaped UTF-8 text leaf with zero-GC interpolation and single-line `truncate` support.", CommonAttrs),
        new("Button", "Interactive focusable button with automatic focus ring and centered label defaults.", CommonAttrs),
        new("ScrollView", "Hardware-clipped scroll viewport with Apple rubber-band / Android fling physics and native `flex-col-reverse` bottom anchoring.",
            new[] { "Class", "@key", "AriaLabel", "Direction", "ShowScrollbar", "ScrollToEndKey", "OnScroll" }),
        new("Virtualize", "Variable-height windowed list (`O(visible)` nodes) directly inside `<ScrollView>`.",
            new[] { "Items", "Context", "EstimatedItemSize", "Overscan", "ResetKey" }),
        new("TextInput", "Single-line UTF-8 text input (desktop IME + pooled mobile `UITextField`/`EditText` overlay).",
            new[] { "Class", "@key", "AriaLabel", "Value", "Placeholder", "IsPassword", "IsReadOnly", "OnInput", "OnChange", "OnSubmit", "OnFocus", "OnBlur" }),
        new("Popover", "Single-pass anchored overlay escaping `<ScrollView>` clips with auto-flip and optional focus trap.",
            new[] { "Class", "@key", "AriaLabel", "IsOpen", "Placement", "Offset", "DismissOnOutsideClick", "TrapFocus", "OnClose" }),
        new("Tooltip", "Single-pass hover/focus tooltip anchored to its parent element.",
            new[] { "Class", "@key", "Placement", "Offset" }),
        new("Image", "Zero-LOH async decoded image (`object-cover`/`contain`/`fill`/`none`) with bounded LRU GPU cache.",
            new[] { "Class", "@key", "Alt", "AriaLabel", "Src", "Asset", "Placeholder", "OnLoad", "OnError" }),
        new("GpuViewport", "Zero-copy offscreen `wgpu` texture & custom WGSL render-pass container (`IGpuViewport`) supporting direct `.ravia` HUD overlays at 120 Hz.",
            new[] { "Class", "@key", "Viewport", "AriaLabel", "OnClick", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnFocus", "OnBlur", "OnKeyDown" }),
        new("VideoSurface", "Low-level zero-copy single-pass hardware YUV (`NV12`/`P010`) video surface with automatic `<NativeHost>` DRM underlay fallback (`DrmProtected=\"true\"`). For batteries-included playback with aspect-fit and transport controls, use `<Video>` from `Ravia.Video`.",
            new[] { "Class", "@key", "Source", "Controller", "Playing", "Muted", "Loop", "Volume", "PlaybackRate", "DrmProtected", "AriaLabel", "OnStateChanged", "OnTimeUpdated", "OnEnded", "OnError", "OnClick", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnFocus", "OnBlur", "OnKeyDown" }),
        new("NativeHost", "Underlay escape hatch punching an anti-aliased transparent hole (`alpha = 0`) for OS-restricted surfaces (e.g., hardware DRM video) while keeping `.ravia` controls cleanly on top.",
            new[] { "Class", "@key", "Host", "AriaLabel", "OnClick", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnFocus", "OnBlur", "OnKeyDown" }),
    };

    private static readonly Dictionary<string, string> ExactDescriptions = new(StringComparer.Ordinal)
    {
        ["flex-row"] = "Horizontal Flexbox direction (`FlexDirection.Row`).",
        ["flex-col"] = "Vertical Flexbox direction (`FlexDirection.Column`).",
        ["flex-row-reverse"] = "Reversed horizontal Flexbox direction (`FlexDirection.RowReverse`).",
        ["flex-col-reverse"] = "Reversed vertical Flexbox direction (`FlexDirection.ColumnReverse`); enables native bottom-anchored scroll physics on `<ScrollView>`.",
        ["flex-1"] = "Grow and shrink equally from `0px` basis (`flex: 1 1 0px`).",
        ["flex-auto"] = "Grow and shrink from automatic basis (`flex: 1 1 auto`).",
        ["flex-none"] = "Fixed natural size (`flex: 0 0 auto`).",
        ["grow"] = "Allow item to grow to fill remaining space (`FlexGrow = 1`).",
        ["grow-0"] = "Prevent item from growing (`FlexGrow = 0`).",
        ["shrink"] = "Allow item to shrink when container is tight (`FlexShrink = 1`).",
        ["shrink-0"] = "Prevent item from shrinking (`FlexShrink = 0`).",
        ["flex-wrap"] = "Wrap flex items onto multiple lines (`FlexWrap.Wrap`).",
        ["flex-nowrap"] = "Keep flex items on a single line (`FlexWrap.NoWrap`).",
        ["flex-wrap-reverse"] = "Wrap flex items in reverse cross-axis order (`FlexWrap.WrapReverse`).",
        ["overflow-hidden"] = "Clip overflowing children and glyphs to the inner padding-box (`OverflowMode.Clip`).",
        ["overflow-clip"] = "Clip overflowing children and glyphs to the inner padding-box (`OverflowMode.Clip`).",
        ["overflow-visible"] = "Allow children to paint outside container bounds (`OverflowMode.Visible`).",
        ["overflow-scroll"] = "Clip and enable scrolling (`OverflowMode.Scroll`).",
        ["whitespace-normal"] = "Allow normal word/glyph wrapping (`Wrap::WordOrGlyph`).",
        ["whitespace-nowrap"] = "Disable line wrapping (`StyleFlags.TextNoWrap` / `Wrap::None`).",
        ["text-ellipsis"] = "Truncate overflowing single-line text with `…` when combined with `whitespace-nowrap` (`StyleFlags.TextEllipsis`).",
        ["text-clip"] = "Disable ellipsis truncation (`StyleFlags.TextEllipsis` cleared).",
        ["truncate"] = "Shorthand for `overflow-hidden whitespace-nowrap text-ellipsis` (clips and appends `…`).",
        ["pt-safe"] = "Additive top OS safe-area inset (`SafeAreaInsets.Top`, e.g. Dynamic Island / status bar).",
        ["pr-safe"] = "Additive right OS safe-area inset (`SafeAreaInsets.Right`).",
        ["pb-safe"] = "Additive bottom OS safe-area inset (`SafeAreaInsets.Bottom`, home indicator).",
        ["pl-safe"] = "Additive left OS safe-area inset (`SafeAreaInsets.Left`).",
        ["p-safe"] = "Additive OS safe-area padding on all four edges.",
        ["px-safe"] = "Additive horizontal OS safe-area padding (`Left` + `Right`).",
        ["py-safe"] = "Additive vertical OS safe-area padding (`Top` + `Bottom`).",
        ["pb-keyboard"] = "Additive bottom padding matching `max(SafeAreaInsets.Bottom, KeyboardBottom)` for mobile IME avoidance.",
        ["aspect-auto"] = "Unconstrained Flexbox aspect ratio (`AspectRatioPreset.None`).",
        ["aspect-square"] = "Fixed `1:1` square Flexbox aspect ratio (`AspectRatioPreset.Square`).",
        ["aspect-video"] = "Fixed `16:9` widescreen video Flexbox aspect ratio (`AspectRatioPreset.Video`).",
        ["aspect-4/3"] = "Fixed `4:3` photo Flexbox aspect ratio (`AspectRatioPreset.Photo`).",
        ["aspect-9/16"] = "Fixed `9:16` vertical portrait Flexbox aspect ratio (`AspectRatioPreset.Portrait`).",
    };

    public static string DescribeToken(string fullToken)
    {
        string prefix = string.Empty;
        string token = fullToken;
        int colonIdx = fullToken.IndexOf(':');
        if (colonIdx > 0)
        {
            prefix = $"[{fullToken.Substring(0, colonIdx)} variant] ";
            token = fullToken.Substring(colonIdx + 1);
        }

        if (ExactDescriptions.TryGetValue(token, out string? desc))
        {
            return prefix + desc;
        }

        if (TailwindTokenTables.FontSizes.TryGetValue(token, out float size))
        {
            return $"{prefix}Font size `{size}px`.";
        }

        if (TailwindTokenTables.FontWeights.TryGetValue(token, out ushort weight))
        {
            return $"{prefix}Font weight `{weight}`.";
        }

        if (token.StartsWith("bg-", StringComparison.Ordinal))
        {
            return $"{prefix}Background color token `{token}` (`O(1)` GPU palette-indexed for theme tokens).";
        }

        if (token.StartsWith("text-", StringComparison.Ordinal))
        {
            return $"{prefix}Text color token `{token}`.";
        }

        if (token.StartsWith("border-", StringComparison.Ordinal))
        {
            return $"{prefix}Border color/width token `{token}`.";
        }

        if (token.StartsWith("rounded", StringComparison.Ordinal))
        {
            return $"{prefix}Analytic SDF border radius utility `{token}`.";
        }

        if (token.StartsWith("shadow", StringComparison.Ordinal) || token.StartsWith("ring", StringComparison.Ordinal))
        {
            return $"{prefix}Analytic SDF shadow / focus-ring utility `{token}`.";
        }

        return $"{prefix}Ravia compile-time Tailwind utility `{token}`.";
    }

    public static bool TryGetPrimitive(string tagName, out RaviaPrimitiveMetadata metadata)
    {
        for (int i = 0; i < Primitives.Length; i++)
        {
            if (string.Equals(Primitives[i].Name, tagName, StringComparison.Ordinal))
            {
                metadata = Primitives[i];
                return true;
            }
        }

        metadata = default;
        return false;
    }
}
