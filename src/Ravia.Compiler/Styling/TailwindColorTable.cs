using System.Globalization;

namespace Ravia.Compiler.Styling;

internal enum ColorChannelKind : byte
{
    Background = 0,
    Text = 1,
    Border = 2,
    Shadow = 3,
}

internal static class TailwindColorTable
{
    private static readonly Dictionary<string, string> SemanticColors = new(StringComparer.Ordinal)
    {
        ["transparent"] = "Transparent",
        ["app"] = "AppBackground",
        ["app-background"] = "AppBackground",
        ["surface"] = "Surface",
        ["surface-elevated"] = "SurfaceElevated",
        ["surface-hover"] = "SurfaceHover",
        ["subtle"] = "BorderSubtle",
        ["border-subtle"] = "BorderSubtle",
        ["strong"] = "BorderStrong",
        ["border-strong"] = "BorderStrong",
        ["primary"] = "TextPrimary",
        ["text-primary"] = "TextPrimary",
        ["secondary"] = "TextSecondary",
        ["text-secondary"] = "TextSecondary",
        ["muted"] = "TextMuted",
        ["text-muted"] = "TextMuted",
        ["accent"] = "Accent",
        ["accent-hover"] = "AccentHover",
        ["accent-pressed"] = "AccentPressed",
        ["accent-muted"] = "AccentMuted",
        ["success"] = "StatusSuccess",
        ["status-success"] = "StatusSuccess",
        ["shadow"] = "Shadow",
        ["badge-background"] = "BadgeBackground",
        ["badge-border"] = "BadgeBorder",
        ["badge-text"] = "BadgeText",
        ["focus-ring"] = "FocusRing",
        ["danger"] = "Danger",
        ["warning"] = "Warning",
        ["selection"] = "Selection",
        ["scrollbar-thumb"] = "ScrollbarThumb",
    };

    private static readonly Dictionary<string, uint> NamedLiteralColors = new(StringComparer.Ordinal)
    {
        ["black"] = 0x000000FFu,
        ["white"] = 0xFFFFFFFFu,
    };

    public static IReadOnlyDictionary<string, string> GetSemanticColorEntries() => SemanticColors;

    public static IReadOnlyDictionary<string, uint> GetNamedLiteralColorEntries() => NamedLiteralColors;

    public static bool TryParseColor(
        string colorPart,
        ColorChannelKind channel,
        out TailwindColor color,
        out string? malformedReason)
    {
        color = default;
        malformedReason = null;

        int slashIdx = colorPart.IndexOf('/');
        string basePart = slashIdx >= 0 ? colorPart.Substring(0, slashIdx) : colorPart;
        string? opacityPart = slashIdx >= 0 ? colorPart.Substring(slashIdx + 1) : null;

        byte? alphaOverride = null;
        if (opacityPart is not null)
        {
            if (!int.TryParse(opacityPart, NumberStyles.None, CultureInfo.InvariantCulture, out int pct) ||
                pct < 0 || pct > 100)
            {
                malformedReason = $"opacity modifier '/{opacityPart}' must be an integer between 0 and 100";
                return false;
            }

            alphaOverride = (byte)(((pct * 255) + 50) / 100);
        }

        // Arbitrary hex: [#RGB], [#RRGGBB], [#RRGGBBAA]
        if (basePart.StartsWith("[", StringComparison.Ordinal) && basePart.EndsWith("]", StringComparison.Ordinal))
        {
            string inner = basePart.Substring(1, basePart.Length - 2);
            if (!inner.StartsWith("#", StringComparison.Ordinal))
            {
                malformedReason = $"arbitrary color '{basePart}' must start with '#' (e.g., [#1E293B])";
                return false;
            }

            string hex = inner.Substring(1);
            if (!TryParseHexRgba(hex, out uint rgba8))
            {
                malformedReason = $"hex color '{inner}' must be 3, 6, or 8 hexadecimal digits";
                return false;
            }

            if (alphaOverride.HasValue)
            {
                rgba8 = (rgba8 & 0xFFFFFF00u) | alphaOverride.Value;
            }

            color = TailwindColor.FromHexRgba(rgba8);
            return true;
        }

        // Context-aware 'badge' shorthand
        if (string.Equals(basePart, "badge", StringComparison.Ordinal))
        {
            if (alphaOverride.HasValue)
            {
                malformedReason = "opacity modifiers ('/N') are supported on literal colors (black, white, [#RRGGBB]), not theme palette tokens";
                return false;
            }

            string slot = channel switch
            {
                ColorChannelKind.Background => "BadgeBackground",
                ColorChannelKind.Border => "BadgeBorder",
                ColorChannelKind.Text => "BadgeText",
                _ => "BadgeBackground",
            };
            color = TailwindColor.FromTheme(slot);
            return true;
        }

        if (NamedLiteralColors.TryGetValue(basePart, out uint literal))
        {
            if (alphaOverride.HasValue)
            {
                literal = (literal & 0xFFFFFF00u) | alphaOverride.Value;
            }

            color = TailwindColor.FromHexRgba(literal);
            return true;
        }

        if (SemanticColors.TryGetValue(basePart, out string? enumMember))
        {
            if (alphaOverride.HasValue)
            {
                malformedReason = "opacity modifiers ('/N') are supported on literal colors (black, white, [#RRGGBB]), not theme palette tokens";
                return false;
            }

            color = TailwindColor.FromTheme(enumMember);
            return true;
        }

        return false;
    }

    private static bool TryParseHexRgba(string hex, out uint rgba8)
    {
        rgba8 = 0;
        if (hex.Length == 3)
        {
            if (!TryParseHexNibble(hex[0], out uint r) ||
                !TryParseHexNibble(hex[1], out uint g) ||
                !TryParseHexNibble(hex[2], out uint b))
            {
                return false;
            }

            rgba8 = ((r * 17u) << 24) | ((g * 17u) << 16) | ((b * 17u) << 8) | 0xFFu;
            return true;
        }

        if (hex.Length == 6)
        {
            if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            {
                return false;
            }

            rgba8 = (rgb << 8) | 0xFFu;
            return true;
        }

        if (hex.Length == 8)
        {
            return uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgba8);
        }

        return false;
    }

    private static bool TryParseHexNibble(char c, out uint value)
    {
        if (c >= '0' && c <= '9')
        {
            value = (uint)(c - '0');
            return true;
        }

        if (c >= 'a' && c <= 'f')
        {
            value = (uint)(c - 'a' + 10);
            return true;
        }

        if (c >= 'A' && c <= 'F')
        {
            value = (uint)(c - 'A' + 10);
            return true;
        }

        value = 0;
        return false;
    }
}
