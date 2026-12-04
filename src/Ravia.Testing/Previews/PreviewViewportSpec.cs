using System.Globalization;
using System.Text;

namespace Ravia.Testing;

/// <summary>
/// Viewport preset or custom dimension specification for headless <see cref="RaviaPreviewRunner"/> captures.
/// </summary>
public readonly record struct PreviewViewportSpec(
    string Name,
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale,
    InputModality InputModality)
{
    /// <summary>Built-in mobile portrait preset (<c>390×844 @ 2x</c>, <see cref="InputModality.Touch"/>).</summary>
    public static PreviewViewportSpec Phone { get; } = new("phone", 390f, 844f, 2f, InputModality.Touch);

    /// <summary>Built-in tablet preset (<c>820×1180 @ 2x</c>, <see cref="InputModality.Touch"/>).</summary>
    public static PreviewViewportSpec Tablet { get; } = new("tablet", 820f, 1180f, 2f, InputModality.Touch);

    /// <summary>Built-in desktop preset (<c>1280×800 @ 1x</c>, <see cref="InputModality.Pointer"/>).</summary>
    public static PreviewViewportSpec Desktop { get; } = new("desktop", 1280f, 800f, 1f, InputModality.Pointer);

    /// <summary>Default viewport matrix (<see cref="Phone"/>, <see cref="Tablet"/>, <see cref="Desktop"/>).</summary>
    public static IReadOnlyList<PreviewViewportSpec> DefaultMatrix { get; } = [Phone, Tablet, Desktop];

    /// <summary>Default theme matrix (<see cref="RaviaThemeMode.Light"/>, <see cref="RaviaThemeMode.Dark"/>).</summary>
    public static IReadOnlyList<RaviaThemeMode> DefaultThemes { get; } = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

    /// <summary>
    /// Parses a viewport preset (<c>"phone"</c>, <c>"tablet"</c>, <c>"desktop"</c>) or custom specification
    /// (<c>"WxH"</c>, <c>"WxH@scale"</c>, <c>"WxH:touch"</c>, <c>"WxH@scale:pointer"</c>).
    /// </summary>
    public static PreviewViewportSpec Parse(string spec)
    {
        if (!TryParse(spec, out PreviewViewportSpec result, out string? error))
        {
            throw new FormatException(error ?? $"Invalid viewport specification '{spec}'.");
        }

        return result;
    }

    /// <summary>Attempts to parse a viewport preset or custom <c>WxH[@scale][:touch|pointer]</c> string.</summary>
    public static bool TryParse(string? spec, out PreviewViewportSpec result, out string? error)
    {
        result = default;
        error = null;
        if (string.IsNullOrWhiteSpace(spec))
        {
            error = "Viewport specification must not be empty.";
            return false;
        }

        string trimmed = spec.Trim();
        if (trimmed.Equals("phone", StringComparison.OrdinalIgnoreCase))
        {
            result = Phone;
            return true;
        }

        if (trimmed.Equals("tablet", StringComparison.OrdinalIgnoreCase))
        {
            result = Tablet;
            return true;
        }

        if (trimmed.Equals("desktop", StringComparison.OrdinalIgnoreCase))
        {
            result = Desktop;
            return true;
        }

        // Parse optional :touch / :pointer suffix.
        string body = trimmed;
        InputModality? explicitModality = null;
        int colonIdx = body.LastIndexOf(':');
        if (colonIdx >= 0)
        {
            string modPart = body.Substring(colonIdx + 1).Trim();
            body = body.Substring(0, colonIdx).Trim();
            if (modPart.Equals("touch", StringComparison.OrdinalIgnoreCase))
            {
                explicitModality = InputModality.Touch;
            }
            else if (modPart.Equals("pointer", StringComparison.OrdinalIgnoreCase))
            {
                explicitModality = InputModality.Pointer;
            }
            else
            {
                error = $"Unknown input modality '{modPart}' in viewport '{spec}' (expected 'touch' or 'pointer').";
                return false;
            }
        }

        // Parse optional @scale suffix.
        float dpiScale = 1f;
        int atIdx = body.LastIndexOf('@');
        if (atIdx >= 0)
        {
            string scalePart = body.Substring(atIdx + 1).Trim();
            body = body.Substring(0, atIdx).Trim();
            if (!float.TryParse(scalePart, NumberStyles.Float, CultureInfo.InvariantCulture, out dpiScale) ||
                !float.IsFinite(dpiScale) ||
                dpiScale is < 0.5f or > 4f)
            {
                error = $"Invalid DPI scale '{scalePart}' in viewport '{spec}' (expected 0.5..4.0).";
                return false;
            }
        }

        int xIdx = body.IndexOf('x');
        if (xIdx < 0)
        {
            xIdx = body.IndexOf('X');
        }

        if (xIdx <= 0 || xIdx >= body.Length - 1)
        {
            error = $"Invalid viewport '{spec}'; expected 'phone', 'tablet', 'desktop', or 'WxH[@scale][:touch|pointer]'.";
            return false;
        }

        string wStr = body.Substring(0, xIdx).Trim();
        string hStr = body.Substring(xIdx + 1).Trim();
        if (!float.TryParse(wStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float width) ||
            !float.TryParse(hStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float height) ||
            !float.IsFinite(width) || !float.IsFinite(height) ||
            width is < 64f or > 8192f ||
            height is < 64f or > 8192f)
        {
            error = $"Viewport dimensions in '{spec}' must be between 64 and 8192 points.";
            return false;
        }

        InputModality modality = explicitModality ?? (width < 840f ? InputModality.Touch : InputModality.Pointer);
        string slugName = string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)MathF.Round(width)}x{(int)MathF.Round(height)}-{(int)MathF.Round(dpiScale * 100f)}");
        result = new PreviewViewportSpec(slugName, width, height, dpiScale, modality);
        return true;
    }

    /// <summary>Parses a theme name (<c>"light"</c> or <c>"dark"</c>) into <see cref="RaviaThemeMode"/>.</summary>
    public static bool TryParseTheme(string? text, out RaviaThemeMode mode, out string? error)
    {
        mode = RaviaThemeMode.Dark;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Theme name must not be empty.";
            return false;
        }

        string trimmed = text.Trim();
        if (trimmed.Equals("light", StringComparison.OrdinalIgnoreCase))
        {
            mode = RaviaThemeMode.Light;
            return true;
        }

        if (trimmed.Equals("dark", StringComparison.OrdinalIgnoreCase))
        {
            mode = RaviaThemeMode.Dark;
            return true;
        }

        error = $"Unknown theme '{text}' (expected 'light' or 'dark').";
        return false;
    }

    /// <summary>
    /// Converts <paramref name="raw"/> into a deterministic, path-traversal-proof ASCII filename slug
    /// (<c>[a-z0-9-]</c>), never returning <c>"."</c>, <c>".."</c>, or an empty string.
    /// </summary>
    public static string Slugify(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "preview";
        }

        var sb = new StringBuilder(raw.Length);
        bool prevDash = true;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }

        while (sb.Length > 0 && sb[^1] == '-')
        {
            sb.Length--;
        }

        return sb.Length == 0 ? "preview" : sb.ToString();
    }
}
