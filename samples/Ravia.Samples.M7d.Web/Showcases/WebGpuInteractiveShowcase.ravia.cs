namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Self-contained Lane A5b (<c>M12a.2</c>) WebGPU interactive showcase exercising 2D <c>&lt;Canvas&gt;</c>
/// Bezier/SVG paths, linear &amp; elliptical radial gradients, dashed strokes, <c>PushTransform</c>,
/// <c>CanvasBlendMode.Multiply</c>/<c>Screen</c>/<c>Plus</c> over <c>bg-surface</c>, polylines,
/// <c>DrawText</c>, plain + password <c>&lt;TextInput&gt;</c> &amp; <c>&lt;TextArea&gt;</c> IME,
/// <c>&lt;ScrollView&gt;</c>, dismissible <c>&lt;Popover&gt;</c>, ripples, and CSS cursors.
/// </summary>
public sealed partial class WebGpuInteractiveShowcase
{
    private readonly CanvasPath _wavePath = BuildWavePath();
    private readonly CanvasPath _starSvgPath = BuildStarPath();
    private readonly CanvasPoint[] _sparklinePoints =
    [
        new(24f, 152f),
        new(84f, 128f),
        new(148f, 142f),
        new(212f, 108f),
        new(276f, 124f),
        new(340f, 94f),
    ];

    private bool _dashedStroke;
    private bool _popoverOpen;
    private string _query = string.Empty;
    private string _secret = string.Empty;
    private string _notes = string.Empty;
    private int _submitCount;
    private int _selectedRow = -1;

    /// <summary>True when the Bezier stroke renders dashed.</summary>
    public bool DashedStroke => _dashedStroke;

    /// <summary>True while the dismissible inspect popover is open.</summary>
    public bool PopoverOpen => _popoverOpen;

    /// <summary>Current plain search input value.</summary>
    public string Query => _query;

    /// <summary>Current masked password input value.</summary>
    public string Secret => _secret;

    /// <summary>Current multiline notes value.</summary>
    public string Notes => _notes;

    /// <summary>Total number of <c>&lt;TextInput&gt;</c> submissions observed.</summary>
    public int SubmitCount => _submitCount;

    /// <summary>Most recently clicked <c>&lt;ScrollView&gt;</c> row index (<c>-1</c> if none).</summary>
    public int SelectedRow => _selectedRow;

    private void ToggleStrokeStyle()
    {
        _dashedStroke = !_dashedStroke;
        StateHasChanged();
    }

    private void TogglePopover()
    {
        _popoverOpen = !_popoverOpen;
        StateHasChanged();
    }

    private void ClosePopover()
    {
        if (_popoverOpen)
        {
            _popoverOpen = false;
            StateHasChanged();
        }
    }

    private void OnQuerySubmit()
    {
        _submitCount++;
        StateHasChanged();
    }

    private void SelectRow(int row)
    {
        _selectedRow = row;
        StateHasChanged();
    }

    private void DrawVectorScene(ref CanvasDrawContext ctx, float width, float height)
    {
        float safeW = width > 1f ? width : 640f;
        float safeH = height > 1f ? height : 192f;

        ctx.PushClipRoundedRect(4f, 4f, MathF.Max(1f, safeW - 8f), MathF.Max(1f, safeH - 8f), 10f);

        // 1. Linear-gradient Bezier wave path.
        GradientSpec waveGrad = GradientSpec.Linear(
            135f,
            ColorToken.FromTheme(ThemeColorId.Accent),
            ColorToken.FromHexRgba(0x7C3AEDFFu));
        ctx.DrawPath(
            _wavePath,
            in waveGrad,
            GradientSpec.None,
            stroke: ColorToken.FromTheme(ThemeColorId.TextPrimary),
            strokeWidth: 2.5f,
            fillRule: CanvasFillRule.NonZero,
            cap: CanvasLineCap.Round,
            join: CanvasLineJoin.Round,
            dashLength: _dashedStroke ? 8f : 0f,
            gapLength: _dashedStroke ? 5f : 0f);

        // 2. Elliptical radial-gradient oval + Multiply / Screen / Plus blend discs over seeded bg-surface.
        GradientSpec ellGrad = GradientSpec.Radial(
            ColorToken.FromHexRgba(0x38BDF8E0u),
            ColorToken.FromHexRgba(0x1D4ED840u),
            centerX: 0.45f,
            centerY: 0.45f,
            radiusX: 0.65f,
            radiusY: 0.35f);
        ctx.FillOvalGradient(280f, 18f, 160f, 84f, in ellGrad, ColorToken.FromHexRgba(0x93C5FDFFu), 1.5f);

        ctx.DrawCircle(490f, 58f, 26f, fill: ColorToken.FromHexRgba(0xF43F5ECCu), blendMode: CanvasBlendMode.Multiply);
        ctx.DrawCircle(512f, 58f, 26f, fill: ColorToken.FromHexRgba(0x22D3EECCu), blendMode: CanvasBlendMode.Screen);
        ctx.DrawCircle(501f, 76f, 22f, fill: ColorToken.FromHexRgba(0xFACC1599u), blendMode: CanvasBlendMode.Plus);

        // 3. Transformed SVG path star + dashed highlight rect + sparkline polyline.
        ctx.PushTransform(CanvasTransform.Translate(400f, 128f).RotateDegrees(_dashedStroke ? 18f : 0f));
        ctx.FillPath(_starSvgPath, ColorToken.FromHexRgba(0xF59E0BFFu), CanvasFillRule.EvenOdd);
        ctx.PopTransform();

        ctx.DrawDashedRect(
            18f, 14f, 240f, 92f,
            radius: 10f,
            strokeWidth: 1.5f,
            dashLength: 6f,
            gapLength: 4f,
            phase: 0f,
            color: ColorToken.FromTheme(ThemeColorId.Accent),
            haloColor: ColorToken.FromHexRgba(0x00000040u));

        ctx.DrawPolyline(
            _sparklinePoints,
            strokeWidth: 2.5f,
            color: ColorToken.FromHexRgba(0x34D399FFu),
            roundCapsAndJoins: true);

        // 4. Direct UTF-8 DrawText inside <Canvas>.
        ctx.DrawText(
            28f,
            24f,
            maxWidth: 220f,
            fontSizePx: 14f,
            color: ColorToken.FromTheme(ThemeColorId.TextPrimary),
            text: "2D Vector Canvas + 日本語"u8,
            fontWeight: 600);

        ctx.PopClip();
    }

    private static CanvasPath BuildWavePath()
    {
        var path = new CanvasPath();
        path.MoveTo(24f, 86f);
        path.CubicTo(76f, 34f, 140f, 118f, 210f, 54f);
        path.QuadTo(234f, 36f, 250f, 78f);
        path.LineTo(250f, 98f);
        path.LineTo(24f, 98f);
        path.Close();
        return path;
    }

    private static CanvasPath BuildStarPath() =>
        CanvasPath.ParseSvg("M 0 -22 L 6 -6 L 22 -6 L 9 4 L 14 20 L 0 10 L -14 20 L -9 4 L -22 -6 L -6 -6 Z");
}
