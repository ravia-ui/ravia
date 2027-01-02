using Ravia.Gpu;

namespace Ravia.Samples.M14.A;

/// <summary>
/// Interactive Lane A (<c>A7b</c> / <c>M14a.2</c>) showcase demonstrating full 2D <c>&lt;Canvas&gt;</c>
/// CPU rendering, BiDi/emoji <c>&lt;RichText&gt;</c>, focal/zoom <see cref="ImageCrop"/>, static M13
/// glass degradation, explicit button-triggered multi-adapter <c>TryCreateWithReport</c> probing
/// (<c>0</c> <c>wgpu</c> initialization on mount), and live CPU snapshot capture.
/// </summary>
public partial class LaneAShowcasePage : RaviaComponent
{
    private static readonly CanvasPoint[] SparklinePoints =
    [
        new(14f, 88f),
        new(64f, 62f),
        new(112f, 76f),
        new(166f, 44f),
        new(222f, 58f),
    ];

    private static readonly GradientSpec BannerGradient = GradientSpec.Linear(
        degrees: 135f,
        ColorToken.FromHexRgba(0x1D4ED8FFu),
        ColorToken.FromHexRgba(0x7C3AEDFFu));

    private static readonly GradientSpec PathStrokeGradient = GradientSpec.Linear(
        degrees: 90f,
        ColorToken.FromHexRgba(0x38BDF8FFu),
        ColorToken.FromHexRgba(0x22C55EFFu));

    private readonly RaviaNativeRendererCapabilities _capabilities;
    private readonly string _statusSummary;
    private readonly CanvasPath _badgeWavePath;
    private int _fitModeIndex;
    private ImageFit _imageFit = ImageFit.Contain;
    private ImageCrop _badgeCrop = ImageCrop.Default;
    private string _sampleText = "Ravia A7b CPU";
    private string _snapshotReadout = "No CPU snapshot captured yet";
    private string _adapterProbeReadout = "Adapters: Not probed (zero wgpu init)";

    /// <summary>
    /// Initializes the Lane A showcase without touching <c>wgpu</c> and caches static capability
    /// text and vector paths once (0 B per-render GC).
    /// </summary>
    public LaneAShowcasePage()
    {
        _capabilities = RaviaSoftwareRenderer.QueryNativeCapabilities();
        string policyLabel = FormatManagedPolicyLabel();
        _statusSummary =
            $"Status: A7b CPU (Compiled={_capabilities.IsSoftwareCompiled}, Policy={policyLabel}, Max={_capabilities.MaxCpuWidth}px, Budget={_capabilities.MaxCpuBufferMiB}MiB, Cache={_capabilities.DefaultCpuImageCacheMiB}MiB)";
        _badgeWavePath = new CanvasPath();
        _badgeWavePath.MoveTo(18f, 36f);
        _badgeWavePath.CubicTo(52f, 8f, 92f, 64f, 132f, 28f);
        _badgeWavePath.QuadTo(164f, 6f, 206f, 32f);
    }

    private string StatusSummary => _statusSummary;

    private string FitModeLabel => _fitModeIndex switch
    {
        1 => "Cover (Centered)",
        2 => "Cover + Crop (1.35x, +0.25/-0.15)",
        _ => "Contain (Uncropped)",
    };

    private string FitToggleLabel => _fitModeIndex switch
    {
        1 => "Fit: Cover",
        2 => "Fit: Cover+Crop",
        _ => "Fit: Contain",
    };

    private void ToggleImageFit()
    {
        _fitModeIndex = (_fitModeIndex + 1) % 3;
        switch (_fitModeIndex)
        {
            case 1:
                _imageFit = ImageFit.Cover;
                _badgeCrop = ImageCrop.Default;
                break;
            case 2:
                _imageFit = ImageFit.Cover;
                _badgeCrop = ImageCrop.FromAlignment(alignX: 0.25f, alignY: -0.15f, zoom: 1.35f);
                break;
            default:
                _imageFit = ImageFit.Contain;
                _badgeCrop = ImageCrop.Default;
                break;
        }

        StateHasChanged();
    }

    private void PaintW7bCanvas(ref CanvasDrawContext ctx, float width, float height)
    {
        float w = MathF.Max(width, 220f);
        float h = MathF.Max(height, 100f);

        ctx.PushClipRoundedRect(4f, 4f, w - 8f, h - 8f, 8f);
        ctx.FillRoundedRectGradient(10f, 10f, MathF.Min(120f, w * 0.42f), 34f, 8f, in BannerGradient);
        ctx.DrawOval(
            MathF.Min(144f, w - 64f),
            12f,
            32f,
            32f,
            fill: ColorToken.FromHexRgba(0x0EA5E9CCu),
            stroke: ColorToken.FromHexRgba(0xE0F2FEFFu),
            strokeWidth: 2.5f);
        ctx.DrawDashedRect(
            MathF.Min(188f, w - 90f),
            12f,
            76f,
            32f,
            radius: 6f,
            strokeWidth: 1.5f,
            dashLength: 6f,
            gapLength: 3f,
            phase: 0f,
            color: ColorToken.FromHexRgba(0xFACC15FFu),
            haloColor: ColorToken.FromHexRgba(0x00000080u));

        ctx.StrokePath(
            _badgeWavePath,
            strokeWidth: 2.5f,
            in PathStrokeGradient,
            cap: CanvasLineCap.Round,
            join: CanvasLineJoin.Round);
        ctx.DrawPolyline(
            SparklinePoints,
            strokeWidth: 2f,
            color: ColorToken.FromHexRgba(0xF472B6E0u),
            roundCapsAndJoins: true);
        ctx.DrawText(
            18f,
            19f,
            110f,
            fontSizePx: 12f,
            color: ColorToken.FromHexRgba(0xF8FAFCFFu),
            text: "A7b Vector"u8);
        ctx.PopClip();
    }

    /// <summary>
    /// Explicitly probes GPU adapters via bounded <see cref="RaviaHeadlessRenderer.TryCreateWithReport"/>
    /// strictly on user click (never invoked during mount or render).
    /// </summary>
    private void ProbeGpuAdapters()
    {
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaStatus hwStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64u,
            64u,
            RaviaSurfaceFlags.None,
            attempts,
            out RaviaGpuSelectionReport hwReport,
            out RaviaHeadlessRenderer? hwRenderer);
        hwRenderer?.Dispose();

        Span<RaviaAdapterAttemptInfo> swAttempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaStatus swStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64u,
            64u,
            RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
            swAttempts,
            out RaviaGpuSelectionReport swReport,
            out RaviaHeadlessRenderer? swRenderer);
        swRenderer?.Dispose();

        _adapterProbeReadout =
            $"Probe: Default={hwStatus}({hwReport.SelectedBackend}/{hwReport.SelectedDeviceType},0x{hwReport.SelectedVendorId:X4}:0x{hwReport.SelectedDeviceId:X4},n={hwReport.AttemptCount}) · SysSW={swStatus}({swReport.TerminalFailureStage},n={swReport.AttemptCount})";
        StateHasChanged();
    }

    private void CaptureCpuSnapshot()
    {
        if (!_capabilities.IsSoftwareCompiled)
        {
            _snapshotReadout = "CPU renderer not compiled in this build";
            StateHasChanged();
            return;
        }

        const uint width = 240;
        const uint height = 96;
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = width,
            Height = height,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };

        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        RaviaStatus createStatus = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? renderer);
        if (createStatus != RaviaStatus.Ok || renderer is null)
        {
            _snapshotReadout = createStatus == RaviaStatus.Unsupported
                ? "CPU compiled, but disabled by managed policy (RaviaEnableSoftwareRenderer)"
                : $"CPU create failed: {createStatus}";
            StateHasChanged();
            return;
        }

        using (renderer)
        {
            FrameBuilder ui = arena.BeginFrame(width, height, 1f);
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(width),
                Height = Dimension.Px(height),
                Direction = FlexDirection.Column,
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(12f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = ui.OpenCol(in rootStyle, 1u, 1u);
            Style textStyle = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = ui.Text(in textStyle, $"{_sampleText}", 1u, 2u);
            ui.CloseCol();

            ThemePalette palette = ThemePalettes.Dark;
            RaviaStatus renderStatus = renderer.RenderFrame(context, arena, in palette, out RaviaRenderStats stats);
            if (renderStatus != RaviaStatus.Ok)
            {
                _snapshotReadout = $"Render failed: {renderStatus}";
                StateHasChanged();
                return;
            }

            uint generation = 0;
            uint stride = 0;
            RaviaCpuPixelFormat fmt = RaviaCpuPixelFormat.Rgba8Premul;
            int nonZeroPixels = 0;
            if (renderer.AcquireFrameLease(out RaviaCpuPixelLease lease) == RaviaStatus.Ok)
            {
                using (lease)
                {
                    RaviaCpuPixelBufferView view = lease.View;
                    generation = view.Generation;
                    stride = view.StrideBytes;
                    fmt = view.PixelFormat;
                    nonZeroPixels = CountNonZeroAlphaPixels(in view);
                }
            }

            ulong cacheBytes = renderer.TryGetImageCacheStats(out RaviaImageCacheStats cacheStats)
                ? cacheStats.ResidentBytes
                : 0UL;

            _snapshotReadout = $"Gen={generation} · {fmt} · Stride={stride}B · Draws={stats.DrawCalls} · Px={nonZeroPixels} · Cache={cacheBytes}B";
        }

        StateHasChanged();
    }

    private static string FormatManagedPolicyLabel()
    {
        bool hasSwitch = AppContext.TryGetSwitch("Ravia.EnableSoftwareRenderer", out bool enabled);
        bool isMobile = OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();
        if (isMobile)
        {
            return hasSwitch && enabled ? "DirectOnly" : "Disabled";
        }

        return !hasSwitch || enabled ? "Allowed" : "Disabled";
    }

    private static unsafe int CountNonZeroAlphaPixels(in RaviaCpuPixelBufferView view)
    {
        if (view.DataPtr == 0 || view.ByteLength == 0)
        {
            return 0;
        }

        ReadOnlySpan<byte> pixels = new((void*)view.DataPtr, checked((int)view.ByteLength));
        int count = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 0)
            {
                count++;
            }
        }

        return count;
    }
}
