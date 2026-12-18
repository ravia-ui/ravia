using System.Globalization;

namespace Ravia.Compiler.Styling;

internal static class TailwindTokenTables
{
    public static readonly Dictionary<string, float> SpacingScale = new(StringComparer.Ordinal)
    {
        ["0"] = 0f,
        ["px"] = 1f,
        ["0.5"] = 2f,
        ["1"] = 4f,
        ["1.5"] = 6f,
        ["2"] = 8f,
        ["2.5"] = 10f,
        ["3"] = 12f,
        ["3.5"] = 14f,
        ["4"] = 16f,
        ["5"] = 20f,
        ["6"] = 24f,
        ["7"] = 28f,
        ["8"] = 32f,
        ["9"] = 36f,
        ["10"] = 40f,
        ["11"] = 44f,
        ["12"] = 48f,
        ["14"] = 56f,
        ["16"] = 64f,
        ["20"] = 80f,
        ["24"] = 96f,
        ["28"] = 112f,
        ["32"] = 128f,
        ["36"] = 144f,
        ["40"] = 160f,
        ["44"] = 176f,
        ["48"] = 192f,
        ["56"] = 224f,
        ["64"] = 256f,
    };

    public static readonly Dictionary<string, float> RadiusSuffixScale = new(StringComparer.Ordinal)
    {
        [""] = 6f,
        ["none"] = 0f,
        ["sm"] = 4f,
        ["md"] = 8f,
        ["lg"] = 12f,
        ["xl"] = 14f,
        ["2xl"] = 18f,
        ["full"] = 999f,
    };

    public static readonly Dictionary<string, float> RadiusScale = new(StringComparer.Ordinal)
    {
        ["rounded-none"] = 0f,
        ["rounded-sm"] = 4f,
        ["rounded"] = 6f,
        ["rounded-md"] = 8f,
        ["rounded-lg"] = 12f,
        ["rounded-xl"] = 14f,
        ["rounded-2xl"] = 18f,
        ["rounded-full"] = 999f,
    };

    public static readonly Dictionary<string, float> FontSizes = new(StringComparer.Ordinal)
    {
        ["text-xs"] = 12f,
        ["text-sm"] = 13f,
        ["text-base"] = 14f,
        ["text-lg"] = 16f,
        ["text-xl"] = 20f,
        ["text-2xl"] = 24f,
        ["text-3xl"] = 28f,
    };

    public static readonly Dictionary<string, ushort> FontWeights = new(StringComparer.Ordinal)
    {
        ["font-thin"] = 100,
        ["font-extralight"] = 200,
        ["font-light"] = 300,
        ["font-normal"] = 400,
        ["font-medium"] = 500,
        ["font-semibold"] = 600,
        ["font-bold"] = 700,
        ["font-extrabold"] = 800,
        ["font-black"] = 900,
    };

    public static readonly Dictionary<string, (float OffsetY, float Blur, float Spread)> ShadowPresets = new(StringComparer.Ordinal)
    {
        ["shadow-sm"] = (2f, 6f, 0f),
        ["shadow"] = (4f, 12f, 0f),
        ["shadow-md"] = (8f, 20f, 0f),
        ["shadow-lg"] = (12f, 28f, 0f),
        ["shadow-xl"] = (16f, 36f, 0f),
    };

    public static readonly string[] KnownSuggestionVocabulary =
    {
        "hidden", "flex", "block", "grid",
        "grid-cols-1", "grid-cols-2", "grid-cols-3", "grid-cols-4", "grid-cols-6", "grid-cols-12",
        "grid-auto-fit-xs", "grid-auto-fit-sm", "grid-auto-fit-md", "grid-auto-fit-lg", "grid-auto-fit-xl",
        "col-span-1", "col-span-2", "col-span-3", "col-span-4", "col-span-6", "col-span-full",
        "row-span-1", "row-span-2", "row-span-3", "row-span-4",
        "ripple", "ripple-accent", "ripple-none",
        "cursor-auto", "cursor-default", "cursor-pointer", "cursor-text", "cursor-grab", "cursor-grabbing",
        "cursor-move", "cursor-crosshair", "cursor-not-allowed",
        "cursor-ew-resize", "cursor-ns-resize", "cursor-nwse-resize", "cursor-nesw-resize",
        "flex-row", "flex-col", "flex-row-reverse", "flex-col-reverse",
        "flex-1", "flex-auto", "flex-none", "grow", "grow-0", "shrink", "shrink-0",
        "flex-wrap", "flex-nowrap", "flex-wrap-reverse",
        "justify-start", "justify-end", "justify-center", "justify-between", "justify-around", "justify-evenly",
        "items-stretch", "items-start", "items-end", "items-center",
        "relative", "absolute",
        "overflow-hidden", "overflow-visible", "overflow-scroll",
        "overflow-x-hidden", "overflow-x-visible", "overflow-x-scroll",
        "overflow-y-hidden", "overflow-y-visible", "overflow-y-scroll",
        "p-0", "p-1", "p-2", "p-3", "p-4", "p-5", "p-6", "px-2", "px-3", "px-4", "py-1", "py-1.5", "py-2", "py-3",
        "ps-0", "ps-1", "ps-2", "ps-3", "ps-4", "ps-6", "pe-0", "pe-1", "pe-2", "pe-3", "pe-4", "pe-6", "ps-safe", "pe-safe",
        "m-0", "m-2", "m-4", "m-auto", "mx-2", "mx-auto", "my-2", "my-auto", "mt-auto", "mr-auto", "mb-auto", "ml-auto",
        "ms-0", "ms-1", "ms-2", "ms-3", "ms-4", "ms-auto", "me-0", "me-1", "me-2", "me-3", "me-4", "me-auto",
        "-ms-1", "-ms-2", "-ms-4", "-me-1", "-me-2", "-me-4",
        "gap-1", "gap-2", "gap-3", "gap-4", "gap-x-2", "gap-y-2",
        "w-full", "w-auto", "h-full", "h-auto", "min-w-0", "min-h-0", "basis-0", "basis-auto", "basis-full", "basis-1/2",
        "inset-0", "inset-auto", "inset-x-auto", "inset-y-auto", "top-0", "top-auto", "right-0", "right-auto", "bottom-0", "bottom-auto", "left-0", "left-auto",
        "start-0", "start-1", "start-2", "start-4", "start-auto", "end-0", "end-1", "end-2", "end-4", "end-auto",
        "-start-1", "-start-2", "-start-4", "-end-1", "-end-2", "-end-4",
        "border", "border-0", "border-2", "border-4", "border-8",
        "border-t", "border-t-0", "border-t-2", "border-t-4", "border-t-8",
        "border-r", "border-r-0", "border-r-2", "border-r-4", "border-r-8",
        "border-b", "border-b-0", "border-b-2", "border-b-4", "border-b-8",
        "border-l", "border-l-0", "border-l-2", "border-l-4", "border-l-8",
        "border-x", "border-x-0", "border-x-2", "border-x-4", "border-x-8",
        "border-y", "border-y-0", "border-y-2", "border-y-4", "border-y-8",
        "border-s", "border-s-0", "border-s-2", "border-s-4", "border-s-8",
        "border-e", "border-e-0", "border-e-2", "border-e-4", "border-e-8",
        "dir-ltr", "dir-rtl", "dir-auto",
        "rounded", "rounded-none", "rounded-sm", "rounded-md", "rounded-lg", "rounded-xl", "rounded-2xl", "rounded-full",
        "rounded-t", "rounded-t-lg", "rounded-r-lg", "rounded-b-lg", "rounded-l-lg",
        "rounded-tl-md", "rounded-tr-md", "rounded-br-md", "rounded-bl-md",
        "rounded-s", "rounded-s-none", "rounded-s-sm", "rounded-s-md", "rounded-s-lg", "rounded-s-xl", "rounded-s-full",
        "rounded-e", "rounded-e-none", "rounded-e-sm", "rounded-e-md", "rounded-e-lg", "rounded-e-xl", "rounded-e-full",
        "rounded-ss", "rounded-ss-sm", "rounded-ss-md", "rounded-ss-lg",
        "rounded-se", "rounded-se-sm", "rounded-se-md", "rounded-se-lg",
        "rounded-es", "rounded-es-sm", "rounded-es-md", "rounded-es-lg",
        "rounded-ee", "rounded-ee-sm", "rounded-ee-md", "rounded-ee-lg",
        "shadow-none", "shadow-sm", "shadow", "shadow-md", "shadow-lg", "shadow-xl",
        "shadow-inner-none", "shadow-inner-sm", "shadow-inner", "shadow-inner-md", "shadow-inner-lg", "shadow-inner-accent",
        "ring", "ring-0", "ring-1", "ring-2", "ring-4", "ring-focus-ring", "ring-accent",
        "ring-glow-none", "ring-glow-sm", "ring-glow", "ring-glow-md", "ring-glow-lg", "ring-glow-xl", "ring-glow-focus-ring", "ring-glow-accent",
        "blur-none", "blur-xs", "blur-sm", "blur", "blur-md", "blur-lg", "blur-xl", "blur-2xl", "blur-3xl",
        "backdrop-blur-none", "backdrop-blur-xs", "backdrop-blur-sm", "backdrop-blur", "backdrop-blur-md", "backdrop-blur-lg", "backdrop-blur-xl", "backdrop-blur-2xl", "backdrop-blur-3xl",
        "backdrop-saturate-0", "backdrop-saturate-50", "backdrop-saturate-100", "backdrop-saturate-125", "backdrop-saturate-150", "backdrop-saturate-200",
        "backdrop-glass-none", "backdrop-glass-sm", "backdrop-glass", "backdrop-glass-md", "backdrop-glass-lg", "backdrop-glass-xl",
        "backdrop-fluted-none", "backdrop-fluted-sm", "backdrop-fluted", "backdrop-fluted-md", "backdrop-fluted-lg", "backdrop-fluted-h",
        "text-xs", "text-sm", "text-base", "text-lg", "text-xl", "text-2xl", "text-3xl",
        "whitespace-normal", "whitespace-nowrap", "text-ellipsis", "text-clip", "truncate", "text-fade", "text-scale-none",
        "text-left", "text-start", "text-center", "text-right", "text-end",
        "font-thin", "font-extralight", "font-light", "font-normal", "font-medium", "font-semibold", "font-bold", "font-extrabold", "font-black", "font-sans",
        "italic", "not-italic", "underline", "no-underline", "line-through", "no-line-through",
        "tabular-nums", "normal-nums",
        "tracking-tighter", "tracking-tight", "tracking-normal", "tracking-wide", "tracking-wider", "tracking-widest",
        "bg-app", "bg-surface", "bg-surface-elevated", "bg-surface-hover", "bg-accent", "bg-accent-hover",
        "bg-accent-pressed", "bg-accent-muted", "bg-badge", "bg-success", "bg-danger", "bg-warning", "bg-selection", "bg-scrollbar-thumb", "bg-transparent",
        "bg-none", "bg-radial", "bg-dither", "bg-dither-none",
        "bg-grain-none", "bg-grain-sm", "bg-grain", "bg-grain-md", "bg-grain-lg",
        "bg-gradient-to-t", "bg-gradient-to-tr", "bg-gradient-to-r", "bg-gradient-to-br",
        "bg-gradient-to-b", "bg-gradient-to-bl", "bg-gradient-to-l", "bg-gradient-to-tl",
        "from-accent", "from-surface", "from-transparent", "via-accent", "to-accent", "to-surface", "to-transparent",
        "text-primary", "text-secondary", "text-muted", "text-accent", "text-badge", "text-success", "text-danger", "text-warning",
        "border-subtle", "border-strong", "border-accent", "border-badge", "border-focus-ring",
        "object-fill", "object-cover", "object-contain", "object-none",
        "aspect-auto", "aspect-square", "aspect-video", "aspect-4/3", "aspect-9/16",
        "pt-safe", "pr-safe", "pb-safe", "pl-safe", "p-safe", "px-safe", "py-safe", "pb-keyboard",
        "opacity-0", "opacity-25", "opacity-50", "opacity-75", "opacity-90", "opacity-100",
        "scale-0", "scale-50", "scale-75", "scale-90", "scale-95", "scale-100", "scale-105", "scale-110", "scale-125", "scale-150",
        "-scale-x-100", "-scale-y-100", "-scale-100",
        "rotate-0", "rotate-1", "rotate-2", "rotate-3", "rotate-6", "rotate-12", "rotate-45", "rotate-90", "rotate-180",
        "-rotate-1", "-rotate-2", "-rotate-3", "-rotate-6", "-rotate-12", "-rotate-45", "-rotate-90", "-rotate-180",
        "scale-x-95", "scale-x-100", "scale-x-105", "scale-y-95", "scale-y-100", "scale-y-105",
        "translate-x-0", "translate-x-1", "translate-x-2", "translate-x-4", "-translate-x-1", "-translate-x-2", "-translate-x-4",
        "translate-y-0", "translate-y-1", "translate-y-2", "translate-y-4", "-translate-y-1", "-translate-y-2", "-translate-y-4",
        "origin-center", "origin-top", "origin-top-right", "origin-right", "origin-bottom-right", "origin-bottom", "origin-bottom-left", "origin-left", "origin-top-left",
        "transition", "transition-none", "transition-all", "transition-colors", "transition-opacity", "transition-shadow", "transition-transform", "transition-layout",
        "duration-0", "duration-75", "duration-100", "duration-150", "duration-200", "duration-300", "duration-500", "duration-700", "duration-1000",
        "ease-linear", "ease-in", "ease-out", "ease-in-out", "ease-spring",
        "animate-none", "animate-spin", "animate-pulse", "animate-bounce", "animate-ping",
        "animate-shimmer-none", "animate-shimmer-slow", "animate-shimmer", "animate-shimmer-fast", "shimmer-white", "shimmer-accent",
    };

    public static bool TryParseSpacingValue(
        string raw,
        out float pixels,
        out string? malformedReason,
        bool allowNegative = false,
        bool allowAuto = false)
    {
        pixels = 0f;
        malformedReason = null;

        if (allowAuto && string.Equals(raw, "auto", StringComparison.Ordinal))
        {
            pixels = float.NaN;
            return true;
        }

        if (SpacingScale.TryGetValue(raw, out pixels))
        {
            return true;
        }

        if (raw.StartsWith("[", StringComparison.Ordinal) && raw.EndsWith("]", StringComparison.Ordinal))
        {
            return TryParseArbitraryPixels(raw, out pixels, out malformedReason, allowNegative);
        }

        return false;
    }

    public static bool TryParseDimensionValue(string raw, out TailwindDimension dimension, out string? malformedReason)
    {
        dimension = default;
        malformedReason = null;

        if (string.Equals(raw, "auto", StringComparison.Ordinal))
        {
            dimension = TailwindDimension.Auto;
            return true;
        }

        if (string.Equals(raw, "full", StringComparison.Ordinal))
        {
            dimension = TailwindDimension.Percent(100f);
            return true;
        }

        switch (raw)
        {
            case "1/2":
                dimension = TailwindDimension.Percent(50f);
                return true;
            case "1/3":
                dimension = TailwindDimension.Percent(33.333332f);
                return true;
            case "2/3":
                dimension = TailwindDimension.Percent(66.666664f);
                return true;
            case "1/4":
                dimension = TailwindDimension.Percent(25f);
                return true;
            case "3/4":
                dimension = TailwindDimension.Percent(75f);
                return true;
        }

        if (SpacingScale.TryGetValue(raw, out float scalePx))
        {
            dimension = TailwindDimension.Px(scalePx);
            return true;
        }

        if (raw.StartsWith("[", StringComparison.Ordinal) && raw.EndsWith("]", StringComparison.Ordinal))
        {
            string inner = raw.Substring(1, raw.Length - 2);
            if (inner.EndsWith("px", StringComparison.Ordinal))
            {
                string num = inner.Substring(0, inner.Length - 2);
                if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float px) &&
                    !float.IsNaN(px) && !float.IsInfinity(px) && px >= 0f)
                {
                    dimension = TailwindDimension.Px(px);
                    return true;
                }

                malformedReason = $"expected non-negative pixel length inside '{raw}' (e.g., [120px])";
                return false;
            }

            if (inner.EndsWith("%", StringComparison.Ordinal))
            {
                string num = inner.Substring(0, inner.Length - 1);
                if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct) &&
                    !float.IsNaN(pct) && !float.IsInfinity(pct) && pct >= 0f)
                {
                    dimension = TailwindDimension.Percent(pct);
                    return true;
                }

                malformedReason = $"expected non-negative percentage inside '{raw}' (e.g., [50%])";
                return false;
            }

            malformedReason = $"arbitrary dimension '{raw}' must end with 'px' or '%'";
            return false;
        }

        return false;
    }

    public static bool TryParseArbitraryPixels(
        string bracketed,
        out float pixels,
        out string? malformedReason,
        bool allowNegative = false)
    {
        pixels = 0f;
        malformedReason = null;
        if (!bracketed.StartsWith("[", StringComparison.Ordinal) || !bracketed.EndsWith("]", StringComparison.Ordinal))
        {
            return false;
        }

        string inner = bracketed.Substring(1, bracketed.Length - 2);
        if (!inner.EndsWith("px", StringComparison.Ordinal))
        {
            malformedReason = $"arbitrary length '{bracketed}' must end with 'px' (e.g., [12px])";
            return false;
        }

        string num = inner.Substring(0, inner.Length - 2);
        if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out pixels) ||
            float.IsNaN(pixels) || float.IsInfinity(pixels))
        {
            malformedReason = $"invalid numeric value inside '{bracketed}'";
            return false;
        }

        if (!allowNegative && pixels < 0f)
        {
            malformedReason = $"expected non-negative pixel length inside '{bracketed}'";
            return false;
        }

        return true;
    }
}
