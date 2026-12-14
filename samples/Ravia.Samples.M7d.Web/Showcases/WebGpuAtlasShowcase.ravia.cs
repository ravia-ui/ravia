namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Self-contained Lane A5a (<c>M12a.1</c>) WebGPU showcase exercising real glyph &amp; color-emoji
/// shelf atlases, monochrome icons, inline <c>&lt;SvgImage&gt;</c>, <c>&lt;Image&gt;</c> with
/// <c>ThumbHash</c> + <c>TransitionMs</c> + focal crop, CSS Grid (<c>grid-cols-*</c> / auto-fit),
/// <c>FlexWrap</c>, gradients, asymmetric borders, 2D transforms, backdrop fallback, and
/// <c>&lt;ScrollView&gt;</c> clipping.
/// </summary>
public sealed partial class WebGpuAtlasShowcase
{
    private const string HeroThumbHash = "1QcSHQRnh493V4dIh4eXh1h4kJUI";

    private const string BadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'>" +
        "<rect x='2' y='2' width='28' height='28' rx='6' fill='#2563eb' />" +
        "<circle cx='16' cy='16' r='8' fill='#f8fafc' />" +
        "</svg>";

    private readonly ImageSource _heroSource = ImageSource.FromSvgBytes(
        cacheKey: "a5a:showcase-hero",
        svgUtf8Bytes: CreateSyntheticSvgHeroBytes());

    private int _clicks;
    private bool _compactGrid;

    /// <summary>Current button click counter.</summary>
    public int Clicks => _clicks;

    /// <summary>True when toggled to fixed 3-column grid layout.</summary>
    public bool CompactGrid => _compactGrid;

    private void IncrementClicks()
    {
        _clicks++;
        StateHasChanged();
    }

    private void ToggleCompactGrid()
    {
        _compactGrid = !_compactGrid;
        StateHasChanged();
    }

    private static byte[] CreateSyntheticSvgHeroBytes() =>
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 320 160'>"u8.ToArray().Concat(
        "<rect x='0' y='0' width='320' height='160' fill='#1e293b' />"u8.ToArray()).Concat(
        "<circle cx='96' cy='80' r='44' fill='#38bdf8' />"u8.ToArray()).Concat(
        "<rect x='168' y='44' width='112' height='72' rx='12' fill='#818cf8' />"u8.ToArray()).Concat(
        "</svg>"u8.ToArray()).ToArray();
}
