namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>Scenario 2 (<c>typography-icons-media</c>): wrapped text, emoji, icons, cropped <c>&lt;Image&gt;</c>, <c>&lt;SvgImage&gt;</c>, and 2D <c>&lt;Canvas&gt;</c>.</summary>
public sealed partial class ParityTypographyIconsMediaScenario : IParityScenarioComponent
{
    private const string BadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'>" +
        "<rect x='2' y='2' width='60' height='60' rx='12' fill='#1e293b' stroke='#38bdf8' stroke-width='3'/>" +
        "<circle cx='24' cy='24' r='10' fill='#38bdf8'/>" +
        "<path d='M16 48 L32 26 L48 48 Z' fill='#a855f7'/></svg>";

    private static readonly ImageSource s_gradientImage = ImageSource.FromBytes(
        "parity:gradient-img",
        BuildSyntheticPngBytes());

    private readonly ImageSource _gradientImage = s_gradientImage;
    private bool _highlight;

    private void ToggleAccent()
    {
        _highlight = !_highlight;
        StateHasChanged();
    }

    private void DrawParityCanvas(ref CanvasDrawContext ctx)
    {
        ctx.FillRect(8f, 8f, 52f, 36f, _highlight ? ColorToken.FromHexRgba(0x22C55EFFu) : ColorToken.FromHexRgba(0x38BDF8FFu));
        ctx.FillRect(74f, 16f, 44f, 44f, ColorToken.FromHexRgba(0xA855F7FFu), radius: 22f);
        ctx.DrawLine(12f, 76f, 160f, 76f, 3f, ColorToken.FromHexRgba(0xF59E0BFFu));
    }

    /// <inheritdoc />
    public string GetParityStateSummary() => $"highlight={(_highlight ? "on" : "off")}";

    // Valid CRC-verified 2x2 RGBA PNG for zero-network deterministic <Image> decoding in Chrome/WebGPU.
    private static byte[] BuildSyntheticPngBytes() =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x02,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x72, 0xB6, 0x0D,
        0x24, 0x00, 0x00, 0x00, 0x1B, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x50, 0x4D, 0x7E, 0xFD,
        0xBF, 0xC6, 0xEA, 0xED, 0x7F, 0x06, 0xBE, 0xA5,
        0x2F, 0xFF, 0x2B, 0x1D, 0x8D, 0xFB, 0x0F, 0x00,
        0x55, 0x8D, 0x09, 0xF4, 0xFF, 0xE3, 0x4B, 0xB3,
        0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44,
        0xAE, 0x42, 0x60, 0x82,
    ];
}
